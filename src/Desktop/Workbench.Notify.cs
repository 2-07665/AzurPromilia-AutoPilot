using Apap.Games.AzurPromilia;

namespace Apap.Desktop;

// A new notification needs an id here, its switch in the settings tab and one Notify call.
internal sealed partial class Workbench
{
    private const string PatrolReport = "patrol.report", PatrolEmpty = "patrol.empty";
    private static readonly TimeSpan NotifyGrace = TimeSpan.FromSeconds(30);
    private readonly CancellationTokenSource _notifyStop = new();
    private readonly Lock _notifyGate = new();
    private Task _notifying = Task.CompletedTask;
    private string NotifyFile => Path.Combine(_root, "notifications.json");

    private NotifyOptions NotifySettings()
    {
        lock (_notifyGate)
        {
            // The window and the child session share this file, so neither keeps a copy.
            try { if (File.Exists(NotifyFile)) return JsonFile.Read<NotifyOptions>(NotifyFile).Checked(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DataError)
            { _log.Add("notify.settings", ex.GetType().Name); }
            return new([], [PatrolReport]);
        }
    }

    private async Task<object> NotifyCommand(string command, JsonElement body, CancellationToken cancel)
    {
        if (command == "testNotify")
        {
            var target = Body<NotifyTarget>(body).Checked();
            await SendNotice(target, new("test", _text("notify.testTitle"), _text("notify.testText"),
                [new(_text("notify.testTitle"), AtlasTiles.SamplePicture())]), cancel).ConfigureAwait(false);
        }
        else if (command == "setNotify")
        {
            var next = Body<NotifyOptions>(body).Checked();
            lock (_notifyGate) JsonFile.Save(NotifyFile, next);
        }
        return NotifySettings();
    }

    /// <summary>Send in the background. The content is only built when a destination wants the event.</summary>
    private void Notify(string[] events, Func<Notice?> create)
    {
        lock (_notifyGate)
        {
            var previous = _notifying;
            _notifying = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                try
                {
                    var options = NotifySettings();
                    if (options.Targets.Length == 0 || !events.Any(options.Events.Contains)) return;
                    await _journal.FlushAsync(_notifyStop.Token).ConfigureAwait(false);
                    if (create() is not { } notice || !options.Events.Contains(notice.Event)) return;
                    await Task.WhenAll(options.Targets.Select(async target =>
                    {
                        try { await SendNotice(target, notice, _notifyStop.Token).ConfigureAwait(false); }
                        catch (Exception error) when (error is DataError or OperationCanceledException) { /* Logged by SendNotice. */ }
                    })).ConfigureAwait(false);
                }
                catch (Exception error) { NoteFault(error, "notify"); }
            });
        }
    }

    private async Task SendNotice(NotifyTarget target, Notice notice, CancellationToken cancel)
    {
        string detail = $"event={notice.Event} kind={target.Kind} pictures={notice.Pictures.Length}";
        try
        {
            await Notifications.SendAsync(target, notice, cancel).ConfigureAwait(false);
            _log.Add("notify.sent", detail);
        }
        catch (Exception error) when (error is DataError or OperationCanceledException)
        {
            string reason = (error as DataError)?.InnerException?.Message ?? error.GetType().Name;
            _log.Add((error as DataError)?.Key ?? "error.cancelled", $"{detail} {reason}", failure: true);
            throw;
        }
    }

    private Task FinishNotifications()
    {
        _notifyStop.CancelAfter(NotifyGrace);
        lock (_notifyGate) return _notifying;
    }

    private void ReportPatrol(long after, long through, bool stopped) =>
        Notify([PatrolReport, PatrolEmpty], () => PatrolNotice(after, through, stopped));

    private Notice? PatrolNotice(long after, long through, bool stopped)
    {
        var runs = _journal.RunsBetween("patrol", after, through);
        if (runs.Count == 0) return null;
        var snapshot = _kiboResources.PatrolFinds(_journal, runs.Select(r => r.Batch).Distinct(), KiboCatalog);
        var finds = snapshot.Rows.Where(d => d.Review != "falsePositive" && d.Kind is "discovery.special" or "discovery.suspectSpecial").ToArray();
        int suspects = finds.Count(d => d.Kind == "discovery.suspectSpecial");
        string Fill(string key, object value) => _text(key).Replace("{n}", value.ToString());
        string title = $"{Fill("notify.patrolTitle", GameDay.Of(runs[0].Started).ToString("MM-dd"))} · " +
            (finds.Length == 0 ? _text("notify.patrolNone") : Fill("notify.patrolCount", finds.Length)) +
            (suspects > 0 ? Fill("notify.patrolSuspects", suspects) : "");
        var text = new List<string>();
        var pictures = new List<NotifyPicture>();
        int number = 0;
        foreach (string map in runs.Select(r => r.MapId).Distinct())
        {
            var found = finds.Where(d => d.MapId == map).OrderBy(d => d.Time).ToArray();
            text.Add($"{_text("atlas." + map)} · {Fill("notify.patrolCount", found.Length)}");
            if (found.Length == 0) continue;
            var catalog = KiboCatalog(map);
            GameAssets? assets = null;
            try { assets = _library.AssetsFor(map); }
            catch (Exception error) when (error is DataError or JsonException or IOException or UnauthorizedAccessException) { NoteFault(error, "notify"); }
            foreach (var item in found)
            {
                var info = _kiboResources.Detail(_root, catalog, KiboResources.Lookup(_journal, snapshot, item.Id, map));
                var habitat = _kiboResources.Association(catalog, snapshot, item).Habitat;
                string name = habitat?.Label ?? info.Sites.FirstOrDefault()?.Label ?? _text("notify.unknownKibo");
                if (item.Kind == "discovery.suspectSpecial") name += _text("notify.suspect");
                bool located = !snapshot.Unlocated(item);
                var near = located ? assets?.NearestTeleport(item.Position) : null;
                string place = !located ? _text("notify.unlocated") : near is { } tp
                    ? _text("notify.near").Replace("{name}", tp.Label).Replace("{way}", _text("notify.way" + tp.Compass)).Replace("{n}", tp.Meters.ToString())
                    : $"x {item.Position.X:F0}, y {item.Position.Y:F0}";
                text.Add($"{++number}. {name} · {place}");
                byte[]? shot = info.Evidence.FirstOrDefault() is { } evidence ? KiboImage(new Uri(evidence.Url).AbsolutePath) : null;
                if (_tiles.FindPicture(located ? assets : null, item.Position, near?.At, shot) is { } jpeg)
                    pictures.Add(new($"{number}. {name}", jpeg));
            }
        }
        int missed = runs.GroupBy(r => (r.Batch, r.Slot)).Count(g => !g.Any(r => r.Status == "task.done"));
        if (missed > 0) text.Add(Fill("notify.patrolMissed", missed));
        if (stopped) text.Add(_text("notify.patrolStopped"));
        return new(finds.Length == 0 ? PatrolEmpty : PatrolReport, title, string.Join('\n', text), [.. pictures]);
    }
}
