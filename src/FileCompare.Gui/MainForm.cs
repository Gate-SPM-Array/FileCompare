using System.Diagnostics;
using FileCompare.Core;

namespace FileCompare.Gui;

/// <summary>Finestra principale: due cartelle, modalità, Confronta, elenco dei risultati e report.</summary>
internal sealed class MainForm : Form
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly TextBox _folderA = new() { Dock = DockStyle.Fill };
    private readonly TextBox _folderB = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380 };
    private readonly CheckBox _hashAll = new() { Text = L.T("Hash anche dei file non accoppiati"), AutoSize = true };
    private readonly NumericUpDown _tolerance = new() { Minimum = 0, Maximum = 86400, DecimalPlaces = 0, Width = 70 };
    private readonly TextBox _excludes = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 48 };
    private readonly Button _compare = new() { Text = "🔍 " + L.T("Confronta"), AutoSize = true };
    private readonly Button _cancel = new() { Text = L.T("Annulla"), AutoSize = true, Enabled = false };
    private readonly Button _openHtml = new() { Text = L.T("Apri report HTML"), AutoSize = true, Enabled = false };
    private readonly Button _openFolder = new() { Text = L.T("Apri cartella log"), AutoSize = true, Enabled = false };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 18 };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Height = 20, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TextBox _summary = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, Height = 64, ScrollBars = ScrollBars.Vertical };
    private readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, GridLines = true, HideSelection = false,
    };

    private readonly CompareProgress _prog = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 300 };
    private CancellationTokenSource? _cts;
    private CompareResult? _result;
    private List<CompareItem> _view = new();

    public MainForm()
    {
        Text = $"{AppInfo.Name} v{AppInfo.Version}";
        Width = 1200;
        Height = 780;
        StartPosition = FormStartPosition.CenterScreen;

        _mode.Items.AddRange(new object[]
        {
            L.T("Superfast: CRC32 di inizio e fine file"),
            L.T("Completa: SHA-256 e CRC32 dell'intero file"),
            L.T("Solo dimensione e data (contenuto non letto)"),
        });
        _mode.SelectedIndex = _settings.Mode switch { CompareMode.Full => 1, CompareMode.Metadata => 2, _ => 0 };
        _folderA.Text = _settings.FolderA ?? "";
        _folderB.Text = _settings.FolderB ?? "";
        _hashAll.Checked = _settings.HashAll;
        _tolerance.Value = (decimal)Math.Clamp(_settings.DateToleranceSeconds, 0, 86400);
        _excludes.Text = string.Join(Environment.NewLine, _settings.Excludes);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(8) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddFolderRow(top, L.T("A — riferimento (es. backup pulito):"), _folderA);
        AddFolderRow(top, L.T("B — da verificare (es. sistema ripristinato):"), _folderB);

        top.Controls.Add(new Label { Text = L.T("Modalità:"), AutoSize = true, Anchor = AnchorStyles.Left });
        var modeRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        modeRow.Controls.Add(_mode);
        modeRow.Controls.Add(new Label { Text = L.T("Tolleranza date (s):"), AutoSize = true, Margin = new Padding(16, 6, 0, 0) });
        modeRow.Controls.Add(_tolerance);
        modeRow.Controls.Add(_hashAll);
        _hashAll.Margin = new Padding(16, 4, 0, 0);
        top.Controls.Add(modeRow);
        top.SetColumnSpan(modeRow, 2);

        top.Controls.Add(new Label { Text = L.T("Esclusioni (una per riga):"), AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top });
        top.Controls.Add(_excludes);
        top.SetColumnSpan(_excludes, 2);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange(new Control[] { _compare, _cancel, _openHtml, _openFolder });
        top.Controls.Add(new Label());
        top.Controls.Add(buttons);
        top.SetColumnSpan(buttons, 2);
        top.Controls.Add(new Label());
        top.Controls.Add(_progress);
        top.SetColumnSpan(_progress, 2);
        top.Controls.Add(new Label());
        top.Controls.Add(_status);
        top.SetColumnSpan(_status, 2);
        top.Controls.Add(new Label { Text = L.T("Esito:"), AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top });
        top.Controls.Add(_summary);
        top.SetColumnSpan(_summary, 2);
        top.Controls.Add(new Label { Text = L.T("Mostra:"), AutoSize = true, Anchor = AnchorStyles.Left });
        top.Controls.Add(_filter);

        foreach (var (title, width) in new[]
        {
            (L.T("Percorso"), 380), (L.T("Esito"), 210), (L.T("Dimensione A"), 95), (L.T("Dimensione B"), 95),
            (L.T("Modificato A"), 140), (L.T("Modificato B"), 140), ("CRC32 A", 80), ("CRC32 B", 80),
            ("SHA-256 A", 160), ("SHA-256 B", 160), (L.T("Note"), 260),
        })
            _list.Columns.Add(title, width);
        _list.RetrieveVirtualItem += (_, e) => e.Item = MakeRow(_view[e.ItemIndex]);
        _list.DoubleClick += (_, _) => RevealSelected();

        Controls.Add(_list);
        Controls.Add(top);
        MainMenuStrip = BuildMenu();
        Controls.Add(MainMenuStrip);

        _compare.Click += async (_, _) => await CompareAsync();
        _cancel.Click += (_, _) => _cts?.Cancel();
        _openHtml.Click += (_, _) => { if (_result?.ReportHtml is { } p) Open(p); };
        _openFolder.Click += (_, _) => { if (Program.Log.LogDirectory is { } d) Open(d); };
        _filter.SelectedIndexChanged += (_, _) => RefreshView();
        _timer.Tick += (_, _) => ShowProgress();
        FillFilter();

        foreach (var m in Program.LanguageMessages) Program.Log.System(LogLevel.Warning, m);
        Program.Log.System(LogLevel.Info, L.F("{0} v{1} avviato.", AppInfo.Name, AppInfo.Version));
        FormClosing += (_, e) =>
        {
            if (_cts is not null) { e.Cancel = true; _cts.Cancel(); return; }
            SaveSettings();
        };
    }

    private void AddFolderRow(TableLayoutPanel t, string label, TextBox box)
    {
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
        t.Controls.Add(box);
        var browse = new Button { Text = L.T("Sfoglia..."), AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = box.Text, UseDescriptionForTitle = true, Description = label };
            if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.SelectedPath;
        };
        t.Controls.Add(browse);
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem(L.T("&File"));
        file.DropDownItems.Add(L.T("Apri cartella dei log"), null, (_, _) => { Directory.CreateDirectory(AppPaths.LogDirectory); Open(AppPaths.LogDirectory); });
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(L.T("&Esci"), null, (_, _) => Close());
        var lang = new ToolStripMenuItem("🌐 " + L.T("&Lingua"));
        foreach (var l in L.Available())
        {
            var item = new ToolStripMenuItem(l.Name) { Checked = l.Code.Equals(L.Code, StringComparison.OrdinalIgnoreCase) };
            item.Click += (_, _) =>
            {
                _settings.Language = l.Code;
                SaveSettings();
                MessageBox.Show(this, L.T("La lingua scelta si applica al prossimo avvio del programma."), AppInfo.Name);
            };
            lang.DropDownItems.Add(item);
        }
        var help = new ToolStripMenuItem(L.T("&Aiuto"));
        help.DropDownItems.Add(L.T("Informazioni"), null, (_, _) => MessageBox.Show(this,
            $"{AppInfo.Name} v{AppInfo.Version}\n" + L.T("Confronto di cartelle per la verifica dopo un ripristino. Legge soltanto: non modifica mai i file.") +
            "\n\n" + L.F("Lingua: {0}", L.Name) + "\n" + L.F("Cartella del programma: {0}", AppPaths.BaseDirectory), AppInfo.Name));
        menu.Items.AddRange(new ToolStripItem[] { file, lang, help });
        return menu;
    }

    private CompareMode SelectedMode => _mode.SelectedIndex switch { 1 => CompareMode.Full, 2 => CompareMode.Metadata, _ => CompareMode.Fast };

    private List<string> ExcludeList => _excludes.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private void SaveSettings()
    {
        _settings.FolderA = _folderA.Text.Trim();
        _settings.FolderB = _folderB.Text.Trim();
        _settings.Mode = SelectedMode;
        _settings.HashAll = _hashAll.Checked;
        _settings.DateToleranceSeconds = (double)_tolerance.Value;
        _settings.Excludes = ExcludeList;
        _settings.Save();
    }

    private async Task CompareAsync()
    {
        string a = _folderA.Text.Trim(), b = _folderB.Text.Trim();
        foreach (var (dir, name) in new[] { (a, "A"), (b, "B") })
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(this, L.F("La cartella {0} non esiste: {1}", name, dir), AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        SaveSettings();
        var options = new CompareOptions
        {
            Mode = SelectedMode, HashAll = _hashAll.Checked, DateTolerance = TimeSpan.FromSeconds((double)_tolerance.Value), Excludes = ExcludeList,
        };
        SetRunning(true);
        _result = null;
        _view = new();
        _list.VirtualListSize = 0;
        _summary.Text = "";
        _cts = new CancellationTokenSource();
        try
        {
            var ct = _cts.Token;
            _result = await Task.Run(() => CompareEngine.RunSession(a, b, options, Program.Log, _prog, ct));
            _summary.Text = _result.Summary.ReplaceLineEndings(Environment.NewLine);
            _summary.BackColor = _result.Verified ? Color.FromArgb(230, 244, 234) : _result.Differences > 0 || _result.Cancelled
                ? Color.FromArgb(253, 236, 234) : Color.FromArgb(255, 248, 225);
            _status.Text = _result.ReportHtml is { } html ? L.F("Report: {0}", html) : L.T("Report non scritti: vedi il log.");
            FillFilter();
        }
        catch (Exception ex)
        {
            Program.Log.System(LogLevel.Error, L.F("Errore imprevisto: {0}", ex));
            _status.Text = L.F("Errore: {0}", ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetRunning(false);
        }
    }

    private void SetRunning(bool running)
    {
        _compare.Enabled = !running;
        _cancel.Enabled = running;
        _openHtml.Enabled = !running && _result?.ReportHtml is not null;
        _openFolder.Enabled = !running && Program.Log.LogDirectory is not null;
        _progress.Value = 0;
        if (running) _timer.Start(); else _timer.Stop();
    }

    private void ShowProgress()
    {
        if (_prog.HashTotal > 0)
        {
            _progress.Value = _prog.BytesTotal > 0 ? (int)Math.Min(1000, _prog.BytesDone * 1000 / _prog.BytesTotal) / 10 : 0;
            _status.Text = L.F("{0}: {1}/{2} file, {3} di {4}", _prog.Phase, Format.Number(_prog.HashDone), Format.Number(_prog.HashTotal),
                Format.Bytes(_prog.BytesDone), Format.Bytes(_prog.BytesTotal));
        }
        else _status.Text = L.F("{0}: {1} file in A, {2} in B", _prog.Phase, Format.Number(_prog.FilesA), Format.Number(_prog.FilesB));
    }

    /// <summary>Voci del filtro: differenze, tutti, poi una per ogni esito presente.</summary>
    private void FillFilter()
    {
        _filter.BeginUpdate();
        _filter.Items.Clear();
        _filter.Items.Add(new FilterItem(L.T("Solo differenze"), i => i.IsDifference));
        _filter.Items.Add(new FilterItem(L.T("Tutti i file"), _ => true));
        if (_result is not null)
            foreach (var o in Enum.GetValues<Outcome>())
            {
                int n = _result.Count(o);
                if (n > 0) _filter.Items.Add(new FilterItem($"{CompareResult.OutcomeLabel(o)} ({Format.Number(n)})", i => i.Outcome == o));
            }
        _filter.EndUpdate();
        _filter.SelectedIndex = 0;
    }

    private sealed record FilterItem(string Text, Func<CompareItem, bool> Match)
    {
        public override string ToString() => Text;
    }

    private void RefreshView()
    {
        var f = (_filter.SelectedItem as FilterItem)?.Match ?? (i => i.IsDifference);
        _view = _result is null ? new() : _result.Items.Where(f).OrderBy(i => i.Outcome).ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
        _list.VirtualListSize = _view.Count;
        _list.Invalidate();
    }

    private static ListViewItem MakeRow(CompareItem i)
    {
        var row = new ListViewItem(i.Path);
        row.SubItems.AddRange(new[]
        {
            CompareResult.OutcomeLabel(i.Outcome),
            i.A is { } a ? Format.Number(a.Size) : "", i.B is { } b ? Format.Number(b.Size) : "",
            ReportWriter.Iso(i.A?.ModifiedUtc), ReportWriter.Iso(i.B?.ModifiedUtc),
            i.HashA?.Crc32 ?? "", i.HashB?.Crc32 ?? "", i.HashA?.Sha256 ?? "", i.HashB?.Sha256 ?? "",
            i.ExcludedBy is { } rule ? L.F("regola: {0}", rule) : i.Note ?? "",
        });
        row.BackColor = i.Outcome switch
        {
            Outcome.ContentDiffers or Outcome.OnlyInB => Color.FromArgb(253, 236, 234),
            Outcome.OnlyInA or Outcome.SizeDiffers or Outcome.Unreadable => Color.FromArgb(255, 243, 224),
            _ => SystemColors.Window,
        };
        return row;
    }

    /// <summary>Doppio clic: mostra il file in Esplora risorse (lato B se esiste, altrimenti A).</summary>
    private void RevealSelected()
    {
        if (_result is null || _list.SelectedIndices.Count == 0) return;
        var i = _view[_list.SelectedIndices[0]];
        string root = i.B is not null ? _result.RootB : _result.RootA;
        string full = Path.Combine(root, i.Path.Replace('/', Path.DirectorySeparatorChar));
        try { Process.Start("explorer.exe", $"/select,\"{full}\""); } catch { /* Esplora risorse non disponibile */ }
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { /* nessun programma associato */ }
    }
}
