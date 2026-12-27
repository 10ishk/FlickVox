using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Application = System.Windows.Application;
using SystemColors = System.Windows.SystemColors;

namespace FlickVox.Infrastructure;

public static class ThemeManager
{
    public const string DefaultPalette = "Afterglow";
    public const string DefaultMode = "System";

    public static readonly string[] Palettes =
    ["Afterglow", "Plum Lime", "Forest Apricot", "Graphite Coral", "Berry Mint", "Ink and Paper"];

    public static readonly string[] Modes = ["System", "Light", "Dark"];

    static readonly Dictionary<string, string> PalettePrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Afterglow"] = "Afterglow",
        ["Plum Lime"] = "PlumLime",
        ["PlumLime"] = "PlumLime",
        ["Forest Apricot"] = "ForestApricot",
        ["ForestApricot"] = "ForestApricot",
        ["Graphite Coral"] = "GraphiteCoral",
        ["GraphiteCoral"] = "GraphiteCoral",
        ["Berry Mint"] = "BerryMint",
        ["BerryMint"] = "BerryMint",
        ["Ink and Paper"] = "InkAndPaper",
        ["InkAndPaper"] = "InkAndPaper"
    };

    static readonly Dictionary<string, string> CanonicalPaletteNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Afterglow"] = "Afterglow",
        ["Plum Lime"] = "Plum Lime",
        ["PlumLime"] = "Plum Lime",
        ["Forest Apricot"] = "Forest Apricot",
        ["ForestApricot"] = "Forest Apricot",
        ["Graphite Coral"] = "Graphite Coral",
        ["GraphiteCoral"] = "Graphite Coral",
        ["Berry Mint"] = "Berry Mint",
        ["BerryMint"] = "Berry Mint",
        ["Ink and Paper"] = "Ink and Paper",
        ["InkAndPaper"] = "Ink and Paper"
    };

    static bool _initialized;

    public static string Palette { get; private set; } = DefaultPalette;
    public static string Mode { get; private set; } = DefaultMode;
    public static bool IsDark { get; private set; } = true;
    public static bool IsHighContrast { get; private set; }
    public static string ActiveTheme { get; private set; } = "Afterglow (Dark)";

    public sealed record PalettePreview(
        string Name, Color Bg, Color Card, Color Raised, Color Ink, Color Muted, Color Line,
        Color Me, Color MeEnd, Color MeTrack, Color Call, Color CallEnd, Color CallTrack);

    public sealed record ContrastFinding(string Dictionary, string Pair, double Ratio, double Required);

    public static string NormalizePalette(string? value)
    {
        if (value is not null && CanonicalPaletteNames.TryGetValue(value.Trim(), out var canonical))
            return canonical;
        return DefaultPalette;
    }

    public static string NormalizeMode(string? value) => value?.Trim() switch
    {
        var s when string.Equals(s, "Light", StringComparison.OrdinalIgnoreCase) => "Light",
        var s when string.Equals(s, "Dark", StringComparison.OrdinalIgnoreCase) => "Dark",
        _ => DefaultMode
    };

    public static void Initialize(string palette, string mode = DefaultMode)
    {
        Palette = NormalizePalette(palette);
        Mode = NormalizeMode(mode);
        Apply();
        if (_initialized) return;
        _initialized = true;
        SystemEvents.UserPreferenceChanged += (_, _) =>
            Application.Current?.Dispatcher.BeginInvoke(Apply);
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                Application.Current?.Dispatcher.BeginInvoke(Apply);
        };
    }

    public static void SetTheme(string palette, string mode)
    {
        Palette = NormalizePalette(palette);
        Mode = NormalizeMode(mode);
        Apply();
    }

    public static void SetPreference(string paletteOrLegacy) => SetTheme(paletteOrLegacy, Mode);

    public static PalettePreview Preview(string palette, bool? darkOverride = null)
    {
        var normalized = NormalizePalette(palette);
        var dark = darkOverride ?? ResolveDark(Mode);
        var dict = LoadPaletteDictionary(normalized, dark);
        return new PalettePreview(
            normalized,
            (Color)dict["Color.Bg"],
            (Color)dict["Color.Card"],
            (Color)dict["Color.Raised"],
            (Color)dict["Color.Ink"],
            (Color)dict["Color.Muted"],
            (Color)dict["Color.Line"],
            (Color)dict["Color.Me"],
            (Color)dict["Color.MeEnd"],
            (Color)dict["Color.MeTrack"],
            (Color)dict["Color.Call"],
            (Color)dict["Color.CallEnd"],
            (Color)dict["Color.CallTrack"]);
    }

    static bool ResolveDark(string mode) => mode switch
    {
        "Light" => false,
        "Dark" => true,
        _ => !SystemUsesLightTheme()
    };

    static ResourceDictionary LoadPaletteDictionary(string palette, bool dark)
    {
        var prefix = PalettePrefixes[NormalizePalette(palette)];
        var suffix = dark ? "Dark" : "Light";
        return new ResourceDictionary { Source = new Uri($"pack://application:,,,/FlickVox;component/Themes/{prefix}{suffix}.xaml", UriKind.Absolute) };
    }

    static void Apply()
    {
        if (Application.Current is null) return;
        IsHighContrast = SystemParameters.HighContrast;
        IsDark = IsHighContrast ? Contrast(Colors.White, SystemColors.WindowColor) >= Contrast(Colors.Black, SystemColors.WindowColor) : ResolveDark(Mode);

        ResourceDictionary primary;
        ResourceDictionary semantic;
        if (IsHighContrast)
        {
            ActiveTheme = "High Contrast";
            primary = new ResourceDictionary { Source = new Uri("pack://application:,,,/FlickVox;component/Themes/HighContrast.xaml", UriKind.Absolute) };
            semantic = BuildHighContrastSemantic();
        }
        else
        {
            ActiveTheme = $"{Palette} ({(IsDark ? "Dark" : "Light")})";
            primary = LoadPaletteDictionary(Palette, IsDark);
            semantic = BuildSemantic(primary, IsDark);
        }

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (dictionaries.Count >= 2)
        {
            dictionaries[0] = primary;
            dictionaries[1] = semantic;
        }
        foreach (Window window in Application.Current.Windows)
            WindowBackdrop.Apply(window, IsDark);
    }

    static ResourceDictionary BuildHighContrastSemantic()
    {
        var bg = SystemColors.WindowColor;
        var card = SystemColors.WindowColor;
        var raised = SystemColors.ControlColor;
        var ink = SystemColors.WindowTextColor;
        var line = SystemColors.ControlTextColor;
        var highlight = SystemColors.HighlightColor;
        var highlightText = SystemColors.HighlightTextColor;
        var darkWindow = Contrast(Colors.White, bg) >= Contrast(Colors.Black, bg);
        var error = EnsureContrast(darkWindow ? Color.FromRgb(0xFF, 0x8A, 0x80) : Color.FromRgb(0xB3, 0x26, 0x1E), bg, 4.5);

        var r = new ResourceDictionary();
        void AddBrush(string key, Color color) => r[key] = new SolidColorBrush(color);

        r["Theme.IsDark"] = darkWindow;
        r["Theme.IsHighContrast"] = true;
        r["Live.BorderThickness"] = new Thickness(3);
        r["LiveCall.BorderThickness"] = new Thickness(3);

        r["Color.Bg"] = bg; r["Color.Card"] = card; r["Color.Raised"] = raised;
        r["Color.Ink"] = ink; r["Color.Muted"] = ink; r["Color.Line"] = line;
        r["Color.Error"] = error; r["Color.Focus"] = highlight;
        r["Color.Me"] = highlight; r["Color.MeEnd"] = highlight; r["Color.MeTrack"] = bg; r["Color.MeText"] = highlightText;
        r["Color.Call"] = highlight; r["Color.CallEnd"] = highlight; r["Color.CallTrack"] = bg; r["Color.CallText"] = highlightText;

        AddBrush("Brush.Bg", bg); AddBrush("Brush.Card", card); AddBrush("Brush.Raised", raised);
        AddBrush("Brush.Ink", ink); AddBrush("Brush.Muted", ink); AddBrush("Brush.Line", line);
        AddBrush("Brush.Error", error); AddBrush("Brush.Focus", highlight);
        AddBrush("Brush.Me", highlight); AddBrush("Brush.MeFill", highlight); AddBrush("Brush.MeTrack", bg); AddBrush("Brush.MeText", highlightText);
        AddBrush("Brush.Call", highlight); AddBrush("Brush.CallFill", highlight); AddBrush("Brush.CallTrack", bg); AddBrush("Brush.CallText", highlightText);
        AddBrush("Brush.LiveCallOutline", line);

        AddBrush("Brush.RaisedHover", Blend(raised, highlight, 0.25));
        AddBrush("Brush.MeHover", highlight);
        AddBrush("Brush.MePressed", highlight);
        AddBrush("Brush.CallHover", highlight);
        AddBrush("Brush.CallPressed", highlight);
        AddBrush("Brush.OnMeStopBg", bg);
        AddBrush("Brush.OnMeStopFg", ink);
        AddBrush("Brush.OnCallStopBg", bg);
        AddBrush("Brush.OnCallStopFg", ink);
        r["Brush.Selection"] = new SolidColorBrush(highlight);

        AddCompatibilityAliases(r, bg, card, raised, ink, ink, line, highlight, highlight, highlightText, error, raised, highlight, highlight);
        return r;
    }

    static ResourceDictionary BuildSemantic(ResourceDictionary palette, bool dark)
    {
        var bg = (Color)palette["Color.Bg"];
        var card = (Color)palette["Color.Card"];
        var raised = (Color)palette["Color.Raised"];
        var ink = (Color)palette["Color.Ink"];
        var muted = (Color)palette["Color.Muted"];
        var line = (Color)palette["Color.Line"];
        var error = (Color)palette["Color.Error"];
        var focus = (Color)palette["Color.Focus"];
        var me = (Color)palette["Color.Me"];
        var call = (Color)palette["Color.Call"];
        var meText = (Color)palette["Color.MeText"];
        var callText = (Color)palette["Color.CallText"];

        var r = new ResourceDictionary();
        void AddBrush(string key, Color color) => r[key] = new SolidColorBrush(color);

        var raisedHover = Blend(raised, ink, dark ? 0.10 : 0.06);
        var meHover = Blend(me, dark ? Colors.White : Colors.Black, 0.10);
        var mePressed = Blend(me, dark ? Colors.White : Colors.Black, 0.20);
        var callHover = Blend(call, callText, 0.08);
        var callPressed = Blend(call, callText, 0.16);
        var accentText = EnsureContrast(me, card, 4.5);

        AddBrush("Brush.RaisedHover", raisedHover);
        AddBrush("Brush.MeHover", meHover);
        AddBrush("Brush.MePressed", mePressed);
        AddBrush("Brush.CallHover", callHover);
        AddBrush("Brush.CallPressed", callPressed);
        AddBrush("Brush.OnMeStopBg", Colors.White);
        AddBrush("Brush.OnMeStopFg", callText);
        AddBrush("Brush.OnCallStopBg", callText);
        AddBrush("Brush.OnCallStopFg", Colors.White);
        r["Brush.Selection"] = new SolidColorBrush(Color.FromArgb(95, me.R, me.G, me.B));

        AddCompatibilityAliases(r, bg, card, raised, ink, muted, line, me, accentText, meText, error, raisedHover, meHover, mePressed);
        return r;
    }

    static void AddCompatibilityAliases(
        ResourceDictionary r, Color bg, Color card, Color raised, Color ink, Color muted, Color line,
        Color me, Color accentText, Color meText, Color error, Color hover, Color meHover, Color mePressed)
    {
        void Add(string key, Color color) => r[key] = new SolidColorBrush(color);
        Add("Brush.Canvas", bg);
        Add("Brush.Surface", card);
        Add("Brush.SurfaceRaised", raised);
        Add("Brush.SurfaceHover", hover);
        Add("Brush.Text", ink);
        Add("Brush.TextSecondary", muted);
        Add("Brush.TextTertiary", muted);
        Add("Brush.StrokeControl", line);
        Add("Brush.StrokeSubtle", line);
        Add("Brush.Accent", me);
        Add("Brush.AccentHover", meHover);
        Add("Brush.AccentPressed", mePressed);
        Add("Brush.AccentText", accentText);
        Add("Brush.PrimaryAction", me);
        Add("Brush.OnPrimary", meText);
        Add("Brush.Signal", me);
        Add("Brush.SignalBorder", me);
        Add("Brush.Danger", error);
        Add("Brush.Warning", error);
        r["Brush.AccentSubtle"] = new SolidColorBrush(Color.FromArgb(42, me.R, me.G, me.B));
        r["Brush.SignalSubtle"] = r["Brush.AccentSubtle"];
    }

    public static IReadOnlyList<ContrastFinding> AuditContrast()
    {
        var findings = new List<ContrastFinding>();
        foreach (var palette in Palettes)
        {
            foreach (var dark in new[] { false, true })
            {
                var label = $"{palette} ({(dark ? "Dark" : "Light")})";
                var d = LoadPaletteDictionary(palette, dark);
                var bg = (Color)d["Color.Bg"];
                var card = (Color)d["Color.Card"];
                var raised = (Color)d["Color.Raised"];
                var ink = (Color)d["Color.Ink"];
                var muted = (Color)d["Color.Muted"];
                var line = (Color)d["Color.Line"];
                var error = (Color)d["Color.Error"];
                var focus = (Color)d["Color.Focus"];
                var me = (Color)d["Color.Me"];
                var meEnd = (Color)d["Color.MeEnd"];
                var meTrack = (Color)d["Color.MeTrack"];
                var meText = (Color)d["Color.MeText"];
                var call = (Color)d["Color.Call"];
                var callEnd = (Color)d["Color.CallEnd"];
                var callTrack = (Color)d["Color.CallTrack"];
                var callText = (Color)d["Color.CallText"];

                void Check(string pair, Color fg, Color bgColor, double required)
                {
                    var ratio = Contrast(fg, bgColor);
                    if (ratio < required) findings.Add(new ContrastFinding(label, pair, Math.Round(ratio, 2), required));
                }

                Check("Ink / Bg", ink, bg, 4.5);
                Check("Ink / Card", ink, card, 4.5);
                Check("Ink / Raised", ink, raised, 4.5);
                Check("Muted / Bg", muted, bg, 4.5);
                Check("Muted / Card", muted, card, 4.5);
                Check("Muted / Raised", muted, raised, 4.5);
                Check("Error / Bg", error, bg, 4.5);
                Check("Error / Card", error, card, 4.5);
                Check("Error / Raised", error, raised, 4.5);
                Check("MeText / Me", meText, me, 4.5);
                Check("MeText / MeEnd", meText, meEnd, 4.5);
                Check("MeText / MeTrack", meText, meTrack, 4.5);
                Check("CallText / Call", callText, call, 4.5);
                Check("CallText / CallEnd", callText, callEnd, 4.5);
                Check("CallText / CallTrack", callText, callTrack, 4.5);
                Check("Line / Bg", line, bg, 3.0);
                Check("Line / Card", line, card, 3.0);
                Check("Line / Raised", line, raised, 3.0);
                Check("Focus / Bg", focus, bg, 3.0);
                Check("Focus / Card", focus, card, 3.0);
                if (!dark) Check("LiveCallOutline (Line / Bg)", line, bg, 3.0);
            }
        }
        return findings;
    }

    static Color EnsureContrast(Color candidate, Color background, double minimum)
    {
        if (Contrast(candidate, background) >= minimum) return candidate;
        var target = Contrast(Colors.White, background) > Contrast(Colors.Black, background) ? Colors.White : Colors.Black;
        for (var i = 1; i <= 100; i++)
        {
            var adjusted = Blend(candidate, target, i / 100.0);
            if (Contrast(adjusted, background) >= minimum) return adjusted;
        }
        return target;
    }

    static Color Blend(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));

    public static double Contrast(Color a, Color b)
    {
        static double Luminance(Color color)
        {
            static double Channel(byte value)
            {
                var normalized = value / 255.0;
                return normalized <= .04045 ? normalized / 12.92 : Math.Pow((normalized + .055) / 1.055, 2.4);
            }
            return .2126 * Channel(color.R) + .7152 * Channel(color.G) + .0722 * Channel(color.B);
        }
        var first = Luminance(a); var second = Luminance(b);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }

    static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch { return false; }
    }
}
