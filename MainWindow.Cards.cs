using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
namespace Puls;

/// <summary>Oppsettene inne i kortene. Hvert kort har ett for lave, ett for vanlige og ett for høye bokser, og <see cref="FitBox"/> velger.</summary>
public partial class MainWindow
{
    enum AppsShape { Rows, Stacked, Columns }
    AppsShape _appsShape;
    bool? _shapedWithGraphs;

    void ShapeCards()
    {
        if (_shapedWithGraphs == _set.Graphs) return; // grafene er det eneste valget som endrer hva kortene trenger av plass
        bool first = _shapedWithGraphs is null;
        _shapedWithGraphs = _set.Graphs;
        CpuFit.Fill = GpuFit.Fill = _set.Graphs ? 0.85 : 0.88;
        CpuFit.Shapes = ChipShapes(CpuHead, CpuLoadBox, CpuTempBox, CpuDetails, CpuLine);
        GpuFit.Shapes = ChipShapes(GpuHead, GpuLoadBox, GpuTempBox, GpuDetails, GpuLine);
        CpuFit.Compact = CompactChip(CpuHead, CpuLoadBox, CpuTempBox, CpuDetails, CpuLine);
        GpuFit.Compact = CompactChip(GpuHead, GpuLoadBox, GpuTempBox, GpuDetails, GpuLine);
        if (!first) return;
        RamFit.Compact = CompactBar(RamLabel, RamBox, RamBar, RamSub);
        DiskFit.Compact = CompactBar(DiskLabel, DiskBox, DiskBar, DiskSub);
        NetFit.Compact = [new(120, 90, () =>
        {
            Define((Grid)NetLabel.Parent!, "Auto,Auto,*,Auto,Auto", "*");
            Hide(NetLabel);
            At(DownLabel, 0, 0); At(DownBox, 1, 0, size: 20, autoRow: true);
            At(UpLabel, 3, 0); At(UpBox, 4, 0, size: 20, autoRow: true);
        })];
        AppsFit.Compact = [new(100, 80, () => { _appsShape = AppsShape.Rows; PlaceApps(); })]; // lange navn kuttes
        RamFit.Shapes = BarShapes(RamLabel, RamBox, RamBar, RamSub);
        DiskFit.Shapes = BarShapes(DiskLabel, DiskBox, DiskBar, DiskSub);
        NetFit.Shapes = NetShapes();
        AppsFit.Shapes =
        [
            new(150, 94, () => { _appsShape = AppsShape.Rows; PlaceApps(); }),
            new(96, 150, () => { _appsShape = AppsShape.Stacked; PlaceApps(); }),
            new(290, 58, () => { _appsShape = AppsShape.Columns; PlaceApps(); }),
        ];
    }

    CardShape[] ChipShapes(StackPanel head, GrowBox load, StackPanel temp, TextBlock details, Sparkline line)
    {
        var grid = (Grid)head.Parent!;
        void Temp(HorizontalAlignment h) { foreach (var c in temp.Children) c.HorizontalAlignment = h; Unhide(head.Children[1]); }
        // Uten graf får tallene plassen den ville hatt.
        return _set.Graphs
            ?
            [
                new(260, 190, () =>
                {
                    Define(grid, "Auto,Auto,Auto,*", "*,Auto");
                    At(head, 0, 0, cols: 2);
                    At(load, 1, 0, size: 46, margin: new(0, 10, 0, 8));
                    At(temp, 1, 1); Temp(HorizontalAlignment.Right);
                    At(details, 2, 0, cols: 2, margin: new(0, 0, 0, 8));
                    At(line, 3, 0, cols: 2);
                }),
                new(150, 305, () =>
                {
                    Define(grid, "Auto,Auto,Auto,Auto,*", "*");
                    At(head, 0, 0);
                    At(load, 1, 0, size: 46, margin: new(0, 8, 0, 4));
                    At(temp, 2, 0, HorizontalAlignment.Left, margin: new(0, 0, 0, 8)); Temp(HorizontalAlignment.Left);
                    At(details, 3, 0, margin: new(0, 0, 0, 8));
                    At(line, 4, 0);
                }),
                new(440, 140, () =>
                {
                    Define(grid, "Auto,*,Auto", "230,24,*");
                    At(head, 0, 0);
                    At(load, 1, 0, size: 46, margin: new(0, 0, 95, 0)); // plass til temperaturen
                    At(temp, 1, 0, HorizontalAlignment.Right); Temp(HorizontalAlignment.Right);
                    At(details, 2, 0);
                    At(line, 0, 2, rows: 3);
                }),
            ]
            :
            [
                new(260, 142, () =>
                {
                    Define(grid, "Auto,*,Auto", "*,Auto");
                    At(head, 0, 0, cols: 2);
                    At(load, 1, 0, size: 56);
                    At(temp, 1, 1); Temp(HorizontalAlignment.Right);
                    At(details, 2, 0, cols: 2);
                }),
                new(150, 235, () =>
                {
                    Define(grid, "Auto,*,*,Auto", "*");
                    At(head, 0, 0);
                    At(load, 1, 0, size: 50);
                    At(temp, 2, 0, HorizontalAlignment.Left); Temp(HorizontalAlignment.Left);
                    At(details, 3, 0);
                }),
            ];
    }

    /// <summary>Uten modellnavn og detaljlinje.</summary>
    CardShape[] CompactChip(StackPanel head, GrowBox load, StackPanel temp, TextBlock details, Sparkline line)
    {
        var grid = (Grid)head.Parent!;
        double graph = _set.Graphs ? 44 : 0;
        string last = _set.Graphs ? ",*" : "";
        void Temp(HorizontalAlignment h) { foreach (var c in temp.Children) c.HorizontalAlignment = h; }
        void Common()
        {
            Hide(details);
            At(head, 0, 0, cols: grid.ColumnDefinitions.Count);
            Hide(head.Children[1]);
        }
        return
        [
            new(236, 84 + graph, () =>
            {
                Define(grid, _set.Graphs ? "Auto,Auto,*" : "Auto,*", "*,Auto");
                Common();
                At(load, 1, 0, size: 46);
                At(temp, 1, 1); Temp(HorizontalAlignment.Right);
                if (_set.Graphs) At(line, 2, 0, cols: 2);
            }),
            new(138, 132 + graph, () =>
            {
                Define(grid, "Auto,*,Auto" + last, "*");
                if (_set.Graphs) grid.RowDefinitions[1].Height = GridLength.Auto;
                Common();
                At(load, 1, 0, size: 46);
                At(temp, 2, 0, HorizontalAlignment.Left); Temp(HorizontalAlignment.Left);
                if (_set.Graphs) At(line, 3, 0);
            }),
        ];
    }

    /// <summary>Uten linja under måleren.</summary>
    static CardShape[] CompactBar(TextBlock label, GrowBox value, Meter bar, TextBlock sub) =>
    [
        new(80, 62, () =>
        {
            Define((Grid)label.Parent!, "Auto,*,Auto", "*");
            Hide(sub);
            At(label, 0, 0);
            At(value, 1, 0, size: 26);
            At(bar, 2, 0);
        }),
    ];

    static CardShape[] BarShapes(TextBlock label, GrowBox value, Meter bar, TextBlock sub)
    {
        var grid = (Grid)label.Parent!;
        return
        [
            new(150, 94, () =>
            {
                Define(grid, "Auto,*,Auto,Auto", "*");
                At(label, 0, 0);
                At(value, 1, 0, size: 26);
                At(bar, 2, 0, margin: new(0, 0, 0, 8));
                At(sub, 3, 0);
            }),
            new(128, 130, () =>
            {
                Define(grid, "Auto,*,Auto,Auto", "*");
                At(label, 0, 0);
                At(value, 1, 0, size: 44);
                At(bar, 2, 0, margin: new(0, 0, 0, 8));
                At(sub, 3, 0);
            }),
            new(240, 52, () =>
            {
                Define(grid, "Auto,*,Auto", "*,Auto");
                At(label, 0, 0);
                At(sub, 1, 0);
                At(value, 0, 1, rows: 2, size: 28, margin: new(12, 0, 0, 0));
                At(bar, 2, 0, cols: 2, margin: new(0, 6, 0, 0));
            }),
        ];
    }

    CardShape[] NetShapes()
    {
        var grid = (Grid)NetLabel.Parent!;
        return
        [
            new(155, 82, () =>
            {
                Define(grid, "Auto,*,*", "Auto,*");
                At(NetLabel, 0, 0, cols: 2);
                At(DownLabel, 1, 0); At(DownBox, 1, 1, HorizontalAlignment.Right, size: 20, margin: new(8, 0, 0, 0));
                At(UpLabel, 2, 0); At(UpBox, 2, 1, HorizontalAlignment.Right, size: 20, margin: new(8, 0, 0, 0));
            }),
            new(122, 144, () =>
            {
                Define(grid, "Auto,2*,Auto,Auto,2*,Auto,Auto,*", "*");
                At(NetLabel, 0, 0);
                At(DownLabel, 2, 0); At(DownBox, 3, 0, size: 21, autoRow: true);
                At(UpLabel, 5, 0); At(UpBox, 6, 0, size: 21, autoRow: true);
            }),
            new(320, 48, () =>
            {
                Define(grid, "Auto,*", "Auto,*,Auto,*");
                At(NetLabel, 0, 0, cols: 4);
                At(DownLabel, 1, 0); At(DownBox, 1, 1, size: 20, margin: new(8, 0, 8, 0));
                At(UpLabel, 1, 2); At(UpBox, 1, 3, size: 20, margin: new(8, 0, 0, 0));
            }),
        ];
    }

    /// <summary>Navn og prosent ligger annenhver gang i AppsGrid.</summary>
    void PlaceApps()
    {
        Define(AppsGrid, _appsShape switch
        {
            AppsShape.Rows => "*,*,*",
            AppsShape.Stacked => "2*,Auto,Auto,2*,Auto,Auto,2*,Auto,Auto,*",
            _ => "Auto,Auto",
        }, _appsShape switch { AppsShape.Rows => "*,Auto", AppsShape.Stacked => "*", _ => "*,*,*" });
        AppsGrid.VerticalAlignment = _appsShape == AppsShape.Columns ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        (AppsGrid.Parent as Grid)?.InvalidateMeasure(); // rutenettet ligger inni et annet, som ellers kan beholde det gamle målet
        for (int i = 0; i < AppsGrid.Children.Count; i++)
        {
            int app = i / 2, part = i % 2;
            var (row, col) = _appsShape switch
            {
                AppsShape.Rows => (app, part),
                AppsShape.Stacked => (app * 3 + part + 1, 0),
                _ => (part, app),
            };
            At(AppsGrid.Children[i], row, col,
                part == 1 && _appsShape == AppsShape.Rows ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                size: part == 0 ? 12 : _appsShape == AppsShape.Stacked ? 18 : 13);
        }
    }

    static void Define(Grid g, string rows, string cols)
    {
        (g.RowDefinitions, g.ColumnDefinitions) = (new RowDefinitions(rows), new ColumnDefinitions(cols));
        // Grid husker hvilke celler barna ligger i til et av dem bytter rad, og krasjer hvis radene er blitt færre i mellomtiden.
        // Flytt derfor alltid ett barn. At() setter den riktige raden etterpå.
        if (g.Children.Count > 0) Grid.SetRow(g.Children[0], Grid.GetRow(g.Children[0]) + 1);
    }

    // IsVisible er opptatt: den følger det sensorene har å vise og det brukeren har slått av.
    static void Hide(Control c)
    {
        Grid.SetRow(c, 0); Grid.SetColumn(c, 0); Grid.SetRowSpan(c, 1);
        (c.Margin, c.MaxHeight, c.Opacity, c.IsHitTestVisible) = (default, 0, 0, false);
    }

    static void Unhide(Control c) => (c.MaxHeight, c.Opacity, c.IsHitTestVisible) = (double.PositiveInfinity, 1, true);

    static void At(Control c, int row, int col, HorizontalAlignment h = HorizontalAlignment.Stretch,
        int rows = 1, int cols = 1, Thickness margin = default, double? size = null, bool autoRow = false)
    {
        Grid.SetRow(c, row); Grid.SetColumn(c, col); Grid.SetRowSpan(c, rows); Grid.SetColumnSpan(c, cols);
        c.HorizontalAlignment = h;
        c.VerticalAlignment = c is Sparkline ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        c.Margin = margin;
        Unhide(c);
        if (c is GrowBox g)
        {
            (g.AlignRight, g.GrowInAutoRow) = (h == HorizontalAlignment.Right, autoRow);
            c.HorizontalAlignment = HorizontalAlignment.Stretch;
            c.VerticalAlignment = VerticalAlignment.Stretch;
            g.InvalidateMeasure();
            c = g.Child!;
        }
        if (size is { } s && c is TextBlock t) t.FontSize = s;
    }
}
