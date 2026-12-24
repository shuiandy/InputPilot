using System.Drawing;
using System.Globalization;
using InputPilot.Core.Ime;

namespace InputPilot.Core.Config;

/// <summary>What the indicator says: "中", "微信输入法 中文" or "中 微信输入法".</summary>
public enum IndicatorContent { Short, Name, ShortAndName }

/// <summary>Colorful and Soft give each state its own color. The rest look the same for all states. Custom is a color the user picked.</summary>
public enum IndicatorScheme { Colorful, Soft, System, Light, Dark, Custom }

/// <summary>The colors of one badge.</summary>
public readonly record struct BadgeColors(Color Back, Color Text)
{
    /// <summary>A faint line that keeps a badge visible on a page of its own color; null where the color stands out by itself.</summary>
    public Color? Border => Luminance(Back) switch { > 200 => Color.FromArgb(0x38, Color.Black), < 60 => Color.FromArgb(0x48, Color.White), _ => null };

    /// <summary>Black or white, whichever can be read on it.</summary>
    public static Color TextOn(Color back) => Luminance(back) > 170 ? Color.Black : Color.White;

    private static double Luminance(Color c) => c.R * 0.299 + c.G * 0.587 + c.B * 0.114;
}

public static class IndicatorPalette
{
    private static readonly BadgeColors LightColors = new(Color.FromArgb(0xFA, 0xFA, 0xFA), Color.FromArgb(0x1F, 0x1F, 0x1F));
    private static readonly BadgeColors DarkColors = new(Color.FromArgb(0x2B, 0x2B, 0x2B), Color.FromArgb(0xF5, 0xF5, 0xF5));

    /// <summary>Ready-made pairs to pick from.</summary>
    public static IReadOnlyList<BadgeColors> Presets { get; } =
    [
        .. new[] { 0xD83B3B, 0xC2570C, 0x2E8B57, 0x0F766E, 0x2B6CD4, 0x7C4DBD, 0xC13C7B, 0x4A4F57 }.Select(c => new BadgeColors(Opaque(c), Color.White)),
        new(Opaque(0xFFD54A), Color.Black), LightColors, DarkColors,
    ];

    /// <param name="state">Unknown for a message that is not about a state.</param>
    /// <param name="dark">Whether Windows shows apps in dark mode.</param>
    public static BadgeColors Of(InputState state, AppConfig config, bool dark) =>
        Chosen(state, config) ?? (state.General() != state ? Chosen(state.General(), config) : null) ??
        (config.IndicatorScheme == IndicatorScheme.Custom ? Custom(config) : Default(state.General(), config.IndicatorScheme, dark));

    /// <summary>Whether the user chose colors for this state, or for its language as a whole.</summary>
    public static bool HasOwn(InputState state, AppConfig config) => (Chosen(state, config) ?? Chosen(state.General(), config)) is not null;

    /// <summary>The user's colors for all states.</summary>
    public static BadgeColors Custom(AppConfig config) => Pair(config.IndicatorCustom?.Color, config.IndicatorCustom?.TextColor) ?? Presets[4];

    /// <summary>The user's own text for a state, else null.</summary>
    public static string? TextOf(InputState state, AppConfig config) =>
        (config.IndicatorTexts.FirstOrDefault(t => t.State == state) ?? config.IndicatorTexts.FirstOrDefault(t => t.State == state.General()))?.Text is { } text
            && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static BadgeColors? Chosen(InputState state, AppConfig config) =>
        config.IndicatorColors.FirstOrDefault(c => c.State == state) is { } own ? Pair(own.Color, own.TextColor) : null;

    private static BadgeColors? Pair(string? color, string? textColor) =>
        Parse(color) is { } back ? new BadgeColors(back, Parse(textColor) ?? BadgeColors.TextOn(back)) : null;

    private static BadgeColors Default(InputState state, IndicatorScheme scheme, bool dark) => scheme switch
    {
        IndicatorScheme.Light => LightColors,
        IndicatorScheme.Dark => DarkColors,
        IndicatorScheme.System => dark ? DarkColors : LightColors,
        IndicatorScheme.Soft => state switch
        {
            InputState.Chinese => new(Opaque(0xFBE0DE), Opaque(0x9B1C1C)),
            InputState.English => new(Opaque(0xDCE8FB), Opaque(0x1B4A9C)),
            InputState.EnglishKeyboard or InputState.Unknown => new(Opaque(0xE6E8EB), Opaque(0x363B42)),
            _ => new(Opaque(0xDDF1E4), Opaque(0x1D5E39)),
        },
        _ => new(state switch
        {
            InputState.Chinese => Opaque(0xD83B3B),
            InputState.English => Opaque(0x2B6CD4),
            InputState.EnglishKeyboard or InputState.Unknown => Opaque(0x4A4F57),
            _ => Opaque(0x2E8B57),
        }, Color.White),
    };

    private static Color Opaque(int rgb) => Color.FromArgb(0xFF, Color.FromArgb(rgb));

    private static Color? Parse(string? text) => text is { Length: 7 } && text[0] == '#'
        && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb) ? Opaque(rgb) : null;
}
