using System.Text.Json;

namespace Apap.Windows;

// CDP 协议级错误（响应里的 error 对象），或本客户端判定的协议异常。
public sealed class CloudCdpException : Exception
{
    public int Code { get; }
    public string? Detail { get; }

    public CloudCdpException(int code, string message, string? detail = null) : base($"CDP {code}: {message}")
    {
        Code = code;
        Detail = detail;
    }
}

public interface ICloudPage
{
    bool IsOpen { get; }
    Task<JsonElement?> SendAsync(string method, object? parameters = null, int timeoutMs = 10000, CancellationToken cancel = default);
    Task<JsonElement?> EvaluateAsync(string expression, int timeoutMs = 10000, CancellationToken cancel = default);
    Task<string> CaptureScreenshotAsync(int quality = 80, int timeoutMs = 15000, CloudSurface? surface = null, CancellationToken cancel = default);
}

public interface ICloudBrowser : IAsyncDisposable
{
    ICloudPage Page { get; }
    bool IsOpen { get; }
    Task<CloudSurface?> SurfaceAsync(CancellationToken cancel = default);
    event Action? InputFocusLost;
}

// 内嵌云游戏视图在 APAP 主窗口网页中的物理像素屏幕矩形；Width/Height<=0 表示隐藏。
public readonly record struct CloudViewPlacement(int X, int Y, int Width, int Height, bool Interactive, bool Muted)
{
    public bool Visible => Width > 0 && Height > 0;
}