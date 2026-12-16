using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HiddenApp;

/// <summary>
/// Cria uma "cópia" de um programa feita de hard links (não ocupa espaço extra).
/// Como o .exe da cópia fica em outro caminho, o firewall consegue bloquear só ela.
/// As cópias ficam em  X:\HiddenAppClones\  (no mesmo disco do programa original,
/// porque hard links só funcionam dentro do mesmo disco).
/// Um programa pode ter várias cópias numeradas, cada uma com bloqueio e perfil próprios:
///   Nome_HASH      → cópia 1
///   Nome_HASH_2    → cópia 2 ...
/// </summary>
internal static class CloneManager
{
    const string CloneFolderName = "HiddenAppClones";
    const int MaxFiles = 30000;

    const string MetaFileName = "_HiddenApp.json";
    const string DataDirName = "_HiddenAppData";

    public record CloneResult(string CloneExe, int Number, int Linked, int Copied, int Failed)
    {
        /// <summary>Arquivos que mudaram no original e foram refeitos na cópia nesta passada.</summary>
        public int Relinked { get; init; }
    }

    /// <summary>Uma cópia existente de um programa.</summary>
    public record CloneEntry(string Dir, int Number, string ExePath, string Label, string Args)
    {
        public bool IsBlocked => FirewallManager.IsBlocked(ExePath);
    }

    /// <summary>Dados salvos dentro da pasta da cópia (nome dado pelo usuário e argumentos usados).</summary>
    class CloneMeta
    {
        public string? Label { get; set; }
        public string? Args { get; set; }
        /// <summary>Caminho do programa original (cópias antigas não têm).</summary>
        public string? Source { get; set; }
        /// <summary>Rota (aba Rotas) por onde a cópia sai para a internet; null = internet normal.</summary>
        public string? Route { get; set; }
    }

    /// <summary>Uma cópia de qualquer programa, para a janela "Gerenciar cópias".</summary>
    public record AnyClone(string Dir, int Number, string ExePath, string Label, bool Named, string? Source, bool InUse, string? Route = null)
    {
        public bool IsBlocked => FirewallManager.IsBlocked(ExePath);
        /// <summary>Nome do programa sem o .exe (ex.: "chrome").</summary>
        public string ProgramName => Path.GetFileNameWithoutExtension(ExePath);
    }

    static readonly Regex CloneFolderRegex = new(@"_[0-9A-F]{8}(?:_(\d+))?$", RegexOptions.IgnoreCase);

    public static string CloneRootFor(string path) =>
        Path.Combine(Path.GetPathRoot(Path.GetFullPath(path))!, CloneFolderName);

    public static bool IsClone(string? exePath) =>
        exePath != null &&
        exePath.StartsWith(CloneRootFor(exePath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Pasta raiz da cópia a que um .exe (de dentro de uma cópia) pertence.</summary>
    public static string CloneDirOf(string cloneExePath)
    {
        string root = CloneRootFor(cloneExePath);
        string rel = Path.GetRelativePath(root, cloneExePath);
        return Path.Combine(root, rel.Split(Path.DirectorySeparatorChar)[0]);
    }

    /// <summary>Nome base das pastas de cópia de um programa (sempre o mesmo para o mesmo programa).</summary>
    static string BaseFolderName(string exePath)
    {
        string srcDir = Path.GetDirectoryName(Path.GetFullPath(exePath))!;
        string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(srcDir.ToLowerInvariant())))[..8];
        return $"{Path.GetFileNameWithoutExtension(exePath)}_{hash}";
    }

    /// <summary>Pasta da cópia número <paramref name="number"/> de um programa.</summary>
    public static string CloneDirFor(string exePath, int number)
    {
        string name = BaseFolderName(exePath) + (number <= 1 ? "" : $"_{number}");
        return Path.Combine(CloneRootFor(exePath), name);
    }

    /// <summary>Lista as cópias já criadas de um programa, em ordem.</summary>
    public static List<CloneEntry> ListClones(string exePath)
    {
        var list = new List<CloneEntry>();
        string root = CloneRootFor(exePath);
        if (!Directory.Exists(root)) return list;

        string baseName = BaseFolderName(exePath);
        string exeName = Path.GetFileName(exePath);
        foreach (var dir in Directory.GetDirectories(root, baseName + "*"))
        {
            string folder = Path.GetFileName(dir);
            int number;
            if (folder.Equals(baseName, StringComparison.OrdinalIgnoreCase)) number = 1;
            else if (!folder.StartsWith(baseName + "_", StringComparison.OrdinalIgnoreCase) ||
                     !int.TryParse(folder[(baseName.Length + 1)..], out number)) continue;

            string exe = Path.Combine(dir, exeName);
            if (!File.Exists(exe)) continue;
            var meta = ReadMeta(dir);
            list.Add(new CloneEntry(dir, number, exe, LabelFrom(meta, number), meta.Args ?? ""));
        }
        return list.OrderBy(c => c.Number).ToList();
    }

    /// <summary>Menor número livre para uma cópia nova (reaproveita os números de cópias apagadas).</summary>
    public static int NextNumber(string exePath) => NextNumber(ListClones(exePath));

    public static int NextNumber(IEnumerable<CloneEntry> existing)
    {
        var used = existing.Select(c => c.Number).ToHashSet();
        int n = 1;
        while (used.Contains(n)) n++;
        return n;
    }

    /// <summary>Caminhos dos .exe de todos os processos abertos (para saber quais cópias estão em uso).</summary>
    public static List<string> RunningPaths()
    {
        var running = new List<string>();
        foreach (var p in Process.GetProcesses())
        {
            try { var path = Native.GetProcessPath((uint)p.Id); if (path != null) running.Add(path); }
            catch { }
            finally { p.Dispose(); }
        }
        return running;
    }

    /// <summary>Algum programa aberto está rodando de dentro desta pasta de cópia?</summary>
    public static bool IsInUse(string cloneDir, IEnumerable<string> running) =>
        running.Any(r => r.StartsWith(cloneDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    /// <summary>Cópia "sem nome" (o usuário não deu nome), que pode ser reaproveitada por qualquer um.</summary>
    public static bool IsUnnamed(CloneEntry c) => c.Label == DefaultLabel(c.Number);

    /// <summary>
    /// Primeira cópia que pode ser reaproveitada: sem nome, fechada e fora dos favoritos.
    /// Cópias com nome ou favoritas são "identidades" do usuário (perfil próprio) e não são reaproveitadas sozinhas.
    /// </summary>
    public static CloneEntry? FindFree(IEnumerable<CloneEntry> existing, IEnumerable<string> running, Func<string, bool> isFavorite) =>
        existing.Where(c => IsUnnamed(c) && !isFavorite(c.ExePath) && !IsInUse(c.Dir, running))
                .OrderBy(c => c.Number).FirstOrDefault();

    /// <summary>Todas as cópias de todos os programas, em todos os discos.</summary>
    public static List<AnyClone> ListAllClones()
    {
        var list = new List<AnyClone>();
        var running = RunningPaths();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            string root = Path.Combine(drive.RootDirectory.FullName, CloneFolderName);
            if (!Directory.Exists(root)) continue;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var dir in dirs)
            {
                string folder = Path.GetFileName(dir);
                var m = CloneFolderRegex.Match(folder);
                if (!m.Success) continue;
                int number = m.Groups[1].Success && int.TryParse(m.Groups[1].Value, out int n) ? n : 1;
                var meta = ReadMeta(dir);
                // O .exe principal tem o nome da pasta sem o "_HASH[_N]" (ou o nome do original, se salvo)
                string exeName = meta.Source != null ? Path.GetFileName(meta.Source) : folder[..m.Index] + ".exe";
                string exe = Path.Combine(dir, exeName);
                if (!File.Exists(exe))
                {
                    // Nome com maiúsculas/minúsculas diferentes ou pasta incompleta: pega o .exe de mesmo nome base
                    exe = Directory.EnumerateFiles(dir, "*.exe").FirstOrDefault(f =>
                        Path.GetFileNameWithoutExtension(f).Equals(folder[..m.Index], StringComparison.OrdinalIgnoreCase)) ?? exe;
                }
                string label = LabelFrom(meta, number);
                list.Add(new AnyClone(dir, number, exe, label, !string.IsNullOrWhiteSpace(meta.Label), meta.Source, IsInUse(dir, running), meta.Route));
            }
        }
        return list.OrderBy(c => c.ProgramName, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Number).ToList();
    }

    /// <summary>Apaga a pasta de uma cópia (só os links; o original não é tocado). Devolve false se não deu.</summary>
    public static bool DeleteClone(string cloneDir)
    {
        string root = Path.GetDirectoryName(cloneDir)!;
        if (!Path.GetFileName(root).Equals(CloneFolderName, StringComparison.OrdinalIgnoreCase)) return false; // segurança
        try { Directory.Delete(cloneDir, true); }
        catch { return false; }
        try { if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root); } catch { }
        return true;
    }

    /// <summary>Número da cópia a partir de um .exe que está dentro dela.</summary>
    public static int NumberOf(string cloneExePath)
    {
        var m = CloneFolderRegex.Match(Path.GetFileName(CloneDirOf(cloneExePath)));
        return m.Success && m.Groups[1].Success && int.TryParse(m.Groups[1].Value, out int n) ? n : 1;
    }

    /// <summary>Nome exibido de uma cópia: o nome dado pelo usuário ou "Cópia N".</summary>
    public static string LabelOf(string cloneExePath)
    {
        int n = NumberOf(cloneExePath);
        return LabelFrom(ReadMeta(CloneDirOf(cloneExePath)), n);
    }

    /// <summary>Argumentos usados da última vez para abrir esta cópia.</summary>
    public static string ArgsOf(string cloneExePath) => ReadMeta(CloneDirOf(cloneExePath)).Args ?? "";

    /// <summary>Rota da cópia (id da aba Rotas) ou null se ela sai pela internet normal.</summary>
    public static string? RouteOf(string? cloneExePath) =>
        IsClone(cloneExePath) ? ReadMeta(CloneDirOf(cloneExePath!)).Route : null;

    /// <summary>Define por qual rota a cópia sai (null = internet normal).</summary>
    public static void SetRoute(string cloneExePath, string? routeId)
    {
        try
        {
            string dir = CloneDirOf(cloneExePath);
            var meta = ReadMeta(dir);
            meta.Route = string.IsNullOrEmpty(routeId) ? null : routeId;
            File.WriteAllText(Path.Combine(dir, MetaFileName), JsonSerializer.Serialize(meta));
        }
        catch { }
    }

    /// <summary>Pasta de perfil da cópia (usada pelos navegadores com perfil próprio).</summary>
    public static string ProfileDirOf(string cloneExePath) => Path.Combine(CloneDirOf(cloneExePath), DataDirName);

    static string LabelFrom(CloneMeta meta, int number) =>
        string.IsNullOrWhiteSpace(meta.Label) ? DefaultLabel(number) : meta.Label.Trim();

    /// <summary>Nome padrão de uma cópia sem nome ("Cópia 2"), no idioma da interface.</summary>
    public static string DefaultLabel(int number) => L.F("Cópia {0}", number);

    static CloneMeta ReadMeta(string cloneDir)
    {
        try
        {
            string f = Path.Combine(cloneDir, MetaFileName);
            if (File.Exists(f)) return JsonSerializer.Deserialize<CloneMeta>(File.ReadAllText(f)) ?? new();
        }
        catch { }
        return new();
    }

    /// <summary>Salva o nome e os argumentos da cópia (para reabrir do mesmo jeito depois).</summary>
    public static void SaveMeta(string cloneExePath, string? label, string args, string? source = null)
    {
        try
        {
            var old = ReadMeta(CloneDirOf(cloneExePath));
            source ??= old.Source;
            var meta = new CloneMeta { Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim(), Args = args, Source = source, Route = old.Route };
            File.WriteAllText(Path.Combine(CloneDirOf(cloneExePath), MetaFileName), JsonSerializer.Serialize(meta));
        }
        catch { }
    }

    /// <summary>Conta os arquivos da pasta do programa (para avisar se for gigante).</summary>
    public static int CountFiles(string exePath)
    {
        int n = 0;
        foreach (var _ in EnumerateFiles(Path.GetDirectoryName(exePath)!))
            if (++n > MaxFiles) break;
        return n;
    }

    public static bool TooManyFiles(int count) => count > MaxFiles;

    /// <summary>
    /// Cria (ou atualiza) a cópia. Arquivos que já existem e não mudaram são mantidos,
    /// então abrir a cópia de novo é instantâneo.
    /// </summary>
    public static CloneResult CreateOrUpdate(string exePath, int number, IProgress<string>? progress = null)
    {
        exePath = Path.GetFullPath(exePath);
        if (IsClone(exePath)) throw new InvalidOperationException("Esse programa já é uma cópia do HiddenApp.");

        string srcDir = Path.GetDirectoryName(exePath)!;
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (winDir.Length > 0 && srcDir.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Programas da pasta do Windows não podem ser copiados.");

        if (number < 1) number = NextNumber(exePath);
        string dstDir = CloneDirFor(exePath, number);
        Directory.CreateDirectory(dstDir);

        int linked = 0, copied = 0, failed = 0, done = 0, relinked = 0;
        foreach (var src in EnumerateFiles(srcDir))
        {
            string rel = Path.GetRelativePath(srcDir, src);
            string dst = Path.Combine(dstDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);

            if (++done % 200 == 0) progress?.Report($"Preparando cópia... {done} arquivos");

            try
            {
                if (File.Exists(dst))
                {
                    var a = new FileInfo(src); var b = new FileInfo(dst);
                    if (a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc) { linked++; continue; }
                    File.Delete(dst); // o original foi atualizado: refaz o link
                    relinked++;
                }

                if (Native.CreateHardLink(dst, src, IntPtr.Zero)) linked++;
                else { File.Copy(src, dst, true); copied++; } // sem permissão p/ link: copia de verdade
            }
            catch { failed++; }
        }

        string cloneExe = Path.Combine(dstDir, Path.GetFileName(exePath));
        if (!File.Exists(cloneExe))
            throw new InvalidOperationException("Não foi possível criar o executável da cópia.");

        return new CloneResult(cloneExe, number, linked, copied, failed) { Relinked = relinked };
    }

    /// <summary>
    /// Sincroniza uma cópia existente com o programa original antes de abrir (arquivos novos ou atualizados no original
    /// viram links novos). Usado ao abrir pelos favoritos, bandeja, bloqueados e "Gerenciar cópias", que antes abriam a
    /// cópia como estava. Cópias antigas sem <c>Source</c> salvo, ou de um original que sumiu, ficam como estão (null).
    /// </summary>
    public static CloneResult? Refresh(string cloneExe)
    {
        string dir = CloneDirOf(cloneExe);
        string? source = ReadMeta(dir).Source;
        if (string.IsNullOrEmpty(source) || !File.Exists(source)) return null;
        int number = NumberOf(cloneExe);
        if (!CloneDirFor(source, number).Equals(dir, StringComparison.OrdinalIgnoreCase)) return null;
        try { return CreateOrUpdate(source, number); }
        catch { return null; }
    }

    /// <summary>
    /// Sugere argumentos para programas que só deixam abrir uma instância
    /// (sem isso eles só "repassam" a janela para o programa original).
    /// </summary>
    public static string SuggestArgs(string exePath, int number)
    {
        string dataDir = Path.Combine(CloneDirFor(exePath, number), DataDirName);
        return Path.GetFileName(exePath).ToLowerInvariant() switch
        {
            "chrome.exe" or "msedge.exe" or "brave.exe" or "vivaldi.exe" or "opera.exe"
                => $"--user-data-dir=\"{dataDir}\"",
            "firefox.exe" => $"-no-remote -profile \"{dataDir}\"",
            _ => ""
        };
    }

    /// <summary>Abre a cópia como usuário comum. Retorna o PID (ou 0).</summary>
    public static int Launch(string cloneExe, string args)
    {
        // Firefox exige que a pasta do perfil exista
        if (args.Contains(DataDirName))
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(cloneExe)!, DataDirName));

        // Cópia que sai por uma rota (aba Rotas): liga o túnel e aponta o programa para ele
        args = RouteManager.PrepareLaunch(cloneExe, args, out var env);

        string workDir = Path.GetDirectoryName(cloneExe)!;
        int pid = Native.StartUnelevated(cloneExe, args, workDir, env);
        if (pid != 0) return pid;

        // Plano B: abre normalmente (vai herdar o modo administrador)
        var psi = new ProcessStartInfo(cloneExe, args) { WorkingDirectory = workDir, UseShellExecute = false };
        if (env != null) foreach (var (k, v) in env) psi.Environment[k] = v;
        var p = Process.Start(psi);
        return p?.Id ?? 0;
    }

    /// <summary>Apaga todas as cópias de todos os discos (só apaga os links, nunca o original).</summary>
    public static (int deleted, int inUse) DeleteAllClones()
    {
        int deleted = 0, inUse = 0;

        // Caminhos de todos os processos abertos, para não apagar uma cópia em uso
        var running = RunningPaths();

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            string root = Path.Combine(drive.RootDirectory.FullName, CloneFolderName);
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (IsInUse(dir, running)) { inUse++; continue; }
                try { Directory.Delete(dir, true); deleted++; }
                catch { inUse++; } // programa da cópia ainda aberto
            }
            try { if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root); } catch { }
        }
        return (deleted, inUse);
    }

    /// <summary>Lista arquivos recursivamente, sem entrar em atalhos de pasta (junctions/symlinks).</summary>
    static IEnumerable<string> EnumerateFiles(string dir)
    {
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            string[] files, subdirs;
            try
            {
                files = Directory.GetFiles(current);
                subdirs = Directory.GetDirectories(current);
            }
            catch { continue; }

            foreach (var f in files) yield return f;
            foreach (var d in subdirs)
            {
                try
                {
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                    if (Path.GetFileName(d).Equals("_HiddenAppData", StringComparison.OrdinalIgnoreCase)) continue;
                }
                catch { continue; }
                stack.Push(d);
            }
        }
    }
}
