using Apap.Core;

namespace Apap.Games.AzurPromilia;

public sealed record ArchiveFilter(DateOnly? From, DateOnly? To, string Map, string Plugin, bool Unassigned,
    int Page, string Kind = "", string State = "", string FarmGroup = "", int FarmPage = 1);
public sealed record ExplorationTotals(int Specials, int Eggs, int Caught, int Missed, int Pending, int Manual,
    int Attempts, long Duration, int MissingDuration);
public sealed record ExplorationPlace(string Map, ExplorationTotals Totals);
public sealed record ExplorationDay(DateOnly Day, ExplorationTotals Totals);
public sealed record ExplorationFindDay(DateOnly Day, int Specials, int Eggs, int Manual);
public sealed record ExplorationRouteDay(DateOnly Day, int Runs);
public sealed record ExplorationRoute(string Plugin, string Map, string Route, string Label, string Version,
    bool Legacy, int Attempts, int Settled, int FirstDone, int Done, int Failed, int Partial, int Stopped,
    int Unavailable, int Interrupted, int Running, long? Median, long? P90, long FailureMs, int Timed,
    int Scans, double? ScansPerHour, ExplorationRouteDay[] Days);
public sealed record ExplorationFind(MappedDiscovery Discovery, string State, long Timestamp, int? Searches);
public sealed record ExplorationReport(string Name, string[] Names, DateOnly Today, DateOnly? Earliest,
    DateTimeOffset Updated, ExplorationTotals Total, ExplorationPlace[] Maps, ExplorationDay[] Days,
    ExplorationRoute[] Routes, ResultPage<ExplorationFind> Finds, ExplorationFindDay[] FindDays,
    int Retained, ScanSummary Scans, FarmReport Farm);

public sealed partial class KiboResources
{
    private sealed record Trip(ArchiveAttempt First, string Status, bool FirstDone, long Duration, int Attempts,
        bool Legacy, bool Timed, bool Retained, long ScanMs, int Scans);

    private static bool IsExploration(string plugin) => plugin is "patrol" or "explore" or "farm" or "farm_shiny";

    private static Trip RollUp(IEnumerable<ArchiveAttempt> attempts, ILookup<long, ObservationPeriod> periods)
    {
        var rows = attempts.OrderBy(r => r.Retry).ThenBy(r => r.Started).ToArray();
        var first = rows[0];
        var last = rows[^1];
        static string Result(ArchiveAttempt r) => r.Plugin == "patrol" && r.Status == "task.done" && r.Goal < r.Total
            ? "task.partial" : r.Status;
        var scanned = rows.SelectMany(r => periods[r.Id]).Where(p => p.Complete && p.Frames > 0).ToArray();
        int sites = scanned.SelectMany(p => p.Sites.Select(s => (p.Catalog, s.Id))).Distinct().Count();
        return new(first, Result(last), first.Retry == 0 && Result(first) == "task.done",
            rows.Sum(r => Math.Max(0, r.Duration)), rows.Length, first.Batch == 0 || first.Round <= 0,
            rows.All(r => r.Duration > 0), rows.Any(r => r.Retained), scanned.Sum(p => p.ActiveMs), sites);
    }

    private static ExplorationRoute RouteStats(IEnumerable<Trip> group)
    {
        var trips = group.ToArray();
        var run = trips[0].First;
        var durations = trips.Where(t => t.Status == "task.done" && t.Timed).Select(t => t.Duration).Order().ToArray();
        int Count(string key) => trips.Count(t => t.Status == key);
        int done = Count("task.done"), failed = Count("task.failed"), partial = Count("task.partial");
        long? median = durations.Length == 0 ? null :
            (durations[(durations.Length - 1) / 2] + durations[durations.Length / 2]) / 2;
        long? p90 = durations.Length == 0 ? null : durations[(int)Math.Ceiling(durations.Length * .9) - 1];
        long scanMs = trips.Sum(t => t.ScanMs);
        int scans = trips.Sum(t => t.Scans);
        var days = trips.GroupBy(t => GameDay.Of(t.First.Started)).OrderBy(g => g.Key)
            .Select(g => new ExplorationRouteDay(g.Key, g.Count())).ToArray();
        return new(run.Plugin, run.Map, run.Route, run.Label, run.Version, trips[0].Legacy,
            trips.Sum(t => t.Attempts), done + failed + partial, trips.Count(t => t.FirstDone && t.Status == "task.done"),
            done, failed, partial, Count("task.stopped"), Count("task.unavailable"), Count("task.interrupted"),
            Count("task.running"), median, p90, trips.Where(t => t.Status is "task.failed" or "task.partial").Sum(t => t.Duration),
            durations.Length, scans, scanMs > 0 ? scans * 3600000d / scanMs : null, days);
    }

    public ExplorationReport Archive(RunJournal journal, ArchiveFilter filter, Func<string, KiboMap> catalog,
        CancellationToken cancel)
    {
        if (filter.From > filter.To || filter.From < new DateOnly(1970, 1, 1) || filter.To >= DateOnly.MaxValue)
            throw new DataError("archive.dates");
        var data = journal.ReadArchive(filter.Unassigned,
            filter.From is { } start ? GameDay.Start(start) : DateTimeOffset.MinValue,
            filter.To is { } end ? GameDay.Start(end.AddDays(1)) : DateTimeOffset.MaxValue, cancel);
        return Summarize(data, filter, catalog, cancel);
    }

    internal ExplorationReport Summarize(ArchiveData data, ArchiveFilter filter, Func<string, KiboMap> catalog,
        CancellationToken cancel = default)
    {
        bool Includes(DateOnly date) => !(date < filter.From || date > filter.To);
        bool InMap(string map) => filter.Map.Length == 0 || map == filter.Map;
        bool InPlugin(string plugin) => filter.Plugin.Length == 0 || plugin == filter.Plugin;
        var runsInScope = data.Runs.Where(r => IsExploration(r.Plugin) && InPlugin(r.Plugin) && InMap(r.Map)).ToArray();
        var periods = data.Periods.Where(p => Includes(p.Day)).ToLookup(p => p.Run);
        var attempts = runsInScope.Where(r => r.Plugin is "patrol" or "explore")
            .Where(r => Includes(GameDay.Of(r.Started)) || periods.Contains(r.Id)).ToDictionary(r => r.Id);
        var trips = runsInScope
            .GroupBy(r => (r.Plugin, r.Map, r.Route, r.Batch, r.Slot, r.Round, Fallback: r.Batch == 0 || r.Round <= 0 ? r.Id : 0))
            .Select(group => RollUp(group, periods)).Where(t => Includes(GameDay.Of(t.First.Started))).ToArray();
        var routes = trips.Where(t => t.First.Plugin != "explore")
            .GroupBy(t => (t.First.Plugin, t.First.Map, t.First.Route, t.First.Version, t.Legacy,
                Label: t.First.Route.Length == 0 ? t.First.Label : ""))
            .Select(RouteStats).OrderByDescending(r => r.Settled).ThenBy(r => r.Label).ToArray();
        cancel.ThrowIfCancellationRequested();
        // Group across sources before filtering a specific task, as the discovery map does.
        var ranked = data.Finds.Where(m => InMap(m.Item.MapId) && Includes(GameDay.Of(m.Item.Time)))
            .OrderByDescending(m => m.Quality).ThenBy(m => m.Item.Id > 0).ThenBy(m => Math.Abs(m.Item.Id)).ToArray();
        var snapshot = Group(ranked, catalog);
        static string CaptureState(string kind, string? review, bool missed) => kind == "discovery.manual" ? "manual" :
            review == "caught" ? "caught" : missed ? "missed" : "pending";
        string State(Discovery d) => CaptureState(d.Kind, d.Review, data.Missed.Contains(d.Id));
        var finds = snapshot.Rows.Where(d => d.Kind is "discovery.special" or "discovery.egg" or "discovery.manual")
            .Where(d => d.Review != "falsePositive" && !Encounter(d) && !d.Detail.StartsWith("discovery.patrolPreview|", StringComparison.Ordinal))
            .Where(d => InPlugin(d.Source.StartsWith("farm_shiny:", StringComparison.Ordinal) ? "farm_shiny" : d.Plugin)).ToArray();
        ExplorationTotals Totals(IEnumerable<Trip> tasks, IEnumerable<Discovery> items)
        {
            var runs = tasks.ToArray();
            var rows = items.ToArray();
            return new(rows.Count(d => d.Kind == "discovery.special"), rows.Count(d => d.Kind == "discovery.egg"),
                rows.Count(d => State(d) == "caught"), rows.Count(d => State(d) == "missed"),
                rows.Count(d => State(d) == "pending"), rows.Count(d => State(d) == "manual"),
                runs.Sum(t => t.Attempts), runs.Sum(t => t.Duration), runs.Count(t => !t.Timed));
        }
        var runDays = trips.ToLookup(t => GameDay.Of(t.First.Started));
        var findDays = finds.ToLookup(d => GameDay.Of(d.Time));
        var days = runDays.Select(g => g.Key).Union(findDays.Select(g => g.Key)).OrderDescending()
            .Select(day => new ExplorationDay(day, Totals(runDays[day], findDays[day]))).ToArray();
        var maps = trips.Select(t => t.First.Map).Union(finds.Select(d => d.MapId)).Select(map =>
            new ExplorationPlace(map, Totals(trips.Where(t => t.First.Map == map), finds.Where(d => d.MapId == map))))
            .OrderByDescending(m => m.Totals.Specials).ToArray();
        cancel.ThrowIfCancellationRequested();
        var detail = snapshot with { Rows = finds.Where(d => (filter.Kind.Length == 0 || filter.Kind == d.Kind) &&
            (filter.State.Length == 0 || filter.State == State(d))).ToArray() };
        var detailDays = detail.Rows.GroupBy(d => GameDay.Of(d.Time)).OrderByDescending(group => group.Key)
            .Select(group => new ExplorationFindDay(group.Key,
                group.Count(d => d.Kind == "discovery.special"), group.Count(d => d.Kind == "discovery.egg"),
                group.Count(d => d.Kind == "discovery.manual"))).ToArray();
        var scans = CountScans(snapshot, finds, attempts, attempts.Keys.SelectMany(id => periods[id]).ToArray(), catalog);
        var page = MapPage(detail, filter.Page, 25, catalog);
        var items = page.Items.Select(d => new ExplorationFind(d, CaptureState(d.Kind, d.Review, data.Missed.Contains(d.Id)),
            d.Time.ToUnixTimeMilliseconds(), scans.Intervals.TryGetValue(d.Id, out int n) ? n : null)).ToArray();
        return new(data.Name, data.Names, GameDay.Today, days.LastOrDefault()?.Day, DateTimeOffset.Now,
            Totals(trips, finds), maps, days, routes, new(page.Total, items), detailDays,
            trips.Where(t => t.Retained).Sum(t => t.Attempts) + finds.Count(d => d.Id < 0), scans.Summary,
            FarmArchive.Build(data, filter, snapshot, catalog));
    }
}
