using Apap.Core;

namespace Apap.Games.AzurPromilia;

// One map and game day. Retain only samples with positive evidence. An empty
// frame may mean the scan expired, the player was too high or the HUD was hidden.
internal sealed class PatrolSpecialReview(AtlasInfo atlas, KiboSite[]? sites = null)
{
    private const string Special = "discovery.special";
    private const double ObserveMeters = 60, RoamMeters = 12;
    private readonly List<Sight> _sights = [];
    private readonly Dictionary<string, List<PatrolSample>> _poses = [];
    private readonly HashSet<(string Source, string Track)> _approved = [];
    private readonly record struct Sight(string Source, double Scale, PatrolSample Frame);
    private readonly record struct Hit(Sight Sight, PatrolMark Mark)
    {
        public PatrolSample Frame => Sight.Frame;
    }

    internal enum Continuation { Unrelated, Pending, SameTarget, Separate }
    private sealed record Target(long Id, string Source, WorldPoint Point, int Quality, DiscoveryProof Proof, bool Hint = false)
    {
        // A unique habitat can collapse a bearing to one display point without measuring depth.
        public bool Ray => Proof.Estimate is { } span && (span.Start != span.End || Quality == 50);
        public bool Owns(string track) => Proof.Track == track || Proof.Aliases?.Contains(track) == true;
        public bool Separate(Target other) => Source == other.Source &&
            (Proof.Peers?.Any(other.Owns) == true || other.Proof.Peers?.Any(Owns) == true);
    }

    public void Add(string source, double scale, IEnumerable<PatrolSample> frames)
    {
        if (!_poses.TryGetValue(source, out var poses)) _poses[source] = poses = [];
        foreach (var frame in frames)
        {
            // Switching can hide the HUD icon while the separately accepted player pose stays valid.
            if (frame.Confidence >= .55 && atlas.Contains(frame.Position)) poses.Add(frame);
            if (frame.DuringSwitch) continue;
            if (frame.Approved != null)
                foreach (string track in frame.Approved) _approved.Add((source, track));
            if (frame.Marks.Any(m => m.Kind == Special)) _sights.Add(new(source, scale, frame));
        }
    }

    private bool ContinuousApproach(string source, PatrolSample from, PatrolSample to)
    {
        if (atlas.DistanceMeters(from.Position, to.Position) <= 5) return true;
        var poses = _poses[source];
        var prior = poses.Where(f => f.Segment == from.Segment && f.CapturedMs <= from.CapturedMs &&
            from.CapturedMs - f.CapturedMs <= 1000).ToArray();
        var bridge = poses.Where(f => f.Segment == from.Segment && f.CapturedMs > from.CapturedMs &&
            f.CapturedMs <= to.CapturedMs).ToArray();
        if (prior.Length < 3 || prior[^1] != from || bridge.Length < 2 || bridge[^1] != to) return false;
        static bool Continuous(PatrolSample[] path) => path.Zip(path.Skip(1), (a, b) => b.CapturedMs - a.CapturedMs)
            .All(gap => gap > 0 && PositionContinuity.Continuous(landing: false, gap));
        if (!Continuous(prior) || !Continuous([from, .. bridge])) return false;

        // Estimate velocity from the lead-in, independently of the handoff being tested.
        var start = prior[0];
        double elapsed = from.CapturedMs - start.CapturedMs;
        double vx = (from.Position.X - start.Position.X) / elapsed, vy = (from.Position.Y - start.Position.Y) / elapsed;
        return bridge.All(f =>
        {
            double dt = f.CapturedMs - from.CapturedMs;
            var predicted = new WorldPoint(from.Position.X + dt * vx, from.Position.Y + dt * vy);
            return atlas.DistanceMeters(predicted, f.Position) <= 2;
        });
    }

    private bool RimPointsTo(Hit h, WorldPoint wanted, WorldPoint other) => !h.Mark.Direct &&
        Supports(h.Sight, h.Mark, wanted, 4) && !Supports(h.Sight, h.Mark, other, 4);

    private bool RimReturn(Hit leaving, Hit returning, WorldPoint earlier, WorldPoint later) =>
        returning.Frame.Segment == leaving.Frame.Segment && returning.Mark.InWorld &&
        returning.Frame.CapturedMs - leaving.Frame.CapturedMs is > 0 and <= 1000 &&
        RimPointsTo(leaving, later, earlier) && RimPointsTo(returning, earlier, later);

    internal bool FollowsReturn(double scale, PatrolSample leaving, PatrolMark entity, PatrolSample returning, PatrolMark habitat,
        PatrolSample frame, PatrolMark mark, WorldPoint earlier, WorldPoint later) =>
        frame.Segment == returning.Segment && frame.CapturedMs - returning.CapturedMs is > 0 and <= 1000 && mark.InWorld &&
        RimReturn(new(new("", scale, leaving), entity), new(new("", scale, returning), habitat), earlier, later) &&
        RimPointsTo(new(new("", scale, frame), mark), earlier, later);

    private bool SupportsEntityEntry(Target current, Hit first, IEnumerable<Hit> after)
    {
        if (Supports(first.Sight, first.Mark, current.Point, 4)) return true;
        // A moving creature can be several metres from its entry point by the last fix.
        // Verify the entry itself using another world-backed view, before using the later fix for display.
        if (!first.Mark.InWorld || current.Proof.FirstPoint is not { } entry || !Supports(first.Sight, first.Mark, entry, 4))
            return false;
        return after.Any(h => h.Frame.Segment == first.Frame.Segment &&
            h.Frame.CapturedMs - first.Frame.CapturedMs is > 0 and <= 1000 && h.Mark.Direct && h.Mark.InWorld &&
            atlas.DistanceMeters(h.Frame.Position, first.Frame.Position) >= 1 && Reliable(h.Sight, h.Mark) &&
            Supports(h.Sight, h.Mark, entry, 4));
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

    // The stop can approve a track after its icon has left the frame. Earlier
    // weak matches still need their own world icon, not a later frame's vote.
    private bool Reliable(Sight sight, PatrolMark mark) =>
        !(sight.Frame.WorldSpecials > sight.Frame.Specials) && ReliableIcon(sight, mark);

    private bool ReliableIcon(Sight sight, PatrolMark mark)
    {
        var frame = sight.Frame;
        return frame.Confidence >= .55 &&
            (mark.Score >= .68 || mark.InWorld && (mark.Verified ||
                frame.Specials == 1 && _approved.Contains((sight.Source, mark.Track))));
    }

    // Require distinct views of one attributable icon, not just the absence of
    // a second detection. An unrelated icon on the other side need not block it.
    private bool Single(Target a, List<Target> group)
    {
        var b = group[0];
        bool samePass = a.Ray && a.Source == b.Source;
        int votes = 0, contact = 0;
        var images = new HashSet<string>();
        bool moved = false, sawA = false, sawB = false;
        WorldPoint first = default;
        foreach (var sight in _sights)
        {
            var frame = sight.Frame;
            // Once the bearings agree within one pass, count around the measured
            // position. The midpoint moves with the observer and the OCR limit.
            if (!samePass && atlas.DistanceMeters(frame.Position, a.Point) > ObserveMeters ||
                atlas.DistanceMeters(frame.Position, b.Point) > ObserveMeters) continue;
            PatrolMark? single = null;
            foreach (var mark in frame.Marks)
            {
                if (mark.Kind != Special || !Supports(sight, mark, b.Point, 6) &&
                    (samePass || !Supports(sight, mark, a.Point, 6))) continue;
                if (single != null) return false;
                single = mark;
            }
            if (single == null || !Reliable(sight, single)) continue;
            bool ownA = !a.Ray && a.Source == sight.Source && a.Owns(single.Track);
            bool ownB = group.Any(t => !t.Ray && !t.Hint && t.Source == sight.Source && t.Owns(single.Track));
            if (!ownA && !ownB) continue;
            if (frame.Image is { Length: > 0 } image && !images.Add(image)) continue;
            sawA |= ownA && single.Direct;
            sawB |= ownB && (single.Direct || samePass && b.Quality is >= 100 and < 200);
            if (ownB && single.Direct && Supports(sight, single, a.Point, 3)) contact++;
            if (votes++ == 0) first = frame.Position;
            else moved |= atlas.DistanceMeters(first, frame.Position) >= 2;
        }
        // A distant triangulation must agree with measured positions, even if
        // an earlier direct view has since become an alias of a moving track.
        if (votes < 3 || !moved || !sawB) return false;
        if (a.Quality >= 200) return sawA;
        return a.Ray || contact >= 3 ||
            group.Any(p => !p.Ray && !p.Hint && atlas.DistanceMeters(a.Point, p.Point) <= 6);
    }

    // A confirmed outer-ring track can also have been counted as an independent
    // discovery. Require consistent bearings to a single measured track, even
    // when the marker shifted from its spawn to the moving creature.
    private bool Follows(Target ray, Target target)
    {
        if (ray.Quality == 50 && atlas.DistanceMeters(ray.Point, target.Point) > RoamMeters) return false;
        int count = 0;
        var images = new HashSet<string>();
        WorldPoint start = default;
        bool moved = false, atFirst = target.Proof.FirstPoint.HasValue, atLast = true;
        foreach (var sight in _sights)
        {
            if (sight.Source != ray.Source) continue;
            var frame = sight.Frame;
            foreach (var mark in frame.Marks)
            {
                if (mark.Kind != Special || !ray.Owns(mark.Track)) continue;
                if (mark.Direct) return false;
                if (!Reliable(sight, mark)) continue;
                if (frame.Specials > 1 && frame.Marks.Any(other => other.Track != mark.Track &&
                    other.Kind == Special && Supports(sight, other, target.Point, 5))) return false;
                atFirst &= target.Proof.FirstPoint is { } p && Supports(sight, mark, p, 5);
                atLast &= Supports(sight, mark, target.Point, 5);
                if (!atFirst && !atLast) return false;
                if (frame.Image is { Length: > 0 } image && !images.Add(image)) continue;
                if (count++ == 0) start = frame.Position;
                else moved |= atlas.DistanceMeters(start, frame.Position) >= 2;
            }
        }
        return count >= 3 && moved;
    }

    // The HUD can move directly from a habitat marker to the loaded creature.
    // Use the original two trajectories. Their OCR distances constrain different points.
    private Continuation CheckContinuation(Target previous, Target current, Hit[] before, Hit[] after,
        IEnumerable<Sight> sights, bool preview = false)
    {
        if (previous.Separate(current)) return Continuation.Separate;
        var last = before.LastOrDefault(h => h.Mark.Direct && Reliable(h.Sight, h.Mark));
        // The first sight can expose a second world marker before it can cast a single-target vote.
        var first = after.FirstOrDefault(h => h.Mark.Direct && ReliableIcon(h.Sight, h.Mark));
        bool HandoffDistance(WorldPoint point) => atlas.DistanceMeters(previous.Point, point) is > RoamMeters and <= 35;
        bool nearFinal = HandoffDistance(current.Point);
        if (last.Mark == null || first.Mark == null || last.Frame.Segment != first.Frame.Segment ||
            first.Frame.CapturedMs - last.Frame.CapturedMs is not (> 0 and <= 1000) ||
            !nearFinal && (current.Proof.FirstPoint is not { } entryPoint || !HandoffDistance(entryPoint)))
            return Continuation.Unrelated;

        var segment = last.Frame.Segment;
        if (before.Count(h => h.Mark.Direct && h.Frame.Segment == segment && Reliable(h.Sight, h.Mark) &&
                Supports(h.Sight, h.Mark, previous.Point, 2)) < 3 ||
            before.Any(h => h.Mark.Direct && h.Frame.Segment == segment && Reliable(h.Sight, h.Mark) &&
                !Supports(h.Sight, h.Mark, previous.Point, 2)) ||
            preview && !first.Mark.InWorld) return Continuation.Unrelated;

        var firstSites = (sites ?? []).Where(s => (s.Kind is "special" or "boss") &&
            atlas.DistanceMeters(previous.Point, new(s.X, s.Y)) < 16).Take(2).ToArray();
        if (firstSites is not [{ Kind: "special" } site] || atlas.DistanceMeters(previous.Point, new(site.X, site.Y)) > 3 ||
            sites!.Any(s => s.Id != site.Id && (s.Kind is "special" or "boss") &&
                (atlas.DistanceMeters(current.Point, new(s.X, s.Y)) <= 6 ||
                 current.Proof.FirstPoint is { } entry && atlas.DistanceMeters(entry, new(s.X, s.Y)) <= 6)))
            return Continuation.Unrelated;

        var origins = new List<WorldPoint>();
        WorldPoint? entityOrigin = null;
        bool entityMoved = false;
        var images = new HashSet<string>();
        int oldVotes = 0, newVotes = 0;
        long start = before.First(h => h.Mark.Direct).Frame.CapturedMs;
        long end = after.Last(h => h.Mark.Direct).Frame.CapturedMs;
        var returns = before.Where(h => h.Frame.CapturedMs >= first.Frame.CapturedMs && Reliable(h.Sight, h.Mark)).ToArray();
        bool returned = returns is [var rim, ..] && RimReturn(after[^1], rim, previous.Point, current.Point) &&
            returns.All(h => h.Frame.Segment == segment && h.Mark.InWorld && RimPointsTo(h, previous.Point, current.Point));
        long conflictEnd = returned ? returns[^1].Frame.CapturedMs : end;
        foreach (var sight in sights)
        {
            var frame = sight.Frame;
            if (frame.Segment != segment || frame.CapturedMs < start || frame.CapturedMs > conflictEnd || !(frame.Confidence >= .55)) continue;
            if (frame.CapturedMs > end)
            {
                if (frame.WorldSpecials > 1 && frame.Marks.Any(m => m.Kind == Special &&
                    (Supports(sight, m, previous.Point, 4) || Supports(sight, m, current.Point, 4)))) return Continuation.Separate;
                continue;
            }
            // Both positions must project to resolvable parts of the inner minimap.
            if (frame.Position.DistanceTo(previous.Point) / sight.Scale is not (>= 20 and < PatrolMark.ClipRadius)) continue;
            bool Resolvable(WorldPoint point) => frame.Position.DistanceTo(point) / sight.Scale is (>= 20 and < PatrolMark.ClipRadius) &&
                previous.Point.DistanceTo(point) >= 24 * sight.Scale && atlas.DistanceMeters(previous.Point, point) > 8;
            bool finalVisible = Resolvable(current.Point);
            var entry = current.Proof.FirstPoint;
            bool entryVisible = entry is { } p && frame.CapturedMs - first.Frame.CapturedMs is >= 0 and <= 1000 && Resolvable(p);
            if (!finalVisible && !entryVisible) continue;
            bool oldSide = frame.Marks.Any(m => m.Kind == Special && m.Direct && Supports(sight, m, previous.Point, 4));
            bool newSide = frame.Marks.Any(m => m.Kind == Special && m.Direct &&
                (finalVisible && Supports(sight, m, current.Point, 4) || entryVisible && Supports(sight, m, entry!.Value, 4)));
            if (oldSide && newSide || frame.WorldSpecials > 1 && (oldSide || newSide)) return Continuation.Separate;
            if (!finalVisible) continue;

            bool earlier = frame.CapturedMs <= last.Frame.CapturedMs;
            var target = earlier ? previous : current;
            if (!frame.Marks.Any(m => m.Kind == Special && m.Track == target.Proof.Track && m.Direct &&
                    Reliable(sight, m) && Supports(sight, m, target.Point, 4))) continue;
            if (frame.Image is { Length: > 0 } image && !images.Add(image)) continue;
            if (earlier) oldVotes++;
            else
            {
                newVotes++;
                entityOrigin ??= frame.Position;
                entityMoved |= atlas.DistanceMeters(entityOrigin.Value, frame.Position) >= 2;
            }
            if (origins.Count < 3 && origins.All(origin => atlas.DistanceMeters(frame.Position, origin) >= 2))
                origins.Add(frame.Position);
        }

        if (!nearFinal || returns.Length > 0 && !returned || oldVotes == 0 || newVotes == 0 || oldVotes + newVotes < 5 ||
            origins.Count < 3 || !Reliable(first.Sight, first.Mark) || !ContinuousApproach(previous.Source, last.Frame, first.Frame) ||
            !SupportsEntityEntry(current, first, after)) return Continuation.Pending;
        bool HasRange(Hit h) => h.Frame.Segment == segment && h.Mark.InWorld && h.Mark.Range.HasValue &&
            h.Mark.Radius is >= 1 and <= 74;
        bool HasRangeAgreement(IEnumerable<Hit> hits, WorldPoint point, int minimumFits) => PatrolEstimate.RangeConsistent(atlas, point,
            hits.Select(h => (h.Frame.Position, h.Mark.Range!.Value)), minimumFits);
        var entityRanges = after.Where(HasRange).ToArray();
        bool confirmedReturn = returned && entityMoved && entityRanges is [var measured] &&
            Supports(measured.Sight, measured.Mark, current.Point, 4) && !Supports(measured.Sight, measured.Mark, previous.Point, 4);
        return HasRangeAgreement(before.Where(h => HasRange(h) && h.Frame.CapturedMs <= last.Frame.CapturedMs), previous.Point, 2) &&
            (confirmedReturn || HasRangeAgreement(entityRanges, current.Point, preview ? 0 : 2))
            ? Continuation.SameTarget : Continuation.Pending;
    }

    internal Continuation PreviewContinuation(double scale, PatrolFix before, PatrolFix after, IEnumerable<PatrolSample> samples)
    {
        Add("", scale, samples);
        Hit[] Views(string track) => _sights.SelectMany(s => s.Frame.Marks.Where(m => m.Track == track)
            .Select(m => new Hit(s, m))).ToArray();
        return CheckContinuation(new(0, "", before.Position, before.Quality, before.Proof),
            new(1, "", after.Position, after.Quality, after.Proof), Views(before.Proof.Track),
            Views(after.Proof.Track), _sights, preview: true);
    }

    private Dictionary<long, long> MatchContinuations(Target[] targets, CancellationToken cancel,
        IReadOnlyDictionary<long, long>? existing = null, IReadOnlySet<long>? reserved = null, ISet<long>? separated = null,
        IDictionary<long, long>? pending = null, ISet<long>? resolvedPending = null,
        ICollection<(long Earlier, long Later)>? independent = null)
    {
        if (sites is not { Length: > 0 } || targets.Length < 2) return [];
        var pairs = new List<(long Earlier, long Later)>();
        var uncertain = new List<(long Earlier, long Later)>();
        foreach (var group in targets.GroupBy(t => t.Source))
        {
            var ordered = group.OrderBy(t => t.Proof.FirstMs).ToArray();
            if (ordered.Length < 2) continue;
            var sights = _sights.Where(s => s.Source == group.Key).ToArray();
            var observations = sights.SelectMany(s => s.Frame.Marks.Where(m => m.Kind == Special).Select(m => new Hit(s, m)))
                .OrderBy(h => h.Frame.CapturedMs).ToLookup(h => h.Mark.Track);
            for (int i = 0; i < ordered.Length - 1; i++)
            for (int j = i + 1; j < ordered.Length; j++)
            {
                cancel.ThrowIfCancellationRequested();
                var earlier = ordered[i];
                var later = ordered[j];
                if (earlier.Proof.PendingFrom != null || later.Proof.PendingFrom is { } anchor && anchor != earlier.Proof.Track) continue;
                bool linked = existing?.GetValueOrDefault(earlier.Id) == later.Id;
                if (!linked && (reserved?.Contains(earlier.Id) == true || reserved?.Contains(later.Id) == true)) continue;
                var before = observations[earlier.Proof.Track].ToArray();
                var after = observations[later.Proof.Track].ToArray();
                bool Verified(Target target, Hit[] hits) => _approved.Contains((target.Source, target.Proof.Track)) ||
                    hits.Any(h => h.Mark.Verified);
                if (before.Length == 0 || after.Length == 0 || !Verified(earlier, before) || !Verified(later, after)) continue;
                var status = CheckContinuation(earlier, later, before, after, sights);
                if (!linked && status == Continuation.SameTarget) pairs.Add((earlier.Id, later.Id));
                if (pending != null && !linked && status == Continuation.Pending) uncertain.Add((earlier.Id, later.Id));
                if (status != Continuation.Separate) continue;
                if (linked) separated?.Add(earlier.Id);
                if (later.Proof.PendingFrom != null) resolvedPending?.Add(later.Id);
                independent?.Add((earlier.Id, later.Id));
            }
        }
        // A mutually unique handoff cannot join two neighbours through a third track.
        static IEnumerable<(long Earlier, long Later)> Unique(IEnumerable<(long Earlier, long Later)> candidates)
        {
            var all = candidates.ToArray();
            var claims = all.SelectMany(p => new[] { p.Earlier, p.Later }).ToLookup(id => id);
            return all.Where(p => claims[p.Earlier].Count() == 1 && claims[p.Later].Count() == 1);
        }
        var matches = Unique(pairs).ToDictionary(p => p.Earlier, p => p.Later);
        if (pending != null)
        {
            var used = pairs.SelectMany(p => new[] { p.Earlier, p.Later }).ToHashSet();
            foreach (var pair in Unique(uncertain.Where(p => !used.Contains(p.Earlier) && !used.Contains(p.Later))))
                pending[pair.Later] = pair.Earlier;
        }
        return matches;
    }

    internal static Dictionary<string, string> MatchContinuations(AtlasInfo atlas, KiboSite[] sites, double scale,
        IReadOnlyList<PatrolFix> fixes, IEnumerable<PatrolSample> samples, IDictionary<string, string>? pending = null,
        ICollection<(string Earlier, string Later)>? independent = null)
    {
        var targets = fixes.Select((fix, i) => (fix, i)).Where(x => x.fix.Kind == Special && x.fix.Quality >= 200 &&
            x.fix.Proof is { Estimate: null, Unlocated: false })
            .Select(x => new Target(x.i, "", x.fix.Position, x.fix.Quality, x.fix.Proof)).ToArray();
        if (targets.Length < 2) return [];
        var review = new PatrolSpecialReview(atlas, sites);
        review.Add("", scale, samples);
        var waiting = pending == null ? null : new Dictionary<long, long>();
        var separate = independent == null ? null : new List<(long Earlier, long Later)>();
        var matches = review.MatchContinuations(targets, default, pending: waiting, independent: separate);
        if (waiting != null)
            foreach (var (later, earlier) in waiting) pending![fixes[(int)later].Proof.Track] = fixes[(int)earlier].Proof.Track;
        if (separate != null)
            foreach (var (earlier, later) in separate) independent!.Add((fixes[(int)earlier].Proof.Track, fixes[(int)later].Proof.Track));
        return matches.ToDictionary(
            pair => fixes[(int)pair.Key].Proof.Track, pair => fixes[(int)pair.Value].Proof.Track);
    }

    public Dictionary<long, long> MatchContinuations(DiscoveryMeasurement[] rows, ISet<long> separated, CancellationToken cancel,
        ISet<long>? resolvedPending = null)
    {
        var existing = rows.Where(r => r.ContinuationAnchor.HasValue).ToDictionary(r => r.Item.Id, r => r.ContinuationAnchor!.Value);
        var reserved = existing.Keys.Concat(existing.Values).ToHashSet();
        foreach (var row in rows)
        {
            if (row.Item.Review != null) reserved.Add(row.Item.Id);
            if (row.SeparateFrom is not long other) continue;
            reserved.Add(row.Item.Id);
            reserved.Add(other);
        }
        var targets = rows.Where(r => r.Quality >= 200 && r.Proof is { Estimate: null, Unlocated: false } &&
            (r.Item.Kind == Special || r.Item.Kind == KiboResources.SuspectSpecial && r.Proof.PendingFrom != null))
            .Select(r => new Target(r.Item.Id, r.Item.Source, r.Item.Position, r.Quality, r.Proof!)).ToArray();
        return MatchContinuations(targets, cancel, existing, reserved, separated, resolvedPending: resolvedPending);
    }

    private Dictionary<long, long> Match(IEnumerable<Target> targets, CancellationToken cancel)
    {
        var groups = new List<List<Target>>();
        var links = new Dictionary<long, long>();
        var ranked = targets.OrderBy(t => t.Hint).ThenBy(t => t.Ray).ThenByDescending(t => t.Quality).ThenBy(t => t.Id);
        foreach (var t in ranked)
        {
            cancel.ThrowIfCancellationRequested();
            bool Fits(List<Target> group)
            {
                if (group.Any(t.Separate)) return false;
                // A second triangulated site makes a bearing ambiguous, even across routes.
                if (t.Ray) return group.Any(p => p.Quality >= 100 && Follows(t, p));
                if (group[0].Quality < 200) return false;
                // A near hint already explained by a secondary fix must not
                // reappear when that fix becomes hidden after map review.
                if (t.Hint) return group.Skip(1).Any(p => !p.Hint && !p.Ray &&
                    atlas.DistanceMeters(t.Point, p.Point) <= 3);
                return group.All(p => atlas.DistanceMeters(t.Point, p.Point) <= RoamMeters);
            }
            var choices = groups.Where(Fits).Take(2).ToArray();
            if (choices is [var only] && (only[0].Quality >= 200 || t.Ray && t.Source == only[0].Source) && Single(t, only))
            {
                links[t.Id] = only[0].Id;
                only.Add(t);
            }
            else if (!t.Ray && !t.Hint) groups.Add([t]);
        }
        return links;
    }

    public static void Reconcile(AtlasInfo atlas, double scale, List<PatrolSample> samples, List<PatrolFix> fixes)
    {
        if (fixes.Count(f => f.Kind == Special) < 2) return;
        var review = new PatrolSpecialReview(atlas);
        review.Add("", scale, samples);
        var links = review.Match(fixes.Select((f, i) => (f, i))
            .Where(x => x.f.Kind == Special && !x.f.Proof.Unlocated)
            .Select(x => new Target(x.i, "", x.f.Position, x.f.Quality, x.f.Proof)), default);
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

    public void MatchMap(DiscoveryMeasurement[] rows, Dictionary<long, long> links, CancellationToken cancel)
    {
        var tracks = _sights.SelectMany(s => s.Frame.Marks.Where(m => m.Kind == Special)
            .Select(m => (s.Source, m.Track))).ToHashSet();
        var candidates = rows.Where(r => r.Item.Review == null &&
            r.Proof is { Unlocated: false, PendingFrom: null } && tracks.Contains((r.Item.Source, r.Proof.Track)) && (r.Item.Kind == Special ||
                r.Item.Kind == KiboResources.SuspectSpecial && r.Proof.FirstPoint != null &&
                r.Item.Detail.StartsWith("discovery.moving|", StringComparison.Ordinal)))
            .Select(r => new Target(r.Item.Id, r.Item.Source, r.Item.Position, r.Quality, r.Proof!, r.Item.Kind != Special)).ToArray();
        var matches = Match(candidates, cancel);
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
