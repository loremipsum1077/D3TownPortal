using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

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

    static readonly Lazy<Bitmap> Portal = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://D3TownPortal/Assets/GothicPortal.png"));
        return Bitmap.DecodeToWidth(stream, 512, BitmapInterpolationMode.HighQuality);
    });

    public static Border PortalArt()
    {
        var image = new Image
        {
            Source = Portal.Value, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Bottom,
            MaxHeight = 232, IsHitTestVisible = false,
            OpacityMask = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(Colors.Transparent, 0), new(Colors.Black, 0.16),
                    new(Colors.Black, 0.83), new(Colors.Transparent, 1)
                }
            }
        };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        // At short window heights the illustration narrows inside the rail.
        return new Border
        {
            Child = image, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            OpacityMask = new LinearGradientBrush
            {
                StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(Colors.Transparent, 0), new(Colors.Black, 0.14),
                    new(Colors.Black, 0.86), new(Colors.Transparent, 1)
                }
            }
        };
    }
}
