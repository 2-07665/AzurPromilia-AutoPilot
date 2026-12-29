using Apap.Games.AzurPromilia;
using OpenCvSharp;

namespace Apap.Desktop;

internal sealed partial class AtlasTiles
{
    private const int ReportEdge = 560;
    private static readonly ImageEncodingParam[] ReportJpegParams = [new(ImwriteFlags.JpegQuality, 86)];

    /// <summary>The place on the map with its nearest teleport, beside the picture kept from the game. Null when neither exists.</summary>
    internal byte[]? FindPicture(GameAssets? assets, WorldPoint at, WorldPoint? teleport, byte[]? shot)
    {
        using var map = assets?.MapPath != null ? ReportMap(assets, at, teleport) : null;
        using var photo = shot == null ? null : Cv2.ImDecode(shot, ImreadModes.Color);
        if (photo is not { Width: > 0, Height: > 0 }) return map?.ToBytes(".jpg", ReportJpegParams);
        using var scaled = new Mat();
        double fit = Math.Min((double)ReportEdge / photo.Height, (double)ReportEdge / photo.Width);
        Cv2.Resize(photo, scaled, new Size(Math.Max(1, (int)(photo.Width * fit)), Math.Max(1, (int)(photo.Height * fit))), 0, 0,
            InterpolationFlags.Cubic);
        if (map == null) return scaled.ToBytes(".jpg", ReportJpegParams);
        using var both = new Mat(ReportEdge, ReportEdge + 6 + scaled.Width, MatType.CV_8UC3, Scalar.All(0));
        map.CopyTo(both[new Rect(0, 0, ReportEdge, ReportEdge)]);
        scaled.CopyTo(both[new Rect(ReportEdge + 6, (ReportEdge - scaled.Height) / 2, scaled.Width, scaled.Height)]);
        return both.ToBytes(".jpg", ReportJpegParams);
    }

    private Mat? ReportMap(GameAssets assets, WorldPoint at, WorldPoint? teleport)
    {
        var atlas = assets.Atlas;
        var pyramid = Acquire(assets.MapPath!, atlas.Revision);
        if (pyramid == null) return null;
        try
        {
            // Keep the teleport in view unless that would make the surroundings unreadable.
            double span = Math.Clamp((teleport?.DistanceTo(at) ?? 0) * 2.4, 160, 700) * atlas.UnitsPerMeter;
            double step = span / (ReportEdge * atlas.MetersPerPixel);
            var src = pyramid.Levels[Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(1, step))), 0, pyramid.Levels.Length - 1)];
            double sx = src.Width / (double)pyramid.Width, sy = src.Height / (double)pyramid.Height;
            using var transform = new Mat(2, 3, MatType.CV_64FC1, Scalar.All(0));
            transform.Set(0, 0, step * sx);
            transform.Set(1, 1, step * sy);
            transform.Set(0, 2, (at.X - span / 2) / atlas.MetersPerPixel * sx);
            transform.Set(1, 2, (at.Y - span / 2) / atlas.MetersPerPixel * sy);
            using var view = new Mat();
            Cv2.WarpAffine(src, view, transform, new Size(ReportEdge, ReportEdge), InterpolationFlags.Linear | InterpolationFlags.WarpInverseMap);
            var image = new Mat();
            if (view.Channels() == 4) Cv2.CvtColor(view, image, ColorConversionCodes.BGRA2BGR);
            else view.CopyTo(image);
            Point Spot(WorldPoint p) => new((int)((p.X - at.X) / span * ReportEdge) + ReportEdge / 2,
                (int)((p.Y - at.Y) / span * ReportEdge) + ReportEdge / 2);
            if (teleport is { } tp)
            {
                var spot = Spot(tp);
                var box = new Rect(spot.X - 9, spot.Y - 9, 18, 18);
                Cv2.Rectangle(image, box, Scalar.White, 6, LineTypes.AntiAlias);
                Cv2.Rectangle(image, box, new Scalar(235, 130, 30), 3, LineTypes.AntiAlias);
            }
            Cv2.Circle(image, Spot(at), 15, Scalar.White, 7, LineTypes.AntiAlias);
            Cv2.Circle(image, Spot(at), 15, new Scalar(40, 40, 230), 4, LineTypes.AntiAlias);
            return image;
        }
        finally { pyramid.Release(); }
    }

    internal static byte[] SamplePicture()
    {
        using var image = new Mat(180, 320, MatType.CV_8UC3, new Scalar(96, 150, 70));
        Cv2.Circle(image, new Point(160, 90), 44, Scalar.White, 8, LineTypes.AntiAlias);
        Cv2.Line(image, new Point(140, 91), new Point(155, 106), Scalar.White, 8, LineTypes.AntiAlias);
        Cv2.Line(image, new Point(155, 106), new Point(182, 75), Scalar.White, 8, LineTypes.AntiAlias);
        return image.ToBytes(".jpg", ReportJpegParams);
    }
}
