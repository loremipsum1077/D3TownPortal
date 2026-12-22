using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace TownPortal;

static class Design
{
    // The palette is shared by the desktop windows. Update existing brushes
    // in place so a display change never rebuilds an open form or pack draft.
    static readonly Dictionary<string, SolidColorBrush> colors = [];
    static bool contrast;
    static Color Tint(string hex) => Color.Parse(!contrast ? hex : hex switch
    {
        Sky or Accent or AccentHover or AccentPressed => "#FFEB70",
        Warning or Danger => "#FFB954",
        Good or Bright or Muted or Faint => "#FFFFFF",
        Line or CardEdge or QuietEdge => "#D7D7D7",
        Chosen or QuietHover => "#493000",
        OnAccent or Night or Rail or Field or Card or Quiet or QuietPressed => "#000000",
        _ => hex
    });

    public static void Contrast(bool enabled)
    {
        contrast = enabled;
        foreach (var (hex, brush) in colors) brush.Color = Tint(hex);
    }

    public static IBrush Ink(string hex)
    {
        if (!colors.TryGetValue(hex, out var brush)) colors[hex] = brush = new SolidColorBrush(Tint(hex));
        return brush;
    }

    // Text: Sky marks what can be clicked, Good and Warning mark a state.
    public const string Bright = "#F2F6FC", Muted = "#A9B7CB", Faint = "#8192AA";
    public const string Sky = "#7CC4FF", Good = "#74DDB0", Warning = "#FFC46B", Danger = "#FF8A7A";
    // Surfaces, from the window up to the chosen item. The edges match their
    // surface and only show in high contrast.
    public const string Night = "#0E1520", Rail = "#131D2B", Field = "#0A1019";
    public const string Card = "#1A2636", CardEdge = "#1A2637", Line = "#2F4159", Chosen = "#1F3B5C";
    // The main action, and every other button.
    public const string Accent = "#3D9BF0", AccentHover = "#5BAEF8", AccentPressed = "#2F86D6", OnAccent = "#06182C";
    public const string Quiet = "#25364C", QuietEdge = "#25364D", QuietHover = "#304763", QuietPressed = "#1D2C3F";

    public static TextBlock Text(string text, double size = 15, string color = Bright, bool bold = false) => new()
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
        Background = Ink(selected ? Chosen : Card), BorderThickness = new Thickness(1),
        BorderBrush = Ink(selected ? Sky : CardEdge), CornerRadius = new CornerRadius(10),
        Padding = new Thickness(18, 14), Child = child
    };

    public static Button Button(string caption, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = caption, Padding = new Thickness(16, 9), FontSize = 14, CornerRadius = new CornerRadius(8),
            Background = Ink(primary ? Accent : Quiet), Foreground = Ink(primary ? OnAccent : Bright),
            BorderBrush = Ink(primary ? Accent : QuietEdge),
            BorderThickness = new Thickness(caption.Length == 0 ? 0 : 1), FontWeight = FontWeight.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        States(button, primary ? AccentHover : QuietHover, primary ? AccentPressed : QuietPressed, primary ? OnAccent : Bright);
        button.Click += (_, _) => action();
        return button;
    }

    // One of a few choices or views side by side. Blue is left for the main action.
    public static Button Choice(string caption, Action action, bool chosen)
    {
        var button = Button(caption, action);
        if (chosen)
        {
            button.Background = Ink(Chosen);
            button.BorderBrush = Ink(Sky);
        }
        return button;
    }

    // A quiet action inside a row, such as Change.
    public static Button Link(string caption, Action action)
    {
        var button = Button(caption, action);
        button.Background = button.BorderBrush = Brushes.Transparent;
        button.Foreground = Ink(Sky);
        button.Padding = new Thickness(10, 7);
        States(button, QuietHover, QuietPressed, Sky);
        return button;
    }

    static void States(Button button, string hover, string pressed, string text)
    {
        button.Resources["ButtonBackgroundPointerOver"] = button.Resources["ButtonBorderBrushPointerOver"] = Ink(hover);
        button.Resources["ButtonBackgroundPressed"] = button.Resources["ButtonBorderBrushPressed"] = Ink(pressed);
        button.Resources["ButtonForegroundPointerOver"] = button.Resources["ButtonForegroundPressed"] = Ink(text);
        button.Resources["ButtonBackgroundDisabled"] = button.Resources["ButtonBorderBrushDisabled"] = Ink(QuietPressed);
        button.Resources["ButtonForegroundDisabled"] = Ink(Faint);
    }

    // One of the pages in the sidebar, or one of the steps of the setup guide.
    public static void Place(TemplatedControl link, bool active)
    {
        link.Background = active ? Ink(Chosen) : Brushes.Transparent;
        link.Foreground = Ink(active ? Bright : Muted);
        link.BorderThickness = default;
        link.Padding = new Thickness(14, 7);
        link.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
    }

    // Shows which of several cards is chosen, like the radio buttons on the Play page.
    public static Control Dot(bool chosen) => new Avalonia.Controls.Shapes.Ellipse
    {
        Width = 20, Height = 20, Stroke = Ink(chosen ? Accent : Muted), StrokeThickness = chosen ? 6 : 1,
        Fill = chosen ? Ink(Bright) : Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
    };

    // The arrow of a control that opens a list.
    public static Control Arrow() => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse("M0,0 L5,5 L10,0"), Stroke = Ink(Muted), StrokeThickness = 1.8, VerticalAlignment = VerticalAlignment.Center
    };

    // The .ico carries bolder drawings for the taskbar and title bar sizes.
    public static WindowIcon PortalIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://D3TownPortal/Assets/Portal.ico"));
        return new(stream);
    }
}
