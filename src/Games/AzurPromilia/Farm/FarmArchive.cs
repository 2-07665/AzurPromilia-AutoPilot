using Apap.Core;

namespace Apap.Games.AzurPromilia;

public sealed record FarmTotals(long ActiveMs, int Searches, int Found, int Dry, int Clears, int BossKills,
    int LegacyBossKills, int Interrupted, int Unobserved, double? ClearsPerHour, double? SearchesPerHour, double? BossPerHour);
public sealed record FarmGroup(string Key, string Name, string Map, WorldPoint? Position, int Layer,
    string? Version, FarmTotals Totals);
public sealed record FarmEntry(DateTimeOffset Time, string Map, string Line, string? Site, WorldPoint? Position, long DurationMs,
    string? Mode, string Result, long ActiveMs, long CooldownMs, int? Interval, MappedDiscovery? Discovery);
public sealed record FarmReport(FarmTotals Total, FarmGroup[] Lines, FarmGroup[] Stations, ResultPage<FarmEntry> Timeline,
    int LegacyRuns, int EarlierClears);

internal static class FarmArchive
{
    private sealed record Row(ActivityRecord Item, string Map, string? Station, string? SiteName, Discovery? Find = null)
    {
        public string RouteKey => $"line:{Map}:{Item.Line}:{Item.Version}";
        public bool Line => Item.Mode == null;
    }

    private static FarmTotals Count(IEnumerable<Row> rows, bool station, Dictionary<Row, int>? intervals = null)
    {
        long active = 0;
        int searches = 0, hits = 0, dry = 0, cleared = 0, boss = 0, legacy = 0, interrupted = 0, unobserved = 0;
        foreach (var row in rows)
        {
            var item = row.Item;
            if (station || row.Line) active += item.ActiveMs;
            if (row.Line) continue;
            switch (item.Result)
            {
                case "boss": boss++; break;
                case "legacyBoss": legacy++; break;
                case "clear": cleared++; break;
                case "interrupted": interrupted++; break;
                case "unobserved": unobserved++; break;
            }
            if (!item.Searched && item.Result != "found") continue;
            searches++;
            dry++;
            if (item.Result != "found") continue;
            hits++;
            if (intervals != null) intervals[row] = dry;
            dry = 0;
        }
        double? Rate(int count) => active > 0 ? count * 3600000d / active : null;
        return new(active, searches, hits, dry, cleared, boss + legacy, legacy, interrupted, unobserved,
            Rate(cleared), Rate(searches), Rate(boss));
    }

    public static FarmReport Build(ArchiveData data, ArchiveFilter filter, DiscoverySnapshot snapshot,
        Func<string, KiboMap> catalog)
    {
        var runs = data.Runs.Where(r => (r.Plugin is "farm" or "farm_shiny") &&
            (filter.Plugin.Length == 0 || filter.Plugin == r.Plugin) && (filter.Map.Length == 0 || filter.Map == r.Map))
            .ToDictionary(r => r.Id);
        bool Included(DateTimeOffset time) => !(GameDay.Of(time) < filter.From || GameDay.Of(time) > filter.To);
        var bosses = new Dictionary<string, KiboSite>();
        foreach (var map in runs.Values.Select(r => r.Map).Where(id => id.Length > 0).Distinct())
            foreach (var site in catalog(map).Sites.Where(s => s.Kind == "boss"))
                bosses[FarmStation.BossSubject(map, site.Id)] = site;
        var evidence = new Dictionary<string, Discovery>();
        foreach (var reading in data.Finds)
        {
            var d = reading.Item;
            if (d.Kind != "discovery.special" || d.Review == "falsePositive") continue;
            if (d.Source.StartsWith("farm_shiny:", StringComparison.Ordinal)) evidence[d.Source] = d;
            else if (KiboResources.Encounter(d) && reading.Proof != null) evidence[reading.Proof.Track] = d;
        }
        // Both boss combat paths finish through CompleteAction. Consume the exact receipt once.
        var receipts = data.Completions.Where(c => runs.TryGetValue(c.Run, out var run) &&
            c.Subject.StartsWith($"farm/{run.Map}/", StringComparison.Ordinal) && Included(DateTimeOffset.FromUnixTimeMilliseconds(c.At)))
            .ToHashSet();
        var events = new List<Row>();
        var logged = new HashSet<long>();
        foreach (var current in data.Activities)
        {
            if (!runs.TryGetValue(current.Run, out var run) || !Included(current.Ended)) continue;
            var item = current;
            var subject = item.Subject;
            string? siteName = subject == null ? null : bosses.GetValueOrDefault(subject)?.Label ?? subject;
            string? station = subject ?? (item.Position is { } p
                ? FormattableString.Invariant($"site:{run.Map}:{item.Layer}:{p.X:R}:{p.Y:R}") : null);
            Discovery? discovery = null;
            if (item.Mode == null)
            {
                logged.Add(run.Id);
                if (item.Result == "ended" || item.Result == "running" && run.Status != "task.running")
                    item = item with { Result = run.Status };
            }
            else if (item.Result == "interrupted" && run.Status == "task.running")
                item = item with { Result = "searching" };
            else if (item.Result == "boss" && (subject == null ||
                !receipts.Remove(new(run.Id, subject, item.Ended.ToUnixTimeMilliseconds()))))
                item = item with { Result = "unverified", Searched = false };
            else if (item.Result == "found" && !evidence.TryGetValue(item.Evidence ?? "", out discovery))
                item = item with { Result = "withdrawn" };
            events.Add(new(item, run.Map, station, siteName, discovery));
        }
        foreach (var receipt in receipts)
        {
            var run = runs[receipt.Run];
            var time = DateTimeOffset.FromUnixTimeMilliseconds(receipt.At);
            var boss = bosses.GetValueOrDefault(receipt.Subject);
            var item = new ActivityRecord(run.Id, 0, run.Route, run.Label, run.Version, time, time, 0, "legacyBoss",
                boss == null ? null : new(boss.X, boss.Y), Subject: receipt.Subject, Mode: "legacy");
            events.Add(new(item, run.Map, receipt.Subject, boss?.Label ?? receipt.Subject));
        }
        var sorted = events.OrderBy(e => e.Item.Ended).ThenBy(e => e.Item.Run).ThenBy(e => e.Item.Sequence).ToArray();
        var lines = sorted.GroupBy(e => e.RouteKey).Select(g => new FarmGroup(g.Key, g.First().Item.Label,
            g.First().Map, null, 0, g.First().Item.Version, Count(g, false))).OrderByDescending(g => g.Totals.ActiveMs).ToArray();
        var stations = sorted.Where(e => e.Station != null).GroupBy(e => e.Station!).Select(g =>
        {
            var first = g.First();
            return new FarmGroup(g.Key, first.SiteName ?? "", first.Map, first.Item.Position, first.Item.Layer,
                null, Count(g, true));
        }).OrderByDescending(g => g.Totals.Searches).ThenByDescending(g => g.Totals.BossKills).ToArray();
        var selected = sorted.Where(e => filter.FarmGroup.Length == 0 || e.RouteKey == filter.FarmGroup ||
            e.Station == filter.FarmGroup).ToArray();
        var intervals = new Dictionary<Row, int>();
        var total = Count(selected, filter.FarmGroup.Length > 0 && !filter.FarmGroup.StartsWith("line:", StringComparison.Ordinal), intervals);
        int offset = Math.Clamp(filter.FarmPage - 1, 0, int.MaxValue / 25) * 25;
        var timeline = selected.Reverse().Skip(offset).Take(25).Select(row =>
        {
            var entry = row.Item;
            return new FarmEntry(entry.Ended, row.Map, entry.Label, row.SiteName, entry.Position,
                Math.Max(0, (long)(entry.Ended - entry.Started).TotalMilliseconds), entry.Mode,
                entry.Result, entry.ActiveMs, entry.CooldownMs, intervals.TryGetValue(row, out var count) ? count : null,
                row.Find is { } found ? MappedDiscovery.From(found, snapshot, KiboAssociation.None) : null);
        }).ToArray();
        return new(total, lines, stations, new(selected.Length, timeline),
            runs.Values.Count(r => Included(r.Started) && !logged.Contains(r.Id)),
            data.EarlierEvents.Count(e => e.Scope == "farm_shiny" && Included(e.Time)));
    }
}
