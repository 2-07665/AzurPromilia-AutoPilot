using System.Threading.Channels;
using Apap.Core;
using Apap.Games.AzurPromilia.Vision;
using OpenCvSharp;

namespace Apap.Games.AzurPromilia.Farm;

/// <summary>
/// Keeps pictures of single moments: a special kibo found on a line, or a mount that failed while
/// the developer option is on. The picture is encoded on the spot and written by a background
/// task for mount diagnostics. Finds are saved before their names enter the journal.
/// </summary>
public sealed class FarmShots : IDisposable
{
    public const string Found = "found", Mount = "mount";
    private readonly string _home;
    private readonly Channel<(string Path, byte[] Jpeg)> _queue = Channel.CreateBounded<(string, byte[])>(
        new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest, SingleWriter = false, SingleReader = true });
    private readonly Task _writer;
    private static long _sequence = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 100;

    /// <param name="home">The data directory. Pictures go to its <c>found</c> or <c>diagnostics</c> folder.</param>
    public FarmShots(string home)
    {
        _home = home;
        _writer = Task.Run(WriteAsync);
    }

    /// <summary>
    /// Queues the content area of a frame and returns its name, which is later used to read it back.
    /// The name is empty when the frame could not be encoded.
    /// </summary>
    public string Keep(Frame frame, string kind) => Keep(frame, kind, _home, _queue.Writer);

    internal static string KeepEncounter(Frame frame, string home) => Keep(frame, Found, home, null);

    private static string Keep(Frame frame, string kind, string home, ChannelWriter<(string, byte[])>? writer)
    {
        try
        {
            return Encode(frame, kind, home, writer);
        }
        catch (Exception error) when (error is OpenCVException or ArgumentException or ObjectDisposedException or IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static string Encode(Frame frame, string kind, string home, ChannelWriter<(string, byte[])>? writer)
    {
        using var view = frame.View();
        using var area = view.Crop(frame.Content);
        using var bgr = new Mat();
        Cv2.CvtColor(area, bgr, ColorConversionCodes.BGRA2BGR);
        UidMask.Paint(bgr, new(0, 0, bgr.Width, bgr.Height));
        var jpeg = bgr.ToBytes(".jpg", [new ImageEncodingParam(ImwriteFlags.JpegQuality, 88)]);
        string name = $"{kind}-{Interlocked.Increment(ref _sequence):D22}.jpg";
        if (kind == Found)
        {
            string directory = Path.Combine(home, Found);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, name), jpeg);
        }
        else writer!.TryWrite((Path.Combine(home, "diagnostics", name), jpeg));
        return name;
    }

    /// <summary>The full path of a kept picture, or null when no picture has that name.</summary>
    public string? PathOf(string name)
    {
        bool mount = name.StartsWith(Mount + "-", StringComparison.Ordinal);
        bool plain = name.Length is > 6 and <= 64 && name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) &&
            name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');
        return plain && (mount || name.StartsWith(Found + "-", StringComparison.Ordinal))
            ? Path.Combine(_home, mount ? "diagnostics" : Found, name) : null;
    }

    // Keep one original per encounter. Small views are created only when the
    // WebView requests them, including for screenshots taken by older builds.
    public byte[]? Preview(string name, bool mini, string content, string locale)
    {
        if (!name.StartsWith(Found + "-", StringComparison.Ordinal) || PathOf(name) is not { } path) return null;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length is <= 0 or > 16777216 || file.LinkTarget != null) return null;
            using var image = Cv2.ImDecode(File.ReadAllBytes(path), mini ? ImreadModes.Color : ImreadModes.ReducedColor4);
            if (image.Empty()) return null;
            if (!mini)
            {
                using var thumb = new Mat();
                int width = Math.Min(320, image.Width);
                Cv2.Resize(image, thumb, new Size(width, Math.Max(1, width * image.Height / image.Width)),
                    interpolation: InterpolationFlags.Area);
                return thumb.ToBytes(".jpg", [new ImageEncodingParam(ImwriteFlags.JpegQuality, 85)]);
            }
            using var rules = ScreenRules.Load(Path.Combine(content, "visual"), locale, loadPatterns: false);
            var hud = rules.Hud;
            double scale = image.Height / 1080d;
            int radius = (int)Math.Round(hud.Radius * scale);
            int x = (int)Math.Round(hud.CenterX * scale), y = (int)Math.Round(hud.CenterY * scale);
            if (radius < 2 || x + radius > image.Width || y + radius > image.Height) return null;
            using var crop = new Mat(image, new Rect(x - radius, y - radius, 2 * radius, 2 * radius));
            return crop.ToBytes(".png");
        }
        catch (Exception error) when (error is OpenCVException or ArgumentException or IOException or
            UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { return null; }
    }

    private async Task WriteAsync()
    {
        await foreach (var (path, jpeg) in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllBytesAsync(path, jpeg).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A picture that cannot be stored is lost; the record of the event stays.
            }
        }
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _writer.GetAwaiter().GetResult();
    }
}
