using System.Diagnostics;

namespace HiddenApp;

/// <summary>
/// Janela "Gerenciar cópias": lista as cópias de todos os programas (aberta/fechada, com/sem internet,
/// favorita) e permite abrir, renomear e apagar — uma a uma ou todas as que estão sobrando.
/// </summary>
internal class ClonesDialog : Form
{
    readonly ListBox _list = new()
    {
        BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Theme.S(46),
        IntegralHeight = false, SelectionMode = SelectionMode.MultiExtended,
        Width = Theme.S(680), Height = Theme.S(360)
    };
    readonly Label _summary = new() { AutoSize = true, Margin = new Padding(0, Theme.S(8), 0, 0) };
    readonly ThemedToolTip _tips = new();

    readonly Func<string, bool> _isFavorite;
    readonly Func<IReadOnlyList<CloneManager.AnyClone>, (int deleted, int failed)> _delete;
    readonly Action<string> _open;

    public ClonesDialog(Func<string, bool> isFavorite,
                        Func<IReadOnlyList<CloneManager.AnyClone>, (int deleted, int failed)> delete,
                        Action<string> open)
    {
        _isFavorite = isFavorite;
        _delete = delete;
        _open = open;

        var p = Theme.Current;
        Text = "Gerenciar cópias";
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

        _list.BackColor = p.Back;
        _list.ForeColor = p.Text;
        _list.DrawItem += DrawItem;
        _list.DoubleClick += (_, _) => OpenSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) DeleteSelected();
            else if (e.Control && e.KeyCode == Keys.A) { for (int i = 0; i < _list.Items.Count; i++) _list.SetSelected(i, true); }
        };

        var title = new Label { Text = "Gerenciar cópias", AutoSize = true, Font = new Font("Segoe UI Semibold", 13f), ForeColor = p.Text };
        var intro = new Label
        {
            AutoSize = true, MaximumSize = new Size(Theme.S(680), 0), ForeColor = p.Muted, Margin = new Padding(0, Theme.S(4), 0, Theme.S(12)),
            Text = "Cópias fechadas e sem nome são reaproveitadas ao abrir uma cópia nova, então normalmente não é preciso " +
                   "apagar nada. Cópias com nome ou favoritas guardam um perfil próprio (logins, configurações) e só são " +
                   "apagadas se você pedir. Apagar uma cópia não mexe no programa original."
        };

        var btnOpen = new RoundButton("Abrir", ButtonKind.Primary) { Margin = new Padding(0, 0, Theme.S(8), 0) };
        var btnRename = new RoundButton("Renomear") { Margin = new Padding(0, 0, Theme.S(8), 0) };
        var btnFolder = new RoundButton("Abrir pasta") { Margin = new Padding(0, 0, Theme.S(8), 0) };
        var btnDelete = new RoundButton("Apagar selecionadas", ButtonKind.Danger) { Margin = new Padding(0, 0, Theme.S(8), 0) };
        var btnClean = new RoundButton("Apagar as que sobram", ButtonKind.Danger) { Margin = new Padding(0) };
        btnOpen.Click += (_, _) => OpenSelected();
        btnRename.Click += (_, _) => RenameSelected();
        btnFolder.Click += (_, _) =>
        {
            if (Selected().FirstOrDefault() is { } c)
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{c.Dir}\"") { UseShellExecute = true }); } catch { }
        };
        btnDelete.Click += (_, _) => DeleteSelected();
        btnClean.Click += (_, _) => CleanUnused();

        _tips.Set(btnOpen, "Abrir", "Abre a cópia selecionada, com os mesmos argumentos e perfil da última vez.");
        _tips.Set(btnRename, "Renomear", "Dá um nome para a cópia (ex.: Trabalho, Pessoal). Cópias com nome não são reaproveitadas sozinhas.");
        _tips.Set(btnFolder, "Abrir pasta", "Mostra a pasta da cópia no Explorador de Arquivos.");
        _tips.Set(btnDelete, "Apagar selecionadas",
            "Apaga as cópias selecionadas (Ctrl e Shift selecionam várias). Tira o bloqueio de internet e os favoritos delas. " +
            "Cópias abertas não são apagadas.");
        _tips.Set(btnClean, "Apagar as que sobram",
            "Apaga de uma vez as cópias fechadas, sem nome e fora dos favoritos — as que só estavam acumulando. " +
            "Cópias com nome, favoritas ou abertas ficam.");

        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, Theme.S(12), 0, 0) };
        actions.Controls.AddRange(new Control[] { btnOpen, btnRename, btnFolder, btnDelete, btnClean });

        var close = new RoundButton("Fechar") { DialogResult = DialogResult.Cancel, Margin = new Padding(0) };
        CancelButton = close;
        var bottom = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(16), 0, 0) };
        bottom.Controls.Add(close);

        var frame = new Panel { Padding = new Padding(1), BackColor = p.Border, AutoSize = true, Margin = new Padding(0) };
        frame.Controls.Add(_list);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(Theme.S(22), Theme.S(18), Theme.S(22), Theme.S(18)) };
        layout.Controls.Add(title);
        layout.Controls.Add(intro);
        layout.Controls.Add(frame);
        layout.Controls.Add(_summary);
        layout.Controls.Add(actions);
        layout.Controls.Add(bottom);
        Controls.Add(layout);

        _summary.ForeColor = p.Muted;
        Reload();
        L.Apply(this);
    }

    IEnumerable<CloneManager.AnyClone> Selected() => _list.SelectedItems.OfType<CloneManager.AnyClone>();

    void Reload()
    {
        var keep = Selected().Select(c => c.Dir).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = CloneManager.ListAllClones();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var c in all) _list.Items.Add(c);
        for (int i = 0; i < _list.Items.Count; i++)
            if (keep.Contains(((CloneManager.AnyClone)_list.Items[i]).Dir)) _list.SetSelected(i, true);
        _list.EndUpdate();

        int open = all.Count(c => c.InUse);
        int spare = all.Count(IsSpare);
        _summary.Text = all.Count == 0
            ? L.T("Nenhuma cópia criada.")
            : L.F("{0} cópias · {1} abertas · {2} sobrando (fechadas, sem nome e fora dos favoritos)", all.Count, open, spare);
    }

    bool IsSpare(CloneManager.AnyClone c) => !c.InUse && !c.Named && !_isFavorite(c.ExePath);

    void OpenSelected()
    {
        if (Selected().FirstOrDefault() is not { } c) { Hint(); return; }
        _open(c.ExePath);
        Reload();
    }

    void RenameSelected()
    {
        if (Selected().FirstOrDefault() is not { } c) { Hint(); return; }
        using var dlg = new RenameDialog(c.Named ? c.Label : "");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        CloneManager.SaveMeta(c.ExePath, dlg.Value, CloneManager.ArgsOf(c.ExePath));
        Reload();
    }

    void DeleteSelected()
    {
        var sel = Selected().ToList();
        if (sel.Count == 0) { Hint(); return; }
        string msg = sel.Count == 1
            ? L.F("Apagar a cópia \"{0}\" de {1}?", sel[0].Label, sel[0].ProgramName)
            : L.F("Apagar as {0} cópias selecionadas?", sel.Count);
        if (sel.Any(c => c.Named || _isFavorite(c.ExePath)))
            msg += "\n\n" + L.T("Algumas têm nome ou são favoritas: o perfil delas (logins, configurações salvas dentro da cópia) será perdido.");
        if (Msg.Show(this, msg, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Report(_delete(sel));
    }

    void CleanUnused()
    {
        var spare = _list.Items.OfType<CloneManager.AnyClone>().Where(IsSpare).ToList();
        if (spare.Count == 0)
        {
            Msg.Show(this, "Não há cópias sobrando: todas estão abertas, têm nome ou são favoritas.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (Msg.Show(this, L.F("Apagar {0} cópias fechadas, sem nome e fora dos favoritos?", spare.Count), Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Report(_delete(spare));
    }

    void Report((int deleted, int failed) r)
    {
        Reload();
        if (r.failed > 0)
            Msg.Show(this, L.F("{0} cópias apagadas; {1} não puderam ser apagadas (estão abertas ou com arquivos em uso).", r.deleted, r.failed),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void Hint() => Msg.Show(this, "Selecione uma cópia na lista.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);

    void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _list.Items[e.Index] is not CloneManager.AnyClone c) return;
        var p = Theme.Current;
        var g = e.Graphics;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color bg = selected ? p.Selection : p.Back;
        using (var b = new SolidBrush(bg)) g.FillRectangle(b, e.Bounds);

        var bold = MainForm.BoldFont;
        var small = MainForm.SmallFont;
        int x = e.Bounds.Left + Theme.S(12);
        int line1 = bold.Height + Theme.S(4);
        int top = e.Bounds.Top + (e.Bounds.Height - line1 - small.Height) / 2;

        string name = $"{c.ProgramName} — {c.Label}";
        int nameW = Math.Min(TextRenderer.MeasureText(name, bold).Width, e.Bounds.Width / 2);
        TextRenderer.DrawText(g, name, bold, new Rectangle(x, top, nameW, line1), p.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

        var row = new Rectangle(e.Bounds.Left, top, e.Bounds.Width, line1);
        int px = x + nameW + Theme.S(8);
        void Pill(string text, Color color)
        {
            MainForm.DrawPill(g, text, color, bg, px, row);
            px += TextRenderer.MeasureText(L.T(text), MainForm.PillFont).Width + Theme.S(16);
        }
        Pill(c.IsBlocked ? "SEM INTERNET" : "COM INTERNET", c.IsBlocked ? p.Danger : p.Success);
        if (c.InUse) Pill("ABERTA", p.Accent);
        if (_isFavorite(c.ExePath)) Pill("FAVORITA", p.Favorite);

        TextRenderer.DrawText(g, c.Dir, small, new Rectangle(x, top + line1, e.Bounds.Width - Theme.S(24), small.Height), p.Muted,
            TextFormatFlags.Left | TextFormatFlags.PathEllipsis | TextFormatFlags.SingleLine);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTitleBar(this);
    }

    /// <summary>Caixinha para digitar o nome da cópia.</summary>
    sealed class RenameDialog : Form
    {
        readonly TextBox _box = new() { Width = Theme.S(320), BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "Ex.: Trabalho, Pessoal, Jogo..." };
        public string Value => _box.Text.Trim();

        public RenameDialog(string current)
        {
            var p = Theme.Current;
            Text = "Renomear cópia";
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
            _box.Text = current;
            _box.BackColor = p.Surface2;
            _box.ForeColor = p.Text;
            _box.Font = new Font("Segoe UI", 10.5f);

            var hint = new Label
            {
                AutoSize = true, MaximumSize = new Size(Theme.S(320), 0), ForeColor = p.Muted, Margin = new Padding(0, Theme.S(6), 0, 0),
                Text = "Deixe em branco para voltar ao nome padrão (\"Cópia N\")."
            };
            var ok = new RoundButton("Salvar", ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = new Padding(Theme.S(8), 0, 0, 0) };
            var cancel = new RoundButton("Cancelar") { DialogResult = DialogResult.Cancel, Margin = new Padding(Theme.S(8), 0, 0, 0) };
            AcceptButton = ok; CancelButton = cancel;
            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(16), 0, 0) };
            buttons.Controls.AddRange(new Control[] { ok, cancel });

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(Theme.S(20), Theme.S(16), Theme.S(20), Theme.S(16)) };
            layout.Controls.Add(_box);
            layout.Controls.Add(hint);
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
}
