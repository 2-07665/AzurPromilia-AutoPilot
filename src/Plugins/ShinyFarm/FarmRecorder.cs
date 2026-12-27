using Apap.Core;
using Apap.Games.AzurPromilia;
using Apap.Games.AzurPromilia.Farm;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Plugins.ShinyFarm;

// Interactive capture only. The engine owns frame lifetime, pause and emergency stop.
// This activity never sends an action or navigates a menu.
public sealed class FarmRecorder(GameAssets assets, Settings settings, ReadText readText,
    Func<DeviceStatus> device, Func<DeviceStatus, int> buttons, FarmRecording tape) : IActivity
{
    public const string Plugin = "farm_record";
    public string Label => "farmRecord.title";
    public string MapId => assets.Atlas.Id;
    public int Count => 0;
    private GameVision? _vision;
    private MapLocator? _locator;
    private WorldPoint? _last;
    private long _sampleAt, _lastAt, _capture, _frame = -1, _teamAt, _mapAt;
    private bool _teamSeen;
    private CancellationTokenSource? _listening;
    private Task? _listener;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(long At, FarmCue Key, bool Down)> _pending = new();
    private static readonly FarmCue[] Cues =
        [FarmCue.Lock, FarmCue.Formation, FarmCue.Map, FarmCue.Jump, FarmCue.Descend, FarmCue.Dismount, FarmCue.Forward];

    private async Task Listen(CancellationToken token)
    {
        int last = -1;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(12));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                int current = buttons(device());
                if (last >= 0 && current >= 0 && current != last)
                {
                    long now = Environment.TickCount64;
                    for (int i = 0; i < Cues.Length; i++)
                        if (((current ^ last) & (1 << i)) != 0)
                            _pending.Enqueue((now, Cues[i], (current & (1 << i)) != 0));
                }
                last = current;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
    private void Process(long until)
    {
        while (_pending.TryPeek(out var edge) && edge.At <= until && _pending.TryDequeue(out edge))
        {
            if (edge.Key == FarmCue.Formation)
            {
                if (edge.Down) { _teamAt = edge.At; _teamSeen = false; }
            }
            else if (edge.Key == FarmCue.Map)
            {
                if (edge.Down) { _sampleAt = 0; _last = null; _mapAt = edge.At; }
            }
            else tape.Cue(edge.At, edge.Key, edge.Down);
        }
    }

    public void Reset(long releasedAt)
    {
        StopListening();
        _last = null;
        _sampleAt = _lastAt = _teamAt = _mapAt = 0;
        _teamSeen = false;
        _frame = -1;
    }
    private void StopListening()
    {
        _listening?.Cancel();
        _listener?.GetAwaiter().GetResult();
        _listening?.Dispose();
        _listener = null;
        _listening = null;
        Process(long.MaxValue);
    }
    public async ValueTask<StepResult> AdvanceAsync(Frame? frame, RunContext run, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (_listening == null)
        {
            _listening = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            _listener = Listen(_listening.Token);
        }
        var state = device();
        if (frame == null || state.CaptureId != frame.CaptureId || !state.Foreground)
        {
            run.Status("farmRecord.focus");
            return StepResult.Continue;
        }
        if (_capture != frame.CaptureId) { _frame = -1; _last = null; _capture = frame.CaptureId; }
        if (frame.Sequence == _frame) return StepResult.Continue;
        _frame = frame.Sequence;
        long now = frame.CapturedMs;
        Process(now);
        _vision ??= new GameVision(assets.VisualRoot, settings.GameLocale, readText, assets.ModelRoot, assets.Pages, settings.OcrEngine);
        if (_teamAt != 0 && now - _teamAt is >= 0 and <= 3600)
        {
            // The page can be open for less than 250 ms. Do not spend that window
            // running general text recognition on the preceding loading animation.
            bool world = _vision.HasWorldCompass(frame);
            bool shown = !world && FormationPage.Visible(frame);
            if (shown && _teamSeen)
            {
                tape.Cue(now, FarmCue.Formation);
                _last = null;
                run.Stage("farmRecord.team");
                _teamAt = 0;
            }
            _teamSeen = shown;
            if (!world) return StepResult.Continue;
        }
        if (now < _sampleAt) return StepResult.Continue;
        _sampleAt = now + 180;
        var scene = await _vision.ObserveAsync(frame, null, null, cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        if (device().CaptureId != _capture) return StepResult.Continue;
        if (scene.Page is "ap.map" or "ap.region" || scene.Page == "ap.loading" && _mapAt > 0 && now - _mapAt < 15000)
        {
            tape.Cue(now, FarmCue.Map);
            _last = null;
            run.Status("farmRecord.map");
            return StepResult.Continue;
        }
        if (scene.Page != "ap.world" || scene.Overlay != null || scene.MiniMap == null) return StepResult.Continue;
        _locator ??= assets.OpenLocator(settings);
        if (now - _lastAt > 3000) _last = null;
        var fix = _locator.LocateMini(frame, scene, _last, now - _lastAt > 1100, cancel);
        if (fix is not { Position: { } point, Score: >= .46 } ||
           _last is { } previous && assets.Atlas.DistanceMeters(previous, point) > 6 + .034 * (now - _lastAt))
        {
            run.Status("farmRecord.locating");
            return StepResult.Continue;
        }
        _lastAt = now;
        _last = point;
        if (!scene.Flying) _sampleAt = now + 60;
        double? camera = _vision.FarmCamera(frame, scene, _locator, point, fix.Score);
        tape.Position(now, point, scene.Flying, camera);
        run.Measure(point, fix.Score, new("farmRecord.active", scene.Page, HeadingDeg: scene.HeadingDeg, CameraDeg: camera,
            Flying: scene.Flying, Mounted: scene.Mounted, PageCapture: _capture, PageMs: now, PageSource: frame.Source));
        return StepResult.Continue;
    }

    public void Dispose()
    {
        StopListening();
        _locator?.Dispose();
        _vision?.Dispose();
    }
}
