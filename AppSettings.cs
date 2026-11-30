using System.Text.Json;

namespace HiddenApp;

/// <summary>Preferências salvas em %AppData%\HiddenApp\settings.json.</summary>
internal class AppSettings
{
    public bool DarkTheme { get; set; } = true;
    public bool TrayHintShown { get; set; }

    /// <summary>Idioma da interface: "auto" (idioma do Windows), "pt-BR", "en" ou "zh-CN".</summary>
    public string Language { get; set; } = L.Auto;

    // ---------- Auto clique ----------
    /// <summary>Teclas de atalho globais (valor de System.Windows.Forms.Keys, com modificadores).</summary>
    public int HotkeyStart { get; set; } = (int)Keys.F7;
    public int HotkeyStop { get; set; } = (int)Keys.F8;
    public int HotkeyCapture { get; set; } = (int)Keys.F9;
    public string? LastMacroId { get; set; }
    /// <summary>Aba aberta por último (0 = Internet, 1 = Auto clique).</summary>
    public int LastTab { get; set; }

    /// <summary>Programas favoritos (caminho completo do .exe, inclusive de cópias).</summary>
    public List<string> Favorites { get; set; } = new();
    /// <summary>Tecla global de cada favorito (caminho → valor de Keys) que corta e volta a internet dele.</summary>
    public Dictionary<string, int> FavoriteHotkeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ---------- Atualizações ----------
    /// <summary>Receber versões beta (pré-lançamento) além das versões estáveis.</summary>
    public bool IncludePrereleases { get; set; }
    /// <summary>Última versão sobre a qual o usuário já foi perguntado (para não perguntar toda hora).</summary>
    public string? LastPromptedVersion { get; set; }
    public DateTime LastPromptedUtc { get; set; }

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HiddenApp", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
                // O JSON cria o dicionário diferenciando maiúsculas; caminhos do Windows não diferenciam
                var keys = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var (path, key) in s.FavoriteHotkeys ?? new()) keys[path] = key;
                s.FavoriteHotkeys = keys;
                return s;
            }
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
