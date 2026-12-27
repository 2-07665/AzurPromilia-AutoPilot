using Apap.Core;

namespace Apap.Games.AzurPromilia;

public sealed record ScanSummary(long ActiveMs, double FlightMeters, int Frames, int SpecialSites, int EggSites,
    int Hits, int Unmatched, int OpenSearch, int Skipped, DateOnly? Since);

public sealed partial class KiboResources
{
    private readonly record struct ScanKey(DateOnly Day, string Map, string Version, string Site);
    private sealed record ScanResult(ScanSummary Summary, Dictionary<long, int> Intervals);

    // A successful second pass counts for its route, but only once per natural spawn day.
    private ScanResult CountScans(DiscoverySnapshot snapshot, Discovery[] finds,
        Dictionary<long, ArchiveAttempt> attempts, ObservationPeriod[] periods, Func<string, KiboMap> catalog)
    {
        var eligible = new Dictionary<(long, DateOnly), ObservationPeriod>();
        var visits = new Dictionary<ScanKey, long>();
        var eggs = new HashSet<ScanKey>();
        var hitIds = new Dictionary<ScanKey, List<Discovery>>();
        var maps = new Dictionary<string, KiboMap>();
        KiboMap Map(string id) => maps.TryGetValue(id, out var map) ? map : maps[id] = catalog(id);
        int skipped = 0, unmatched = 0;
        foreach (var period in periods)
        {
            var map = attempts[period.Run].Map;
            if (!period.Complete || period.Frames == 0 || period.Catalog != Map(map).Version)
            {
                skipped++;
                continue;
            }
            eligible.Add((period.Run, period.Day), period);
            foreach (var site in period.Sites)
            {
                var key = new ScanKey(period.Day, map, period.Catalog, site.Id);
                if (site.Kind == "egg") eggs.Add(key);
                else if (site.Kind == "special" && (!visits.TryGetValue(key, out var first) || site.FirstMs < first))
                    visits[key] = site.FirstMs;
            }
        }
        foreach (var d in finds)
        {
            if (d.Kind != "discovery.special" || RunId(d) is not long run || !attempts.ContainsKey(run)) continue;
            var day = GameDay.Of(d.Time);
            var map = Map(d.MapId);
            if (!eligible.TryGetValue((run, day), out var period) || attempts[run].Map != d.MapId ||
                !snapshot.Measurements.TryGetValue(d.Id, out var reading) ||
                _indexes.GetValue(map, static m => new HabitatIndex(m)).Match(reading).Habitat is not { } habitat ||
                !period.Sites.Any(s => s.Kind == "special" && s.Id == habitat.Id))
            {
                unmatched++;
                continue;
            }
            var key = new ScanKey(day, d.MapId, map.Version, habitat.Id);
            if (!hitIds.TryGetValue(key, out var hits)) hitIds[key] = hits = [];
            hits.Add(d);
        }
        var intervals = new Dictionary<long, int>();
        int open = 0;
        var timeline = visits.GroupBy(v => hitIds.TryGetValue(v.Key, out var hits)
            ? hits.Min(d => d.Time.ToUnixTimeMilliseconds()) : v.Value).OrderBy(g => g.Key);
        foreach (var frame in timeline)
        {
            open += frame.Count();
            bool hit = false;
            foreach (var visit in frame)
            {
                if (!hitIds.TryGetValue(visit.Key, out var discoveries)) continue;
                foreach (var d in discoveries) intervals[d.Id] = open;
                hit = true;
            }
            if (hit) open = 0;
        }
        var known = periods.Select(p => p.Run).ToHashSet();
        var complete = periods.Where(p => p.Complete).ToArray();
        return new(new(complete.Sum(p => p.ActiveMs), complete.Sum(p => p.FlightMeters), eligible.Values.Sum(p => p.Frames),
            visits.Count, eggs.Count, hitIds.Count, unmatched, open,
            skipped + attempts.Keys.Count(id => !known.Contains(id)),
            complete.Min(p => (DateOnly?)p.Day)), intervals);
    }
}
