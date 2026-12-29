using Apap.Core;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Games.AzurPromilia;

public sealed partial class GameSession
{
    private readonly DeliveryPopup _delivery = new();

    private async ValueTask HandleDeliveryAsync(Frame frame, Scene scene, DeliveryPopup.Decision decision,
        RunContext run, CancellationToken cancel)
    {
        bool monthly = scene.Overlay == "ap.monthlyReceipt";
        if (scene.Overlay == "ap.receipt" && decision != DeliveryPopup.Decision.Review) ReceiptFrame = scene.FrameId;
        string status = decision == DeliveryPopup.Decision.Review ? "session.needsReview" :
            monthly ? "session.monthlyReceipt" : scene.Overlay == "ap.subscription" ? "session.subscription" : "session.receipt";
        Interrupt(run, status);
        _recovering = true;
        _waitUntil = run.NowMs + 260;
        if (decision != DeliveryPopup.Decision.Close || !Foreground || !IsCurrent(frame)) return;

        // Click moves the cursor immediately. Give the game time to unlock it even if the world just returned.
        const int altLimitMs = 650, clickWindowMs = 240;
        cancel.ThrowIfCancellationRequested();
        long started = run.NowMs;
        run.Send(new(InputKind.Hold, "Alt", altLimitMs, ForegroundOnly: true));
        try
        {
            await Task.Delay(100, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            var device = _device();
            if (!device.Foreground || device.CaptureId != frame.CaptureId ||
                device.Content is { } current && current != frame.Content ||
                run.NowMs - started >= altLimitMs - clickWindowMs) return;

            var blank = OverlayRegion.ReceiptBlank(frame.Content);
            Act(run, scene, new(InputKind.Click, From: blank, ForegroundOnly: true), 950);
            _delivery.Clicked(run.NowMs, monthly);
            run.Stage(status, $"request=Alt+Click x={blank.X} y={blank.Y} size={frame.Content.Width}x{frame.Content.Height}");
            // The input loop hovers for 90 ms and presses for 80 ms. Stay inside the existing settle period.
            await Task.Delay(clickWindowMs, cancel).ConfigureAwait(false);
        }
        finally
        {
            run.Send(new(InputKind.Release, "Alt"));
        }
    }
}
