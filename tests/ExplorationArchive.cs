using Apap.Core;
using Apap.Games.AzurPromilia;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void ExplorationArchiveChecks()
    {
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
    }
}
