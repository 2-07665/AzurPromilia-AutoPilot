using Apap.Core;

namespace Apap.Games.AzurPromilia;

// One map and game day. Retain only samples with positive evidence. An empty
// frame may mean the scan expired, the player was too high or the HUD was hidden.
internal sealed class PatrolSpecialReview(AtlasInfo atlas)
{
    private const string Special = "discovery.special";
    private const double ObserveMeters = 70, VisibleAfterSightingMeters = 100, BearingMeters = 7, RoamMeters = 12;
    private readonly Dictionary<(string Source, int Segment, string Track), long> _firstSeen = [];
    private readonly List<Sight> _sights = [];
    private readonly record struct Sight(string Source, double Scale, PatrolSample Frame);
    private sealed record Target(long Id, string Source, WorldPoint Point, int Quality, DiscoveryProof Proof, bool Hint = false)
    {
        public bool Owns(string track) => Proof.Track == track || Proof.Aliases?.Contains(track) == true;
        public bool Separate(Target other) => Source == other.Source &&
            (Proof.Peers?.Any(other.Owns) == true || other.Proof.Peers?.Any(Owns) == true);
    }

    public void Add(string source, double scale, IEnumerable<PatrolSample> frames)
    {
        foreach (var frame in frames)
        {
            if (frame.DuringSwitch || !frame.Marks.Any(m => m.Kind == Special)) continue;
            _sights.Add(new(source, scale, frame));
            foreach (var mark in frame.Marks)
            {
                if (mark.Kind != Special || !Reliable(frame, mark)) continue;
                var key = (source, frame.Segment, mark.Track);
                if (!_firstSeen.TryGetValue(key, out long ms) || frame.CapturedMs < ms)
                    _firstSeen[key] = frame.CapturedMs;
            }
        }
    }

    private static bool Reliable(PatrolSample frame, PatrolMark mark) =>
        frame.Confidence >= .55 && mark.Radius is >= 1 and <= 74 &&
        (mark.Score >= .68 || mark.Verified && mark.InWorld);

    // The longer HUD range only applies after this individual was seen in
    // this flight segment. Later fixes and other routes cannot backdate it.
    private bool InCountRange(Sight sight, Target target)
    {
        var frame = sight.Frame;
        double distance = atlas.DistanceMeters(frame.Position, target.Point);
        if (distance <= ObserveMeters) return true;
        if (distance > VisibleAfterSightingMeters || sight.Source != target.Source) return false;
        bool Earlier(string track) => _firstSeen.TryGetValue((sight.Source, frame.Segment, track), out long at) &&
            at < frame.CapturedMs;
        return Earlier(target.Proof.Track) || target.Proof.Aliases?.Any(Earlier) == true;
    }

    // A clipped icon supplies a bearing, never a distance to the midpoint of the ray.
    private bool Supports(Sight sight, PatrolMark mark, WorldPoint p, double meters)
    {
        var origin = sight.Frame.Position;
        double r = mark.Radius;
        if (r is not (>= 1 and <= 74)) return false;
        double x = p.X - origin.X, y = p.Y - origin.Y;
        double slack = meters * atlas.UnitsPerMeter;
        if (mark.Direct) return double.Hypot(x - mark.Dx * sight.Scale, y - mark.Dy * sight.Scale) <= slack;
        double along = (x * mark.Dx + y * mark.Dy) / r;
        return along >= PatrolMark.ClipRadius * sight.Scale - slack &&
            Math.Abs(x * mark.Dy - y * mark.Dx) / r <= slack &&
            atlas.DistanceMeters(origin, p) <= (mark.Range is int range
                ? PatrolEstimate.RangeLimit(range) : PatrolEstimate.MaxRangeMeters);
    }

    // Require distinct views of one attributable icon, not just the absence of
    // a second detection. An unrelated icon on the other side need not block it.
    private bool Single(Target a, List<Target> group)
    {
        var b = group[0];
        int votes = 0, contact = 0;
        var images = new HashSet<string>();
        bool moved = false, sawA = false, sawB = false;
        WorldPoint first = default;
        foreach (var sight in _sights)
        {
            var frame = sight.Frame;
            if (!InCountRange(sight, a) || !InCountRange(sight, b)) continue;
            PatrolMark? single = null;
            foreach (var mark in frame.Marks)
            {
                double tolerance = mark.Direct ? 6 : BearingMeters;
                if (mark.Kind != Special || !Supports(sight, mark, a.Point, tolerance) &&
                    !Supports(sight, mark, b.Point, tolerance)) continue;
                if (single != null) return false;
                single = mark;
            }
            if (single == null || !Reliable(frame, single) || frame.WorldSpecials > frame.Specials) continue;
            bool ownA = a.Source == sight.Source && a.Owns(single.Track);
            bool ownB = group.Any(t => !t.Hint && t.Source == sight.Source && t.Owns(single.Track));
            if (!ownA && !ownB) continue;
            if (frame.Image is { Length: > 0 } image && !images.Add(image)) continue;
            sawA |= ownA && single.Direct;
            sawB |= ownB && single.Direct;
            if (ownB && single.Direct && Supports(sight, single, a.Point, 3)) contact++;
            if (votes++ == 0) first = frame.Position;
            else moved |= atlas.DistanceMeters(first, frame.Position) >= 2;
        }
        if (votes < 3 || !moved || !sawB || !sawA) return false;
        return !a.Hint || contact >= 3 ||
            group.Any(p => !p.Hint && atlas.DistanceMeters(a.Point, p.Point) <= 6);
    }

    // The journal keeps the last direct fix. Recover earlier measurements from
    // the actual views, including those merged under a different track ID.
    private WorldPoint[] MeasuredPoints(List<Target> group)
    {
        var points = new List<WorldPoint> { group[0].Point };
        foreach (var sight in _sights)
        {
            var frame = sight.Frame;
            foreach (var mark in frame.Marks)
            {
                if (mark.Kind != Special || !mark.Direct || !Reliable(frame, mark) ||
                    !group.Any(t => !t.Hint && t.Source == sight.Source && t.Owns(mark.Track))) continue;
                var p = new WorldPoint(frame.Position.X + mark.Dx * sight.Scale, frame.Position.Y + mark.Dy * sight.Scale);
                if (atlas.DistanceMeters(p, group[0].Point) <= RoamMeters && points.All(q => atlas.DistanceMeters(p, q) >= 1))
                    points.Add(p);
            }
        }
        return [.. points];
    }

    private readonly record struct Vote(Sight Sight, Target? Owner, bool Extra);

    private bool Consistent(IEnumerable<Sight> observations, int total)
    {
        // A few bad bearings are tolerable, but isolated hits on opposite sides
        // of a reset or a long gap cannot supply each other with parallax.
        int count = 0, streak = 0;
        Sight? previous = null;
        WorldPoint start = default;
        bool continuous = false;
        foreach (var sight in observations)
        {
            var frame = sight.Frame;
            count++;
            if (previous is not { } prior || prior.Source != sight.Source || prior.Frame.Segment != frame.Segment ||
                frame.CapturedMs - prior.Frame.CapturedMs is <= 0 or > 3500)
            {
                start = frame.Position;
                streak = 0;
            }
            previous = sight;
            if (++streak >= 3 && atlas.DistanceMeters(start, frame.Position) >= 2) continuous = true;
        }
        return continuous && count * 5 >= total * 4;
    }

    // Only simultaneous coverage counts. AB and BC on different stretches
    // cannot establish a limit for ABC. Include frames inside additional
    // circles when checking the peak for any subset.
    private void ReviewOverlap(Target[] ranked, Dictionary<long, long> links,
        HashSet<long> uncertain, CancellationToken cancel)
    {
        var candidates = ranked.Where(t => !links.ContainsKey(t.Id))
            .OrderBy(t => t.Hint || uncertain.Contains(t.Id)).ToArray();
        if (candidates.Length < 2) return;

        var fragments = ranked.ToLookup(t => links.GetValueOrDefault(t.Id, t.Id));
        var frames = _sights.Where(s => s.Frame.Confidence >= .55 && (s.Frame.WorldSpecials ?? 0) <= s.Frame.Specials)
            .Select(s => (Sight: s, Inside: candidates.Where(t =>
                atlas.DistanceMeters(s.Frame.Position, t.Point) <= ObserveMeters).ToArray()))
            .Where(v => v.Inside.Length > 1).ToArray();
        var kept = new Dictionary<Target, List<Target>>();
        foreach (var t in candidates)
        {
            cancel.ThrowIfCancellationRequested();
            var members = fragments[t.Id].ToList();
            var shared = frames.Where(v => v.Inside.Contains(t)).ToArray();
            var circles = shared.Select(v => v.Inside.Where(kept.ContainsKey).ToArray())
                .Where(g => g.Length > 0).DistinctBy(g => string.Join(',', g.Select(p => p.Id)))
                .OrderByDescending(g => g.Length);
            foreach (var group in circles)
            {
                var common = shared.Where(v => group.All(v.Inside.Contains)).Select(v => v.Sight).ToArray();
                // One extra icon in a single shared frame protects the extra
                // individual, even if every other frame has a smaller count.
                int peak = common.Max(s => s.Frame.Specials);
                if (peak >= group.Length + 1) continue;
                var images = new HashSet<string>();
                var usable = common.Where(s => s.Frame.Marks.Any(m => m.Kind == Special && Reliable(s.Frame, m)) &&
                    (s.Frame.Image is not { Length: > 0 } image || images.Add(image))).ToArray();
                if (!Consistent(usable, usable.Length)) continue;

                // Keep all original same-frame exclusions, including earlier
                // fragments. Flatten every link to a surviving representative.
                var anchor = group.Where(p => !members.Any(m => kept[p].Any(m.Separate)))
                    .MinBy(p => atlas.DistanceMeters(t.Point, p.Point));
                if (anchor == null) continue;
                foreach (var m in members) links[m.Id] = anchor.Id;
                kept[anchor].AddRange(members);
                uncertain.Remove(t.Id);
                break;
            }
            if (!links.ContainsKey(t.Id)) kept[t] = members;
        }
    }

    private void AssignBearings(List<List<Target>> groups, Target[] outer, Dictionary<long, long> links,
        HashSet<long> uncertain, CancellationToken cancel)
    {
        if (outer.Length == 0) return;
        var positions = groups.ToDictionary(g => g, MeasuredPoints);
        var evidence = outer.ToDictionary(t => t, _ => new List<Vote>());
        var byTrack = outer.SelectMany(t => (t.Proof.Aliases ?? []).Append(t.Proof.Track)
            .Select(track => (t.Source, track, Target: t))).ToLookup(x => (x.Source, x.track), x => x.Target);
        foreach (var sight in _sights)
        {
            cancel.ThrowIfCancellationRequested();
            var frame = sight.Frame;
            if (!(frame.Confidence >= .55) || frame.WorldSpecials > frame.Specials) continue;
            var marks = frame.Marks.Where(m => m.Kind == Special && m.Radius is >= 1 and <= 74).ToArray();
            // Each measured individual has exactly one slot in this frame. Reserve
            // tracked and near icons first, including additional icons from JPG review.
            var free = groups.ToList();
            var remaining = new List<PatrolMark>();
            foreach (var mark in marks)
            {
                var owner = groups.Find(g => g.Any(t => t.Source == sight.Source && t.Owns(mark.Track)));
                if (owner != null) free.Remove(owner);
                else remaining.Add(mark);
            }
            bool Projects(PatrolMark m, List<Target> g, double meters) =>
                positions[g].Any(p => Supports(sight, m, p, meters));
            PatrolSurvey.AssignUnique(remaining.Where(m => m.Direct), free, (m, g) => Projects(m, g, 6));
            var assigned = PatrolSurvey.AssignUnique(remaining.Where(m => !m.Direct), free,
                (m, g) => Projects(m, g, BearingMeters));
            foreach (var mark in remaining)
            {
                if (mark.Direct || !Reliable(frame, mark)) continue;
                foreach (var t in byTrack[(sight.Source, mark.Track)])
                {
                    var owner = assigned.GetValueOrDefault(mark)?[0];
                    // A plausible shift is not a positive match. Nor does it prove
                    // another creature exists. Retain that evidence as uncertain.
                    bool extra = owner == null && !free.Any(g => Projects(mark, g, RoamMeters));
                    evidence[t].Add(new(sight, owner, extra));
                }
            }
        }

        var supported = groups.Where(g => Single(g[0], g)).ToDictionary(g => g[0]);
        foreach (var (t, observations) in evidence)
        {
            var images = new HashSet<string>();
            var votes = observations.Where(v => v.Sight.Frame.Image is not { Length: > 0 } image || images.Add(image)).ToArray();
            var owners = votes.Where(v => v.Owner != null).GroupBy(v => v.Owner!)
                .Where(g => supported.TryGetValue(g.Key, out var group) && !group.Any(t.Separate)).ToArray();
            var match = owners.SingleOrDefault(g => Consistent(g.Select(v => v.Sight), votes.Length));
            if (match != null)
            {
                links[t.Id] = match.Key.Id;
                supported[match.Key].Add(t);
            }
            else if (!t.Hint && !Consistent(votes.Where(v => v.Extra).Select(v => v.Sight), votes.Length)) uncertain.Add(t.Id);
        }
    }

    private Dictionary<long, long> Match(IEnumerable<Target> targets, HashSet<long> uncertain, CancellationToken cancel)
    {
        var groups = new List<List<Target>>();
        var links = new Dictionary<long, long>();
        var direct = _sights.SelectMany(s => s.Frame.Marks.Where(m => m.Kind == Special && m.Direct)
            .Select(m => (s.Source, m.Track))).ToHashSet();
        var ranked = targets.OrderBy(t => t.Hint).ThenByDescending(t => t.Quality).ThenBy(t => t.Id).ToArray();
        bool Measured(Target t) => direct.Contains((t.Source, t.Proof.Track));
        foreach (var t in ranked.Where(Measured))
        {
            cancel.ThrowIfCancellationRequested();
            bool Fits(List<Target> group)
            {
                if (group.Any(t.Separate)) return false;
                return group.All(p => p.Hint || atlas.DistanceMeters(t.Point, p.Point) <= RoamMeters);
            }
            var choices = groups.Where(g => Fits(g) && Single(t, g)).Take(2).ToArray();
            if (choices is [var only])
            {
                links[t.Id] = only[0].Id;
                only.Add(t);
            }
            else if (!t.Hint && t.Quality >= 200) groups.Add([t]);
        }
        AssignBearings(groups, ranked.Where(t => !Measured(t)).ToArray(), links, uncertain, cancel);
        ReviewOverlap(ranked, links, uncertain, cancel);
        return links;
    }

    private static string UncertainDetail(string detail) =>
        detail.Replace("discovery.estimate|", "discovery.patrolUncertain|", StringComparison.Ordinal);

    public static void Reconcile(AtlasInfo atlas, double scale, List<PatrolSample> samples, List<PatrolFix> fixes)
    {
        if (!fixes.Any(f => f.Kind == Special) && fixes.Count(f => f.Kind == KiboResources.SuspectSpecial) < 2) return;
        var review = new PatrolSpecialReview(atlas);
        review.Add("", scale, samples);
        var uncertain = new HashSet<long>();
        var links = review.Match(fixes.Select((f, i) => (f, i))
            .Where(x => x.f.Kind is Special or KiboResources.SuspectSpecial && !x.f.Proof.Unlocated)
            .Select(x => new Target(x.i, "", x.f.Position, x.f.Quality, x.f.Proof, x.f.Kind != Special)), uncertain, default);
        foreach (int index in uncertain)
            fixes[index] = fixes[index] with
            {
                Kind = KiboResources.SuspectSpecial, Detail = UncertainDetail(fixes[index].Detail)
            };
        foreach (var (from, to) in links)
        {
            var fragment = fixes[(int)from].Proof;
            var fix = fixes[(int)to];
            fixes[(int)to] = fix with { Proof = fix.Proof with
            {
                Aliases = [.. fix.Proof.Aliases ?? [], fragment.Track, .. fragment.Aliases ?? []],
                Peers = [.. fix.Proof.Peers.Union(fragment.Peers)]
            } };
        }
        foreach (var index in links.Keys.OrderDescending()) fixes.RemoveAt((int)index);
    }

    public void MatchMap(DiscoveryMeasurement[] rows, Dictionary<long, long> links, CancellationToken cancel,
        List<DiscoveryMeasurement>? refinements = null)
    {
        var tracks = _sights.SelectMany(s => s.Frame.Marks.Where(m => m.Kind == Special)
            .Select(m => (s.Source, m.Track))).ToHashSet();
        var candidates = rows.Where(r => r.Item.Review == null &&
            r.Proof is { Unlocated: false } && tracks.Contains((r.Item.Source, r.Proof.Track)) && (r.Item.Kind == Special ||
                r.Item.Kind == KiboResources.SuspectSpecial &&
                !r.Item.Detail.StartsWith("discovery.patrolPreview|", StringComparison.Ordinal)))
            .Select(r => new Target(r.Item.Id, r.Item.Source, r.Item.Position, r.Quality, r.Proof!, r.Item.Kind != Special)).ToArray();
        var uncertain = new HashSet<long>();
        var matches = Match(candidates, uncertain, cancel);
        foreach (var row in rows.Where(r => uncertain.Contains(r.Item.Id)))
            refinements?.Add(row with
            {
                Item = row.Item with { Kind = KiboResources.SuspectSpecial, Detail = UncertainDetail(row.Item.Detail) }
            });
        if (matches.Count == 0) return;
        // Retire the same provisional aliases as the route pass. The journal
        // retains the original rows and restores them if the anchor is rejected.
        var aliases = candidates.Where(t => matches.ContainsKey(t.Id))
            .SelectMany(t => (t.Proof.Aliases ?? []).Select(id => (t.Source, Track: id, Anchor: matches[t.Id])))
            .ToLookup(a => (a.Source, a.Track), a => a.Anchor);
        foreach (var row in rows)
            if (KiboResources.PreviewKind(row.Item) == Special && row.Proof is { } proof &&
                aliases[(row.Item.Source, proof.Track)].Distinct().Take(2).ToArray() is [var anchor])
                links[row.Item.Id] = anchor;
        foreach (var (id, prior) in links.ToArray())
            if (matches.TryGetValue(prior, out long anchor)) links[id] = anchor;
        foreach (var (id, anchor) in matches) links[id] = anchor;
    }
}
