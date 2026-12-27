using Apap.Core;
using Apap.Games.AzurPromilia;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void ExplorationArchiveChecks()
    {
        var atlas = new AtlasInfo("felis", "1", 500, 500, .25);
        var travel = new MeasuredTravel(atlas);
        Check(travel.Add(1, 100, 0, new(20, 100), true) == default &&
            travel.Add(1, 300, 0, new(23, 104), true) == (200, 5) &&
            travel.Add(1, 350, 0, new(23, 108), false) == (50, 0), "only continuous flight contributes distance");
        Check(travel.Add(1, 2500, 0, new(160, 105), true) == default &&
            travel.Add(1, 2550, 1, new(164, 105), true) == default &&
            travel.Add(2, 2650, 1, new(165, 105), true) == default, "pose gaps, reset and new capture disconnect travel");
        var day = new DateOnly(2026, 12, 1);
        var reset = GameDay.Start(day.AddDays(1));
        ArchiveAttempt Attempt(long id, string status) => new(id, reset.AddMinutes(-1), "patrol", "line", "felis",
            "line", "v1", status, 1000, 10, 10, id, 0, 1, 0, false);
        DiscoveryMeasurement Find(long id, string kind, string? review = null) =>
            new(new(id, reset.AddSeconds(-1), kind, new(10 * id, 5), "felis", "patrol:1", "", review, "patrol"), 0, null);
        var data = new ArchiveData("", [""], [
            Attempt(1, "task.failed"),
            Attempt(2, "task.done") with { Batch = 1, Retry = 1, Started = reset, Duration = 2000 },
            Attempt(3, "task.done"), Attempt(4, "task.partial"), Attempt(5, "task.stopped"),
            Attempt(6, "task.done") with { Goal = 8 }, Attempt(7, "task.unavailable"),
            Attempt(8, "task.done") with { Version = "v2" }, Attempt(9, "task.done") with { Batch = 0 },
            Attempt(10, "task.done") with { Started = reset }
        ], [Find(1, "discovery.special", "caught"), Find(2, "discovery.special"), Find(3, "discovery.egg"),
            Find(4, "discovery.egg", "falsePositive"), Find(5, "discovery.suspectSpecial"), Find(6, "discovery.manual")], [2]);
        var resources = new KiboResources();
        var filter = new ArchiveFilter(day, day, "", "", false, 1);
        ExplorationReport Report(ArchiveFilter query) => resources.Summarize(data, query, map => new(map, "", []));
        var report = Report(filter);
        var route = report.Routes.Single(r => r.Version == "v1" && !r.Legacy);
        Check(report.Routes.Length == 3 && route is { Settled: 4, Attempts: 7, Done: 2, FirstDone: 1,
            Partial: 2, Stopped: 1, Unavailable: 1, Median: 2000, P90: 3000 },
            "archive groups retries across reset, isolates versions and separates legacy attempts");
        Check(report.Total is { Attempts: 9, Specials: 2, Eggs: 1, Caught: 1, Missed: 1, Pending: 1, Manual: 1 } &&
            report.Days.Single().Day == day && report.Maps.Single().Totals == report.Total,
            "archive totals exclude false positives and suspects, separating unreviewed and manual finds");
        Check(Report(filter with { From = day.AddDays(1), To = null }).Total.Attempts == 1 &&
            Report(filter with { State = "missed" }).Finds.Items.Single().Discovery.Id == 2 &&
            Report(filter with { Map = "charlulu" }).Days.Length == 0, "archive date, review and map filters");

        static KiboSite Site(string id, double x, string kind = "special") => new(id, kind, "", "", x, 100, 1, false, null, []);
        var map = new KiboMap("felis", "1", [Site("a", 100), Site("b", 130), Site("c", 160), Site("egg", 110, "egg")]);
        var coverage = new SiteCoverage(map, atlas);
        var visible = new List<(string Id, string Kind)>();
        coverage.Observe(new(130, 100), .5, visible);
        Check(visible.Count == 3 && !visible.Any(s => s.Id == "b"), "arrow occlusion is outside usable minimap area");
        coverage.Observe(new(50, 100), .5, visible);
        Check(visible.Count == 0, "no interpolated scans across a position gap");
        var stamp = reset.AddSeconds(-10).ToUnixTimeMilliseconds();
        SiteObservation Visit(string id, long ms) => new(id, "special", stamp + ms, stamp + ms + 1, 100);
        var history = new ArchiveData("", [""], [Attempt(1, "task.failed"), Attempt(2, "task.done") with { Batch = 1, Retry = 1 },
            Attempt(3, "task.done")], [new(new(55, reset.AddSeconds(-5), "discovery.special", new(100, 100), "felis", "patrol:2", ""), 205, null)], [])
        {
            Periods = [new(1, day, "1", 1000, 3, 100, true, [Visit("a", 100), Visit("b", 100)]),
                new(2, day, "1", 1000, 2, 100, true, [Visit("a", 5000)]),
                new(3, day, "1", 1000, 1, 100, true, [Visit("a", 7000), Visit("c", 7000)])]
        };
        var scans = resources.Summarize(history, filter, _ => map);
        Check(scans.Scans is { SpecialSites: 3, Hits: 1, OpenSearch: 1, FlightMeters: 6 } &&
            scans.Finds.Items.Single().Searches == 2 && scans.Routes.Single().Scans == 4,
            "per-day sites, retry coverage, matched intervals and remaining observed misses");
        history.Finds.Clear();
        Check(resources.Summarize(history, filter, _ => map).Scans is { Hits: 0, OpenSearch: 3 },
            "revoking a hit restores its valid negative observation");
    }
}
