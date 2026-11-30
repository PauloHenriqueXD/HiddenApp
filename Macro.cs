using System.Text.Json;
using System.Text.Json.Serialization;

namespace HiddenApp;

public enum ClickButton { Esquerdo, Direito, Meio }

public enum ClickAction { Clique, CliqueDuplo, Segurar }

/// <summary>O que o passo faz: clicar num ponto da janela ou apertar uma tecla.</summary>
public enum StepKind { Clique, Tecla, Texto }

/// <summary>O que acontece quando a tecla de gatilho é apertada.</summary>
public enum TriggerMode { RodarAteParar, UmaVolta }

/// <summary>Quando o agendamento se repete.</summary>
public enum ScheduleRepeat { TodoDia, UmaVez }

public enum ClickMode
{
    /// <summary>Manda o clique direto para o controle embaixo do ponto, sem mexer no mouse (não funciona em todo programa).</summary>
    SegundoPlano,
    /// <summary>Move o mouse de verdade e clica (funciona em quase tudo, mas a janela precisa estar na frente).</summary>
    Real,
    // Modos removidos na 2.0.0 (não funcionaram). Continuam aqui só para macros salvas/exportadas com eles
    // abrirem sem erro: ao carregar, viram SegundoPlano/Real (ver MacroStore.Normalize).
    SegundoPlanoAlternativo,
    RealComRetorno,
}

/// <summary>Um passo da macro: um clique num ponto da janela ou uma tecla.</summary>
public class MacroStep
{
    /// <summary>Nome ou descrição opcional do passo (ex.: "Botão Coletar"), para entender o que cada um faz.</summary>
    public string? Label { get; set; }

    public StepKind Kind { get; set; } = StepKind.Clique;

    /// <summary>Tecla do passo "Tecla", com Ctrl/Alt/Shift se houver (valor de <see cref="Keys"/>). 0 = nenhuma.</summary>
    public int Key { get; set; }

    /// <summary>Texto digitado pelo passo "Texto".</summary>
    public string? Text { get; set; }
    /// <summary>Apertar Enter depois de digitar o texto (ex.: enviar no chat).</summary>
    public bool PressEnter { get; set; }
    /// <summary>Pausa entre as letras do texto, em ms (alguns programas perdem letras se for rápido demais).</summary>
    public int CharDelayMs { get; set; } = 20;

    /// <summary>Posição relativa à área interna da janela (0 a 1), para continuar certa se a janela mudar de tamanho.</summary>
    public double RelX { get; set; } = 0.5;
    public double RelY { get; set; } = 0.5;

    public ClickButton Button { get; set; } = ClickButton.Esquerdo;
    public ClickAction Action { get; set; } = ClickAction.Clique;

    /// <summary>Quanto tempo segurar o botão (só para a ação "Segurar").</summary>
    public int HoldMs { get; set; } = 100;

    /// <summary>Quantos cliques seguidos neste mesmo ponto.</summary>
    public int Repeat { get; set; } = 1;

    /// <summary>Intervalo entre os cliques repetidos neste ponto.</summary>
    public int IntervalMs { get; set; } = 100;

    /// <summary>Espera depois de terminar este ponto, antes de ir para o próximo.</summary>
    public int DelayAfterMs { get; set; } = 100;

    public MacroStep Clone() => (MacroStep)MemberwiseClone();

    public static string Short(string text, int max)
    {
        text = text.Replace("\r", "").Replace('\n', ' ');
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    [JsonIgnore]
    public Keys KeyValue => (Keys)Key;

    public string Describe()
    {
        if (Kind == StepKind.Texto)
        {
            string t = string.IsNullOrEmpty(Text) ? L.T("nenhum texto") : $"\"{Short(Text, 24)}\"";
            string typed = PressEnter ? L.F("Digitar {0} + Enter", t) : L.F("Digitar {0}", t);
            string count = Repeat > 1 ? L.F("{0}x a cada {1}", Repeat, Ms(IntervalMs)) : "1x";
            return L.F("{0} · {1} · depois espera {2}", typed, count, Ms(DelayAfterMs));
        }
        if (Kind == StepKind.Tecla)
        {
            string key = Key == 0 ? L.T("nenhuma tecla") : HotkeyBox.Describe(KeyValue);
            string press = Action == ClickAction.Segurar ? L.F("Segurar {0}", Ms(HoldMs)) : L.T("Apertar");
            string n = Repeat > 1 ? L.F("{0}x a cada {1}", Repeat, Ms(IntervalMs)) : "1x";
            return L.F("{0} · {1} · {2} · depois espera {3}", key, press, n, Ms(DelayAfterMs));
        }
        string action = Action switch
        {
            ClickAction.CliqueDuplo => L.T("Duplo"),
            ClickAction.Segurar => L.F("Segurar {0}", Ms(HoldMs)),
            _ => L.T("Clique"),
        };
        string times = Repeat > 1 ? L.F("{0}x a cada {1}", Repeat, Ms(IntervalMs)) : "1x";
        return L.F("{0} · {1} · {2} · depois espera {3}", L.T(Button.ToString()), action, times, Ms(DelayAfterMs));
    }

    public static string Ms(int ms) => ms >= 1000 && ms % 100 == 0 ? $"{ms / 1000.0:0.#} s" : $"{ms} ms";
}

/// <summary>Uma macro: janela alvo + passos (cliques e teclas) que rodam em loop.</summary>
public class Macro
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Nova macro";

    /// <summary>Programa alvo (caminho do .exe) e título da janela, para reencontrá-la depois.</summary>
    public string? TargetExe { get; set; }
    public string? TargetTitle { get; set; }

    public ClickMode Mode { get; set; } = ClickMode.Real;

    /// <summary>Favorita: aparece no topo da lista, com estrela.</summary>
    public bool Favorite { get; set; }

    /// <summary>
    /// Gatilho: ao "iniciar", a macro fica aguardando; a tecla de gatilho roda a macro (até parar, ou uma volta por toque)
    /// e depois ela volta a aguardar. Valor de <see cref="Keys"/>, com Ctrl/Alt/Shift.
    /// </summary>
    public bool TriggerEnabled { get; set; }
    public int TriggerKey { get; set; }
    public TriggerMode TriggerMode { get; set; } = TriggerMode.RodarAteParar;

    /// <summary>Iniciar sozinha num horário (HH:mm), todo dia ou uma vez.</summary>
    public bool ScheduleEnabled { get; set; }
    public string ScheduleTime { get; set; } = "14:00";
    public ScheduleRepeat ScheduleRepeat { get; set; } = ScheduleRepeat.TodoDia;
    /// <summary>Data em que o agendamento já disparou (evita rodar duas vezes no mesmo dia).</summary>
    public DateTime? ScheduleLastRun { get; set; }

    [JsonIgnore]
    public TimeSpan ScheduleAt => TimeSpan.TryParse(ScheduleTime, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : new TimeSpan(14, 0, 0);

    /// <summary>Quantas vezes repetir a sequência de pontos (0 = sem parar).</summary>
    public int Loops { get; set; }

    /// <summary>Variação aleatória nos intervalos, em % (deixa os cliques menos "robóticos").</summary>
    public int JitterPercent { get; set; }

    public List<MacroStep> Steps { get; set; } = new();

    public Macro Clone()
    {
        var copy = (Macro)MemberwiseClone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Steps = Steps.Select(s => s.Clone()).ToList();
        return copy;
    }

    [JsonIgnore]
    public string TargetName => TargetExe == null ? L.T("nenhuma janela escolhida") : Path.GetFileNameWithoutExtension(TargetExe);
}

/// <summary>Macros salvas em %AppData%\HiddenApp\macros.json.</summary>
internal static class MacroStore
{
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HiddenApp", "macros.json");

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        // Grava acentos e outros idiomas legíveis (o arquivo não vai para páginas web)
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static List<Macro> Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var list = JsonSerializer.Deserialize<List<Macro>>(File.ReadAllText(FilePath), Options) ?? new();
                foreach (var m in list) Normalize(m);
                return list;
            }
        }
        catch { }
        return new();
    }

    // ---------- Compartilhar macros (arquivo .hiddenmacro) ----------
    public const string FileExtension = ".hiddenmacro";
    public const string FileFilter = "Macro do HiddenApp (*.hiddenmacro)|*.hiddenmacro|Todos os arquivos (*.*)|*.*";

    /// <summary>Conteúdo do arquivo exportado: identifica o formato para não aceitar qualquer JSON.</summary>
    class MacroFile
    {
        public string Formato { get; set; } = "HiddenApp.Macro";
        /// <summary>1 = só cliques; 2 = passos de tecla, favorito e agendamento; 3 = passos de texto.</summary>
        public int Versao { get; set; } = 3;
        public List<Macro> Macros { get; set; } = new();
    }

    public static void Export(IEnumerable<Macro> macros, string path)
    {
        var file = new MacroFile { Macros = macros.ToList() };
        File.WriteAllText(path, JsonSerializer.Serialize(file, Options));
    }

    /// <summary>
    /// Conteúdo de .hiddenmacro (compacto) para compartilhar publicamente: sem caminho completo do programa
    /// (teria o nome de usuário do Windows), sem título da janela, sem agendamento e sem favorito.
    /// </summary>
    public static string ToShareJson(Macro macro)
    {
        var copy = JsonSerializer.Deserialize<Macro>(JsonSerializer.Serialize(macro, Options), Options)!;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Favorite = false;
        copy.ScheduleEnabled = false;
        copy.ScheduleLastRun = null;
        copy.TargetExe = copy.TargetExe == null ? null : Path.GetFileName(copy.TargetExe);
        copy.TargetTitle = null;
        var compact = new JsonSerializerOptions(Options) { WriteIndented = false };
        return JsonSerializer.Serialize(new MacroFile { Macros = { copy } }, compact);
    }

    /// <summary>Lê um arquivo exportado. As macros recebem um Id novo e valores fora do normal são corrigidos.</summary>
    public static List<Macro> Import(string path)
    {
        MacroFile? file;
        try { file = JsonSerializer.Deserialize<MacroFile>(File.ReadAllText(path), Options); }
        catch (Exception ex) { throw new InvalidOperationException("O arquivo não é uma macro válida do HiddenApp.", ex); }
        if (file == null || file.Formato != "HiddenApp.Macro" || file.Macros.Count == 0)
            throw new InvalidOperationException("O arquivo não é uma macro válida do HiddenApp.");
        if (file.Versao > 3)
            throw new InvalidOperationException("Esta macro foi criada numa versão mais nova do HiddenApp. Atualize o programa para importá-la.");

        foreach (var m in file.Macros) Sanitize(m);
        return file.Macros;
    }

    /// <summary>Converte modos que não existem mais para o equivalente atual.</summary>
    static void Normalize(Macro m)
    {
        m.Mode = m.Mode switch
        {
            ClickMode.RealComRetorno => ClickMode.Real,
            ClickMode.SegundoPlanoAlternativo => ClickMode.SegundoPlano,
            _ => m.Mode,
        };
        m.Steps ??= new();
        if (!TimeSpan.TryParse(m.ScheduleTime, out _)) m.ScheduleTime = "14:00";
    }

    /// <summary>Garante valores dentro dos limites (arquivos podem ter sido editados à mão).</summary>
    static void Sanitize(Macro m)
    {
        Normalize(m);
        m.Id = Guid.NewGuid().ToString("N");
        m.Name = string.IsNullOrWhiteSpace(m.Name) ? "Macro importada" : m.Name.Trim()[..Math.Min(m.Name.Trim().Length, 80)];
        if (m.Mode != ClickMode.Real) m.Mode = ClickMode.SegundoPlano;
        m.Loops = Math.Clamp(m.Loops, 0, 1_000_000);
        m.JitterPercent = Math.Clamp(m.JitterPercent, 0, 50);
        m.Steps ??= new();
        if (m.Steps.Count > 500) m.Steps = m.Steps.Take(500).ToList();
        m.ScheduleEnabled = false; // agendamento não vem de arquivos de outras pessoas
        m.ScheduleLastRun = null;
        if (!Enum.IsDefined(m.ScheduleRepeat)) m.ScheduleRepeat = ScheduleRepeat.TodoDia;
        if (!Enum.IsDefined(m.TriggerMode)) m.TriggerMode = TriggerMode.RodarAteParar;
        if (m.TriggerKey < 0 || ((Keys)m.TriggerKey & Keys.KeyCode) == Keys.None) { m.TriggerKey = 0; m.TriggerEnabled = false; }
        if (HotkeyBox.IsMainMouseButton((Keys)m.TriggerKey)) m.TriggerMode = TriggerMode.UmaVolta; // esquerdo/direito: só uma volta por toque
        foreach (var s in m.Steps)
        {
            if (!Enum.IsDefined(s.Kind)) s.Kind = StepKind.Clique;
            if (s.Text?.Length > 2000) s.Text = s.Text[..2000];
            s.CharDelayMs = Math.Clamp(s.CharDelayMs, 0, 2000);
            if (s.Key < 0 || ((Keys)s.Key & Keys.KeyCode) == Keys.None) s.Key = 0;
            s.Label = string.IsNullOrWhiteSpace(s.Label) ? null : s.Label.Trim()[..Math.Min(s.Label.Trim().Length, 60)];
            s.RelX = double.IsFinite(s.RelX) ? Math.Clamp(s.RelX, 0, 1) : 0.5;
            s.RelY = double.IsFinite(s.RelY) ? Math.Clamp(s.RelY, 0, 1) : 0.5;
            if (!Enum.IsDefined(s.Button)) s.Button = ClickButton.Esquerdo;
            if (!Enum.IsDefined(s.Action)) s.Action = ClickAction.Clique;
            s.HoldMs = Math.Clamp(s.HoldMs, 10, 3_600_000);
            s.Repeat = Math.Clamp(s.Repeat, 1, 1_000_000);
            s.IntervalMs = Math.Clamp(s.IntervalMs, 1, 3_600_000);
            s.DelayAfterMs = Math.Clamp(s.DelayAfterMs, 0, 3_600_000);
        }
    }

    public static void Save(List<Macro> macros)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(macros, Options));
        }
        catch { }
    }
}
