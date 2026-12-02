using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BPMusic;

internal enum PlayerTheme
{
    Client,
    Worlds,
    Msi,
    FirstStand
}

internal static class PlayerThemes
{
    private sealed record Palette(string Background, string Surface, string Raised, string Outline,
        string Text, string Muted, string Accent, string AccentInk, string Hero, string Selection);

    private static readonly IReadOnlyDictionary<PlayerTheme, Palette> Palettes = new Dictionary<PlayerTheme, Palette>
    {
        [PlayerTheme.Client] = new("#0A1017", "#101A24", "#152331", "#2B3E4F", "#EAEFF4", "#A9BCCB",
            "#ECC680", "#241A0D", "#101E2A", "#2B2A26"),
        [PlayerTheme.Worlds] = new("#0C1020", "#141B30", "#1C263E", "#353F5C", "#EDF2FF", "#B4C0DB",
            "#BED2FF", "#172139", "#171F39", "#263453"),
        [PlayerTheme.Msi] = new("#160D14", "#231420", "#2C1B29", "#573248", "#FFF0F3", "#D7B5C4",
            "#FF8D82", "#311318", "#281523", "#492634"),
        [PlayerTheme.FirstStand] = new("#09140F", "#101E17", "#1B2A20", "#31483A", "#F0F6EC", "#A9C3AD",
            "#C2EF80", "#1A270E", "#11261C", "#273D2C")
    };

    public static void Apply(ResourceDictionary resources, PlayerTheme theme)
    {
        if (!Palettes.TryGetValue(theme, out var palette))
        {
            theme = PlayerTheme.Client;
            palette = Palettes[theme];
        }

        resources["WindowBrush"] = Brush(palette.Background);
        resources["SurfaceBrush"] = Brush(palette.Surface);
        resources["RaisedBrush"] = Brush(palette.Raised);
        resources["OutlineBrush"] = Brush(palette.Outline);
        resources["TextBrush"] = Brush(palette.Text);
        resources["MutedBrush"] = Brush(palette.Muted);
        resources["AccentBrush"] = Brush(palette.Accent);
        resources["AccentInkBrush"] = Brush(palette.AccentInk);
        resources["SelectionBrush"] = Brush(palette.Selection);
        var hero = new LinearGradientBrush(Parse(palette.Hero), Parse(palette.Background), 16);
        hero.Freeze();
        resources["HeroBrush"] = hero;
        var illustration = new BitmapImage(new Uri($"pack://application:,,,/Assets/{theme}.png"));
        illustration.Freeze();
        resources["HeroArt"] = illustration;
    }

    public static void ApplyCaption(IntPtr handle)
    {
        const int useImmersiveDarkMode = 20;
        int enabled = 1;
        DwmSetWindowAttribute(handle, useImmersiveDarkMode, ref enabled, sizeof(int));
    }

    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

    private static SolidColorBrush Brush(string value)
    {
        var brush = new SolidColorBrush(Parse(value));
        brush.Freeze();
        return brush;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
}
