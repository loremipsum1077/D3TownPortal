using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace TownPortal;

static class Design
{
    public static IBrush Ink(string hex) => Brush.Parse(hex);
    public const string Gold = "#F2C886", Mint = "#75DFCF", Muted = "#AEBCCB", White = "#F4F6FA";
    public static TextBlock Text(string text, double size = 15, string color = White, bool bold = false) => new()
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
        Background = Ink(selected ? "#153939" : "#192431"), BorderThickness = new Thickness(1),
        BorderBrush = Ink(selected ? "#5CCBB9" : "#304050"), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(18, 14), Child = child
    };

    public static Button Button(string caption, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = caption, Padding = new Thickness(17, 10), FontSize = 14, CornerRadius = new CornerRadius(7),
            Background = Ink(primary ? Mint : "#253446"), Foreground = Ink(primary ? "#0B2326" : White),
            BorderThickness = new Thickness(0), FontWeight = FontWeight.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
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
            ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(6, 31, 179, 170)), null, center, r, r);
        }
        foreach (var r in new[] { 43, 47, 58, 74 })
            ctx.DrawEllipse(null, new Pen(Design.Ink(r == 47 ? "#68D7CA" : "#29575E"), 1), center, r, r);
        for (var i = 0; i < 48; i++)
        {
            var angle = Math.PI * i / 24;
            Point At(double r) => new(116 + r * Math.Cos(angle), 86 + r * Math.Sin(angle));
            ctx.DrawLine(new Pen(Design.Ink(i % 6 == 0 ? Design.Gold : "#397172")), At(52), At(i % 6 == 0 ? 65 : 55));
        }
        ctx.DrawGeometry(Design.Ink(Design.Gold), null, Geometry.Parse("M116 40 L121 80 L146 86 L121 92 L116 132 L111 92 L86 86 L111 80 Z"));
        ctx.DrawGeometry(Design.Ink("#0D1D2A"), null, Geometry.Parse("M0 112 L33 133 L55 112 L87 148 L111 157 L149 132 L174 101 L185 110 L209 90 L250 117 L250 210 L0 210 Z"));
        ctx.DrawGeometry(Design.Ink("#09131F"), null, Geometry.Parse("M0 125 L34 151 L61 139 L109 170 L137 164 L164 143 L190 151 L235 115 L250 210 L0 210 Z"));
    }
}
