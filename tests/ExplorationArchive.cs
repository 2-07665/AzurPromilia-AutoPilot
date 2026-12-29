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
        DiscoveryMeasurement Find(long id, string kind, string? review = null, DateTimeOffset? at = null) =>
            new(new(id, at ?? reset.AddSeconds(-1), kind, new(10 * id, 5), "felis", "patrol:1", "", review, "patrol"), 0, null);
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
        var routeDays = Report(filter with { To = day.AddDays(1) }).Routes
            .Single(r => r.Version == "v1" && !r.Legacy).Days;
        Check(route.Days.SequenceEqual([new(day, 6)]) && routeDays.SequenceEqual([new(day, 6), new(day.AddDays(1), 1)]) &&
            Report(filter with { From = day.AddDays(1), To = null }).Routes.Single().Days.SequenceEqual([new(day.AddDays(1), 1)]),
            "route chart counts each retried trip once on its starting game day and honors the date filter");
        Check(report.Total is { Attempts: 9, Specials: 2, Eggs: 1, Caught: 1, Missed: 1, Pending: 1, Manual: 1 } &&
            report.Days.Single().Day == day && report.Maps.Single().Totals == report.Total,
            "archive totals exclude false positives and suspects, separating unreviewed and manual finds");
        Check(Report(filter with { From = day.AddDays(1), To = null }).Total.Attempts == 1 &&
            Report(filter with { State = "missed" }).Finds.Items.Single().Discovery.Id == 2 &&
            Report(filter with { Map = "charlulu" }).Days.Length == 0, "archive date, review and map filters");
        var chartData = data with
        {
            Finds = [.. data.Finds, .. Enumerable.Range(20, 26)
                .Select(id => Find(id, "discovery.manual", at: reset))]
        };
        var chartPage = resources.Summarize(chartData,
            filter with { To = day.AddDays(1), Page = 2, Kind = "discovery.manual" }, map => new(map, "", []));
        Check(Report(filter with { State = "missed" }).FindDays.Single() == new ExplorationFindDay(day, 1, 0, 0) &&
            chartPage.Finds.Total == 27 && chartPage.Finds.Items.Count == 2 && chartPage.FindDays.SequenceEqual([
                new(day.AddDays(1), 0, 0, 26), new(day, 0, 0, 1)
            ]), "find chart follows detail filters across the game-day boundary and counts all pages");

        static KiboSite Site(string id, double x, string kind = "special") => new(id, kind, "", "", x, 100, 1, false, null, []);
        var map = new KiboMap("felis", "1", [Site("a", 100), Site("b", 130), Site("c", 160), Site("egg", 110, "egg")]);
        var overnight = new ArchiveData("", [""], [data.Runs[0] with { Retained = true }, data.Runs[1]], [], [])
        {
            Periods = [new(1, day.AddDays(1), "1", 1000, 5, 1, true, [])]
        };
        var tomorrow = filter with { From = day.AddDays(1), To = day.AddDays(1) };
        var nextDay = resources.Summarize(overnight, tomorrow, _ => map);
        Check(resources.Summarize(overnight, filter, _ => map).Routes.Single() is
            { Attempts: 2, Done: 1, FirstDone: 0, Median: 3000 } && nextDay.Total.Attempts == 0 &&
            nextDay.Scans.FlightMeters == 5, "retained start owns retries while next-day travel stays on its observation day");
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
        Check(scans.Scans is { SpecialSites: 3, Hits: 1, FlightMeters: 6 } &&
            scans.Finds.Items.Single().Searches == 2 && scans.Routes.Single().Scans == 4,
            "per-day sites, retry coverage and matched intervals");
        history.Finds.Clear();
        Check(resources.Summarize(history, filter, _ => map).Scans is { Hits: 0, SpecialSites: 3 },
            "revoking a hit restores its valid negative observation");

        var farm = new ArchiveData("", [""], [Attempt(1, "task.done") with { Plugin = "farm_shiny" },
            Attempt(2, "task.done") with { Plugin = "farm" }], [], []);
        var start = reset.AddMinutes(-31);
        var line = new ActivityRecord(1, 1, "route", "line", "v1", start, start.AddMinutes(30), 1800000, "done");
        farm.Activities.Add(line);
        for (int i = 1; i <= 6; i++)
            farm.Activities.Add(line with { Sequence = i + 1, Mode = "s", Position = new(30, 60), ActiveMs = 60000,
                Result = "clear", Searched = true, Ended = start.AddMinutes(i), CooldownMs = 120000 });
        string subject = FarmStation.BossSubject("felis", "boss");
        var kill = line with { Sequence = 8, Mode = "normal", Subject = subject, ActiveMs = 30000,
            Result = "boss", Searched = true, Ended = start.AddMinutes(7) };
        farm.Activities.AddRange([kill, kill with { Sequence = 9, ActiveMs = 0 },
            kill with { Sequence = 10, Ended = start.AddMinutes(8) }]);
        farm.Completions.AddRange([new(1, subject, kill.Ended.ToUnixTimeMilliseconds()),
            new(1, subject, start.AddMinutes(8).ToUnixTimeMilliseconds())]);
        FarmReport Stats(ArchiveFilter query) => resources.Summarize(farm, query, _ => map).Farm;
        var summary = Stats(filter);
        Check(summary.Total is { Clears: 6, ClearsPerHour: 12, BossKills: 2, BossPerHour: 4, Searches: 8, Dry: 8 } &&
            summary.Timeline.Items.Count(e => e.Result == "unverified") == 1,
            "half hour of farm activity counts only receipted kills, separately from clear rounds");
        farm.Activities.Add(kill with { Sequence = 39, Mode = "s", Result = "unverified",
            Searched = false, Ended = start.AddMinutes(9) });
        var pending = Stats(filter);
        Check(pending.Total == summary.Total &&
            pending.Timeline.Items.Any(e => e is { Mode: "s", Result: "unverified", CooldownMs: 0, Interval: null }),
            "an unconfirmed boss remains visible without adding a search, clear, kill or cooldown");
        var site = summary.Stations.Single(g => g.Position != null);
        Check(Stats(filter with { FarmGroup = site.Key }).Total is { Clears: 6, ActiveMs: 360000, BossKills: 0 } &&
            site.Totals.ClearsPerHour == 60, "station time excludes transit and other sites");
        farm.Completions.Add(new(2, subject, start.AddMinutes(9).ToUnixTimeMilliseconds()));
        Check(Stats(filter).Total is { BossKills: 3, LegacyBossKills: 1, BossPerHour: 4 } &&
            Stats(filter with { Plugin = "farm" }).Total is { BossKills: 1, BossPerHour: null },
            "historical kills cannot inflate measured rates");
        const string origin = "farm_shiny:route:45";
        farm.Finds.Add(new(new(45, start.AddMinutes(10), "discovery.special", new(30, 60), "felis", origin, ""), 0, null));
        farm.Activities.AddRange([line with { Sequence = 11, Mode = "travel", Result = "found", Evidence = origin,
            ActiveMs = 0, Ended = start.AddMinutes(10) }, line with { Sequence = 12, Mode = "normal", ActiveMs = 1000,
            Result = "interrupted" }, line with { Sequence = 13, Ended = reset, Version = "v2", Result = "retry" }]);
        var hit = Stats(filter);
        Check(hit.Total is { Found: 1, Dry: 0, Interrupted: 1 } && hit.Timeline.Items.Single(e => e.Discovery != null).Interval == 9 &&
            Stats(filter with { From = null, To = null }).Lines.Length == hit.Lines.Length + 1,
            "early find includes its own round while interruption and next day retry stay separate");
        farm.Finds.Clear();
        Check(Stats(filter).Total is { Found: 0, Searches: 8, Dry: 8 }, "revoked transit find has no independent search evidence");
        for (int i = 0; i < 25; i++) farm.Activities.Add(line with { Sequence = 14 + i, Mode = "normal",
            ActiveMs = 0, Result = "unobserved" });
        var page = Stats(filter with { FarmPage = 2 });
        Check(page.Total.Unobserved == 25 && page.Timeline.Items.Count == page.Timeline.Total - 25 &&
            page.Total.Searches == 8, "timeline pagination preserves the full scope denominator");
    }
}
