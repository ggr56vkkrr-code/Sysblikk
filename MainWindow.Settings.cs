using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
namespace Puls;

public partial class MainWindow
{
    static readonly Dictionary<string, string> CardNames = new()
    {
        ["cpu"] = "Prosessor", ["gpu"] = "Skjermkort", ["ram"] = "Minne",
        ["disk"] = "Disk", ["net"] = "Nettverk", ["apps"] = "Krever mest",
    };

    bool _loading;
    double PanelWidth => Panel.IsVisible || RgbPanel.IsVisible ? Panel.Width : 0;

    void InitSettings()
    {
        foreach (var (id, p) in Themes.All)
            ThemeBox.Items.Add(new ComboBoxItem { Content = p?.Label ?? "Følg Windows", Tag = id });
        foreach (var (id, a) in Themes.Accents)
        {
            var b = new RadioButton { Classes = { "swatch" }, GroupName = "accent", Tag = id };
            ToolTip.SetTip(b, a.Label);
            AutomationProperties.SetName(b, a.Label);
            b.IsCheckedChanged += (_, _) => { if (b.IsChecked == true) Change(() => _set.Accent = id); };
            Swatches.Children.Add(b);
        }
        FillSettings();
        Board.PointerWheelChanged += (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) || Board.CardAt(e.GetPosition(Board)) is not { } id) return;
            if (e.Delta.Y != 0) StepCardScale(id, Math.Sign(e.Delta.Y));
            e.Handled = true;
        };
        foreach (var (key, preset) in CardLayout.Presets)
        {
            var b = new Button { Content = preset.Label, FontSize = 12, Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => Change(() => _set.UsePreset(key));
            PresetList.Children.Add(b);
        }
        Board.Changed += cells => Change(() => { _set.Store(cells); _set.AutoLayout = false; });
        SizeChanged += (_, _) => { ScaleFrame(); if (_set.AutoLayout) Board.Cells = CurrentCells(); };
        BarBox.IsCheckedChanged += (_, _) => Change(() => _set.HideBar = BarBox.IsChecked == true);
        LockBox.IsCheckedChanged += (_, _) => Change(() => _set.Locked = LockBox.IsChecked == true);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) e.Handled = Board.Cancel(); };

        ThemeBox.SelectionChanged += (_, _) => Change(() => _set.Theme = (string)((ComboBoxItem)ThemeBox.SelectedItem!).Tag!);
        ScaleSlider.ValueChanged += (_, _) => Change(() => _set.Scale = Math.Round(ScaleSlider.Value, 2));
        RadiusSlider.ValueChanged += (_, _) => Change(() => _set.Radius = RadiusSlider.Value);
        DetailsBox.IsCheckedChanged += (_, _) => Change(() => _set.Details = DetailsBox.IsChecked == true);
        GraphsBox.IsCheckedChanged += (_, _) => Change(() => _set.Graphs = GraphsBox.IsChecked == true);
        UptimeBox.IsCheckedChanged += (_, _) => Change(() => _set.Uptime = UptimeBox.IsChecked == true);
        Pin.IsCheckedChanged += (_, _) => Change(() => _set.Topmost = Pin.IsChecked == true);
        AdminBox.IsCheckedChanged += (_, _) => Change(() => _set.AutoAdmin = AdminBox.IsChecked == true);
        UpdateBox.IsCheckedChanged += (_, _) => Change(() => _set.AutoUpdate = UpdateBox.IsChecked == true);
        Reset.Click += (_, _) => { _set = new Settings(); FillSettings(); Apply(); _set.Save(); };
        OpenSettings.Click += (_, _) => TogglePanel(Panel, !Panel.IsVisible);
        CloseSettings.Click += (_, _) => TogglePanel(Panel, false);
        if (Application.Current!.PlatformSettings is { } ps) ps.ColorValuesChanged += (_, _) => Apply();
    }

    // Vinduet vokser med panelet, så kortene beholder plassen sin mens man ser endringene.
    void TogglePanel(Border panel, bool open)
    {
        double before = PanelWidth;
        Panel.IsVisible = open && panel == Panel;
        RgbPanel.IsVisible = open && panel == RgbPanel;
        if (WindowState == WindowState.Normal && PanelWidth != before) Width = Math.Max(MinWidth, Bounds.Width + PanelWidth - before);
        ApplyRgb(); // utstyret sjekkes bare mens panelet er åpent eller lysene er på
    }

    void Change(Action a)
    {
        if (_loading) return;
        a();
        Apply();
        if (!_set.Save()) Status.Text = "Kunne ikke lagre innstillingene";
    }

    void FillSettings()
    {
        _loading = true;
        ThemeBox.SelectedIndex = Themes.All.Keys.ToList().IndexOf(_set.Theme);
        foreach (RadioButton b in Swatches.Children.Cast<RadioButton>()) b.IsChecked = (string)b.Tag! == _set.Accent;
        ScaleSlider.Value = _set.Scale;
        RadiusSlider.Value = _set.Radius;
        DetailsBox.IsChecked = _set.Details;
        GraphsBox.IsChecked = _set.Graphs;
        UptimeBox.IsChecked = _set.Uptime;
        Pin.IsChecked = _set.Topmost;
        LockBox.IsChecked = _set.Locked;
        BarBox.IsChecked = _set.HideBar;
        AdminBox.IsChecked = _set.AutoAdmin;
        UpdateBox.IsChecked = _set.AutoUpdate;
        FillCardList();
        FillRgb();
        _loading = false;
    }

    readonly Dictionary<string, Button> _sizeButtons = [];
    Dictionary<string, FitBox> Fits => new()
        { ["cpu"] = CpuFit, ["gpu"] = GpuFit, ["ram"] = RamFit, ["disk"] = DiskFit, ["net"] = NetFit, ["apps"] = AppsFit };

    double CardScale(string id) => _set.CardScale.GetValueOrDefault(id, 1);

    void StepCardScale(string id, int steps)
    {
        if (steps > 0 && Fits[id].IsFull && !_set.Hidden.Contains(id))
        {
            Status.Text = $"{CardNames[id]} er full. Gjør boksen større for å få større tekst.";
            return;
        }
        double k = Math.Clamp(Math.Round(CardScale(id) + 0.1 * steps, 1), Settings.MinCardScale, Settings.MaxCardScale);
        Change(() => { if (k == 1) _set.CardScale.Remove(id); else _set.CardScale[id] = k; });
    }

    void FillCardList()
    {
        CardList.Children.Clear();
        foreach (var id in Settings.Cards)
        {
            var show = new CheckBox { Content = CardNames[id], IsChecked = !_set.Hidden.Contains(id) };
            show.IsCheckedChanged += (_, _) => Change(() =>
            {
                var before = _set.Visible;
                _set.Hidden.Remove(id);
                if (show.IsChecked != true) _set.Hidden.Add(id);
                if (!_set.AutoLayout) _set.Store(show.IsChecked == true ? CardLayout.Show(before, id, _set.Cells[id]) : CardLayout.Hide(before, id));
            });
            var size = new Button { Classes = { "icon" }, MinWidth = 52, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
            var smaller = new Button { Classes = { "icon" }, Content = "A−" };
            var larger = new Button { Classes = { "icon" }, Content = "A+" };
            smaller.Click += (_, _) => StepCardScale(id, -1);
            larger.Click += (_, _) => StepCardScale(id, 1);
            size.Click += (_, _) => Change(() => _set.CardScale.Remove(id));
            foreach (var (b, tip) in new[] { (smaller, "Mindre tekst"), (size, "Vanlig tekststørrelse"), (larger, "Større tekst") })
            {
                ToolTip.SetTip(b, tip);
                AutomationProperties.SetName(b, $"{tip}: {CardNames[id]}");
            }
            _sizeButtons[id] = size;
            var row = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), Children = { show, smaller, size, larger } };
            for (int i = 0; i < row.Children.Count; i++) Grid.SetColumn(row.Children[i], i);
            CardList.Children.Add(row);
        }
    }

    Dictionary<string, Cell> CurrentCells()
    {
        double w = Bounds.Width > 0 ? Bounds.Width - PanelWidth : _set.Width, h = Bounds.Height > 0 ? Bounds.Height : _set.Height;
        return _set.AutoLayout ? CardLayout.Preset(w < 560 && h > w ? "column" : "standard", _set.Hidden) : _set.Visible;
    }

    /// <summary>Marger, hjørner og bunnlinja vokser med vinduet, så de ikke blir bittesmå på en stor skjerm.</summary>
    void ScaleFrame()
    {
        double w = Bounds.Width > 0 ? Bounds.Width - PanelWidth : _set.Width, h = Bounds.Height > 0 ? Bounds.Height : _set.Height;
        double k = Math.Round(Math.Clamp(Math.Min(w / 1100, h / 680), 1, 3), 1);
        Board.Gap = 12 * k;
        Main.Margin = new Thickness(16 * k, 16 * k, 16 * k, 8 * k);
        Main.RowSpacing = 8 * k;
        Application.Current!.Resources["CardPadding"] = new Thickness(16 * k, 14 * k);
        Application.Current!.Resources["Radius"] = new CornerRadius(_set.Radius * k);
        Status.FontSize = 12 * k;
        foreach (var b in new[] { OpenSettings, OpenRgb, UpdateButton }) (b.FontSize, b.Padding) = (12 * k, new Thickness(8 * k, 4 * k));
    }

    void Apply()
    {
        bool systemDark = Application.Current!.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
        var p = Themes.Resolve(_set.Theme, systemDark);
        RequestedThemeVariant = p.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var accents = Themes.Accents[_set.Accent];
        var accent = Color.Parse(p.Dark ? accents.Dark : accents.Light);
        void Set(string key, Color c, double opacity = 1) => Application.Current!.Resources[key] = new SolidColorBrush(c, opacity);
        Set("Plane", Color.Parse(p.Plane)); Set("Card", Color.Parse(p.Card)); Set("Line", Color.Parse(p.Line));
        Set("Ink", Color.Parse(p.Ink)); Set("Ink2", Color.Parse(p.Ink2));
        Set("Accent", accent); Set("Track", accent, 0.2);
        ScaleFrame();
        // Fluent-kontrollene (avkryssing, glidere) skal følge samme farge.
        foreach (var k in new[] { "SystemAccentColor", "SystemAccentColorDark1", "SystemAccentColorLight1" })
            Application.Current!.Resources[k] = accent;
        foreach (RadioButton b in Swatches.Children.Cast<RadioButton>())
        {
            var a = Themes.Accents[(string)b.Tag!];
            b.Background = new SolidColorBrush(Color.Parse(p.Dark ? a.Dark : a.Light));
        }

        Application.Current!.Resources["TextScale"] = _set.Scale;
        Board.Outline = new SolidColorBrush(accent);
        Board.Locked = _set.Locked;
        Topmost = _set.Topmost;
        ShowBar(!_set.HideBar);
        Body.Margin = new Thickness(0, _set.HideBar ? 0 : TopBar.Height, 0, 0);
        CpuLine.IsVisible = GpuLine.IsVisible = _set.Graphs;
        ShapeCards();
        foreach (var (id, fit) in Fits)
        {
            fit.CardScale = CardScale(id);
            _sizeButtons[id].Content = $"{CardScale(id) * 100:0} %";
        }
        ApplyRgb();
        _wantApps = !_set.Hidden.Contains("apps");
        Board.Cells = CurrentCells();
        if (_last is { } s) { ShowDetails(CpuDetails, s.Cpu); ShowDetails(GpuDetails, s.Gpu); }
    }

}
