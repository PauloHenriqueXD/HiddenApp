using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace HiddenApp;

/// <summary>
/// Aba "Rotas": (1) "Sair por outro lugar" — cadastra VPNs WireGuard do usuário e abre uma cópia do navegador
/// saindo por elas, sem mexer no resto do PC; (2) "Diagnóstico" — ping ao vivo e caminho salto a salto até o
/// servidor de um programa (ex.: jogo), mostrando onde o atraso aparece.
/// </summary>
internal class RoutesPage : Panel
{
    readonly AppSettings _settings;
    readonly ThemedToolTip _tips;

    readonly TableLayoutPanel _grid = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
    readonly Card _vpnCard = new("Sair por outro lugar", "VPN só para um programa");
    readonly Card _diagCard = new("Diagnóstico", "ping e caminho até o servidor");

    // ---------- VPN ----------
    readonly ListBox _routeList = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        ItemHeight = Theme.S(46), IntegralHeight = false
    };
    readonly Label _routeStatus = new() { AutoSize = true, Tag = "muted", Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, Theme.S(6), 0, Theme.S(6)) };
    readonly RoundButton _btnPower = new("Ligar", ButtonKind.Success);
    readonly RoundButton _btnGetFree = RoundButton.IconTextButton(Theme.Glyph.Help, "Conseguir um .conf grátis", ButtonKind.Secondary);
    readonly RoundButton _btnTest = new("Testar país");
    readonly ComboBox _browser = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill };
    readonly System.Windows.Forms.Timer _idleTimer = new() { Interval = 15_000 };

    // ---------- Diagnóstico ----------
    readonly ComboBox _program = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill };
    readonly ComboBox _server = new() { DropDownStyle = ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill };
    readonly RoundButton _btnPing = new("Medir ping", ButtonKind.Primary);
    readonly RoundButton _btnTrace = new("Ver caminho");
    readonly Label _stats = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, Theme.S(8), 0, Theme.S(4)) };
    readonly PingGraph _graph = new() { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(4), 0, Theme.S(8)) };
    readonly ListBox _hops = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        ItemHeight = Theme.S(24), IntegralHeight = false
    };
    readonly Label _verdict = new() { AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, Theme.S(8), 0, 0) };
    readonly System.Windows.Forms.Timer _pingTimer = new() { Interval = 1000 };
    readonly List<long?> _samples = new();
    IPAddress? _target;
    bool _pingBusy;
    CancellationTokenSource? _traceCts;

    /// <summary>Pede ao MainForm para abrir uma cópia do navegador (exe) saindo pela rota (id).</summary>
    public event Action<string, string>? OpenBrowserRequested;
    public event Action<string>? StatusMessage;
    public event Action? ManageClonesRequested;

    sealed record ProgramItem(string Path, string Name, int Connections, List<Native.TcpConnection> Conns)
    {
        public override string ToString() => L.F("{0}  ·  {1} conexões", Name, Connections);
    }

    sealed record BrowserItem(string Path, string Name)
    {
        public override string ToString() => Name;
    }

    sealed class Hop
    {
        public int Ttl;
        public IPAddress? Address;
        public long? Ms;
        public string? Host;
        public bool Final;
    }

    public RoutesPage(AppSettings settings, ThemedToolTip tips)
    {
        _settings = settings;
        _tips = tips;
        Dock = DockStyle.Fill;
        Padding = new Padding(Theme.S(11), Theme.S(11), Theme.S(11), Theme.S(4));

        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        _grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _grid.Controls.Add(_vpnCard, 0, 0);
        _grid.Controls.Add(_diagCard, 1, 0);
        Controls.Add(_grid);

        BuildVpnCard();
        BuildDiagCard();

        RouteManager.Changed += () => { if (IsHandleCreated) BeginInvoke(RefreshRoutes); };
        _idleTimer.Tick += (_, _) => RouteManager.StopUnused();
        _idleTimer.Start();
        _pingTimer.Tick += async (_, _) => await PingOnce();
        RefreshRoutes();
        ApplyTheme();
    }

    // =====================================================================
    //  Montagem
    // =====================================================================
    // Label com AutoSize ancorada nas duas laterais: a TableLayoutPanel limita a largura e o texto quebra linha sozinho
    static Label Muted(string text) => new()
    {
        Text = text, AutoSize = true, Tag = "muted", Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, Theme.S(8))
    };

    // Título de passo (1., 2.) na cor de destaque
    static Label Step(string text) => new()
    {
        Text = text, AutoSize = true, Tag = "step", Font = MainForm.BoldFont,
        Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, Theme.S(4), 0, Theme.S(6))
    };

    static TableLayoutPanel Column()
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    void BuildVpnCard()
    {
        var intro = Muted("Faz um programa parecer estar em outro país, sem mexer no resto do PC. São só dois passos:");
        var step1 = Step("1. Pegue uma rota (é grátis)");
        var step2 = Step("2. Escolha o programa e clique em Abrir pela rota");

        var btnImport = RoundButton.IconTextButton(Theme.Glyph.Add, "Importar .conf", ButtonKind.Success);
        var btnRename = RoundButton.IconButton(Theme.Glyph.Edit, "Renomear rota", ButtonKind.Secondary);
        var btnRemove = RoundButton.IconButton(Theme.Glyph.Delete, "Remover rota", ButtonKind.Danger);
        var btnHelp = _btnGetFree;
        btnImport.Margin = new Padding(0, 0, Theme.S(6), Theme.S(8));
        btnHelp.Margin = new Padding(0, 0, Theme.S(6), Theme.S(8));
        btnImport.Click += (_, _) => ImportRoute();
        btnRename.Click += (_, _) => RenameRoute();
        btnRemove.Click += (_, _) => RemoveRoute();
        btnHelp.Click += (_, _) => GetFreeConf();

        _btnPower.Click += (_, _) => TogglePower();
        _btnTest.Click += async (_, _) => await TestRoute();
        _btnPower.Margin = _btnTest.Margin = new Padding(0, 0, Theme.S(6), 0);

        var btnOpen = new RoundButton("Abrir pela rota", ButtonKind.Primary) { Margin = new Padding(Theme.S(6), 0, 0, 0), Dock = DockStyle.Fill };
        btnOpen.Click += (_, _) => OpenBrowser();
        FillBrowsers();
        _browser.DropDown += (_, _) => FillBrowsers(); // atualiza a lista de programas abertos ao abrir a caixa
        _browser.DropDownWidth = Theme.S(460);

        _routeList.DrawItem += DrawRouteItem;
        _routeList.SelectedIndexChanged += (_, _) => UpdateRouteButtons();
        _routeList.DoubleClick += (_, _) => TogglePower();

        var toolbar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        toolbar.Controls.AddRange(new Control[] { btnHelp, btnImport, btnRename, btnRemove });
        var power = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(10)), WrapContents = false };
        var btnClones = RoundButton.IconTextButton(Theme.Glyph.Copy, "Gerenciar cópias", ButtonKind.Secondary);
        btnClones.Click += (_, _) => ManageClonesRequested?.Invoke();
        _tips.Set(btnClones, "Gerenciar cópias",
            "Mostra todas as cópias criadas pelo HiddenApp (das abas Internet e Rotas) para abrir, renomear ou apagar. " +
            "Tem um botão para apagar de uma vez as que só estão sobrando.");
        power.Controls.AddRange(new Control[] { _btnPower, _btnTest, btnClones });

        var browserRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        browserRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        browserRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        browserRow.Controls.Add(_browser, 0, 0);
        browserRow.Controls.Add(btnOpen, 1, 0);

        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0) };
        frame.Controls.Add(_routeList);
        frame.Paint += (_, e) => { using var pen = new Pen(Theme.Current.Border); e.Graphics.DrawRectangle(pen, 0, 0, frame.Width - 1, frame.Height - 1); };

        var t = Column();
        for (int i = 0; i < 8; i++)
            t.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        t.Controls.Add(intro, 0, 0);
        t.Controls.Add(step1, 0, 1);
        t.Controls.Add(toolbar, 0, 2);
        t.Controls.Add(frame, 0, 3);
        t.Controls.Add(_routeStatus, 0, 4);
        t.Controls.Add(power, 0, 5);
        t.Controls.Add(step2, 0, 6);
        t.Controls.Add(browserRow, 0, 7);
        _vpnCard.Controls.Add(t);

        _tips.Set(btnImport, "Importar .conf",
            "Adiciona uma rota a partir de um arquivo de configuração WireGuard (.conf) — por exemplo, o do ProtonVPN grátis. " +
            "O arquivo fica guardado só neste computador.");
        _tips.Set(btnRename, "Renomear rota", "Muda o nome da rota (ex.: Holanda, Europa).");
        _tips.Set(btnRemove, "Remover rota", "Apaga a rota e o arquivo dela. Cópias que saíam por ela voltam para a internet normal.");
        _tips.Set(btnHelp, "Conseguir um .conf grátis",
            "Abre a página do ProtonVPN (grátis) e explica o que clicar. Quando o arquivo baixar, o HiddenApp cria a rota sozinho.");
        _tips.Set(_btnPower, "Ligar / desligar",
            "Liga ou desliga o túnel da rota selecionada. Normalmente não precisa: ele liga sozinho ao abrir o navegador e " +
            "desliga quando nenhuma cópia que usa a rota está aberta.");
        _tips.Set(_btnTest, "Testar país", "Mostra com qual endereço e de qual país você aparece saindo por esta rota (pergunta para a Cloudflare).");
        _tips.Set(btnOpen, "Abrir pela rota",
            "Abre uma cópia do programa escolhido saindo pela rota selecionada. Só essa cópia sai pela VPN; " +
            "o original e o resto do PC continuam na sua internet. Depois de abrir, o HiddenApp confere se o programa obedeceu.");
        _tips.Set(_browser, "Programa",
            "Navegadores (Chrome, Edge, Brave, Opera, Vivaldi, Firefox) e programas feitos com Electron (Discord, Spotify...) sempre obedecem. " +
            "Outros programas só se aceitarem proxy — jogos normalmente não aceitam.");
    }

    void BuildDiagCard()
    {
        var intro = Muted("Escolha um programa conectado (ex.: o jogo) para medir o ping até o servidor dele e ver em que ponto do caminho " +
                          "o atraso aparece: na sua casa, na operadora ou perto do servidor.");

        var btnRefresh = RoundButton.IconButton(Theme.Glyph.Refresh, "Atualizar programas", ButtonKind.Secondary);
        btnRefresh.Click += (_, _) => FillPrograms();
        _program.SelectedIndexChanged += (_, _) => FillServers();
        _program.DropDown += (_, _) => { if (_program.Items.Count == 0) FillPrograms(); };

        _btnPing.Click += (_, _) => TogglePing();
        _btnTrace.Click += async (_, _) => await TraceAsync();
        _btnPing.Margin = _btnTrace.Margin = new Padding(0, 0, Theme.S(6), 0);

        var form = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, Theme.S(8)) };
        form.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        form.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var lblProgram = new Label { Text = "Programa", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, Theme.S(8), Theme.S(6)) };
        var lblServer = new Label { Text = "Servidor", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, Theme.S(8), 0) };
        _program.Dock = _server.Dock = DockStyle.None;
        _program.Anchor = _server.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _program.Margin = _server.Margin = new Padding(0);
        btnRefresh.Margin = new Padding(Theme.S(6), 0, 0, 0);
        btnRefresh.Anchor = AnchorStyles.None;
        lblProgram.Margin = lblServer.Margin = new Padding(0, 0, Theme.S(8), 0);
        form.Controls.Add(lblProgram, 0, 0);
        form.Controls.Add(_program, 1, 0);
        form.Controls.Add(btnRefresh, 2, 0);
        form.Controls.Add(lblServer, 0, 1);
        form.Controls.Add(_server, 1, 1);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
        buttons.Controls.AddRange(new Control[] { _btnPing, _btnTrace });

        _hops.DrawItem += DrawHop;
        var hopsFrame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0) };
        hopsFrame.Controls.Add(_hops);
        hopsFrame.Paint += (_, e) => { using var pen = new Pen(Theme.Current.Border); e.Graphics.DrawRectangle(pen, 0, 0, hopsFrame.Width - 1, hopsFrame.Height - 1); };

        var t = Column();
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(92))); // Programa + Servidor (com folga para a ComboBox editável)
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(intro, 0, 0);
        t.Controls.Add(form, 0, 1);
        t.Controls.Add(buttons, 0, 2);
        t.Controls.Add(_stats, 0, 3);
        t.Controls.Add(_graph, 0, 4);
        t.Controls.Add(hopsFrame, 0, 5);
        t.Controls.Add(_verdict, 0, 6);
        _diagCard.Controls.Add(t);

        _tips.Set(btnRefresh, "Atualizar programas", "Procura de novo os programas que estão conectados à internet agora.");
        _tips.Set(_program, "Programa", "Programas com conexões abertas agora. Abra o jogo e entre no servidor antes de escolher.");
        _tips.Set(_server, "Servidor",
            "Endereço com que o programa está conectado (o mais provável de ser o servidor do jogo vem primeiro). " +
            "Também dá para digitar um endereço ou site.");
        _tips.Set(_btnPing, "Medir ping",
            "Mede o tempo de ida e volta até o servidor a cada segundo: ping atual, média, variação (o que causa os \"travadinhos\") e perda de pacotes.");
        _tips.Set(_btnTrace, "Ver caminho",
            "Mostra os equipamentos no caminho até o servidor, salto a salto, e aponta onde o atraso aumenta. Leva até uns 30 segundos.");
        UpdateStats();
        _verdict.Text = L.T("Dica: abra o jogo e entre no servidor, depois clique em Atualizar e escolha o programa.");
    }

    // =====================================================================
    //  VPN
    // =====================================================================
    RouteInfo? SelectedRoute => _routeList.SelectedItem as RouteInfo;

    void RefreshRoutes()
    {
        string? keep = SelectedRoute?.Id;
        _routeList.BeginUpdate();
        _routeList.Items.Clear();
        foreach (var r in RouteManager.Routes) _routeList.Items.Add(r);
        _routeList.EndUpdate();
        int index = RouteManager.Routes.ToList().FindIndex(r => r.Id == keep);
        if (index < 0 && _routeList.Items.Count > 0) index = 0;
        if (index >= 0) _routeList.SelectedIndex = index;
        UpdateRouteButtons();
        _routeList.Invalidate();
    }

    void UpdateRouteButtons()
    {
        var r = SelectedRoute;
        bool on = r != null && RouteManager.IsRunning(r.Id);
        _btnPower.Text = L.T(on ? "Desligar" : "Ligar");
        _btnPower.Kind = on ? ButtonKind.Danger : ButtonKind.Success;
        _btnPower.Enabled = _btnTest.Enabled = r != null;
        _btnPower.Invalidate();
        _btnGetFree.Kind = RouteManager.Routes.Count == 0 ? ButtonKind.Primary : ButtonKind.Secondary;
        _btnGetFree.Invalidate();

        if (!RouteManager.EngineAvailable)
            _routeStatus.Text = L.T("Este HiddenApp foi compilado sem o componente de rotas (wireproxy). Use o executável publicado no GitHub.");
        else if (RouteManager.Routes.Count == 0)
            _routeStatus.Text = L.T("Nenhuma rota ainda. Clique em \"Conseguir um .conf grátis\" e siga as instruções.");
        else if (r != null && !on && RouteManager.LastError(r.Id) is string err)
            _routeStatus.Text = L.T("A rota caiu:") + " " + (err.Length > 300 ? "…" + err[^300..] : err);
        else if (r?.LastTest is string test)
        {
            var parts = test.Split(" · ");
            _routeStatus.Text = L.F("Último teste: você aparece em {0} ({1}).", RouteManager.CountryName(parts[0]), parts.Length > 1 ? parts[1] : "");
        }
        else _routeStatus.Text = L.T("Clique em \"Testar país\" para ver de onde você aparece por esta rota.");
    }

    void ImportRoute()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = L.T("Configuração WireGuard (*.conf)|*.conf|Todos os arquivos (*.*)|*.*"),
            Title = L.T("Escolha o arquivo .conf da VPN"),
            InitialDirectory = DownloadsDir
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        ImportFile(dlg.FileName);
    }

    void ImportFile(string file)
    {
        RouteInfo r;
        try
        {
            r = RouteManager.Import(file, Path.GetFileNameWithoutExtension(file));
        }
        catch (Exception ex)
        {
            Msg.Show(ex.Message, "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        RefreshRoutes();
        _routeList.SelectedItem = r;
        BringAppToFront();
        _ = NameByCountryAsync(r);
    }

    /// <summary>Testa a rota recém-importada e troca o nome do arquivo (ex.: "wg-MX-FREE-11") pelo país ("México").</summary>
    async Task NameByCountryAsync(RouteInfo r)
    {
        string fileName = r.Name;
        _routeStatus.Text = L.T("Rota adicionada. Conferindo de qual país ela sai...");
        _btnTest.Enabled = false;
        try
        {
            var (_, country) = await RouteManager.TestAsync(r);
            if (r.Name == fileName && !string.IsNullOrWhiteSpace(country))
            {
                string name = country;
                for (int n = 2; RouteManager.Routes.Any(o => o != r && o.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); n++)
                    name = $"{country} {n}";
                RouteManager.Rename(r, name);
            }
            StatusMessage?.Invoke(L.F("Pronto! Rota \"{0}\" funcionando. Agora escolha o programa (passo 2) e clique em Abrir pela rota.", r.Name));
            Msg.Show(L.F("Pronto! A rota \"{0}\" está funcionando.\n\nAgora é só o passo 2: escolha o programa embaixo e clique em \"Abrir pela rota\".", r.Name),
                "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Msg.Show(L.T("A rota foi adicionada, mas não conseguiu conectar:") + "\n" + (ex.InnerException?.Message ?? ex.Message) +
                     "\n\n" + L.T("Tente baixar o arquivo de outro servidor grátis."),
                "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _btnTest.Enabled = true; UpdateRouteButtons(); }
    }

    void BringAppToFront()
    {
        if (FindForm() is not Form f) return;
        if (!f.Visible) f.Show();
        if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal;
        f.Activate();
    }

    // ---------- .conf grátis: abre o ProtonVPN e percebe o arquivo baixado ----------
    FileSystemWatcher? _downloadsWatcher;
    readonly System.Windows.Forms.Timer _watchTimeout = new() { Interval = 15 * 60_000 };
    readonly HashSet<string> _offered = new(StringComparer.OrdinalIgnoreCase);

    static string DownloadsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    void GetFreeConf()
    {
        if (Msg.Show("Vamos abrir o site do ProtonVPN (VPN grátis). Lá:\n\n" +
                     "1. Entre na sua conta ou crie uma (grátis, só precisa de e-mail).\n" +
                     "2. Desça até \"WireGuard configuration\".\n" +
                     "3. Escolha \"Windows\", depois um servidor grátis (Free) e clique em \"Create\" e em \"Download\".\n\n" +
                     "Só isso. Quando o arquivo baixar, o HiddenApp cria a rota sozinho e volta para cá.",
                "HiddenApp", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        WatchDownloads();
        UpdateManager.OpenUrl("https://account.protonvpn.com/downloads");
    }

    void WatchDownloads()
    {
        if (!Directory.Exists(DownloadsDir)) return;
        StopWatching(null, EventArgs.Empty);
        _downloadsWatcher = new FileSystemWatcher(DownloadsDir, "*.conf") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        // Navegadores baixam com outro nome e renomeiam no fim, por isso Renamed também conta
        _downloadsWatcher.Created += (_, e) => OnDownloaded(e.FullPath);
        _downloadsWatcher.Renamed += (_, e) => OnDownloaded(e.FullPath);
        _downloadsWatcher.EnableRaisingEvents = true;
        _watchTimeout.Tick += StopWatching;
        _watchTimeout.Start();
    }

    void StopWatching(object? sender, EventArgs e)
    {
        _watchTimeout.Stop();
        _watchTimeout.Tick -= StopWatching;
        _downloadsWatcher?.Dispose();
        _downloadsWatcher = null;
    }

    void OnDownloaded(string path)
    {
        if (!path.EndsWith(".conf", StringComparison.OrdinalIgnoreCase) || !IsHandleCreated) return;
        BeginInvoke(async () =>
        {
            if (!_offered.Add(path)) return;
            await Task.Delay(1500); // espera o navegador terminar de gravar
            try { if (!File.ReadAllText(path).Contains("[Interface]")) return; } catch { return; }
            StopWatching(null, EventArgs.Empty);
            ImportFile(path);
        });
    }

    void RenameRoute()
    {
        if (SelectedRoute is not RouteInfo r) { StatusMessage?.Invoke(L.T("Selecione uma rota primeiro.")); return; }
        using var ask = new TextPromptDialog("Nome da rota", "Novo nome da rota:", r.Name);
        if (ask.ShowDialog(FindForm()) != DialogResult.OK) return;
        RouteManager.Rename(r, ask.Value);
    }

    void RemoveRoute()
    {
        if (SelectedRoute is not RouteInfo r) { StatusMessage?.Invoke(L.T("Selecione uma rota primeiro.")); return; }
        if (Msg.Show(L.F("Remover a rota \"{0}\"? Cópias que saíam por ela voltam para a internet normal.", r.Name),
                "HiddenApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        RouteManager.Remove(r);
        foreach (var c in CloneManager.ListAllClones().Where(c => c.Route == r.Id)) CloneManager.SetRoute(c.ExePath, null);
    }

    void TogglePower()
    {
        if (SelectedRoute is not RouteInfo r) return;
        if (RouteManager.IsRunning(r.Id)) { _ = TurnOffAsync(r); return; }
        try
        {
            UseWaitCursor = true;
            RouteManager.Start(r, manual: true);
            StatusMessage?.Invoke(L.F("Rota \"{0}\" ligada.", r.Name));
        }
        catch (Exception ex) { Msg.Show(ex.Message, "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { UseWaitCursor = false; UpdateRouteButtons(); }
    }

    /// <summary>
    /// Desliga a rota. Se houver programas usando ela, oferece fechá-los: os abertos direto (ex.: Discord) voltam na
    /// internet normal; as cópias do navegador só fecham (o navegador normal continua). Sem fechar, eles ficam sem internet.
    /// </summary>
    async Task TurnOffAsync(RouteInfo r)
    {
        var direct = RouteManager.DirectUsersOf(r.Id);
        var running = CloneManager.RunningPaths();
        var clones = CloneManager.ListAllClones().Where(c => c.Route == r.Id && c.InUse).ToList();
        if (direct.Count + clones.Count > 0)
        {
            var names = direct.Select(Path.GetFileNameWithoutExtension)
                .Concat(clones.Select(c => L.F("cópia de {0}", Path.GetFileNameWithoutExtension(c.ExePath))))
                .Distinct(StringComparer.OrdinalIgnoreCase);
            var answer = Msg.Show(L.F("Estes programas estão usando a rota \"{0}\": {1}.\n\n" +
                                      "Sim: fecha eles e reabre na sua internet normal (cópias do navegador só fecham; o navegador normal continua).\n" +
                                      "Não: só desliga a rota (eles ficam sem internet até você fechar e abrir de novo).", r.Name, string.Join(", ", names)),
                "HiddenApp", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return;
            if (answer == DialogResult.Yes)
            {
                UseWaitCursor = true;
                try
                {
                    var exes = direct.Concat(running.Where(p => clones.Any(c => p.StartsWith(c.Dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    foreach (var exe in exes)
                        foreach (var pid in WindowEnumerator.GetPidsForExe(exe))
                            try { using var proc = Process.GetProcessById((int)pid); proc.Kill(true); } catch { }
                    for (int i = 0; i < 25 && exes.Any(e => WindowEnumerator.GetPidsForExe(e).Count > 0); i++) await Task.Delay(200);
                    RouteManager.Stop(r.Id);
                    foreach (var exe in direct)
                        try { RouteManager.ReopenNormal(exe); } catch { }
                    StatusMessage?.Invoke(L.F("Rota \"{0}\" desligada. Os programas voltaram para a sua internet normal.", r.Name));
                }
                finally { UseWaitCursor = false; UpdateRouteButtons(); }
                return;
            }
        }
        RouteManager.Stop(r.Id);
        StatusMessage?.Invoke(L.F("Rota \"{0}\" desligada.", r.Name));
        UpdateRouteButtons();
    }

    async Task TestRoute()
    {
        if (SelectedRoute is not RouteInfo r) return;
        _btnTest.Enabled = false;
        _routeStatus.Text = L.T("Testando...");
        try
        {
            var (ip, country) = await RouteManager.TestAsync(r);
            StatusMessage?.Invoke(L.F("Pela rota \"{0}\" você aparece em {1} ({2}).", r.Name, country, ip));
        }
        catch (Exception ex)
        {
            Msg.Show(L.T("Não foi possível sair pela rota:") + "\n" + (ex.InnerException?.Message ?? ex.Message) +
                     (RouteManager.LastError(r.Id) is string err ? "\n\n" + err : ""),
                "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _btnTest.Enabled = true; UpdateRouteButtons(); }
    }

    void FillBrowsers()
    {
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new (string Name, string[] Paths)[]
        {
            ("Google Chrome", new[] { $@"{pf}\Google\Chrome\Application\chrome.exe", $@"{pf86}\Google\Chrome\Application\chrome.exe", $@"{local}\Google\Chrome\Application\chrome.exe" }),
            ("Microsoft Edge", new[] { $@"{pf86}\Microsoft\Edge\Application\msedge.exe", $@"{pf}\Microsoft\Edge\Application\msedge.exe" }),
            ("Brave", new[] { $@"{pf}\BraveSoftware\Brave-Browser\Application\brave.exe", $@"{local}\BraveSoftware\Brave-Browser\Application\brave.exe" }),
            ("Opera", new[] { $@"{local}\Programs\Opera\opera.exe", $@"{pf}\Opera\opera.exe" }),
            ("Vivaldi", new[] { $@"{local}\Vivaldi\Application\vivaldi.exe", $@"{pf}\Vivaldi\Application\vivaldi.exe" }),
            ("Firefox", new[] { $@"{pf}\Mozilla Firefox\firefox.exe", $@"{pf86}\Mozilla Firefox\firefox.exe" }),
        };
        string? keep = (_browser.SelectedItem as BrowserItem)?.Path;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _browser.BeginUpdate();
        _browser.Items.Clear();
        foreach (var (name, paths) in candidates)
            if (paths.FirstOrDefault(File.Exists) is string path && seen.Add(path)) _browser.Items.Add(new BrowserItem(path, name));

        // Discord (e versões PTB/Canary) fixos na lista quando instalados, abertos ou não
        foreach (var (name, folder) in new[] { ("Discord", "Discord"), ("Discord PTB", "DiscordPTB"), ("Discord Canary", "DiscordCanary") })
        {
            string launcher = Path.Combine(local, folder, folder + ".exe");
            if (!File.Exists(launcher)) continue;
            string real = RouteManager.ResolveLauncher(launcher); // a janela aberta é do .exe da pasta app-*
            if (seen.Add(real)) { seen.Add(launcher); _browser.Items.Add(new BrowserItem(real, name)); }
        }

        // Programas abertos agora (um por .exe), menos o próprio HiddenApp, cópias e programas do Windows
        string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
        var open = new List<BrowserItem>();
        try
        {
            foreach (var w in WindowEnumerator.GetOpenWindows())
            {
                if (w.ExePath is not string exe || !seen.Add(exe)) continue;
                if (exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) || CloneManager.IsClone(exe) ||
                    exe.StartsWith(windir, StringComparison.OrdinalIgnoreCase)) continue;
                string title = w.Title.Length > 40 ? w.Title[..40] + "…" : w.Title;
                open.Add(new BrowserItem(exe, L.F("{0} — aberto agora ({1})", Path.GetFileNameWithoutExtension(exe), title)));
            }
        }
        catch { }
        foreach (var item in open.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)) _browser.Items.Add(item);
        _browser.Items.Add(new BrowserItem("", L.T("Outro programa...")));

        int index = keep == null ? -1 : _browser.Items.Cast<BrowserItem>().ToList().FindIndex(i => i.Path.Equals(keep, StringComparison.OrdinalIgnoreCase));
        _browser.SelectedIndex = index >= 0 ? index : 0;
        _browser.EndUpdate();
    }

    void OpenBrowser()
    {
        if (RouteManager.Routes.Count == 0)
        {
            if (Msg.Show("Primeiro é preciso pegar uma rota (passo 1). Fazer isso agora?", "HiddenApp",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                GetFreeConf();
            return;
        }
        if (SelectedRoute == null) _routeList.SelectedIndex = 0;
        if (SelectedRoute is not RouteInfo r) return;
        if (_browser.SelectedItem is not BrowserItem b) return;
        string path = b.Path;
        if (path.Length == 0)
        {
            using var dlg = new OpenFileDialog { Filter = L.T("Programas (*.exe)|*.exe"), Title = L.T("Escolha o programa") };
            if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
            path = dlg.FileName;
        }
        // Navegador: cópia (um normal e outro pela rota ao mesmo tempo)
        if (RouteManager.IsBrowser(path))
        {
            OpenBrowserRequested?.Invoke(path, r.Id);
            return;
        }
        _ = OpenDirectAsync(path, r);
    }

    /// <summary>
    /// Outros programas não funcionam bem como cópia (ex.: Discord procura os módulos na pasta original) e quase sempre
    /// só deixam abrir um por vez: são fechados (com confirmação) e reabertos do original já saindo pela rota.
    /// </summary>
    async Task OpenDirectAsync(string path, RouteInfo r)
    {
        path = RouteManager.ResolveLauncher(path); // ex.: Discord\Discord.exe → Discord\app-1.0.x\Discord.exe
        string name = Path.GetFileNameWithoutExtension(path);
        bool discord = RouteManager.IsDiscord(path);
        if (!discord && !RouteManager.KnownToWork(path) &&
            Msg.Show("Este programa não é um navegador conhecido. Ele só vai sair pela rota se aceitar proxy " +
                     "(jogos normalmente não aceitam e continuam na sua internet normal).\n\n" +
                     "O HiddenApp abre o programa e confere em alguns segundos se ele obedeceu. Continuar?",
                "HiddenApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        if (discord &&
            Msg.Show("O Discord vai ser fechado (se estiver aberto) e aberto de novo já saindo pela rota.\n\n" +
                     "Enquanto ele estiver pela rota, as atualizações automáticas dele ficam pausadas (voltam ao normal quando ele fechar). " +
                     "Chamadas de voz podem continuar saindo pela sua internet normal. Continuar?",
                "HiddenApp", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
            return;

        var pids = WindowEnumerator.GetPidsForExe(path);
        if (pids.Count > 0)
        {
            if (!discord && Msg.Show(L.F("{0} já está aberto. Para ele sair pela rota, o HiddenApp precisa fechá-lo e abrir de novo.\n\n" +
                             "Salve o que estiver fazendo nele antes. Fechar e reabrir agora?", name),
                    "HiddenApp", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            foreach (var pid in pids)
                try { using var proc = Process.GetProcessById((int)pid); proc.Kill(true); } catch { }
            for (int i = 0; i < 25 && WindowEnumerator.GetPidsForExe(path).Count > 0; i++) await Task.Delay(200);
        }

        try
        {
            UseWaitCursor = true;
            await Task.Run(() => RouteManager.LaunchDirect(path, r));
            StatusMessage?.Invoke(L.F("Abrindo {0} pela rota \"{1}\"...", name, r.Name));
        }
        catch (Exception ex)
        {
            Msg.Show(ex.Message, "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        finally { UseWaitCursor = false; UpdateRouteButtons(); }

        // Confere se o programa obedeceu (conexões com o proxy local ou direto para a internet)
        var (via, direct) = (0, 0);
        for (int i = 0; i < 6 && via == 0 && direct == 0; i++)
        {
            await Task.Delay(2500);
            (via, direct) = await Task.Run(() => RouteManager.CheckDirect(path, r));
        }
        if (via > 0)
            StatusMessage?.Invoke(L.F("{0} está saindo pela rota \"{1}\".", name, r.Name));
        else if (direct > 0)
            Msg.Show(L.F("{0} abriu, mas está se conectando direto pela sua internet, sem passar pela rota \"{1}\". " +
                         "Ele não aceita proxy (é o caso de jogos e de muitos programas). A rota funciona com navegadores e " +
                         "programas que aceitam proxy.", name, r.Name),
                "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void DrawRouteItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _routeList.Items[e.Index] is not RouteInfo r) return;
        var p = Theme.Current;
        var g = e.Graphics;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color bg = selected ? p.Selection : p.Surface;
        using (var b = new SolidBrush(bg)) g.FillRectangle(b, e.Bounds);

        var bold = MainForm.BoldFont;
        var small = MainForm.SmallFont;
        int x = e.Bounds.Left + Theme.S(12);
        int line1 = bold.Height + Theme.S(4);
        int top = e.Bounds.Top + (e.Bounds.Height - line1 - small.Height) / 2;
        int nameW = Math.Min(TextRenderer.MeasureText(r.Name, bold).Width, e.Bounds.Width / 2);
        TextRenderer.DrawText(g, r.Name, bold, new Rectangle(x, top, nameW, line1), p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        bool on = RouteManager.IsRunning(r.Id);
        MainForm.DrawPill(g, on ? "LIGADA" : "DESLIGADA", on ? p.Success : p.Muted, bg, x + nameW + Theme.S(8),
            new Rectangle(e.Bounds.Left, top, e.Bounds.Width, line1));

        string sub = r.LastTest is string t
            ? L.F("Aparece em {0} · porta local {1}", RouteManager.CountryName(t.Split(" · ")[0]), r.Port)
            : L.F("Ainda não testada · porta local {0}", r.Port);
        TextRenderer.DrawText(g, sub, small, new Rectangle(x, top + line1, e.Bounds.Width - Theme.S(24), small.Height), p.Muted,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    // =====================================================================
    //  Diagnóstico
    // =====================================================================
    static bool IsPublic(IPAddress ip) => RouteManager.IsPublic(ip);

    static bool IsCgnat(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        return b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    void FillPrograms()
    {
        string? keep = (_program.SelectedItem as ProgramItem)?.Path;
        var groups = new Dictionary<string, List<Native.TcpConnection>>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Native.GetTcpConnections())
        {
            if (!IsPublic(c.Remote)) continue;
            string? path = null;
            try { path = Native.GetProcessPath(c.Pid); } catch { }
            if (path == null) continue;
            if (!groups.TryGetValue(path, out var list)) groups[path] = list = new();
            list.Add(c);
        }
        _program.BeginUpdate();
        _program.Items.Clear();
        foreach (var (path, conns) in groups.OrderBy(g => Path.GetFileName(g.Key), StringComparer.OrdinalIgnoreCase))
            _program.Items.Add(new ProgramItem(path, Path.GetFileName(path), conns.Count, conns));
        _program.EndUpdate();
        int index = keep == null ? -1 : _program.Items.Cast<ProgramItem>().ToList().FindIndex(p => p.Path.Equals(keep, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) _program.SelectedIndex = index;
        else if (_program.Items.Count == 0) StatusMessage?.Invoke(L.T("Nenhum programa conectado à internet foi encontrado."));
    }

    void FillServers()
    {
        _server.Items.Clear();
        if (_program.SelectedItem is not ProgramItem prog) return;
        // Servidor de jogo costuma usar porta própria; HTTPS/HTTP (443/80) costumam ser sites, anúncios e atualizações
        var servers = prog.Conns.GroupBy(c => (c.Remote, c.RemotePort))
            .OrderBy(g => g.Key.RemotePort is 443 or 80 ? 1 : 0).ThenByDescending(g => g.Count())
            .Select(g => $"{g.Key.Remote} : {g.Key.RemotePort}");
        foreach (var s in servers) _server.Items.Add(s);
        if (_server.Items.Count > 0) _server.SelectedIndex = 0;
    }

    async Task<IPAddress?> ResolveTargetAsync()
    {
        string text = _server.Text.Trim();
        if (text.Length == 0) return null;
        string host = text.Split(' ', ':')[0];
        if (IPAddress.TryParse(host, out var ip)) return ip;
        try
        {
            var all = await Dns.GetHostAddressesAsync(host);
            return all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault();
        }
        catch { return null; }
    }

    async void TogglePing()
    {
        if (_pingTimer.Enabled)
        {
            _pingTimer.Stop();
            _btnPing.Text = L.T("Medir ping");
            _btnPing.Kind = ButtonKind.Primary;
            _btnPing.Invalidate();
            return;
        }
        _target = await ResolveTargetAsync();
        if (_target == null)
        {
            Msg.Show("Escolha um programa e um servidor (ou digite um endereço).", "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _samples.Clear();
        _graph.Samples = _samples;
        UpdateStats();
        _btnPing.Text = L.T("Parar");
        _btnPing.Kind = ButtonKind.Danger;
        _btnPing.Invalidate();
        _pingTimer.Start();
        await PingOnce();
    }

    async Task PingOnce()
    {
        if (_pingBusy || _target == null) return;
        _pingBusy = true;
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(_target, 1000);
            _samples.Add(reply.Status == IPStatus.Success ? reply.RoundtripTime : null);
        }
        catch { _samples.Add(null); }
        finally { _pingBusy = false; }
        if (_samples.Count > 3600) _samples.RemoveAt(0);
        UpdateStats();
        _graph.Invalidate();
    }

    void UpdateStats()
    {
        var ok = _samples.Where(s => s != null).Select(s => s!.Value).ToList();
        if (_samples.Count == 0)
        {
            _stats.Text = L.T("Agora: —    Média: —    Mín–Máx: —    Variação: —    Perda: —");
            return;
        }
        string now = _samples[^1] is long v ? $"{v} ms" : L.T("sem resposta");
        if (ok.Count == 0)
        {
            _stats.Text = L.F("Agora: {0}    Perda: {1}%", now, 100);
            if (_samples.Count >= 5)
                _verdict.Text = L.T("O servidor não responde a ping (muitos servidores de jogo bloqueiam). Use \"Ver caminho\" para medir até onde dá.");
            return;
        }
        double avg = ok.Average();
        double jitter = 0;
        int pairs = 0;
        long? prev = null;
        foreach (var s in _samples)
        {
            if (s is long cur && prev is long pv) { jitter += Math.Abs(cur - pv); pairs++; }
            prev = s;
        }
        jitter = pairs > 0 ? jitter / pairs : 0;
        double loss = 100.0 * (_samples.Count - ok.Count) / _samples.Count;
        _stats.Text = L.F("Agora: {0}    Média: {1} ms    Mín–Máx: {2}–{3} ms    Variação: {4} ms    Perda: {5}%",
            now, Math.Round(avg), ok.Min(), ok.Max(), Math.Round(jitter), Math.Round(loss, 1));

        if (_samples.Count >= 10 && _hops.Items.Count == 0)
            _verdict.Text = loss >= 2
                ? L.T("Há perda de pacotes: isso causa travadas e \"teleportes\" no jogo. Clique em \"Ver caminho\" para ver onde ela acontece.")
                : jitter >= 15
                    ? L.T("O ping varia bastante (variação alta): costuma ser Wi-Fi, rede ocupada ou caminho congestionado. Veja o caminho para descobrir.")
                    : L.T("Ping estável. Se ainda sente lag, ele pode vir do próprio servidor do jogo.");
    }

    async Task TraceAsync()
    {
        if (_traceCts != null) { _traceCts.Cancel(); return; }
        var target = await ResolveTargetAsync();
        if (target == null)
        {
            Msg.Show("Escolha um programa e um servidor (ou digite um endereço).", "HiddenApp", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _traceCts = new CancellationTokenSource();
        var ct = _traceCts.Token;
        _btnTrace.Text = L.T("Parar caminho");
        _btnTrace.Invalidate();
        _hops.Items.Clear();
        _verdict.Text = L.T("Descobrindo o caminho...");
        var hops = new List<Hop>();
        try
        {
            byte[] data = new byte[32];
            for (int ttl = 1; ttl <= 30 && !ct.IsCancellationRequested; ttl++)
            {
                var hop = new Hop { Ttl = ttl };
                for (int attempt = 0; attempt < 3 && !ct.IsCancellationRequested; attempt++)
                {
                    using var ping = new Ping();
                    var sw = Stopwatch.StartNew();
                    PingReply reply;
                    try { reply = await ping.SendPingAsync(target, 1000, data, new PingOptions(ttl, true)); }
                    catch { continue; }
                    sw.Stop();
                    if (reply.Status is IPStatus.TtlExpired or IPStatus.TimeExceeded or IPStatus.Success)
                    {
                        hop.Address ??= reply.Address;
                        long ms = reply.Status == IPStatus.Success ? reply.RoundtripTime : sw.ElapsedMilliseconds;
                        hop.Ms = hop.Ms is long best ? Math.Min(best, ms) : ms;
                        if (reply.Status == IPStatus.Success) hop.Final = true;
                    }
                }
                hops.Add(hop);
                _hops.Items.Add(hop);
                _hops.TopIndex = Math.Max(0, _hops.Items.Count - 1);
                if (hop.Final || Equals(hop.Address, target)) { hop.Final = true; break; }
            }
            // Nomes dos equipamentos (ajudam a ver a operadora), sem travar se o DNS demorar
            foreach (var hop in hops.Where(h => h.Address != null))
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    var lookup = Dns.GetHostEntryAsync(hop.Address!);
                    if (await Task.WhenAny(lookup, Task.Delay(800, ct)) == lookup && lookup.Result.HostName != hop.Address!.ToString())
                        hop.Host = lookup.Result.HostName;
                }
                catch { }
                _hops.Invalidate();
            }
            _verdict.Text = Verdict(hops);
        }
        catch (OperationCanceledException) { }
        finally
        {
            _traceCts = null;
            _btnTrace.Text = L.T("Ver caminho");
            _btnTrace.Invalidate();
            if (ct.IsCancellationRequested) _verdict.Text = L.T("Caminho interrompido.");
        }
    }

    static string Zone(Hop h, bool firstPublicSeen) =>
        h.Address == null ? "" :
        !IsPublic(h.Address) ? L.T("sua rede") :
        IsCgnat(h.Address) ? L.T("operadora") :
        h.Final ? L.T("servidor") :
        firstPublicSeen ? L.T("internet") : L.T("operadora");

    /// <summary>Explica em português simples onde o atraso aparece.</summary>
    static string Verdict(List<Hop> hops)
    {
        var answered = hops.Where(h => h.Ms != null).ToList();
        if (answered.Count == 0) return L.T("Nenhum equipamento respondeu. Pode ser bloqueio de ping na sua rede ou no caminho.");
        var first = hops.FirstOrDefault();
        if (first?.Ms is long router && router >= 15)
            return L.F("O atraso já aparece no seu roteador ({0} ms no primeiro salto). Costuma ser Wi-Fi fraco ou rede local ocupada: teste com cabo.", router);

        // Maior aumento entre um salto e o anterior que respondeu
        Hop? worst = null;
        long worstJump = 0, best = 0;
        foreach (var h in answered)
        {
            long jump = h.Ms!.Value - best;
            if (jump > worstJump) { worstJump = jump; worst = h; }
            best = Math.Max(best, h.Ms.Value);
        }
        var last = answered[^1];
        bool reached = hops.Any(h => h.Final);
        string end = reached
            ? L.F("O servidor respondeu em {0} ms.", last.Ms)
            : L.T("O servidor não respondeu no fim do caminho (normal em servidores de jogo); os números acima são até onde deu para medir.");
        if (worst != null && worstJump >= 40 && worst.Address != null && IsPublic(worst.Address))
            return L.F("O maior aumento (+{0} ms) acontece no salto {1}, já fora da sua casa: é o caminho da operadora/internet até o servidor. " +
                       "Uma rota diferente (VPN ou serviço tipo ExitLag) pode ajudar. {2}", worstJump, worst.Ttl, end);
        return L.T("Nenhum salto com aumento grande: o caminho parece saudável.") + " " + end;
    }

    void DrawHop(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _hops.Items[e.Index] is not Hop h) return;
        var p = Theme.Current;
        var g = e.Graphics;
        using (var b = new SolidBrush(p.Surface)) g.FillRectangle(b, e.Bounds);
        var font = MainForm.SmallFont;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        int x = e.Bounds.Left + Theme.S(8);
        var row = e.Bounds;

        // Aumento em relação ao maior tempo anterior (destaca onde o atraso aparece)
        long prevMax = 0;
        bool publicBefore = false;
        for (int i = 0; i < e.Index; i++)
            if (_hops.Items[i] is Hop ph)
            {
                if (ph.Ms is long m) prevMax = Math.Max(prevMax, m);
                if (ph.Address != null && IsPublic(ph.Address) && !IsCgnat(ph.Address)) publicBefore = true;
            }
        bool spike = h.Ms is long ms && ms - prevMax >= 40;

        TextRenderer.DrawText(g, h.Ttl.ToString(), font, new Rectangle(x, row.Top, Theme.S(26), row.Height), p.Muted, flags);
        string time = h.Ms is long t ? $"{t} ms" : "*";
        TextRenderer.DrawText(g, time, MainForm.BoldFont, new Rectangle(x + Theme.S(28), row.Top, Theme.S(64), row.Height),
            spike ? p.Danger : h.Ms == null ? p.Muted : p.Text, flags);
        string zone = Zone(h, publicBefore);
        int zoneW = Theme.S(86);
        TextRenderer.DrawText(g, zone, font, new Rectangle(x + Theme.S(96), row.Top, zoneW, row.Height),
            zone == L.T("sua rede") ? p.Accent : zone == L.T("servidor") ? p.Success : p.Muted, flags);
        string addr = h.Address == null ? L.T("não respondeu (normal)") : h.Host != null ? $"{h.Address}  ·  {h.Host}" : h.Address.ToString();
        TextRenderer.DrawText(g, addr, font, new Rectangle(x + Theme.S(96) + zoneW, row.Top, row.Width - Theme.S(96) - zoneW - Theme.S(16), row.Height),
            h.Address == null ? p.Muted : p.Text, flags);
    }

    // =====================================================================
    //  Tema
    // =====================================================================
    public void ApplyTheme()
    {
        var p = Theme.Current;
        BackColor = p.Back;
        _grid.BackColor = p.Back;
        foreach (var card in new[] { _vpnCard, _diagCard }) card.BackColor = p.Surface;
        ThemeChildren(this, p);
        _routeList.BackColor = _hops.BackColor = p.Surface;
        _verdict.ForeColor = p.Text;
        _stats.ForeColor = p.Text;
        Theme.ApplyScrollbars(_routeList);
        Theme.ApplyScrollbars(_hops);
        Invalidate(true);
    }

    static void ThemeChildren(Control root, Palette p)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case TextBox or ComboBox: c.BackColor = p.Surface2; c.ForeColor = p.Text; break;
                case ListBox: c.BackColor = p.Surface; c.ForeColor = p.Text; break;
                case Label l: l.ForeColor = (l.Tag as string) switch { "muted" => p.Muted, "step" => p.Accent, _ => p.Text }; break;
                case Panel or TableLayoutPanel or FlowLayoutPanel when c is not Card: c.BackColor = p.Surface; break;
            }
            ThemeChildren(c, p);
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _program.Items.Count == 0) FillPrograms();
        if (!Visible && _pingTimer.Enabled) TogglePing(); // não fica pingando com a aba escondida
    }

    /// <summary>Gráfico do ping ao vivo (últimos 60 segundos).</summary>
    sealed class PingGraph : Control
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public IReadOnlyList<long?> Samples { get; set; } = Array.Empty<long?>();

        public PingGraph()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            MinimumSize = new Size(0, Theme.S(90));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.Current;
            var g = e.Graphics;
            g.Clear(p.Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new Rectangle(Theme.S(36), Theme.S(6), Width - Theme.S(44), Height - Theme.S(14));
            using (var border = new Pen(p.Border)) g.DrawRectangle(border, area);
            var font = MainForm.SmallFont;

            var last = Samples.Skip(Math.Max(0, Samples.Count - 60)).ToList();
            long max = Math.Max(50, last.Where(s => s != null).Select(s => s!.Value).DefaultIfEmpty(0).Max());
            max = (long)(Math.Ceiling(max / 50.0) * 50);
            TextRenderer.DrawText(g, $"{max}", font, new Rectangle(0, area.Top - Theme.S(6), Theme.S(32), Theme.S(14)), p.Muted, TextFormatFlags.Right);
            TextRenderer.DrawText(g, "0", font, new Rectangle(0, area.Bottom - Theme.S(8), Theme.S(32), Theme.S(14)), p.Muted, TextFormatFlags.Right);
            if (last.Count == 0)
            {
                TextRenderer.DrawText(g, L.T("O gráfico do ping aparece aqui."), font, area, p.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }

            float step = area.Width / 59f;
            PointF? prev = null;
            using var line = new Pen(p.Accent, Math.Max(1.5f, Theme.S(2)));
            using var lost = new SolidBrush(Color.FromArgb(150, p.Danger));
            for (int i = 0; i < last.Count; i++)
            {
                float x = area.Left + step * (60 - last.Count + i);
                if (last[i] is long v)
                {
                    var pt = new PointF(x, area.Bottom - (float)v / max * area.Height);
                    if (prev is PointF pp) g.DrawLine(line, pp, pt);
                    prev = pt;
                }
                else
                {
                    g.FillRectangle(lost, x - step / 2, area.Top, Math.Max(2, step), area.Height);
                    prev = null;
                }
            }
        }
    }
}

/// <summary>Caixinha simples para digitar um texto (nome da rota).</summary>
internal sealed class TextPromptDialog : Form
{
    readonly TextBox _box = new() { Width = Theme.S(320), BorderStyle = BorderStyle.FixedSingle };
    public string Value => _box.Text.Trim();

    public TextPromptDialog(string title, string prompt, string initial)
    {
        var p = Theme.Current;
        Text = title;
        Icon = Theme.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = p.Surface;
        ForeColor = p.Text;
        _box.Text = initial;
        _box.BackColor = p.Surface2;
        _box.ForeColor = p.Text;
        _box.Font = new Font("Segoe UI", 10.5f);

        var label = new Label { Text = prompt, AutoSize = true, ForeColor = p.Text, Margin = new Padding(0, 0, 0, Theme.S(6)) };
        var ok = new RoundButton("Salvar", ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = new Padding(Theme.S(8), 0, 0, 0) };
        var cancel = new RoundButton("Cancelar") { DialogResult = DialogResult.Cancel, Margin = new Padding(Theme.S(8), 0, 0, 0) };
        AcceptButton = ok; CancelButton = cancel;
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(16), 0, 0) };
        buttons.Controls.AddRange(new Control[] { ok, cancel });
        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(Theme.S(20), Theme.S(16), Theme.S(20), Theme.S(16)) };
        layout.Controls.Add(label);
        layout.Controls.Add(_box);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        L.Apply(this);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTitleBar(this);
    }
}
