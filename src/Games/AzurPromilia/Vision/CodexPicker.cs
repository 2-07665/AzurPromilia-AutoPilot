using Apap.Core;
using OpenCvSharp;

namespace Apap.Games.AzurPromilia.Vision;

public static class CodexPicker
{
    public static async Task<(int Number, string Title)[]> HouseRows(Frame frame, bool expanded,
        ReadText read, string locale, CancellationToken cancel)
    {
        Pixel at = CodexCards.At(frame.Width, frame.Height, expanded ? 345 : 352, expanded ? 215 : 801);
        Pixel size = CodexCards.At(frame.Width, frame.Height, expanded ? 292 : 275, expanded ? 588 : 55);
        var hits = await read(frame, new(at.X, at.Y, size.X, size.Y), locale, cancel).ConfigureAwait(false);
        var lines = new List<(int Number, string Title)>();
        var sorted = hits.OrderBy(h => h.Bounds.Center.Y).ToArray();
        for (int i = 0; i < sorted.Length;)
        {
            int start = i, y = sorted[i++].Bounds.Center.Y;
            while (i < sorted.Length && sorted[i].Bounds.Center.Y - y < frame.Height * .018) i++;
            string text = string.Concat(sorted[start..i].OrderBy(h => h.Bounds.X).Select(h => h.Text));
            if (CodexHouses.ReadTitle(text) is { } entry) lines.Add(entry);
        }
        return lines.ToArray();
    }

    // Keep only the title and four rows of nameplates. The selection glow
    // and animated sprites above them otherwise invalidate the same house.
    public static byte[] HouseStamp(Frame frame)
    {
        using var image = frame.View();
        using var small = new Mat();
        var stamp = new byte[5 * CodexHouses.RowBytes];
        Sample(.18, .17, .10, .065, 64, 10, 0);
        for (int row = 0; row < 4; row++)
        for (int col = 0; col < 5; col++)
            Sample((146 + 195 * col) / 2560d, (461 + 195 * row) / 1440d, 94 / 2560d, 22 / 1440d,
                16, 8, (row + 1) * CodexHouses.RowBytes + col * 128);
        return stamp;

        void Sample(double x, double y, double w, double h, int cols, int rows, int offset)
        {
            using var crop = image.Crop(new((int)(frame.Width * x), (int)(frame.Height * y),
                Math.Max(1, (int)(frame.Width * w)), Math.Max(1, (int)(frame.Height * h))));
            Cv2.Resize(crop, small, new Size(cols, rows), 0, 0, InterpolationFlags.Area);
            using var gray = small.Gray();
            gray.AsSpan<byte>().CopyTo(stamp.AsSpan(offset));
        }
    }

    // System OCR often merges three-digit numbers and the adjacent badge into one line.
    // Prefer the existing local reader for card text only. Keep the system reader as fallback.
    public static ReadText CardReader(GameVision vision) => (frame, area, locale, token) =>
        vision.RecheckText(frame, area, token) is { Count: > 0 } hits
            ? ValueTask.FromResult(hits)
            : vision.ReadHudText(frame, area, locale, token);

    public static async ValueTask<IReadOnlyList<TextHit>> Labels(Frame frame, bool expanded,
        ReadText read, string locale, CancellationToken cancel, int row = 0)
    {
        var top = CodexCards.At(frame.Width, frame.Height, 328, expanded ? 284 + row * 172.5 : 870);
        var size = CodexCards.At(frame.Width, frame.Height, 1280, 55);
        return await read(frame, new(top.X, top.Y, size.X, size.Y), locale, cancel).ConfigureAwait(false);
    }

    // Check the information tab, the circular picker button and the light area around it.
    public static bool InDetail(Frame frame)
    {
        using var image = frame.View();
        double Light(int x, int y, int w, int h)
        {
            var at = CodexCards.At(frame.Width, frame.Height, x, y);
            var size = CodexCards.At(frame.Width, frame.Height, w, h);
            using var region = image.Crop(new(at.X, at.Y, size.X, size.Y));
            var mean = Cv2.Mean(region);
            return (mean.Val0 + mean.Val1 + mean.Val2) / 3;
        }
        return Light(980, 40, 180, 34) + 55 < Light(750, 40, 170, 34) &&
            Light(1651, 944, 26, 24) + 35 < Light(1696, 944, 26, 24);
    }

    public static (Pixel Pos, double Score)? Character(Frame frame, Mat? portrait)
    {
        if (portrait == null || portrait.Empty()) return null;
        int x = (int)(frame.Width * .03), y = (int)(frame.Height * .16);
        using var image = frame.View();
        using var region = image.Crop(new(x, y, (int)(frame.Width * .40), (int)(frame.Height * .69)));
        using var search = new Mat();
        Cv2.CvtColor(region, search, ColorConversionCodes.BGRA2BGR);
        (Pixel Pos, double Score)? best = null;
        foreach (double scale in new[] { frame.Width / 1920d, .55, .65, .72, .78, .85, .92, 1, 1.1, 1.22 }.Distinct())
        {
            int w = (int)(portrait.Cols * scale), h = (int)(portrait.Rows * scale);
            if (w < 16 || h < 16 || w >= search.Cols || h >= search.Rows) continue;
            using var resized = new Mat();
            Cv2.Resize(portrait, resized, new Size(w, h), 0, 0, InterpolationFlags.Area);
            using var scores = new Mat();
            Cv2.MatchTemplate(search, resized, scores, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores, out _, out double score, out _, out Point pos);
            if (score > (best?.Score ?? 0))
                best = (new Pixel(x + pos.X + w / 2, y + pos.Y + h / 2), score);
        }
        return best;
    }

    // Both grid layouts use the same badge, with a tighter crop in the picker.
    public static bool? Badge(Mat hsv, double threshold)
    {
        using var mask = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 80, 110), new Scalar(180, 255, 255), mask);
        if (mask.CountNonZero() < hsv.Total() * threshold) return null;
        Cv2.InRange(hsv, new Scalar(0, 80, 110), new Scalar(28, 255, 255), mask);
        int gold = mask.CountNonZero();
        Cv2.InRange(hsv, new Scalar(165, 80, 110), new Scalar(180, 255, 255), mask);
        return gold + mask.CountNonZero() >= hsv.Total() * threshold;
    }

    // The rightmost card can be faded by the strip mask. Read only complete badges.
    public static bool? StripBadge(Frame frame, double center)
    {
        var at = CodexCards.At(frame.Width, frame.Height, center + 37, 881);
        var size = CodexCards.At(frame.Width, frame.Height, 28, 27);
        using var image = frame.View();
        using var badge = image.Crop(new(at.X, at.Y, size.X, size.Y));
        using var hsv = new Mat();
        Cv2.CvtColor(badge, hsv, ColorConversionCodes.BGR2HSV);
        return Badge(hsv, .15);
    }

    public static IReadOnlyList<(int Slot, bool Gold)> Owned(Frame frame)
    {
        using var image = frame.View();
        using var hsv = new Mat();
        var results = new List<(int, bool)>();
        for (int i = 0; i < CodexCards.PageSize; i++)
        {
            var at = CodexCards.At(frame.Width, frame.Height, 430 + i % CodexCards.Columns * 159, 295 + i / CodexCards.Columns * 172.5);
            var size = CodexCards.At(frame.Width, frame.Height, 30, 27);
            using var badge = image.Crop(new(at.X, at.Y, size.X, size.Y));
            Cv2.CvtColor(badge, hsv, ColorConversionCodes.BGR2HSV);
            if (Badge(hsv, .15) is bool gold) results.Add((i, gold));
        }
        return results;
    }
}
