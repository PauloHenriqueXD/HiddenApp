using System.Runtime.InteropServices;
using System.Text;

namespace HiddenApp;

/// <summary>Chamadas diretas à API do Windows (user32, kernel32, iphlpapi).</summary>
internal static class Native
{
    // ---------- Janelas ----------
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hWnd, int attr, out int value, int size);

    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    public const int SW_RESTORE = 9;
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);

    // ---------- Miniatura ao vivo (mesma API do Alt+Tab) ----------
    [DllImport("dwmapi.dll")] public static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] public static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out PSIZE size);
    [DllImport("dwmapi.dll")] public static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);

    [StructLayout(LayoutKind.Sequential)] public struct PSIZE { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    public const uint DWM_TNP_RECTDESTINATION = 0x1, DWM_TNP_OPACITY = 0x4,
                      DWM_TNP_VISIBLE = 0x8, DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

    public const uint GW_OWNER = 4;
    public const int GWL_EXSTYLE = -20;
    public const long WS_EX_TOOLWINDOW = 0x00000080;
    public const int DWMWA_CLOAKED = 14;

    public static string GetTitle(IntPtr hWnd)
    {
        int len = GetWindowTextLength(hWnd);
        if (len == 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    // ---------- Processos ----------
    [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder name, ref int size);

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    /// <summary>Caminho completo do .exe de um processo (funciona até para processos elevados).</summary>
    public static string? GetProcessPath(uint pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    // ---------- Hard links ----------
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool CreateHardLink(string newFile, string existingFile, IntPtr reserved);

    // ---------- Abrir programa SEM privilégio de admin ----------
    // Usa o "token" do Explorer (que roda como usuário comum) para criar o processo.
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attrs, int impersonationLevel, int tokenType, out IntPtr newToken);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string? appName, StringBuilder cmdLine,
        uint creationFlags, IntPtr env, string? curDir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    const uint PROCESS_QUERY_INFORMATION = 0x0400;
    const uint TOKEN_DUPLICATE = 0x0002;
    const uint TOKEN_ALL_FOR_PRIMARY = 0x018B; // QUERY | ASSIGN_PRIMARY | DUPLICATE | ADJUST_DEFAULT | ADJUST_SESSIONID

    [DllImport("userenv.dll", SetLastError = true)]
    static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
    [DllImport("userenv.dll", SetLastError = true)]
    static extern bool DestroyEnvironmentBlock(IntPtr env);
    const uint CREATE_UNICODE_ENVIRONMENT = 0x400;

    /// <summary>Monta um bloco de ambiente (o do usuário + variáveis extras), para passar ao programa aberto.</summary>
    static IntPtr BuildEnvironment(IntPtr token, IReadOnlyDictionary<string, string> extra)
    {
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (CreateEnvironmentBlock(out IntPtr block, token, false))
        {
            try
            {
                IntPtr ptr = block;
                while (true)
                {
                    string? entry = Marshal.PtrToStringUni(ptr);
                    if (string.IsNullOrEmpty(entry)) break;
                    int eq = entry.IndexOf('=', 1); // variáveis como "=C:" começam com '='
                    if (eq > 0) vars[entry[..eq]] = entry[(eq + 1)..];
                    ptr += (entry.Length + 1) * 2;
                }
            }
            finally { DestroyEnvironmentBlock(block); }
        }
        else
        {
            foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
                vars[(string)e.Key] = e.Value as string ?? "";
        }
        foreach (var (k, v) in extra) vars[k] = v;
        var sb = new StringBuilder();
        foreach (var (k, v) in vars.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) sb.Append(k).Append('=').Append(v).Append('\0');
        sb.Append('\0');
        return Marshal.StringToHGlobalUni(sb.ToString());
    }

    /// <summary>
    /// Abre um programa como usuário comum (não elevado). Retorna o PID ou 0 se falhar.
    /// <paramref name="extraEnv"/>: variáveis de ambiente a mais (ex.: proxy da aba Rotas).
    /// </summary>
    public static int StartUnelevated(string exePath, string args, string workingDir, IReadOnlyDictionary<string, string>? extraEnv = null)
    {
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(shell, out uint explorerPid);

        IntPtr hProc = OpenProcess(PROCESS_QUERY_INFORMATION, false, explorerPid);
        if (hProc == IntPtr.Zero) return 0;
        IntPtr tok = IntPtr.Zero, primary = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(hProc, TOKEN_DUPLICATE, out tok)) return 0;
            if (!DuplicateTokenEx(tok, TOKEN_ALL_FOR_PRIMARY, IntPtr.Zero, 2 /*Impersonation*/, 1 /*Primary*/, out primary)) return 0;

            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            var cmd = new StringBuilder($"\"{exePath}\" {args}".TrimEnd());
            IntPtr env = extraEnv is { Count: > 0 } ? BuildEnvironment(primary, extraEnv) : IntPtr.Zero;
            try
            {
                uint flags = env != IntPtr.Zero ? CREATE_UNICODE_ENVIRONMENT : 0;
                if (!CreateProcessWithTokenW(primary, 0, exePath, cmd, flags, env, workingDir, ref si, out var pi)) return 0;
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                return pi.dwProcessId;
            }
            finally { if (env != IntPtr.Zero) Marshal.FreeHGlobal(env); }
        }
        finally
        {
            if (primary != IntPtr.Zero) CloseHandle(primary);
            if (tok != IntPtr.Zero) CloseHandle(tok);
            CloseHandle(hProc);
        }
    }

    // ---------- Auto clique: mouse, coordenadas e mensagens ----------
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hWnd, ref POINT pt);
    [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT pt);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr ChildWindowFromPointEx(IntPtr parent, POINT pt, uint flags);
    [DllImport("user32.dll")] public static extern int MapWindowPoints(IntPtr from, IntPtr to, ref POINT pt, uint count);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public const uint GA_ROOT = 2;
    public const uint CWP_SKIPINVISIBLE = 0x1, CWP_SKIPDISABLED = 0x2, CWP_SKIPTRANSPARENT = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);

    public const uint INPUT_MOUSE = 0;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x02, MOUSEEVENTF_LEFTUP = 0x04,
                      MOUSEEVENTF_RIGHTDOWN = 0x08, MOUSEEVENTF_RIGHTUP = 0x10,
                      MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40;

    /// <summary>Envia um evento de botão do mouse "de verdade" (na posição atual do cursor).</summary>
    public static void SendMouseButton(uint flag)
    {
        var input = new[] { new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flag } } } };
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    const uint MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_VIRTUALDESK = 0x4000, MOUSEEVENTF_ABSOLUTE = 0x8000;
    const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    /// <summary>
    /// Gera um movimento de mouse "de verdade" (SendInput) até o ponto da tela. O <see cref="SetCursorPos"/> só
    /// teletransporta o cursor; jogos que leem o mouse por DirectInput/raw input só percebem a nova posição com um
    /// evento de movimento.
    /// </summary>
    public static void SendMouseMoveTo(int x, int y)
    {
        int left = GetSystemMetrics(SM_XVIRTUALSCREEN), top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int width = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN) - 1), height = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN) - 1);
        var mi = new MOUSEINPUT
        {
            dx = (int)Math.Round((x - left) * 65535.0 / width),
            dy = (int)Math.Round((y - top) * 65535.0 / height),
            dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
        };
        var input = new[] { new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = mi } } };
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    // ---------- Teclado ----------
    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_SCANCODE = 0x8;
    public const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    const uint MAPVK_VK_TO_VSC = 0;

    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>Teclas que o Windows marca como "estendidas" (setas, Insert/Delete, Home/End, Page Up/Down...).</summary>
    public static bool IsExtendedKey(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down
        or Keys.Insert or Keys.Delete or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown
        or Keys.NumLock or Keys.Divide or Keys.RControlKey or Keys.RMenu or Keys.LWin or Keys.RWin or Keys.Apps
        or Keys.PrintScreen;

    public static ushort ScanCode(Keys key) => (ushort)MapVirtualKey((uint)key, MAPVK_VK_TO_VSC);

    /// <summary>
    /// Aperta ou solta uma tecla "de verdade". Manda o código físico (scan code), que é o que jogos com
    /// DirectInput/raw input leem; o Windows converte para a tecla virtual para os demais programas.
    /// </summary>
    public static void SendKey(Keys key, bool up)
    {
        ushort scan = ScanCode(key);
        uint flags = up ? KEYEVENTF_KEYUP : 0;
        if (IsExtendedKey(key)) flags |= KEYEVENTF_EXTENDEDKEY;
        var ki = scan != 0
            ? new KEYBDINPUT { wScan = scan, dwFlags = flags | KEYEVENTF_SCANCODE }
            : new KEYBDINPUT { wVk = (ushort)key, dwFlags = flags };
        var input = new[] { new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = ki } } };
        SendInput(1, input, Marshal.SizeOf<INPUT>());
    }

    const uint KEYEVENTF_UNICODE = 0x4;
    public const uint WM_CHAR = 0x0102;

    /// <summary>Digita um caractere "de verdade" (qualquer letra, com acento, emoji...) no programa em primeiro plano.</summary>
    public static void SendChar(char c)
    {
        var input = new[]
        {
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE } } },
            new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } },
        };
        SendInput(2, input, Marshal.SizeOf<INPUT>());
    }

    /// <summary>lParam de WM_KEYDOWN/WM_KEYUP (contagem 1, scan code, tecla estendida e estado de transição).</summary>
    public static IntPtr KeyLParam(Keys key, bool up)
    {
        long lp = 1 | ((long)ScanCode(key) << 16);
        if (IsExtendedKey(key)) lp |= 1L << 24;
        if (up) lp |= (1L << 30) | (1L << 31);
        return (IntPtr)lp;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);

    /// <summary>Controle que tem o foco do teclado dentro da janela (ou a própria janela).</summary>
    public static IntPtr FocusedChild(IntPtr window)
    {
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        uint thread = GetWindowThreadProcessId(window, out _);
        if (thread != 0 && GetGUIThreadInfo(thread, ref info) && info.hwndFocus != IntPtr.Zero &&
            GetAncestor(info.hwndFocus, GA_ROOT) == window)
            return info.hwndFocus;
        return window;
    }

    public const uint WM_MOUSEMOVE = 0x0200,
                      WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203,
                      WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_RBUTTONDBLCLK = 0x0206,
                      WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_MBUTTONDBLCLK = 0x0209;
    public const int MK_LBUTTON = 0x1, MK_RBUTTON = 0x2, MK_MBUTTON = 0x10;

    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hWnd);

    /// <summary>
    /// Traz uma janela para a frente. O Windows costuma bloquear isso para programas em segundo plano;
    /// "anexar" a entrada à janela que está na frente libera a troca.
    /// </summary>
    public static void ForceForeground(IntPtr hWnd)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == hWnd) return;
        uint fgThread = GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        try
        {
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
        }
        finally { if (attached) AttachThreadInput(me, fgThread, false); }
    }

    public static IntPtr MakeLParam(int x, int y) => (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    // ---------- DPI: usar o mesmo "sistema de coordenadas" da janela alvo ----------
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hWnd);

    /// <summary>
    /// Enquanto existir, a thread atual usa a mesma escala de DPI da janela alvo, para que
    /// posições de mouse e da janela fiquem nas mesmas coordenadas que ela entende.
    /// </summary>
    public readonly struct DpiScope : IDisposable
    {
        readonly IntPtr _old;
        public DpiScope(IntPtr targetWindow)
        {
            IntPtr ctx = targetWindow != IntPtr.Zero ? GetWindowDpiAwarenessContext(targetWindow) : IntPtr.Zero;
            _old = ctx != IntPtr.Zero ? SetThreadDpiAwarenessContext(ctx) : IntPtr.Zero;
        }
        public void Dispose() { if (_old != IntPtr.Zero) SetThreadDpiAwarenessContext(_old); }
    }

    // ---------- Teclas de atalho globais ----------
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;

    // ---------- Conexões TCP ----------
    [DllImport("iphlpapi.dll", SetLastError = true)]
    public static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int af, int tableClass, uint reserved);

    [DllImport("iphlpapi.dll")]
    public static extern uint SetTcpEntry(ref MIB_TCPROW row);

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCPROW_OWNER_PID
    {
        public uint state, localAddr, localPort, remoteAddr, remotePort, owningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MIB_TCPROW
    {
        public uint state, localAddr, localPort, remoteAddr, remotePort;
    }

    const int AF_INET = 2;
    const int TCP_TABLE_OWNER_PID_ALL = 5;
    const uint MIB_TCP_STATE_DELETE_TCB = 12;

    /// <summary>
    /// Derruba as conexões TCP (IPv4) já abertas pelos PIDs informados.
    /// A regra de firewall impede conexões novas; isto corta as que já existiam.
    /// </summary>
    public static int KillTcpConnections(HashSet<uint> pids)
    {
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        IntPtr buf = Marshal.AllocHGlobal(size);
        int killed = 0;
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0) return 0;
            int count = Marshal.ReadInt32(buf);
            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
            IntPtr ptr = buf + 4;
            for (int i = 0; i < count; i++, ptr += rowSize)
            {
                var r = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(ptr);
                if (!pids.Contains(r.owningPid)) continue;
                if (r.state == 2) continue; // LISTEN: não é conexão com a internet
                var row = new MIB_TCPROW
                {
                    state = MIB_TCP_STATE_DELETE_TCB,
                    localAddr = r.localAddr, localPort = r.localPort,
                    remoteAddr = r.remoteAddr, remotePort = r.remotePort
                };
                if (SetTcpEntry(ref row) == 0) killed++;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return killed;
    }

    /// <summary>Conexão TCP (IPv4) estabelecida de um processo com outro computador.</summary>
    public readonly record struct TcpConnection(uint Pid, System.Net.IPAddress Remote, int RemotePort);

    /// <summary>Conexões TCP IPv4 estabelecidas (aba Rotas → Diagnóstico).</summary>
    public static List<TcpConnection> GetTcpConnections()
    {
        var list = new List<TcpConnection>();
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
        if (size <= 0) return list;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0) != 0) return list;
            int count = Marshal.ReadInt32(buf);
            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
            IntPtr ptr = buf + 4;
            for (int i = 0; i < count; i++, ptr += rowSize)
            {
                var r = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(ptr);
                if (r.state != 5) continue; // 5 = ESTABLISHED
                var ip = new System.Net.IPAddress(r.remoteAddr);
                int port = (int)(((r.remotePort & 0xFF) << 8) | ((r.remotePort >> 8) & 0xFF));
                list.Add(new TcpConnection(r.owningPid, ip, port));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    // ---------- Gancho global do mouse (gatilho por botão do mouse) ----------
    const int WH_MOUSE_LL = 14;
    const uint WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    const uint LLMHF_INJECTED = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }

    public delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);

    /// <summary>
    /// Avisa quando um botão do mouse é apertado em qualquer programa (com a posição na tela); esquerdo e direito
    /// avisam quando são soltos.
    /// O callback devolve true para "engolir" o clique (ele não chega ao programa). Cliques simulados
    /// (SendInput, inclusive das próprias macros) são ignorados. Precisa ser instalado na thread da interface.
    /// </summary>
    public sealed class MouseButtonHook : IDisposable
    {
        readonly LowLevelProc _proc;     // guardado em campo para o coletor de lixo não apagar o delegate
        readonly Func<Keys, POINT, bool> _onDown;
        IntPtr _hook;
        Keys _swallowUp = Keys.None;     // botão cujo "soltar" também deve ser engolido

        public MouseButtonHook(Func<Keys, POINT, bool> onDown)
        {
            _onDown = onDown;
            _proc = Callback;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        }

        public bool Installed => _hook != IntPtr.Zero;

        IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                uint msg = (uint)(long)wParam;
                if ((info.flags & LLMHF_INJECTED) == 0)
                {
                    Keys button = msg switch
                    {
                        WM_LBUTTONDOWN or WM_LBUTTONUP => Keys.LButton,
                        WM_RBUTTONDOWN or WM_RBUTTONUP => Keys.RButton,
                        WM_MBUTTONDOWN or WM_MBUTTONUP => Keys.MButton,
                        WM_XBUTTONDOWN or WM_XBUTTONUP => (info.mouseData >> 16) == 1 ? Keys.XButton1 : Keys.XButton2,
                        _ => Keys.None,
                    };
                    if (button != Keys.None)
                    {
                        bool down = msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN;
                        if (button is Keys.LButton or Keys.RButton)
                        {
                            // Esquerdo/direito avisam ao SOLTAR e nunca são engolidos: assim o clique termina normalmente
                            // antes de a macro mexer no mouse (senão viraria um "arrastar")
                            if (!down) _onDown(button | Control.ModifierKeys, info.pt);
                        }
                        else if (down && _onDown(button | Control.ModifierKeys, info.pt)) { _swallowUp = button; return (IntPtr)1; }
                        if (!down && _swallowUp == button) { _swallowUp = Keys.None; return (IntPtr)1; }
                    }
                }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
