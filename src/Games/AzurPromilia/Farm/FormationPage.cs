using Apap.Core;

namespace Apap.Games.AzurPromilia.Farm;

// Team setup has four independent landmarks: a white exit cross and list glyph
// at the top, and a dark quick-setup pill with a bright caption at the bottom.
// The white/blue loading wipe and the world HUD do not establish this state.
public static class FormationPage
{
    // Centre of the close glyph validated below, anchored to the content's right edge.
    internal static Pixel ClosePoint(PixelRect area)
    {
        double unit = Math.Min(area.Width / 1920d, area.Height / 1080d);
        return new(area.X + area.Width - (int)Math.Round(51 * unit), area.Y + (int)Math.Round(44 * unit));
    }

    // The top-centre tab strip arrives after the close icon. The active tab is
    // a light pill with dark text, the other tab has the opposite contrast.
    // Anchor to content centre so the check also works on wide windows.
    internal static bool TabsReady(Frame frame)
    {
        var area = frame.Content;
        double scale = Math.Min(area.Width / 1920d, area.Height / 1080d);
        if (scale <= 0) return false;
        (double Light, double Dark) Half(int side)
        {
            int bright = 0, dark = 0, count = 0;
            var pixels = frame.Pixels;
            int cx = area.X + area.Width / 2;
            for (int y = 30; y <= 63; y++)
            for (int dx = 28; dx <= 225; dx += 2)
            {
                int px = cx + side * (int)Math.Round(dx * scale);
                int py = area.Y + (int)Math.Round(y * scale);
                int i = py * frame.Stride + px * 4;
                int light = (pixels[i] + 2 * pixels[i + 1] + pixels[i + 2]) / 4;
                if (light >= 185) bright++;
                if (light <= 153) dark++;
                count++;
            }
            return (bright / (double)count, dark / (double)count);
        }
        var left = Half(-1);
        var right = Half(1);
        var (selected, other) = left.Light > right.Light ? (left, right) : (right, left);
        return selected.Light >= .68 && selected.Dark >= .028 &&
            other.Dark >= .68 && other.Light >= .032;
    }

    public static bool Visible(Frame frame)
    {
        var area = frame.Content;
        if (area.Width < 1 || area.Height < 1) return false;
        double unit = Math.Min(area.Width / 1920d, area.Height / 1080d);
        (double Light, double Dark) Band(int left, int top, int right, int bottom)
        {
            int x1 = area.X + area.Width - (int)Math.Round((1920 - left) * unit);
            int x2 = area.X + area.Width - (int)Math.Round((1920 - right) * unit);
            int y1 = area.Y + (int)Math.Round(top * unit), y2 = area.Y + (int)Math.Round(bottom * unit);
            if (top > 540)
            {
                y1 = area.Y + area.Height - (int)Math.Round((1080 - top) * unit);
                y2 = area.Y + area.Height - (int)Math.Round((1080 - bottom) * unit);
            }
            int n = 0, light = 0, dark = 0;
            var pixels = frame.Pixels;
            int step = Math.Max(1, (int)unit);
            for (int y = y1; y < y2; y += step)
                for (int x = x1; x < x2; x += step)
                {
                    int i = y * frame.Stride + x * 4;
                    int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                    int high = Math.Max(b, Math.Max(g, r)), low = Math.Min(b, Math.Min(g, r));
                    if (low > 176 && high - low < 54) light++;
                    if (high < 119) dark++;
                    n++;
                }
            return (light / (double)Math.Max(1, n), dark / (double)Math.Max(1, n));
        }
        if (Band(1843, 24, 1891, 68).Light is < .065 or > .32) return false;
        // The world menu icon can occupy the same box. On the team page the
        // four bright petals sit on diagonals, separated by dark gaps on axis.
        double Spot(int x, int y) => Band(1869 + x - 4, 44 + y - 4, 1869 + x + 4, 44 + y + 4).Light;
        double petals = Spot(-10, -10) + Spot(10, -10) + Spot(-10, 10) + Spot(10, 10);
        double gaps = Spot(-10, 0) + Spot(10, 0) + Spot(0, -10) + Spot(0, 10);
        if (petals - gaps < 1.2) return false;
        if (Band(1632, 983, 1840, 1018).Dark < .66) return false;
        return Band(1676, 983, 1790, 1018).Light is > .052 and < .38 &&
            Band(1757, 22, 1786, 67).Dark is > .18 and < .85;
    }
}
