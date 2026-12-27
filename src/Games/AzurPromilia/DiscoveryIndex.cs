using Apap.Core;
using System.Globalization;

namespace Apap.Games.AzurPromilia;

public enum OverlaySource { Both, Patrol, Shiny }

public sealed record DiscoverySnapshot(IReadOnlyList<Discovery> Rows,
    IReadOnlyDictionary<long, DiscoveryMeasurement> Measurements)
{
    public static DateTime ScanDay(DateTimeOffset time) => GameDay.Of(time).ToDateTime(TimeOnly.MinValue);

    public static long ScanStartMs(DateTimeOffset time) => GameDay.Start(GameDay.Of(time)).ToUnixTimeMilliseconds();

    public bool Unlocated(Discovery item) => item.Unlocated || Measurements.GetValueOrDefault(item.Id)?.Proof?.Unlocated == true ||
        item.Detail.StartsWith("encounter|", StringComparison.Ordinal) &&
        item.Detail.EndsWith("|unknown", StringComparison.Ordinal);

    public Discovery[] OverlayPins(AtlasInfo atlas, bool eggs, bool special, DateTime scanDay,
        OverlaySource source = OverlaySource.Both, bool includeCaught = false) => Rows.Where(d =>
        d.MapId == atlas.Id && (string.IsNullOrEmpty(d.Review) || includeCaught && d.Review == "caught") && atlas.Contains(d.Position) &&
        (d.Source == "manual" || ScanDay(d.Time) == scanDay) &&
        (d.Kind != "discovery.special" || source == OverlaySource.Both ||
            d.Source.StartsWith("farm_shiny:", StringComparison.Ordinal) == (source == OverlaySource.Shiny)) &&
        (eggs && d.Kind == "discovery.egg" || special && d.Kind == "discovery.special") &&
        !Unlocated(d)).ToArray();

    // These pins are for drawing only. They must not enter the capture or navigation target list.
    public IEnumerable<OverlayPin> PatrolPreviews(AtlasInfo atlas, DateTime day, long run)
    {
        var source = KiboResources.Origin(run);
        foreach (var item in Rows)
            if (item.Source == source && item.MapId == atlas.Id && DisplayPreviewKind(item) is { } kind &&
                ScanDay(item.Time) == day && PreviewPoints.TryGetValue(item.Id, out var point) && atlas.Contains(point))
                yield return new(point, kind);
    }

    internal IReadOnlyDictionary<long, WorldPoint> PreviewPoints { get; init; } = new Dictionary<long, WorldPoint>();
    internal HashSet<long> FirstSightings { get; init; } = [];
    internal HashSet<long> ExpiredPreviews { get; init; } = [];
    public string? DisplayPreviewKind(Discovery item) => ExpiredPreviews.Contains(item.Id) ? null : KiboResources.PreviewKind(item);
    public bool IsFirstSighting(long id) => FirstSightings.Contains(id);
}

public sealed partial class KiboResources
{
    internal const string SuspectSpecial = "discovery.suspectSpecial", SuspectEgg = "discovery.suspectEgg";

    private static string? ConfirmedKind(string kind) => kind switch
    {
        SuspectSpecial => "discovery.special",
        SuspectEgg => "discovery.egg",
        _ => null
    };

    internal static string? PreviewKind(Discovery item) =>
        string.IsNullOrEmpty(item.Review) && item.Detail.StartsWith("discovery.patrolPreview|", StringComparison.Ordinal)
            ? ConfirmedKind(item.Kind) : null;

    private static bool WorldPreview(Discovery item) => PreviewKind(item) == "discovery.special" &&
        DiscoveryCounts.Read(item) is { World: > 0 };

    private readonly Lock _gate = new();
    private long _revision = -1;
    private DiscoverySnapshot? _snapshot;
    private RunJournal? _source;

    public DiscoverySnapshot Snapshot(RunJournal journal, Func<string, KiboMap>? catalog = null)
    {
        lock (_gate)
        {
            long revision = journal.DiscoveryRevision;
            if (_snapshot != null && journal == _source && _revision == revision) return _snapshot;
            _snapshot = Group(journal.ReadDiscoveries().ToArray(), catalog);
            _source = journal;
            _revision = revision;
            return _snapshot;
        }
    }

    internal static bool FarmSource(Discovery item) => item.Plugin == "farm" && RunId(item).HasValue;
    internal static bool Encounter(Discovery item) => FarmSource(item) && item.Detail.StartsWith("encounter|", StringComparison.Ordinal);
    internal const string ScanPrefix = "explore:";
    public static string Origin(long run, bool exploring = false) =>
        (exploring ? ScanPrefix : "patrol:") + run.ToString(CultureInfo.InvariantCulture);

    internal static long? RunId(Discovery d)
    {
        int prefix = d.Source.StartsWith(ScanPrefix, StringComparison.Ordinal) ? ScanPrefix.Length :
            d.Source.StartsWith("patrol:", StringComparison.Ordinal) ? "patrol:".Length : 0;
        return prefix > 0 && long.TryParse(d.Source.AsSpan(prefix), NumberStyles.None, CultureInfo.InvariantCulture, out long run) && run > 0
            ? run : null;
    }

    public static DiscoveryContext? Lookup(RunJournal journal, DiscoverySnapshot snapshot, long id, string mapId)
    {
        var item = snapshot.Rows.FirstOrDefault(d => d.Id == id && d.MapId == mapId);
        if (item == null) return null;
        if (RunId(item) is not { } run) return new(item, null, "", null);
        var context = journal.LookupDiscovery(item, run);
        return context != null && snapshot.Measurements.GetValueOrDefault(id)?.Proof?.Aliases is { } aliases
            ? context with { Aliases = aliases } : context;
    }

    // Live previews and older patrols have a rank-one bearing before a full survey
    // is available. Compare its bounded segment with a fix from the same pass.
    private static bool RepeatedBearing(DiscoveryMeasurement item, DiscoveryMeasurement anchor, bool unresolved)
    {
        if (item.Quality != 1 || item.Item.Source != anchor.Item.Source || FarmSource(item.Item) ||
            !item.Item.Source.StartsWith("patrol:", StringComparison.Ordinal) ||
            item.Proof is not { Estimate: { } span, Origin: { } origin, Peers.Length: 0 } ray || span.Start == span.End ||
            anchor.Proof is not { Origin: { } observer } fix) return false;
        bool live = WorldPreview(item.Item);
        if (live)
        {
            if (anchor.Quality != 2 || !WorldPreview(anchor.Item)) return false;
        }
        else if (item.Item.Kind != "discovery.special" || anchor.Quality < 100 || fix.Estimate != null ||
            anchor.Item.Review == "falsePositive" || item.Item.Review == "" ||
            item.Item.Review != null && anchor.Item.Review != "caught" ||
            DiscoveryCounts.Read(item.Item) is not { Key: "discovery.estimate", Mini: >= 3, World: >= 2 }) return false;
        long gap = Math.Max(ray.FirstMs, fix.FirstMs) - Math.Min(ray.LastMs, fix.LastMs);
        var atlas = new AtlasInfo(item.Item.MapId);
        return gap is >= 0 and <= PatrolEstimate.RevisitMs && atlas.DistanceMeters(origin, observer) >= 2 &&
            (unresolved || atlas.DistanceMeters(item.Item.Position, anchor.Item.Position) <= 12) &&
            Geometry.Distance(anchor.Item.Position, span.Start, span.End) <= (live ? 6 : 4) * atlas.UnitsPerMeter;
    }

    // Attach candidates to the strongest location, never to the last attached point. In
    // particular A--B--C cannot make A and C identical by transitive radius expansion.
    private static bool Compatible(DiscoveryMeasurement item, List<DiscoveryMeasurement> group,
        Func<DiscoveryMeasurement, string?> site, HashSet<long> unresolved)
    {
        var anchor = group[0];
        if (item.Proof?.PendingFrom != null || anchor.Proof?.PendingFrom != null) return false;
        if (item.Proof?.EggRemainder == true && anchor.Item.Kind == "discovery.egg" &&
            item.Item.Source == anchor.Item.Source) return false;
        double meters = item.Item.Position.DistanceTo(anchor.Item.Position);
        bool suspect = ConfirmedKind(item.Item.Kind) != null;
        if (item.Proof?.Unlocated == true || anchor.Proof?.Unlocated == true) return false;
        bool unknown = unresolved.Contains(item.Item.Id);
        bool bearing = RepeatedBearing(item, anchor, unknown);
        if (meters > 8 && !bearing && !unknown && !(suspect && unresolved.Contains(anchor.Item.Id))) return false;
        foreach (var prior in group)
        {
            if (item.Proof is not { } a || prior.Proof is not { } b) continue;
            if (a.Peers?.Contains(b.Track) == true || b.Peers?.Contains(a.Track) == true ||
                a.Aliases?.Any(id => b.Peers?.Contains(id) == true) == true ||
                b.Aliases?.Any(id => a.Peers?.Contains(id) == true) == true) return false;
        }
        if (item.Item.Kind == "discovery.special" && item.Item.Source != anchor.Item.Source &&
            (item.ContinuationStart.HasValue || group.Any(p => p.ContinuationStart.HasValue)))
        {
            var atlas = new AtlasInfo(item.Item.MapId);
            return item.ContinuationStart is { } entry && site(item) is { } habitat &&
                group.All(p => p.ContinuationStart is { } earlier && p.Item.Source != item.Item.Source &&
                    atlas.DistanceMeters(entry, earlier) <= 3 && atlas.DistanceMeters(item.Item.Position, p.Item.Position) <= 6 &&
                    site(p) == habitat);
        }
        if (bearing) return true;
        if (unknown || unresolved.Contains(anchor.Item.Id))
        {
            // Adjacent replay frames of a stationary rim marker can share a hint. Do not
            // infer identity from two intersecting bearings or a common midpoint.
            if (suspect && item.Item.Source == anchor.Item.Source &&
                item.Proof is { Estimate: { } one } x && anchor.Proof is { } y &&
                // Compare the distance between observation intervals. A replay frame in the
                // middle of a 22-second track is concurrent, even if both endpoints are far away.
                Math.Max(x.FirstMs, y.FirstMs) - Math.Min(x.LastMs, y.LastMs) <= 8000)
            {
                if (unknown && unresolved.Contains(anchor.Item.Id))
                    return y.Estimate is { } two && one.Start.DistanceTo(two.Start) <= 4 && one.End.DistanceTo(two.End) <= 4;
                return unknown
                    ? Geometry.Distance(anchor.Item.Position, one.Start, one.End) <= 3
                    : y.Estimate is { } ray && Geometry.Distance(item.Item.Position, ray.Start, ray.End) <= 3;
            }
            // Midpoints are display hints. Their proximity alone cannot identify a target.
            return item.Proof is { Estimate: { } span } preview && anchor.Proof is { Estimate: null } measured &&
                item.Item.Source == anchor.Item.Source &&
                measured.FirstMs - preview.LastMs is >= 0 and <= 8000 &&
                Geometry.Distance(anchor.Item.Position, span.Start, span.End) <= 3;
        }
        if (meters <= 4) return true;
        if (item.Item.Kind != "discovery.special" || item.Quality < 201 || anchor.Quality < 201) return false;
        // A better fix from another lap may replace the anchor. Keep the original lap's
        // handoff evidence, but never grow the eight-metre radius around the best fix.
        if (group.Any(prior => prior.Item.Position.DistanceTo(anchor.Item.Position) <= 4 && Handoff(item, prior))) return true;
        return meters <= 6 && item.Item.Source != anchor.Item.Source &&
            item.Proof != null && anchor.Proof != null &&
            site(item) is { } id && site(anchor) == id;
    }

    private static bool Handoff(DiscoveryMeasurement item, DiscoveryMeasurement anchor)
    {
        double meters = item.Item.Position.DistanceTo(anchor.Item.Position);
        // A moving special can drift beyond the ordinary radius. Require a continuous
        // handoff between two independent near-field observations in the same run.
        if (meters > 8 || item.Item.Source != anchor.Item.Source ||
            item.Quality < 200 || anchor.Quality < 200 ||
            item.Proof is not { } one || anchor.Proof is not { } two) return false;
        var (before, after) = one.FirstMs < two.FirstMs ? (one, two) : (two, one);
        if (after.FirstMs - before.LastMs is not (>= 0 and <= 3500) ||
            before.LastPoint is not { } p || after.FirstPoint is not { } q) return false;
        // Nearby tracks can move several metres while the player brakes for a second look.
        // Keep the stricter continuity requirement for more distant centres.
        return p.DistanceTo(q) <= (meters <= 6 ? 6 : 2.5);
    }

    private const double MaxMarkerShift = 14;

    // During a close approach the marker can jump away from the player. More frames
    // after that jump improve the rank but do not make the shifted fix a better anchor.
    private static bool Reacquired(DiscoveryMeasurement original, DiscoveryMeasurement later, HabitatIndex index)
    {
        if (original.ContinuationAnchor == later.Item.Id || original.SeparateFrom == later.Item.Id ||
            original.Quality is < 201 or > 208 || later.Quality is < 201 or > 208 ||
            original.Proof is not { Peers.Length: 0, Origin: { } start, LastPoint: { } last } a ||
            later.Proof is not { Peers.Length: 0, Origin: { } end, FirstPoint: { } first } b ||
            b.FirstMs - a.LastMs is not (> 0 and <= 3500)) return false;
        var fix = original.Item.Position;
        double distance = end.DistanceTo(fix);
        return fix.DistanceTo(later.Item.Position) is > 6 and <= MaxMarkerShift &&
            last.DistanceTo(fix) <= 2 && last.DistanceTo(first) <= MaxMarkerShift &&
            start.DistanceTo(fix) >= 28 && distance <= 15 && end.DistanceTo(first) >= distance + 4 &&
            index.SameHabitat(original, later.Item.Position);
    }

    // Input is ordered by measurement quality descending, then by stable record id.
    internal DiscoverySnapshot Group(IReadOnlyList<DiscoveryMeasurement> ranked,
        Func<string, KiboMap>? catalog = null)
    {
        var indexes = new Dictionary<string, HabitatIndex>();
        HabitatIndex? Index(string map)
        {
            if (catalog == null) return null;
            if (!indexes.TryGetValue(map, out var index))
                indexes[map] = index = _indexes.GetValue(catalog(map), static m => new HabitatIndex(m));
            return index;
        }
        string? Site(DiscoveryMeasurement obs) => Index(obs.Item.MapId)?.Match(obs).Habitat?.Id;
        // Superseded patrol previews remain recoverable. Scope aliases to one attempt and scan day.
        var superseded = ranked.Where(r => r.Item.Review != "falsePositive" && r.Proof?.Aliases is { Length: > 0 })
            .SelectMany(r => r.Proof!.Aliases!.Select(id =>
                (r.Item.Source, r.Item.MapId, DiscoverySnapshot.ScanDay(r.Item.Time), id))).ToHashSet();
        var estimates = ranked.Where(r => r.Proof is { Estimate: not null, Unlocated: false })
            .ToLookup(r => (DiscoverySnapshot.ScanDay(r.Item.Time), r.Item.MapId, r.Item.Source, r.Item.Kind,
                WorldPreview(r.Item)), r => r.Proof!);
        var unresolved = new HashSet<long>();
        var days = new Dictionary<(DateTime, string, string, bool), List<List<DiscoveryMeasurement>>>();
        var visible = new List<Discovery>();
        var first = new HashSet<long>();
        var locations = new Dictionary<long, DiscoveryMeasurement>();
        var views = new Dictionary<(DateTime, string, string, bool), WorldPoint>();
        foreach (var reading in ranked)
        {
            var obs = reading;
            var d = obs.Item;
            if (Encounter(d) || RunId(d) == null ||
                d.Kind is not ("discovery.egg" or "discovery.special" or SuspectSpecial or SuspectEgg))
            {
                visible.Add(d);
                first.Add(d.Id);
                continue;
            }
            var day = DiscoverySnapshot.ScanDay(d.Time);
            if (d.Review == null && d.Detail.StartsWith("discovery.patrolPreview|", StringComparison.Ordinal) &&
                obs.Proof is { } provisional && superseded.Contains((d.Source, d.MapId, day, provisional.Track))) continue;
            if (obs.Proof is { Image: { Length: > 0 } image, Origin: { } origin })
            {
                var view = (day, d.MapId, image, FarmSource(d));
                if (views.TryGetValue(view, out var actual) && actual.DistanceTo(origin) > 4) continue;
                views.TryAdd(view, origin);
            }
            var key = (day, d.MapId, d.Kind, FarmSource(d));
            if (obs.Proof is { Estimate: { } span, Unlocated: false } preview)
            {
                bool live = WorldPreview(d);
                if (span.Start != span.End && d.Kind is ("discovery.special" or SuspectSpecial) &&
                    (live || !d.Detail.StartsWith("discovery.patrol", StringComparison.Ordinal)) &&
                    Index(d.MapId)?.UniqueSite(preview, estimates[(day, d.MapId, d.Source, d.Kind, live)], live) is { } site)
                    obs = obs with { Item = d with { Position = site } };
                else if (span.Start != span.End) unresolved.Add(d.Id);
            }
            if (!days.TryGetValue(key, out var groups)) days[key] = groups = [];
            var options = groups.Where(g => Compatible(obs, g, Site, unresolved)).Take(2).ToArray();
            // A clipped bearing compatible with two measured sites cannot identify either.
            // Retain the raw row without adding a third marker between the sites.
            if (options.Length > 1 && obs.Proof?.Estimate == null && obs.Quality < 200 &&
                options.All(g => g[0].Quality >= 200)) continue;
            if (options.Length == 1) options[0].Add(obs);
            else groups.Add([obs]);
        }
        // Resolve isolated shifts only after normal grouping so they can never bridge two sites.
        foreach (var ((_, map, kind, farm), groups) in days)
        {
            if (farm || kind != "discovery.special" || groups.Count < 2 || Index(map) is not { } index) continue;
            var byRun = groups.SelectMany(g => g.Select(m => (Group: g, Reading: m)))
                .ToLookup(pair => pair.Reading.Item.Source);
            foreach (var candidate in groups)
            {
                if (candidate is not [var later] || !later.Item.Source.StartsWith("patrol:", StringComparison.Ordinal)) continue;
                var prior = byRun[later.Item.Source]
                    .Where(pair => pair.Group.Count > 0 && pair.Group != candidate && Reacquired(pair.Reading, later, index))
                    .Select(pair => pair.Group).Distinct().Take(2).ToArray();
                if (prior is not [var original]) continue;
                original.Add(later);
                candidate.Clear();
            }
        }
        foreach (var ((day, map, kind, farm), groups) in days)
        foreach (var group in groups.Where(g => g.Count > 0))
        {
            // Confirmations win regardless of insertion order. Never attach a suspect's
            // review state, quality or evidence to an independently confirmed record.
            if (ConfirmedKind(kind) is { } confirmed)
            {
                if (days.TryGetValue((day, map, confirmed, farm), out var known) &&
                    known.Where(g => g.Count > 0 && group.All(m => Compatible(m, g, Site, unresolved)))
                        .Take(2).Count() == 1) continue;
            }
            else first.Add(group.Min(m => m.Item.Id));
            // Preserve the review target (including an explicit undo) when a better fix arrives.
            var latest = group.All(m => m.ContinuationStart.HasValue)
                ? group.OrderByDescending(m => m.Item.Time).ThenByDescending(m => m.Item.Id).First() : null;
            var chosen = group.FirstOrDefault(m => m.Item.Review != null) ?? latest ??
                (ConfirmedKind(kind) == null ? null : group.FirstOrDefault(m => !unresolved.Contains(m.Item.Id))) ?? group[0];
            visible.Add(chosen.Item);
            if (kind != "discovery.egg") locations[chosen.Item.Id] = chosen;
        }
        var rows = visible.OrderByDescending(x => x.Time).ThenByDescending(x => x.Id).ToArray();
        // A newer world-backed preview takes over the live display from a stale bearing.
        // The old bearing is still available to the route solver and the suspect list.
        var worldPreviews = rows.Where(WorldPreview).ToLookup(d => (d.Source, d.MapId, DiscoverySnapshot.ScanDay(d.Time)), d => d.Time);
        var expired = rows.Where(d => PreviewKind(d) == "discovery.special" &&
            locations.GetValueOrDefault(d.Id)?.Quality == 1 &&
            worldPreviews[(d.Source, d.MapId, DiscoverySnapshot.ScanDay(d.Time))].Any(t =>
                (t - d.Time).TotalMilliseconds > PatrolEstimate.RevisitMs)).Select(d => d.Id).ToHashSet();
        // Project only after grouping. Raw coordinates, proofs and the two review passes
        // must not inherit a provisional site, even when two tracks share one live pin.
        var points = new Dictionary<long, WorldPoint>();
        var shown = new HashSet<(DateTime Day, string Map, string Source, string Kind, WorldPoint Point)>();
        foreach (var item in rows)
        {
            if (expired.Contains(item.Id) || PreviewKind(item) is not { } kind || !locations.TryGetValue(item.Id, out var reading)) continue;
            var day = DiscoverySnapshot.ScanDay(item.Time);
            bool live = WorldPreview(item);
            // Grouping already resolved these bearings against the world-backed time window.
            // Rechecking them as single minimap sightings can discard a valid intersection.
            var projected = live && !unresolved.Contains(item.Id) &&
                reading.Proof is { Estimate: { } span, Unlocated: false } && span.Start != span.End
                ? item.Position
                : Index(item.MapId)?.PatrolPoint(reading, estimates[(day, item.MapId, item.Source, item.Kind, live)]);
            if (projected is not { } point || !shown.Add((day, item.MapId, item.Source, kind, point))) continue;
            points.Add(item.Id, point);
        }
        return new(Array.AsReadOnly(rows), locations.AsReadOnly())
            { FirstSightings = first, ExpiredPreviews = expired, PreviewPoints = points.AsReadOnly() };
    }
}
