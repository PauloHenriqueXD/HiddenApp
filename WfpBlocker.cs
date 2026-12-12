using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HiddenApp;

/// <summary>
/// Bloqueio direto na Plataforma de Filtragem do Windows (WFP), o motor que fica por baixo do Firewall do Windows.
/// Os filtros valem mesmo com o Firewall do Windows desligado (só precisam do serviço BFE, que sempre roda) e, em geral,
/// também com antivírus de firewall próprio (eles usam o mesmo motor e um bloqueio em qualquer subcamada prevalece).
/// Complementa as regras do netsh: o programa fica bloqueado se qualquer um dos dois valer.
///
/// Filtros persistentes (sobrevivem a reinício), numa subcamada própria, com chave determinística por caminho + camada
/// (dá para apagar mesmo sem o arquivo de estado). Loopback (127.0.0.1) fica liberado, igual às regras do firewall.
/// Estruturas conferidas com o código do WireGuard para Windows (tunnel/firewall, x64).
/// </summary>
internal static class WfpBlocker
{
    static readonly string StateFile = Path.Combine(AppSettings.DataDir, "wfp.json");
    static readonly HashSet<string> _targets = new(StringComparer.OrdinalIgnoreCase);
    static bool _loaded;

    // Subcamada própria do HiddenApp (GUID fixo)
    static readonly Guid SubLayerKey = new("6f1c3e2a-8d4b-4c7e-9a51-2b0d7e4f8a13");

    static readonly Guid[] Layers =
    {
        new("c38d57d1-05a7-4c33-904f-7fbceee60e82"), // FWPM_LAYER_ALE_AUTH_CONNECT_V4 (saída)
        new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4"), // FWPM_LAYER_ALE_AUTH_CONNECT_V6
        new("e1cd9fe7-f4b5-4273-96c0-592e487b8650"), // FWPM_LAYER_ALE_AUTH_RECV_ACCEPT_V4 (entrada)
        new("a3b42c97-9f04-4672-b87e-cee9c483257f"), // FWPM_LAYER_ALE_AUTH_RECV_ACCEPT_V6
    };
    static readonly Guid ConditionAppId = new("d78e1e87-8644-4ea5-9437-d809ecefc971"); // FWPM_CONDITION_ALE_APP_ID
    static readonly Guid ConditionFlags = new("632ce23b-5167-435c-86d7-e903684aa80c"); // FWPM_CONDITION_FLAGS

    const uint RPC_C_AUTHN_WINNT = 10;
    const uint FWPM_FILTER_FLAG_PERSISTENT = 0x1;
    const uint FWPM_SUBLAYER_FLAG_PERSISTENT = 0x1;
    const uint FWP_ACTION_BLOCK = 0x1 | 0x1000; // | FWP_ACTION_FLAG_TERMINATING
    const uint FWP_EMPTY = 0, FWP_UINT32 = 3, FWP_BYTE_BLOB_TYPE = 12;
    const uint FWP_MATCH_EQUAL = 0, FWP_MATCH_FLAGS_NONE_SET = 8;
    const uint FWP_CONDITION_FLAG_IS_LOOPBACK = 0x1;
    const uint FWP_E_ALREADY_EXISTS = 0x80320009;

    // ---------- Estruturas (x64) ----------
    [StructLayout(LayoutKind.Sequential)]
    struct FWPM_DISPLAY_DATA0 { public IntPtr name; public IntPtr description; }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    struct FWP_VALUE0 { [FieldOffset(0)] public uint type; [FieldOffset(8)] public IntPtr value; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct FWPM_FILTER_CONDITION0
    {
        [FieldOffset(0)] public Guid fieldKey;
        [FieldOffset(16)] public uint matchType;
        [FieldOffset(24)] public uint valueType;
        [FieldOffset(32)] public IntPtr value; // ponteiro (FWP_BYTE_BLOB*) ou o próprio UINT32
    }

    [StructLayout(LayoutKind.Explicit, Size = 200)]
    struct FWPM_FILTER0
    {
        [FieldOffset(0)] public Guid filterKey;
        [FieldOffset(16)] public FWPM_DISPLAY_DATA0 displayData;
        [FieldOffset(32)] public uint flags;
        [FieldOffset(40)] public IntPtr providerKey;
        [FieldOffset(48)] public uint providerDataSize;
        [FieldOffset(56)] public IntPtr providerData;
        [FieldOffset(64)] public Guid layerKey;
        [FieldOffset(80)] public Guid subLayerKey;
        [FieldOffset(96)] public FWP_VALUE0 weight;
        [FieldOffset(112)] public uint numFilterConditions;
        [FieldOffset(120)] public IntPtr filterCondition;
        [FieldOffset(128)] public uint actionType;
        [FieldOffset(132)] public Guid actionFilterType;
        [FieldOffset(152)] public Guid providerContextKey;
        [FieldOffset(168)] public IntPtr reserved;
        [FieldOffset(176)] public ulong filterId;
        [FieldOffset(184)] public FWP_VALUE0 effectiveWeight;
    }

    [StructLayout(LayoutKind.Explicit, Size = 72)]
    struct FWPM_SUBLAYER0
    {
        [FieldOffset(0)] public Guid subLayerKey;
        [FieldOffset(16)] public FWPM_DISPLAY_DATA0 displayData;
        [FieldOffset(32)] public uint flags;
        [FieldOffset(40)] public IntPtr providerKey;
        [FieldOffset(48)] public uint providerDataSize;
        [FieldOffset(56)] public IntPtr providerData;
        [FieldOffset(64)] public ushort weight;
    }

    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)]
    static extern uint FwpmEngineOpen0(string? serverName, uint authnService, IntPtr authIdentity, IntPtr session, out IntPtr engineHandle);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr engineHandle);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmSubLayerAdd0(IntPtr engineHandle, ref FWPM_SUBLAYER0 subLayer, IntPtr sd);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterAdd0(IntPtr engineHandle, ref FWPM_FILTER0 filter, IntPtr sd, out ulong id);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteByKey0(IntPtr engineHandle, ref Guid key);
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmGetAppIdFromFileName0(string fileName, out IntPtr appId);
    [DllImport("fwpuclnt.dll")] static extern void FwpmFreeMemory0(ref IntPtr p);

    // ---------- API ----------

    /// <summary>Bloqueia entrada e saída (IPv4 e IPv6) do .exe. Lança exceção se o WFP recusar.</summary>
    public static void Block(string exePath)
    {
        Load();
        if (!File.Exists(exePath)) throw new FileNotFoundException(exePath);
        WithEngine(engine =>
        {
            EnsureSubLayer(engine);
            uint r = FwpmGetAppIdFromFileName0(exePath, out IntPtr appId);
            if (r != 0) throw new InvalidOperationException($"FwpmGetAppIdFromFileName0 0x{r:X8}");
            IntPtr conditions = Marshal.AllocHGlobal(Marshal.SizeOf<FWPM_FILTER_CONDITION0>() * 2);
            IntPtr name = Marshal.StringToHGlobalUni("HiddenApp - " + exePath);
            IntPtr desc = Marshal.StringToHGlobalUni("Internet bloqueada pelo HiddenApp");
            try
            {
                Marshal.StructureToPtr(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = ConditionAppId, matchType = FWP_MATCH_EQUAL, valueType = FWP_BYTE_BLOB_TYPE, value = appId
                }, conditions, false);
                Marshal.StructureToPtr(new FWPM_FILTER_CONDITION0
                {
                    fieldKey = ConditionFlags, matchType = FWP_MATCH_FLAGS_NONE_SET, valueType = FWP_UINT32,
                    value = (IntPtr)FWP_CONDITION_FLAG_IS_LOOPBACK
                }, conditions + Marshal.SizeOf<FWPM_FILTER_CONDITION0>(), false);

                for (int i = 0; i < Layers.Length; i++)
                {
                    var filter = new FWPM_FILTER0
                    {
                        filterKey = KeyFor(exePath, i),
                        displayData = new FWPM_DISPLAY_DATA0 { name = name, description = desc },
                        flags = FWPM_FILTER_FLAG_PERSISTENT,
                        layerKey = Layers[i],
                        subLayerKey = SubLayerKey,
                        weight = new FWP_VALUE0 { type = FWP_EMPTY },
                        numFilterConditions = 2,
                        filterCondition = conditions,
                        actionType = FWP_ACTION_BLOCK,
                    };
                    r = FwpmFilterAdd0(engine, ref filter, IntPtr.Zero, out _);
                    if (r != 0 && r != FWP_E_ALREADY_EXISTS) throw new InvalidOperationException($"FwpmFilterAdd0 0x{r:X8}");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(conditions);
                Marshal.FreeHGlobal(name);
                Marshal.FreeHGlobal(desc);
                FwpmFreeMemory0(ref appId);
            }
        });
        _targets.Add(exePath);
        Save();
    }

    /// <summary>Tira os filtros do .exe (não precisa que o arquivo ainda exista).</summary>
    public static void Unblock(string exePath)
    {
        Load();
        try
        {
            WithEngine(engine =>
            {
                for (int i = 0; i < Layers.Length; i++)
                {
                    var key = KeyFor(exePath, i);
                    FwpmFilterDeleteByKey0(engine, ref key); // "não encontrado" também serve
                }
            });
        }
        catch { }
        _targets.Remove(exePath);
        Save();
    }

    public static bool Has(string exePath) { Load(); return _targets.Contains(exePath); }

    /// <summary>Caminhos bloqueados pelo WFP dentro de uma pasta (ex.: todos os .exe de uma cópia, inclusive os que sumiram).</summary>
    public static List<string> TargetsUnder(string dir)
    {
        Load();
        string prefix = dir.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return _targets.Where(t => t.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Remove todos os filtros criados pelo HiddenApp (desinstalar).</summary>
    public static void RemoveAll()
    {
        Load();
        foreach (var t in _targets.ToList()) Unblock(t);
    }

    // ---------- Internos ----------

    // Chave determinística: o mesmo caminho e a mesma camada dão sempre o mesmo GUID
    static Guid KeyFor(string exePath, int layer) =>
        new(MD5.HashData(Encoding.UTF8.GetBytes($"HiddenApp|{exePath.ToLowerInvariant()}|{layer}")));

    static void WithEngine(Action<IntPtr> action)
    {
        uint r = FwpmEngineOpen0(null, RPC_C_AUTHN_WINNT, IntPtr.Zero, IntPtr.Zero, out IntPtr engine);
        if (r != 0) throw new InvalidOperationException($"FwpmEngineOpen0 0x{r:X8}");
        try { action(engine); }
        finally { FwpmEngineClose0(engine); }
    }

    static void EnsureSubLayer(IntPtr engine)
    {
        IntPtr name = Marshal.StringToHGlobalUni("HiddenApp");
        IntPtr desc = Marshal.StringToHGlobalUni("Bloqueios de internet do HiddenApp");
        try
        {
            var sub = new FWPM_SUBLAYER0
            {
                subLayerKey = SubLayerKey,
                displayData = new FWPM_DISPLAY_DATA0 { name = name, description = desc },
                flags = FWPM_SUBLAYER_FLAG_PERSISTENT,
                weight = ushort.MaxValue,
            };
            uint r = FwpmSubLayerAdd0(engine, ref sub, IntPtr.Zero);
            if (r != 0 && r != FWP_E_ALREADY_EXISTS) throw new InvalidOperationException($"FwpmSubLayerAdd0 0x{r:X8}");
        }
        finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(desc); }
    }

    static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(StateFile))
                foreach (var t in JsonSerializer.Deserialize<List<string>>(File.ReadAllText(StateFile)) ?? new())
                    _targets.Add(t);
        }
        catch { }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(_targets.ToList()));
        }
        catch { }
    }
}
