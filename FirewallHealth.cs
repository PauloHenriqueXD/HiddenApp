using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HiddenApp;

/// <summary>
/// Confere se o Firewall do Windows está valendo neste PC. O netsh aceita criar a regra mesmo com o firewall desligado,
/// com um antivírus controlando o firewall ou com uma política da empresa que ignora regras locais, e aí o programa
/// aparece "BLOQUEADO" mas continua com internet. Lê o estado pelo PowerShell (nomes de enum, não texto localizado).
/// </summary>
internal static class FirewallHealth
{
    public sealed record Report(List<string> Problems, bool CanTurnOn, List<string> Products);

    const string Script = """
        $ErrorActionPreference = 'SilentlyContinue'
        $r = [ordered]@{
          Profiles   = @(Get-NetFirewallProfile -PolicyStore ActiveStore | ForEach-Object { @{ Name = "$($_.Name)"; Enabled = "$($_.Enabled)"; Local = "$($_.AllowLocalFirewallRules)" } })
          Categories = @(Get-NetConnectionProfile | ForEach-Object { "$($_.NetworkCategory)" })
          Service    = "$((Get-Service mpssvc).Status)"
          Products   = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName FirewallProduct | ForEach-Object { "$($_.displayName)" })
        }
        ConvertTo-Json -InputObject $r -Compress -Depth 4
        """;

    public static async Task<Report?> CheckAsync()
    {
        string? json = await Task.Run(RunScript);
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var problems = new List<string>();
            bool canTurnOn = false;

            string service = Str(root, "Service");
            if (service.Length > 0 && !service.Equals("Running", StringComparison.OrdinalIgnoreCase))
                problems.Add(L.T("O serviço do Firewall do Windows está parado. Sem ele, nenhuma regra de bloqueio vale."));

            // Perfis das redes conectadas agora (Public, Private, DomainAuthenticated → Domain)
            var active = Items(root, "Categories")
                .Select(c => c.StartsWith("Domain", StringComparison.OrdinalIgnoreCase) ? "Domain" : c)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var p in ItemsObj(root, "Profiles"))
            {
                string name = Str(p, "Name");
                bool inUse = active.Count == 0 || active.Contains(name, StringComparer.OrdinalIgnoreCase);
                if (!inUse) continue;
                if (Str(p, "Enabled").Equals("False", StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add(L.F("O Firewall do Windows está desligado para a rede que você está usando (rede {0}). Sem ele, o bloqueio não vale.", ProfileName(name)));
                    canTurnOn = true;
                }
                if (Str(p, "Local").Equals("False", StringComparison.OrdinalIgnoreCase))
                    problems.Add(L.F("Uma política do Windows (comum em PCs de empresa) manda ignorar regras criadas por programas na rede {0}.", ProfileName(name)));
            }

            var products = Items(root, "Products").Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var product in products)
                problems.Add(L.F("O antivírus \"{0}\" tem firewall próprio e pode estar no lugar do Firewall do Windows. Nesse caso, bloqueie o programa no firewall do {0} ou desligue o firewall dele.", product));

            return new Report(problems.Distinct().ToList(), canTurnOn && products.Count == 0 && service.Equals("Running", StringComparison.OrdinalIgnoreCase), products);
        }
        catch { return null; }
    }

    /// <summary>Liga o Firewall do Windows em todos os perfis. Decide só pelo código de saída do netsh.</summary>
    public static bool TurnOn()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netsh", "advfirewall set allprofiles state on")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }

    static string ProfileName(string name) => name.ToLowerInvariant() switch
    {
        "public" => L.T("pública"),
        "private" => L.T("privada"),
        "domain" => L.T("de domínio"),
        _ => name
    };

    static string? RunScript()
    {
        try
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(Script));
            using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            })!;
            var output = p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return null; }
            string text = output.Result.Trim();
            int start = text.IndexOf('{');
            return start >= 0 ? text[start..] : null;
        }
        catch { return null; }
    }

    static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // ConvertTo-Json pode devolver um item sozinho em vez de lista: aceita os dois
    static IEnumerable<string> Items(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) yield break;
        if (v.ValueKind == JsonValueKind.String) { yield return v.GetString() ?? ""; yield break; }
        if (v.ValueKind != JsonValueKind.Array) yield break;
        foreach (var i in v.EnumerateArray()) if (i.ValueKind == JsonValueKind.String) yield return i.GetString() ?? "";
    }

    static IEnumerable<JsonElement> ItemsObj(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) yield break;
        if (v.ValueKind == JsonValueKind.Object) { yield return v; yield break; }
        if (v.ValueKind != JsonValueKind.Array) yield break;
        foreach (var i in v.EnumerateArray()) yield return i;
    }
}
