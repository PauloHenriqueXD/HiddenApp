using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HiddenApp;

/// <summary>Uma rota da aba "Rotas": uma configuração WireGuard (.conf) do usuário.</summary>
internal class RouteInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    /// <summary>Porta do proxy local (127.0.0.1) que o wireproxy abre para esta rota.</summary>
    public int Port { get; set; }
    /// <summary>Resultado do último "Testar" (ex.: "NL · 185.107.56.10"), só para mostrar.</summary>
    public string? LastTest { get; set; }
}

/// <summary>
/// Rotas: faz só uma cópia de navegador sair por uma VPN WireGuard do usuário, sem mexer no resto do PC.
/// O wireproxy (embutido no .exe, compilado do código oficial pelo workflow) conecta no servidor WireGuard
/// inteiramente sem driver e abre um proxy SOCKS5 em 127.0.0.1; a cópia do navegador é aberta apontando para ele.
/// Nada é instalado no Windows: sem placa de rede virtual e sem mudar rotas do sistema.
/// </summary>
internal static class RouteManager
{
    const string EngineResource = "wireproxy.exe";
    const int FirstPort = 25344;

    static AppSettings? _settings;
    static readonly Dictionary<string, Process> Running = new();
    static readonly Dictionary<string, string> LastErrors = new();
    /// <summary>Rotas ligadas pelo botão "Ligar": não são desligadas sozinhas por falta de uso.</summary>
    static readonly HashSet<string> Manual = new();

    /// <summary>Pasta das rotas (os .conf ficam aqui; apagada junto com os dados no "Desinstalar").</summary>
    static string RoutesDir => Path.Combine(AppSettings.DataDir, "routes");
    static string EnginePath => Path.Combine(AppSettings.DataDir, "bin", "wireproxy.exe");

    public static event Action? Changed;

    public static void Init(AppSettings settings)
    {
        _settings = settings;
        KillOrphans();
        RestorePendingDiscord(); // o HiddenApp foi fechado com um Discord aberto pela rota
    }

    public static IReadOnlyList<RouteInfo> Routes => _settings?.Routes ?? new List<RouteInfo>();
    public static RouteInfo? Find(string? id) => id == null ? null : Routes.FirstOrDefault(r => r.Id == id);

    /// <summary>Este build tem o wireproxy embutido? (builds locais sem Go não têm)</summary>
    public static bool EngineAvailable =>
        Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains(EngineResource);

    public static bool IsRunning(string id) => Running.TryGetValue(id, out var p) && !HasExited(p);

    static bool HasExited(Process p) { try { return p.HasExited; } catch { return true; } }

    // ---------- Programas ----------

    static readonly string[] ChromiumExes = { "chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "opera.exe", "chromium.exe" };

    /// <summary>Qualquer programa pode tentar sair por uma rota (o HiddenApp confere depois de abrir).</summary>
    public static bool Supports(string? exePath) => !string.IsNullOrWhiteSpace(exePath) &&
        exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    public static bool IsFirefox(string? exePath) =>
        Path.GetFileName(exePath ?? "").Equals("firefox.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Navegador Chromium ou programa feito com Electron/CEF (Discord, Spotify, VS Code...): aceitam --proxy-server.
    /// Reconhece pelos arquivos que esses programas sempre trazem ao lado do .exe.
    /// </summary>
    public static bool IsChromiumLike(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        if (ChromiumExes.Contains(Path.GetFileName(exePath).ToLowerInvariant())) return true;
        string dir = Path.GetDirectoryName(exePath) ?? "";
        try
        {
            return File.Exists(Path.Combine(dir, "v8_context_snapshot.bin")) ||
                   (File.Exists(Path.Combine(dir, "icudtl.dat")) && File.Exists(Path.Combine(dir, "resources.pak")));
        }
        catch { return false; }
    }

    /// <summary>O programa costuma obedecer a rota? (navegadores e Electron sim; o resto depende do programa)</summary>
    public static bool KnownToWork(string? exePath) => IsFirefox(exePath) || IsChromiumLike(exePath);

    /// <summary>Endereço da internet (não é da rede local nem do próprio PC).</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return false;
        byte[] b = ip.GetAddressBytes();
        if (b.Length != 4) return true;
        return !(b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) ||
                 (b[0] == 169 && b[1] == 254) || b[0] == 0 || b[0] >= 224);
    }

    /// <summary>
    /// Confere se a cópia aberta está mesmo saindo pela rota: conta as conexões dela com o proxy local
    /// e as que vão direto para a internet (programa que ignora proxy).
    /// </summary>
    public static (int ViaRoute, int Direct) CheckConnections(string cloneExe)
    {
        var route = Find(CloneManager.RouteOf(cloneExe));
        if (route == null) return (0, 0);
        return CheckConnections(WindowEnumerator.GetPidsForExes(FirewallManager.TargetsFor(cloneExe)), route);
    }

    /// <summary>Mesmo teste para um programa aberto direto pela rota (sem cópia).</summary>
    public static (int ViaRoute, int Direct) CheckDirect(string exePath, RouteInfo route) =>
        CheckConnections(WindowEnumerator.GetPidsForExe(exePath), route);

    static (int ViaRoute, int Direct) CheckConnections(HashSet<uint> pids, RouteInfo route)
    {
        int via = 0, direct = 0;
        foreach (var c in Native.GetTcpConnections())
        {
            if (!pids.Contains(c.Pid)) continue;
            if (IPAddress.IsLoopback(c.Remote) && c.RemotePort == route.Port) via++;
            else if (IsPublic(c.Remote)) direct++;
        }
        return (via, direct);
    }

    // ---------- Cadastro ----------

    /// <summary>Importa um .conf do WireGuard (ex.: baixado do ProtonVPN grátis) como rota nova.</summary>
    public static RouteInfo Import(string confPath, string name)
    {
        if (_settings == null) throw new InvalidOperationException("Rotas não iniciadas.");
        string text = File.ReadAllText(confPath);
        if (!text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) ||
            !text.Contains("[Peer]", StringComparison.OrdinalIgnoreCase) ||
            !text.Contains("PrivateKey", StringComparison.OrdinalIgnoreCase) ||
            !text.Contains("Endpoint", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(L.T("Esse arquivo não parece uma configuração WireGuard (.conf). Ele precisa ter as partes [Interface] e [Peer]."));

        var route = new RouteInfo { Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(confPath) : name.Trim() };
        route.Port = FreePort();
        Directory.CreateDirectory(RoutesDir);
        File.WriteAllText(ConfPath(route), text);
        _settings.Routes.Add(route);
        _settings.Save();
        Changed?.Invoke();
        return route;
    }

    public static void Rename(RouteInfo route, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        route.Name = name.Trim();
        _settings?.Save();
        Changed?.Invoke();
    }

    public static void Remove(RouteInfo route)
    {
        Stop(route.Id);
        try { File.Delete(ConfPath(route)); } catch { }
        try { File.Delete(EngineConfPath(route)); } catch { }
        _settings?.Routes.Remove(route);
        _settings?.Save();
        Changed?.Invoke();
    }

    static string ConfPath(RouteInfo r) => Path.Combine(RoutesDir, r.Id + ".conf");
    static string EngineConfPath(RouteInfo r) => Path.Combine(RoutesDir, r.Id + ".wireproxy.conf");

    // ---------- Ligar / desligar ----------

    /// <summary>Liga o túnel da rota (se ainda não estiver) e espera o proxy local aceitar conexões.</summary>
    public static void Start(RouteInfo route, bool manual = false)
    {
        if (manual) Manual.Add(route.Id);
        if (IsRunning(route.Id)) return;
        LastErrors.Remove(route.Id);
        if (!EngineAvailable)
            throw new InvalidOperationException(L.T("Este HiddenApp foi compilado sem o componente de rotas (wireproxy). Use o executável publicado no GitHub."));
        ExtractEngine();

        // Porta ocupada por outro programa: escolhe outra
        if (route.Port <= 0 || !PortFree(route.Port)) { route.Port = FreePort(); _settings?.Save(); }

        Directory.CreateDirectory(RoutesDir);
        // WGConfig aponta para o .conf do usuário; o proxy só escuta no próprio computador
        File.WriteAllText(EngineConfPath(route),
            $"WGConfig = {ConfPath(route)}\n\n[Socks5]\nBindAddress = 127.0.0.1:{route.Port}\n");

        var psi = new ProcessStartInfo(EnginePath, $"-s -c \"{EngineConfPath(route)}\"")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true,
            WorkingDirectory = RoutesDir
        };
        var p = Process.Start(psi) ?? throw new InvalidOperationException(L.T("Não foi possível iniciar a rota."));
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) { err.AppendLine(e.Data); if (err.Length > 4000) err.Remove(0, 1000); } };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (err) { err.AppendLine(e.Data); if (err.Length > 4000) err.Remove(0, 1000); } };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) =>
        {
            // Desligada pelo HiddenApp (Stop) não é "queda": só guarda o erro se ela caiu sozinha
            if (Running.TryGetValue(route.Id, out var cur) && cur == p)
                lock (err) LastErrors[route.Id] = err.ToString().Trim();
            Changed?.Invoke();
        };

        // Espera o proxy abrir a porta (até 6 s)
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(6))
        {
            if (HasExited(p))
            {
                string msg; lock (err) msg = err.ToString().Trim();
                throw new InvalidOperationException(L.T("A rota não conseguiu ligar. Confira se o arquivo .conf está certo e não expirou.") +
                                                    (msg.Length > 0 ? "\n\n" + Tail(msg, 600) : ""));
            }
            if (!PortFree(route.Port)) break;
            Thread.Sleep(100);
        }
        Running[route.Id] = p;
        Changed?.Invoke();
    }

    public static void Stop(string id)
    {
        Manual.Remove(id);
        LastErrors.Remove(id);
        if (!Running.Remove(id, out var p)) return;
        try { if (!p.HasExited) p.Kill(true); } catch { }
        p.Dispose();
        Changed?.Invoke();
    }

    public static void StopAll()
    {
        foreach (var id in Running.Keys.ToList()) Stop(id);
    }

    /// <summary>Último erro do wireproxy desta rota (se ela caiu sozinha).</summary>
    public static string? LastError(string id) => LastErrors.TryGetValue(id, out var e) && e.Length > 0 ? e : null;

    /// <summary>Desliga rotas que não estão sendo usadas por nenhuma cópia aberta.</summary>
    public static void StopUnused()
    {
        if (Running.Count == 0 && Direct.Count == 0) return;
        var running = CloneManager.RunningPaths();
        var used = new HashSet<string>();
        // Programas abertos direto pela rota (sem cópia): contam enquanto estiverem abertos
        foreach (var (exe, id) in Direct.ToList())
        {
            if (running.Contains(exe, StringComparer.OrdinalIgnoreCase)) used.Add(id);
            else
            {
                Direct.Remove(exe);
                if (IsDiscord(exe)) RestoreDiscord(); // fechou: as atualizações do Discord voltam ao normal
            }
        }
        if (Running.Count == 0) return;
        foreach (var c in CloneManager.ListAllClones().Where(c => c.Route != null && CloneManager.IsInUse(c.Dir, running)))
            used.Add(c.Route!);
        foreach (var id in Running.Keys.ToList())
            if (!used.Contains(id) && !Manual.Contains(id)) Stop(id);
    }

    // ---------- Abrir um programa direto pela rota (sem cópia) ----------

    /// <summary>Programas (não navegadores) abertos direto pela rota nesta sessão: .exe → id da rota.</summary>
    static readonly Dictionary<string, string> Direct = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Programas instalados pelo Squirrel (Discord, Slack, GitHub Desktop...) têm na pasta principal só um "lançador" com o mesmo
    /// nome, que abre o programa de verdade em app-X.Y.Z\ e fecha. Argumentos passados ao lançador não chegam ao programa,
    /// e ele fecha logo (parece que o programa fechou). Devolve o .exe de verdade da versão mais nova, se houver.
    /// </summary>
    public static string ResolveLauncher(string exePath)
    {
        try
        {
            string dir = Path.GetDirectoryName(exePath)!;
            string name = Path.GetFileName(exePath);
            var real = Directory.GetDirectories(dir, "app-*")
                .Select(d => (Dir: d, Version: Version.TryParse(Path.GetFileName(d)[4..], out var v) ? v : null))
                .Where(x => x.Version != null && File.Exists(Path.Combine(x.Dir, name)))
                .OrderByDescending(x => x.Version)
                .FirstOrDefault();
            return real.Dir != null ? Path.Combine(real.Dir, name) : exePath;
        }
        catch { return exePath; }
    }

    /// <summary>Navegador conhecido: usa cópia (dá para ter um normal e outro pela rota ao mesmo tempo).</summary>
    public static bool IsBrowser(string? exePath) =>
        IsFirefox(exePath) || ChromiumExes.Contains(Path.GetFileName(exePath ?? "").ToLowerInvariant());

    /// <summary>Rota de um programa aberto direto pela rota (ou null).</summary>
    public static string? DirectRouteOf(string? exePath) =>
        exePath != null && Direct.TryGetValue(exePath, out var id) ? id : null;

    /// <summary>
    /// Abre o próprio programa (não uma cópia) saindo pela rota. Usado para programas que não funcionam como cópia
    /// (ex.: Discord e outros Electron instalados pelo Squirrel procuram os módulos na pasta original).
    /// O programa precisa estar fechado antes: se já estiver aberto, ele só repassaria para a janela existente.
    /// </summary>
    public static int LaunchDirect(string exePath, RouteInfo route)
    {
        Start(route);
        if (IsDiscord(exePath)) PatchDiscord(exePath);
        string args = ProxyArgs(exePath, route, "", out var env);
        string dir = Path.GetDirectoryName(exePath)!;
        int pid = Native.StartUnelevated(exePath, args, dir, env);
        if (pid == 0)
        {
            var psi = new ProcessStartInfo(exePath, args) { WorkingDirectory = dir, UseShellExecute = false };
            if (env != null) foreach (var (k, v) in env) psi.Environment[k] = v;
            pid = Process.Start(psi)?.Id ?? 0;
        }
        Direct[exePath] = route.Id;
        return pid;
    }

    /// <summary>Programas abertos direto por esta rota que ainda estão rodando.</summary>
    public static List<string> DirectUsersOf(string routeId)
    {
        var running = CloneManager.RunningPaths();
        return Direct.Where(d => d.Value == routeId && running.Contains(d.Key, StringComparer.OrdinalIgnoreCase)).Select(d => d.Key).ToList();
    }

    /// <summary>Abre o programa de novo na internet normal (já fechado antes). Discord: devolve as atualizações primeiro.</summary>
    public static void ReopenNormal(string exePath)
    {
        Direct.Remove(exePath);
        if (IsDiscord(exePath)) RestoreDiscord();
        string dir = Path.GetDirectoryName(exePath)!;
        if (Native.StartUnelevated(exePath, "", dir) == 0)
            Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = dir, UseShellExecute = false });
    }

    // ---------- Discord ----------
    // O atualizador do Discord não funciona por proxy (fica em "Update failed — retrying"). O próprio Discord tem as opções
    // SKIP_HOST_UPDATE e SKIP_MODULE_UPDATE no settings.json: ligamos só enquanto ele está aberto pela rota e devolvemos
    // os valores de antes quando ele fecha (anotado em discord-restore.json, caso o HiddenApp feche antes).

    static string RestoreFile => Path.Combine(AppSettings.DataDir, "discord-restore.json");
    static readonly string[] DiscordKeys = { "SKIP_HOST_UPDATE", "SKIP_MODULE_UPDATE" };

    public static bool IsDiscord(string? exePath) =>
        Path.GetFileName(exePath ?? "").ToLowerInvariant() is "discord.exe" or "discordptb.exe" or "discordcanary.exe";

    /// <summary>settings.json do Discord (%AppData%\discord, discordptb ou discordcanary).</summary>
    static string DiscordSettingsFile(string exePath) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant(), "settings.json");

    sealed class DiscordRestore
    {
        public string File { get; set; } = "";
        /// <summary>Valor original de cada opção (null = a opção não existia).</summary>
        public Dictionary<string, bool?> Original { get; set; } = new();
    }

    static void PatchDiscord(string exePath)
    {
        try
        {
            string file = DiscordSettingsFile(exePath);
            var json = (File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) : null) as JsonObject ?? new JsonObject();
            // Se já há uma restauração pendente, ela guarda os valores originais de verdade
            if (!File.Exists(RestoreFile))
            {
                var restore = new DiscordRestore { File = file };
                foreach (var key in DiscordKeys)
                    restore.Original[key] = json[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
                File.WriteAllText(RestoreFile, JsonSerializer.Serialize(restore));
            }
            foreach (var key in DiscordKeys) json[key] = true;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* sem o ajuste o Discord só fica tentando atualizar */ }
    }

    /// <summary>Devolve as opções de atualização do Discord como estavam antes (também usado no "Desinstalar").</summary>
    public static void RestoreDiscord()
    {
        try
        {
            if (!File.Exists(RestoreFile)) return;
            var restore = JsonSerializer.Deserialize<DiscordRestore>(File.ReadAllText(RestoreFile));
            if (restore != null && File.Exists(restore.File))
            {
                var json = JsonNode.Parse(File.ReadAllText(restore.File)) as JsonObject ?? new JsonObject();
                foreach (var (key, value) in restore.Original)
                {
                    if (value is bool b) json[key] = b;
                    else json.Remove(key);
                }
                File.WriteAllText(restore.File, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            File.Delete(RestoreFile);
        }
        catch { }
    }

    /// <summary>Ao abrir o HiddenApp: restauração que ficou para trás, se o Discord já estiver fechado.</summary>
    static void RestorePendingDiscord()
    {
        if (!File.Exists(RestoreFile)) return;
        bool discordOpen = Process.GetProcesses().Any(p =>
        {
            try { return IsDiscord(p.ProcessName + ".exe"); } catch { return false; } finally { p.Dispose(); }
        });
        if (!discordOpen) RestoreDiscord();
    }

    /// <summary>Argumentos e variáveis de ambiente que fazem um programa sair pelo proxy local da rota.</summary>
    static string ProxyArgs(string exePath, RouteInfo route, string args, out Dictionary<string, string>? env)
    {
        env = null;
        bool chromium = IsChromiumLike(exePath);
        if (!chromium && !IsFirefox(exePath))
        {
            // Programas comuns: proxy por variáveis de ambiente (curl, Python, Go, Node e outros leem).
            // Não vai para Chromium/Electron: o atualizador do Discord, por exemplo, lê HTTPS_PROXY mas não aceita
            // SOCKS5 e falha ("Update failed — retrying"); esses já saem pela rota com --proxy-server.
            string socks = $"socks5://127.0.0.1:{route.Port}";
            env = new Dictionary<string, string>
            {
                ["ALL_PROXY"] = $"socks5h://127.0.0.1:{route.Port}",
                ["HTTP_PROXY"] = socks,
                ["HTTPS_PROXY"] = socks,
                ["NO_PROXY"] = "localhost,127.0.0.1"
            };
        }
        if (!chromium) return args;
        // Chromium/Electron: proxy SOCKS5 e WebRTC sem vazar o endereço real
        string result = $"{args} --proxy-server=\"socks5://127.0.0.1:{route.Port}\" --force-webrtc-ip-handling-policy=disable_non_proxied_udp";
        // Só navegadores: nenhuma consulta de DNS fora do túnel (em programas Electron isso pode quebrar recursos locais)
        if (IsBrowser(exePath)) result += " --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\"";
        return result.Trim();
    }

    // ---------- Abrir a cópia pela rota ----------

    /// <summary>
    /// Chamado ao abrir qualquer cópia. Se ela tem rota e não está bloqueada, liga o túnel e devolve os argumentos
    /// com o proxy; se não tem rota, devolve os argumentos como vieram (e desfaz o proxy do Firefox, se havia).
    /// Cópia bloqueada nunca sai pela rota: o bloqueio do firewall vale para ela, mas não para o wireproxy.
    /// </summary>
    public static string PrepareLaunch(string cloneExe, string args, out Dictionary<string, string>? env)
    {
        env = null;
        string? id = CloneManager.RouteOf(cloneExe);
        var route = Find(id);
        bool firefox = IsFirefox(cloneExe);

        if (route == null || FirewallManager.IsBlocked(cloneExe) || !Supports(cloneExe))
        {
            if (firefox) WriteFirefoxPrefs(cloneExe, null);
            return args;
        }

        Start(route);
        string result = ProxyArgs(cloneExe, route, args, out var vars);
        env = vars;
        if (firefox) WriteFirefoxPrefs(cloneExe, route.Port);
        return result;
    }

    const string FirefoxMarker = "// HiddenApp: rota";

    /// <summary>Firefox não aceita proxy por argumento: grava as preferências no perfil da cópia.</summary>
    static void WriteFirefoxPrefs(string cloneExe, int? port)
    {
        try
        {
            string dir = CloneManager.ProfileDirOf(cloneExe);
            string file = Path.Combine(dir, "user.js");
            if (port == null)
            {
                // Só mexe se o arquivo for nosso
                if (File.Exists(file) && File.ReadAllText(file).StartsWith(FirefoxMarker))
                    File.WriteAllText(file, FirefoxMarker + "\nuser_pref(\"network.proxy.type\", 0);\n");
                return;
            }
            Directory.CreateDirectory(dir);
            File.WriteAllText(file, FirefoxMarker + "\n" +
                "user_pref(\"network.proxy.type\", 1);\n" +
                "user_pref(\"network.proxy.socks\", \"127.0.0.1\");\n" +
                $"user_pref(\"network.proxy.socks_port\", {port});\n" +
                "user_pref(\"network.proxy.socks_version\", 5);\n" +
                "user_pref(\"network.proxy.socks_remote_dns\", true);\n" +
                "user_pref(\"network.trr.mode\", 5);\n" +
                "user_pref(\"media.peerconnection.ice.proxy_only\", true);\n");
        }
        catch { }
    }

    // ---------- Teste ----------

    /// <summary>
    /// Pergunta à Cloudflare (cdn-cgi/trace) qual endereço e país aparecem saindo pela rota.
    /// Só roda quando o usuário clica em "Testar".
    /// </summary>
    public static async Task<(string Ip, string Country)> TestAsync(RouteInfo route)
    {
        await Task.Run(() => Start(route));
        using var handler = new HttpClientHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{route.Port}"), UseProxy = true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        string text = await http.GetStringAsync("https://www.cloudflare.com/cdn-cgi/trace");
        string ip = "", loc = "";
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith("ip=")) ip = line[3..].Trim();
            else if (line.StartsWith("loc=")) loc = line[4..].Trim();
        }
        route.LastTest = $"{loc} · {ip}";
        _settings?.Save();
        Changed?.Invoke();
        return (ip, CountryName(loc));
    }

    public static string CountryName(string code)
    {
        try { return new System.Globalization.RegionInfo(code).NativeName; }
        catch { return code; }
    }

    // ---------- Motor (wireproxy) ----------

    /// <summary>Extrai o wireproxy embutido para %AppData%\HiddenApp\bin (só se mudou).</summary>
    static void ExtractEngine()
    {
        using var res = Assembly.GetExecutingAssembly().GetManifestResourceStream(EngineResource)
                        ?? throw new InvalidOperationException("wireproxy ausente.");
        using var ms = new MemoryStream();
        res.CopyTo(ms);
        byte[] data = ms.ToArray();
        if (File.Exists(EnginePath))
        {
            try
            {
                using var f = File.OpenRead(EnginePath);
                if (SHA256.HashData(f).AsSpan().SequenceEqual(SHA256.HashData(data))) return;
            }
            catch { }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(EnginePath)!);
        File.WriteAllBytes(EnginePath, data);
    }

    /// <summary>Fecha wireproxy que ficou aberto de uma execução anterior (app fechado à força).</summary>
    static void KillOrphans()
    {
        foreach (var p in Process.GetProcessesByName("wireproxy"))
        {
            try
            {
                if (string.Equals(p.MainModule?.FileName, EnginePath, StringComparison.OrdinalIgnoreCase)) p.Kill(true);
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    static bool PortFree(int port)
    {
        try
        {
            var l = new TcpListener(IPAddress.Loopback, port);
            l.Start();
            l.Stop();
            return true;
        }
        catch { return false; }
    }

    static int FreePort()
    {
        var used = Routes.Select(r => r.Port).ToHashSet();
        for (int port = FirstPort; port < FirstPort + 200; port++)
            if (!used.Contains(port) && PortFree(port)) return port;
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int any = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return any;
    }

    static string Tail(string text, int max) => text.Length <= max ? text : "…" + text[^max..];
}
