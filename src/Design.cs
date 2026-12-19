using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace TownPortal;

static class Design
{
    public static IBrush Ink(string hex) => Brush.Parse(hex);
    // Console UI accents. Dark surfaces and parchment text are launcher-specific.
    public const string Gold = "#C7B377", UiGold = "#CD9D51", Fire = "#FF691E", Amber = "#FFA800";
    public const string Ivory = "#F6E9D1", Muted = "#C6B8A4", Bronze = "#64482F";
    public const string Ash = "#100F0F", Rail = "#0C0A0A", Shadow = "#080606";

    public static LinearGradientBrush Shade(string from, string to, bool across = false) => new()
    {
        StartPoint = RelativePoint.TopLeft,
        EndPoint = new RelativePoint(across ? 1 : 0, across ? 0 : 1, RelativeUnit.Relative),
        GradientStops = new GradientStops { new(Color.Parse(from), 0), new(Color.Parse(to), 1) }
    };

    public static TextBlock Text(string text, double size = 15, string color = Ivory, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = Ink(color), TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    public static StackPanel Stack(double space, params Control[] items)
    {
        var stack = new StackPanel { Spacing = space };
        foreach (var item in items) stack.Children.Add(item);
        return stack;
    }

    public static StackPanel Row(double space, params Control[] items)
    {
        var panel = Stack(space, items);
        panel.Orientation = Orientation.Horizontal;
        return panel;
    }

    public static Grid GridOf(string columns, params Control[] items)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        for (var i = 0; i < items.Length; i++)
        {
            Grid.SetColumn(items[i], i);
            grid.Children.Add(items[i]);
        }
        return grid;
    }

    public static Border Panel(Control child, bool selected = false) => new()
    {
        Background = selected ? Shade("#481710", "#241312", true) : Shade("#241F1C", "#1B1817"),
        BorderThickness = new Thickness(1),
        BorderBrush = Ink(selected ? UiGold : "#513D2E"), CornerRadius = new CornerRadius(4),
        Padding = new Thickness(18, 14), Child = child
    };

    public static Button Button(string caption, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = caption, Padding = new Thickness(17, 10), FontSize = 14, CornerRadius = new CornerRadius(4),
            Background = primary ? Shade("#94291C", "#510E0B") : Shade("#392D25", "#231C18"),
            Foreground = Ink(primary ? Ivory : Gold), BorderBrush = Ink(primary ? UiGold : Bronze),
            BorderThickness = new Thickness(caption.Length == 0 ? 0 : 1), FontWeight = FontWeight.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        button.Resources["ButtonBackgroundPointerOver"] = Ink(primary ? "#AE3723" : "#4B3526");
        button.Resources["ButtonBackgroundPressed"] = Ink(primary ? "#490B08" : "#221915");
        button.Resources["ButtonForegroundPointerOver"] = Ink(Ivory);
        button.Resources["ButtonForegroundPressed"] = Ink(Gold);
        button.Resources["ButtonBorderBrushPointerOver"] = Ink(UiGold);
        button.Resources["ButtonBorderBrushPressed"] = Ink(Fire);
        button.Click += (_, _) => action();
        return button;
    }
}

// Concentric portal, compass points and a mountain silhouette for the navigation rail.
public sealed class PortalArt : Control
{
    public override void Render(DrawingContext ctx)
    {
        var center = new Point(116, 86);
        for (int n = 0; n < 34; n++)
        {
            var r = 83 - 2 * n;
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(7, 215, 47, 9)), null, center, r, r);
        }
        foreach (var r in new[] { 43, 47, 58, 74 })
            ctx.DrawEllipse(null, new Pen(Design.Ink(r == 47 ? Design.Fire : "#773A1A"), 1), center, r, r);
        for (var i = 0; i < 48; i++)
        {
            var angle = Math.PI * i / 24;
            Point At(double r) => new(116 + r * Math.Cos(angle), 86 + r * Math.Sin(angle));
            ctx.DrawLine(new Pen(Design.Ink(i % 6 == 0 ? Design.UiGold : "#A45623")), At(52), At(i % 6 == 0 ? 65 : 55));
        }
        ctx.DrawGeometry(Design.Shade(Design.Ivory, Design.Amber), null, Geometry.Parse("M116 40 L121 80 L146 86 L121 92 L116 132 L111 92 L86 86 L111 80 Z"));
        ctx.DrawGeometry(Design.Ink("#1D100D"), null, Geometry.Parse("M0 112 L33 133 L55 112 L87 148 L111 157 L149 132 L174 101 L185 110 L209 90 L250 117 L250 210 L0 210 Z"));
        ctx.DrawGeometry(Design.Ink(Design.Shadow), null, Geometry.Parse("M0 125 L34 151 L61 139 L109 170 L137 164 L164 143 L190 151 L235 115 L250 210 L0 210 Z"));
    }
}
