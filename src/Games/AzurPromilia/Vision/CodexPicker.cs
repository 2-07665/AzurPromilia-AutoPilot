using Apap.Core;
using OpenCvSharp;

namespace Apap.Games.AzurPromilia.Vision;

public static class CodexPicker
{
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

    // Restrict the work to the character drawer. The protagonist can change hair and
    // clothing colours, so compare outlines instead of portrait colours for that slot.
    public static (Pixel Pos, double Score, bool Alternate)? Character(Frame frame, Mat? portrait,
        bool protagonist, Mat? alternateEdges)
    {
        int x = (int)(frame.Width * .03), y = (int)(frame.Height * .16);
        using var image = frame.View();
        using var region = image.Crop(new(x, y, (int)(frame.Width * .40), (int)(frame.Height * .69)));
        using var search = new Mat();
        if (protagonist) Outline(region, search);
        else Cv2.CvtColor(region, search, ColorConversionCodes.BGRA2BGR);

        (Pixel Pos, double Score, bool Alternate)? best = null;
        if (portrait != null && !portrait.Empty())
        {
            using var outline = new Mat();
            if (protagonist) Outline(portrait, outline);
            Match(protagonist ? outline : portrait, false);
        }
        // The alternate template is a face-only gradient, without clothes, rank or element badge.
        if (protagonist && alternateEdges != null && !alternateEdges.Empty()) Match(alternateEdges, true);
        return best;

        void Match(Mat pattern, bool alternate)
        {
            foreach (double scale in new[] { frame.Width / 1920d, .55, .65, .72, .78, .85, .92, 1, 1.1, 1.22 }.Distinct())
            {
                int w = (int)(pattern.Cols * scale), h = (int)(pattern.Rows * scale);
                if (w < 16 || h < 16 || w >= search.Cols || h >= search.Rows) continue;
                using var resized = new Mat();
                Cv2.Resize(pattern, resized, new Size(w, h), 0, 0, InterpolationFlags.Area);
                using var scores = new Mat();
                Cv2.MatchTemplate(search, resized, scores, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(scores, out _, out double score, out _, out Point pos);
                if (score > (best?.Score ?? 0) && (!alternate || score >= .55))
                    best = (new Pixel(x + pos.X + w / 2, y + pos.Y + h / 2), score, alternate);
            }
        }
    }

    private static void Outline(Mat image, Mat edges)
    {
        using var gray = image.Gray();
        using var gx = new Mat();
        using var gy = new Mat();
        Cv2.Sobel(gray, gx, MatType.CV_32F, 1, 0);
        Cv2.Sobel(gray, gy, MatType.CV_32F, 0, 1);
        using var magnitude = new Mat();
        Cv2.Magnitude(gx, gy, magnitude);
        magnitude.ConvertTo(edges, MatType.CV_8U);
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
