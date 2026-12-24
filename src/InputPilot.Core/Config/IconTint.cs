using System.Drawing;

namespace InputPilot.Core.Config;

/// <summary>
/// Turns an icon into one color. The color that covers most of the icon is kept, and what differs from it becomes
/// see-through: a green disc with a white sign turns into a disc with the sign cut out, not into a plain disc.
/// </summary>
public static class IconTint
{
    private const int Solid = 200, SameColor = 48;

    /// <param name="pixels">0xAARRGGBB, not premultiplied. Changed in place.</param>
    public static void Apply(int[] pixels, Color color)
    {
        var solid = pixels.Where(p => Alpha(p) >= Solid).ToList();
        // Nearby shades count as one, so that a gradient does not lose to the sign on it.
        var main = solid.GroupBy(p => p & 0xE0E0E0).MaxBy(g => g.Count())?.GroupBy(p => p & 0xFFFFFF).MaxBy(g => g.Count())?.Key ?? 0;
        int furthest = solid.Count == 0 ? 0 : solid.Max(p => Distance(p, main));
        for (int i = 0; i < pixels.Length; i++)
        {
            int alpha = Alpha(pixels[i]);
            if (furthest > SameColor) alpha = alpha * (furthest - Math.Min(furthest, Distance(pixels[i], main))) / furthest;
            pixels[i] = alpha << 24 | color.ToArgb() & 0xFFFFFF;
        }
    }

    private static int Alpha(int p) => p >> 24 & 0xFF;

    private static int Distance(int a, int b) =>
        Math.Abs((a >> 16 & 0xFF) - (b >> 16 & 0xFF)) + Math.Abs((a >> 8 & 0xFF) - (b >> 8 & 0xFF)) + Math.Abs((a & 0xFF) - (b & 0xFF));
}
