using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace TownPortal;

public enum StartPage { Home, Sources, Packs, Coverage, Backups, Diagnostics }

public sealed record Preferences(int Zoom = 100, bool HighContrast = false, bool ReduceMotion = false,
    StartPage Start = StartPage.Home, bool RememberSize = false, int Width = 1000, int Height = 728,
    bool Maximized = false, bool MinimizeToTray = false, bool CheckUpdates = false)
{
    public static readonly int[] Sizes = [100, 110, 125, 150, 175, 200];

    internal Preferences Checked()
    {
        if (!Sizes.Contains(Zoom) || !Enum.IsDefined(Start) || Width is < 840 or > 16384 || Height is < 570 or > 16384)
            throw new InvalidDataException("Invalid application preferences.");
        return this;
    }
}

public sealed partial class Setup
{
    public string? PreferenceWarning { get; private set; }
    string PreferencesPath => Path.Combine(Home, "preferences-v1.json");

    public Preferences LoadPreferences()
    {
        try { return File.Exists(PreferencesPath) ? Read<Preferences>(PreferencesPath).Checked() : new(); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            PreferenceWarning = "TownPortal couldn’t read your preferences. Using the default display settings.";
            return new();
        }
    }

    public void SavePreferences(Preferences value)
    {
        Atomic(PreferencesPath, JsonSerializer.Serialize(value.Checked(), Json));
        PreferenceWarning = null;
    }
}

// Keep the content's normal layout and internal scrolling. Only expose an
// outer scrollbar when magnification leaves less than the minimum usable area.
internal sealed class ZoomView : ScrollViewer
{
    readonly LayoutTransformControl transform = new();
    double minWidth, minHeight;
    double scale = 1;

    public ZoomView(double width, double height)
    {
        minWidth = width;
        minHeight = height;
        HorizontalScrollBarVisibility = VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Content = transform;
        SizeChanged += (_, _) => ResizeContent();
    }

    public Control? Page
    {
        get => transform.Child;
        set { transform.Child = value; ResizeContent(); }
    }

    public void Minimum(double width, double height)
    {
        minWidth = width;
        minHeight = height;
        ResizeContent();
    }

    public void Apply(int percent)
    {
        scale = percent / 100d;
        transform.LayoutTransform = new ScaleTransform(scale, scale);
        ResizeContent();
    }

    void ResizeContent()
    {
        if (Page == null) return;
        Page.Width = Math.Max(minWidth, Math.Floor(Bounds.Width / scale));
        Page.Height = Math.Max(minHeight, Math.Floor(Bounds.Height / scale));
    }
}
