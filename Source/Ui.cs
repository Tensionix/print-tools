using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using System.Globalization;
namespace Audion.Print;

internal static class Ui
{
    public const string Accent = "#83CFFF", Mint = "#7DE2BE", Soft = "#A3B4C5", White = "#EDF4FA", Amber = "#FFCA73", Panel = "#19212B", Line = "#2D3947", Ground = "#10151C";
    public static IBrush B(string color) => Brush.Parse(color);
    public static TextBlock Txt(string t, double size = 14, string color = White, bool bold = false) => new()
    {
        Text = t,
        FontSize = size,
        Foreground = B(color),
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    public static T Hint<T>(T control, string text) where T : Control { ToolTip.SetTip(control, text); return control; }
    public static StackPanel Stack(double gap, params Control[] items) => List(Orientation.Vertical, gap, items);
    public static StackPanel Row(double gap, params Control[] items) => List(Orientation.Horizontal, gap, items);
    static StackPanel List(Orientation direction, double gap, Control[] items)
    {
        var panel = new StackPanel { Orientation = direction, Spacing = gap };
        foreach (var item in items) panel.Children.Add(item);
        return panel;
    }
    public static Grid Col(string columns, params Control[] children) => Arrange(columns, true, children);
    public static Grid Rows(string rows, params Control[] children) => Arrange(rows, false, children);
    static Grid Arrange(string defs, bool columns, Control[] children)
    {
        var g = new Grid();
        if (columns) g.ColumnDefinitions = new ColumnDefinitions(defs); else g.RowDefinitions = new RowDefinitions(defs);
        for (int i = 0; i < children.Length; i++)
        {
            if (columns) Grid.SetColumn(children[i], i); else Grid.SetRow(children[i], i);
            g.Children.Add(children[i]);
        }
        return g;
    }
    public static Border Card(Control child, string bg = Panel, double pad = 14, double radius = 10, string stroke = Line) => new()
    {
        Background = B(bg),
        BorderBrush = B(stroke),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Padding = new Thickness(pad),
        Child = child
    };
    public static Border Pill(string t, string fg = Mint, string bg = "#153B35")
    {
        var b = Card(Txt(t, 12, fg, true), bg, 0, 18, bg);
        b.Padding = new Thickness(10, 4); b.VerticalAlignment = VerticalAlignment.Center;
        b.HorizontalAlignment = HorizontalAlignment.Left; return b;
    }
    public static Border Rule() => new() { Height = 1, Background = B(Line) };
    public static ScrollViewer Scroll(Control c) => new()
    {
        // Fluent scroll bars expand over the viewport. Reserve their full width even at rest.
        Content = new Border { Padding = new Thickness(0, 0, 18, 0), Child = c },
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    public static Button Btn(string title, Action click, string tip, string icon = "", bool primary = false)
    {
        string fg = primary ? "#102331" : White;
        var b = new Button
        {
            Content = icon == "" ? (Control)Txt(title, 13, fg, true) : Row(9, Icon(icon, fg), Txt(title, 13, fg, true)),
            Background = B(primary ? Accent : "#253240"),
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(13, 9),
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        b.Click += (_, _) => click();
        return Hint(b, tip);
    }
    public static Control Icon(string name, string color = Accent) => new Mark(name, B(color));
    static readonly Lazy<Dictionary<string, string>> Icons = new(() => JsonSerializer.Deserialize<Dictionary<string, string>>(
        Assembly.GetExecutingAssembly().GetManifestResourceStream("icons.json")!)!);
    sealed class Mark : Control
    {
        readonly List<Geometry> shapes = [];
        readonly Pen pen;
        public Mark(string name, IBrush ink)
        {
            Width = Height = 16; VerticalAlignment = VerticalAlignment.Center;
            pen = new Pen(ink, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var svg = XElement.Parse(Icons.Value[name]);
            foreach (var elem in svg.Descendants().Where(e => !e.Ancestors().Any(a => a.Name.LocalName == "mask")))
            {
                double D(string attr) => double.Parse(elem.Attribute(attr)!.Value, CultureInfo.InvariantCulture);
                switch (elem.Name.LocalName)
                {
                    case "path": shapes.Add(Geometry.Parse(elem.Attribute("d")!.Value)); break;
                    case "circle": shapes.Add(new EllipseGeometry(new Rect(D("cx") - D("r"), D("cy") - D("r"), D("r") * 2, D("r") * 2))); break;
                    case "rect": shapes.Add(new RectangleGeometry(new Rect(D("x"), D("y"), D("width"), D("height")))); break;
                }
            }
        }
        public override void Render(DrawingContext c) { foreach (var g in shapes) c.DrawGeometry(null, pen, g); }
    }
}