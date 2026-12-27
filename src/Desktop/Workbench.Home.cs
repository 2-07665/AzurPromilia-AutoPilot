using Apap.Games.AzurPromilia;
using Apap.Games.AzurPromilia.Vision;
using Apap.Plugins.Home;
using Apap.Windows;

namespace Apap.Desktop;

internal sealed partial class Workbench
{
    private long _nextHomeProbe;
    private bool _homeSuspended;
    private bool HomeVisitDue => !_homeSuspended && !_interactive && _homeAlarm.Due is { } due &&
        due <= DateTimeOffset.UtcNow && Environment.TickCount64 >= _nextHomeProbe && SessionIdle;

    private void TryHomeVisit()
    {
        int intent;
        lock (_control)
        {
            if (!HomeVisitDue) return;
            if (_cloud is { } cloud ? _cloudView.Interactive || !cloud.Connected || cloud.Phase != CloudPhase.Play
                : _local.Status.CaptureId == 0) return;
            if (!_changes.Wait(0)) return;
            intent = _intent;
        }
        // _changes 同时覆盖后台准备和启动，退出时由 WaitForCommands 等待释放。
        _ = Task.Run(() => RunHomeVisitAsync(intent));
    }

    private async Task RunHomeVisitAsync(int intent)
    {
        try
        {
            if (CheckOcr(_settings).Blocked) return;
            if (_cloud is not null)
                await PrepareCloudAsync("homeVisit", intent, CancellationToken.None).ConfigureAwait(false);
            else if (!await HomeGameReadyAsync().ConfigureAwait(false)) return;
            Job[] dueJobs;
            lock (_control)
            {
                if (intent != _intent || !HomeVisitDue) return;
                dueJobs = _homeAlarm.DueGroup(DateTimeOffset.UtcNow, _homeAlarm.Generation);
            }
            if (dueJobs.Length == 0) return;
            Start(dueJobs, intent, null, revisit: true);
            _log.Add("hatch.waking");
        }
        catch (DataError error) when (error.Key == "error.cancelled") { }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _log.Add("hatch.wakeFailed", error.Message);
        }
        finally
        {
            lock (_control)
                if (intent == _intent) _nextHomeProbe = Environment.TickCount64 + 15000;
            _changes.Release();
        }
    }

    // A launcher, login screen or loading frame is not an invitation to send input.
    private async Task<bool> HomeGameReadyAsync()
    {
        using var frame = _local.Acquire();
        if (frame is not { CaptureId: not 0 }) return false;
        var assets = _library.Assets();
        using var vision = new GameVision(assets.VisualRoot, _settings.GameLocale, GameDevice.ReadTextAsync,
            assets.ModelRoot, assets.Pages, _settings.OcrEngine);
        var scene = await vision.ObserveAsync(frame, null, "ap.home", _shotStop.Token).ConfigureAwait(false);
        return frame.CaptureId == _local.Status.CaptureId && scene.Page is not ("ap.title" or "ap.loading" or "ap.unknown") &&
            scene.Overlay != "ap.reconnect" && !scene.Hits.ContainsKey("startJourney");
    }

    private HomeVisit[] _savedVisits = [];
    private void RestoreVisits(HomeIndex index)
    {
        _homeAlarm.Restore((index.Visits ?? []).Where(v => v is { Number: > 0 and <= 400, Job.Home: not null } &&
            HomeHub.Accepts(v.Job) && v.Job.Home.Repeats(v.Module)));
        _savedVisits = _homeAlarm.Visits;
    }

    private void SaveHomeIndex()
    {
        var current = _homeSchedule.Index;
        HomeVisit[] visits;
        lock (_control) visits = _homeAlarm.Visits;
        if (ReferenceEquals(current, _savedIndex) && ReferenceEquals(visits, _savedVisits)) return;
        try { JsonFile.Save(IndexFile, current with { Visits = visits }); _savedIndex = current; _savedVisits = visits; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DataError) { SaveFault("home", ex); }
    }
}
