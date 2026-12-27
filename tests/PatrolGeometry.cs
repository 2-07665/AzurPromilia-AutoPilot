using Apap.Core;
using Apap.Games.AzurPromilia;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void PatrolGeometry()
    {
        const string egg = "discovery.egg", special = "discovery.special";
        static PatrolMark Mark(string id, double dx, double dy, string kind = egg, bool world = false) =>
            new(id, kind, dx, dy, .88, world, false);
        static PatrolSample At(int ms, double x, double y, params PatrolMark[] marks) =>
            new(ms, DateTimeOffset.UnixEpoch.AddMilliseconds(ms), new(x, y), .9, 0, null, marks);
        static PatrolMark Ray(string id, double x, double y)
        {
            double k = 69 / double.Hypot(200 - x, 200 - y);
            return Mark(id, (200 - x) * k, (200 - y) * k);
        }
        var atlas = new AtlasInfo();
        var switching = new PatrolSurvey(atlas, 1, []);
        var raw = At(0, 100, 100, Mark("transient", 10, 0, special, true) with { Verified = true },
            Mark("temporary", 15, 0, egg, true)) with { DuringSwitch = true };
        Check(switching.Add(raw).Count == 0 && switching.Samples is [{ DuringSwitch: true, Eggs: 1, Specials: 1 }],
            "switching records both raw icons without publishing live previews");
        switching.Add(At(200, 100, 100, Mark("after", 15, 0, egg, true)));
        Check(switching.Solve() is [{ Kind: egg, Proof.Track: "after", Proof.Aliases: null }] &&
            raw.ProjectedEggs == 0 && switching.Samples[1].ProjectedEggs == 1,
            "the first eligible sample stands alone and excluded frames supply no reverse matches");
        var boundary = new PatrolSurvey(atlas, .5845, []);
        boundary.Add(At(0, 100, 100, Mark("near", -3.47, 62.41, world: true), Mark("rim", 64, 0)));
        boundary.Add(At(200, 100, 100));
        var fixes = boundary.Solve();
        Check(fixes.Single(f => f.Kind == egg).Position.DistanceTo(new(100 - 3.47 * .5845, 100 + 62.41 * .5845)) < .001 &&
            fixes.Single(f => f.Proof.Track == "rim").Proof.Estimate is { } span && span.Start != span.End &&
            boundary.Samples[1].Eggs == 0, "direct icon position, clipped bearing and zero count");
        var crossing = new PatrolSurvey(atlas, 1, []);
        crossing.Add(At(0, 100, 200, Ray("a", 100, 200)));
        crossing.Add(At(800, 120, 150, Ray("b", 120, 150)));
        crossing.Add(At(1600, 180, 100, Ray("c", 180, 100)));
        Check(crossing.Solve() is [{ Kind: egg, Position: var p, Proof.Aliases.Length: 2 }] &&
            p.DistanceTo(new(200, 200)) < .01, "three independent fragments intersect without world votes");
        var uncertain = new PatrolSurvey(atlas, 1, [Site("left", 180, kind: "egg"), Site("right", 200, kind: "egg")]);
        for (int i = 0; i < 12; i++) uncertain.Add(At(i * 200, 100, 100, Mark("a", 69, 0, world: true)));
        Check(uncertain.Solve() is [{ Kind: KiboResources.SuspectEgg, Site: null }], "stationary hold cannot resolve collinear eggs");
        var unique = new PatrolSurvey(atlas, 1, [Site("left", 180, kind: "egg")]);
        unique.Add(At(0, 100, 100, Mark("a", 69, 0, world: true)));
        Check(unique.Solve() is [{ Kind: KiboResources.SuspectEgg, Site: "left" }], "single supported ray is a candidate");
        var peers = new PatrolSurvey(atlas, 1, []);
        peers.Add(At(0, 100, 100, Mark("a", 20, 1), Mark("b", 20, 3)));
        Check(peers.Solve().Count == 2, "same-frame peers never collapse");
        var conflict = new PatrolSurvey(atlas, 1, [Site("unique", 180, kind: "egg")]);
        conflict.Add(At(0, 100, 100, Mark("west", 69, 1), Mark("east", 69, -1)));
        var separate = conflict.Solve();
        Check(separate.Count == 2 && separate.All(f => f.Site == null), "one site cannot account for co-visible peers");
        var outlier = new PatrolSurvey(atlas, 1, []);
        outlier.Add(At(0, 100, 200, Ray("fit", 100, 200)));
        outlier.Add(At(200, 120, 150, Ray("fit", 120, 150)));
        outlier.Add(At(400, 180, 100, Ray("fit", 180, 100)));
        outlier.Add(At(600, 190, 90, Mark("fit", -69, 0)));
        Check(outlier.Solve() is [{ Position: var fitted }] && fitted.DistanceTo(new(200, 200)) < .01,
            "outlier cannot drag a supported forward intersection");
        var reviewed = new PatrolSurvey(atlas, 1, []);
        reviewed.Add(At(0, 100, 100, Mark("still", 70, 0, special, true)));
        reviewed.Add(At(3000, 100, 100) with { Approved = ["still"] });
        Check(reviewed.Solve() is [{ Kind: special, Proof.Estimate: not null }],
            "successful review preserved without a final visible mark");
        Check(unique.ReviewEggSite(new(100, 100), 69, 0) == new WorldPoint(180, 100) &&
            unique.ReviewEggSite(new(100, 100), -69, 0) == null &&
            unique.ReviewEggSite(new(100, 100), 62, 0) == null &&
            uncertain.ReviewEggSite(new(100, 100), 69, 0) == null &&
            new PatrolSurvey(atlas, 1, [Site("e", 180, kind: "egg"), Site("sp", 210)])
                .ReviewEggSite(new(100, 100), 69, 0) == null,
            "glow-only review requires a unique forward egg site and excludes competing special markers");
        var reverse = new PatrolSurvey(atlas, 1, []);
        reverse.Add(At(0, 100, 200, Mark("early", 69, 3)));
        reverse.Add(At(200, 100, 200));
        reverse.Add(At(15000, 180, 200, Mark("live", 20, 0, world: true)));
        var solved = reverse.Solve();
        Check(solved is [{ Kind: egg, Proof.Aliases: ["early"] }] &&
            reverse.Samples[0] is { Eggs: 1, ProjectedEggs: 1, ExplainedEggs: 1 } &&
            reverse.Samples[1] is { Eggs: 0, ProjectedEggs: 1, ExplainedEggs: 0 },
            "later egg explains the early bearing without changing the observed counts");
        var extra = At(15200, 100, 200, Ray("early", 100, 200), Ray("jpeg", 100, 200));
        Check(reverse.ProjectEggs(solved, extra).Keys.SequenceEqual(["early"]) && extra.ExplainedEggs == 1,
            "a live alias reserves the egg and preserves a second simultaneous JPEG icon");
        var only = solved.Single();
        var two = only with { Position = new(230, 200), Proof = only.Proof with { Track = "other", Aliases = null } };
        Check(reverse.ProjectEggs([only, two], At(16000, 100, 200, Mark("ambiguous", 69, 0))).Count == 0 &&
            reverse.ProjectEggs([only], At(16200, 100, 200, Mark("short", 69, 0) with { Range = 70 })).Count == 0 &&
            reverse.ProjectEggs([only], At(16400, 100, 200, Mark("wrong", -69, 0))).Count == 0 &&
            reverse.ProjectEggs([only], At(16600, 100, 200, Mark("old", 69, 0)) with { Segment = 1 }).Count == 0,
            "ambiguous, out-of-range, reversed and different-segment marks remain unclaimed");
        var residual = new PatrolSurvey(atlas, 1, []);
        for (int i = 0; i < 3; i++) residual.Add(At(i * 200, 100, 200, Ray("split", 100, 200)));
        residual.Add(At(600, 100, 200, Mark("split", 68, 12)) with { Image = "keep" });
        residual.Add(At(800, 180, 200, Mark("found", 20, 0, world: true)));
        Check(residual.Solve().Single(f => f.Kind == KiboResources.SuspectEgg).Proof is
            { FirstMs: 600, LastMs: 600, Image: "keep", EggRemainder: true },
            "one unexplained frame survives a partial match with its own proof");
        var mapPass = new PatrolSurvey(atlas, 1, []);
        var confirmed = new DiscoveryMeasurement(
            new(11, DateTimeOffset.UnixEpoch, egg, new(200, 200), atlas.Id, "patrol:10", ""), 202,
            new("fixed", [], 10, 200, null, null));
        var candidate = new DiscoveryMeasurement(
            new(12, DateTimeOffset.UnixEpoch, KiboResources.SuspectEgg, new(210, 200), atlas.Id, "patrol:20", ""), 3,
            new("hint", [], 500, 500, null, null) { EggRemainder = true });
        var matches = new Dictionary<long, long>();
        var single = At(500, 100, 200, Ray("hint", 100, 200));
        mapPass.MatchMap([single with { DuringSwitch = true }], [candidate], [confirmed], matches, default);
        Check(matches.Count == 0, "a switching frame cannot explain an egg hint in another route");
        mapPass.MatchMap([single], [candidate], [confirmed], matches, default);
        Check(matches.Count == 1 && matches[12] == 11, "another route explains an isolated egg bearing");
        matches.Clear();
        mapPass.MatchMap([At(500, 100, 200, Ray("hint", 100, 200), Ray("fixed", 100, 200))],
            [candidate], [confirmed], matches, default);
        mapPass.MatchMap([single], [candidate], [confirmed with { Item = confirmed.Item with { MapId = "felis" } }], matches, default);
        mapPass.MatchMap([single], [candidate], [confirmed with { Item = confirmed.Item with { Time = DateTimeOffset.UnixEpoch.AddDays(1) } }], matches, default);
        mapPass.MatchMap([single, At(800, 100, 200, Mark("hint", -69, 0))],
            [candidate with { Proof = candidate.Proof! with { LastMs = 800 } }], [confirmed], matches, default);
        Check(matches.Count == 0, "map pass preserves co-visible, other-map, other-day and partially unexplained clues");
        var joined = new PatrolSurvey(atlas, 1, [Site("nest", 200, 200, "egg")]);
        var rays = new List<PatrolSurvey.MapRay>();
        joined.MatchMap([single], [candidate], [], matches, default, rays);
        var later = candidate with { Item = candidate.Item with { Id = 13, Source = "patrol:21" },
            Proof = candidate.Proof! with { Track = "later", FirstMs = 1100, LastMs = 1500 } };
        joined.MatchMap([At(1100, 120, 150, Ray("later", 120, 150)), At(1500, 180, 100, Ray("later", 180, 100))],
            [later], [], matches, default, rays);
        Check(!joined.CrossEggs(rays.Take(2), matches).Any() && matches.Count == 0 &&
            joined.CrossEggs(rays, matches).Single().Item is { Kind: egg, Position: var fixedPoint } &&
            fixedPoint.DistanceTo(new(200, 200)) < .01 && matches[13] == 12,
            "three independent bearings from two patrols fix a unique egg, two alone leave the hint intact");
        var moving = new PatrolSurvey(atlas, 1, [Site("spawn", 120)]);
        moving.Add(At(0, 100, 100, Mark("roaming", 20, 0, special, true), Mark("egg", 20, 0, world: true)));
        moving.Add(At(1200, 101, 100, Mark("roaming", 21, 0, special, true), Mark("egg", 19.5, 0, world: true)));
        moving.Add(At(2400, 103, 100, Mark("roaming", 22, 0, special, true), Mark("egg", 17, 0, world: true)));
        var pair = moving.Solve();
        Check(pair.Single(f => f.Kind == special) is { Position.X: 125, Proof.LastMs: 2400 } &&
            Math.Abs(pair.Single(f => f.Kind == egg).Position.X - 120.1667) < .001,
            "moving creature follows latest direct observation while stationary egg averages fixes");

        var roaming = new PatrolSurvey(atlas, .5, []);
        PatrolSample Seen(int ms, double x, string track, double target) =>
            At(ms, x, 100, Mark(track, (target - x) * 2, 0, special, true) with { Verified = true });
        var near = new[] { Seen(0, 90, "a", 100), Seen(300, 93, "a", 100), Seen(600, 95, "a", 100) };
        var shifted = Seen(5000, 96, "b", 109);
        foreach (var frame in near.Append(shifted)) roaming.Add(frame);
        Check(roaming.Solve() is [{ Kind: special, Proof.Aliases: ["b"] }] && shifted.Specials == 1,
            "one near marker split by motion keeps the measured fix and original counts");

        var a = confirmed with { Item = confirmed.Item with { Kind = special, Position = new(100, 100) },
            Proof = new("a", [], 0, 600, new(100, 100), new(100, 100)) };
        var b = candidate with { Item = candidate.Item with { Kind = special, Position = new(109, 100) },
            Quality = 201, Proof = new("b", [], 5000, 5000, new(109, 100), new(109, 100)) };
        bool Combined(PatrolSample[] first, PatrolSample[] second, DiscoveryMeasurement other)
        {
            var review = new PatrolSpecialReview(atlas);
            review.Add(a.Item.Source, .5, first);
            review.Add(other.Item.Source, .5, second);
            var links = new Dictionary<long, long>();
            review.MatchMap([a, other], links, default);
            return links.GetValueOrDefault(other.Item.Id) == a.Item.Id;
        }
        var extraIcon = At(700, 95, 100, Mark("a", 10, 0, special), Mark("jpeg", 28, 0, special));
        Check(Combined(near, [shifted], b) && !Combined([.. near, extraIcon], [shifted], b) &&
            Combined([.. near, extraIcon with { DuringSwitch = true }], [shifted], b) &&
            !Combined(near.Select(s => s with { DuringSwitch = true }).ToArray(), [shifted], b) &&
            !Combined([near[0], At(300, 93, 100)], [shifted], b) &&
            !Combined(near.Select(s => s with { WorldSpecials = 2 }).ToArray(), [shifted], b) &&
            !Combined(near, [shifted], b with { Item = b.Item with { Review = "caught" } }),
            "near count needs independent views and respects JPEG peers, missing icons and manual review");
        var rim = b with { Quality = 3, Item = b.Item with { Position = new(148.5, 100) },
            Proof = new("rim", [], 0, 600, null, null, Estimate: new(new(77, 100), new(220, 100))) };
        var bearings = Enumerable.Range(0, 3).Select(i => At(300 * i, 45 + 2 * i, 100,
            Mark("rim", 69, 0, special))).ToArray();
        Check(Combined(near, bearings, rim) && !Combined(near, bearings[..1], rim) &&
            !Combined(near, [.. bearings, At(900, 52, 100, Mark("rim", -69, 0, special))], rim) &&
            !Combined(near.Select(s => Seen((int)s.CapturedMs, s.Position.X - 10, "a", 100)).ToArray(), bearings, rim),
            "consistent bearings and a shared 60 metre observation area required for an outer-ring estimate");

        var distant = rim with { Item = rim.Item with { Source = a.Item.Source, Position = new(175, 100) } };
        var weak = bearings.Select(s => s with { Marks = [s.Marks[0] with { Score = .62, InWorld = true }] }).ToArray();
        var approval = At(3500, 49, 100) with { Approved = ["rim"] };
        Check(Combined(near, [.. weak, approval], distant) && !Combined(near, weak, distant) &&
            !Combined(near, [.. weak, approval with { DuringSwitch = true }], distant) &&
            !Combined(near, [.. weak.Select(s => s with { WorldSpecials = 2 }), approval], distant) &&
            !Combined(near, [.. weak.Select(s => s with { Marks = [s.Marks[0] with { InWorld = false }] }), approval], distant),
            "one-pass count uses the measured location and only corroborated low-score bearings of the approved track");
        var duplicate = At(900, 50, 100, Mark("rim", 69, 0, special), Mark("extra", 68, 1, special));
        Check(!Combined(near, [.. bearings, duplicate], distant) &&
            !Combined(near, [.. bearings, At(900, 50, 100, Mark("rim", 69, 0, special) with { Range = 35 })], distant),
            "a second icon on the bearing or an incompatible slant range prevents absorption");
        var siteRay = distant with { Quality = 50, Item = distant.Item with { Position = new(109, 100) },
            Proof = distant.Proof! with { Estimate = new(new(109, 100), new(109, 100)) } };
        Check(Combined(near, bearings, siteRay) && !Combined(near, bearings[..1], siteRay),
            "a catalog-only outer-ring position still needs independent bearings");
        var intersection = a with { Quality = 105, Proof = new("a", [], 0, 600, null, null) };
        var views = new[] { At(0, 50, 100, Mark("a", 69, 0, special)),
            At(300, 60, 70, Mark("a", 56, 42, special)), At(600, 100, 50, Mark("a", 0, 69, special)) };
        var review = new PatrolSpecialReview(atlas);
        review.Add(a.Item.Source, .5, views.Concat(bearings));
        var links = new Dictionary<long, long>();
        review.MatchMap([intersection, distant], links, default);
        Check(links.GetValueOrDefault(distant.Item.Id) == a.Item.Id,
            "a uniquely triangulated track from the same route can explain a later bearing");
        var rival = a with { Item = a.Item with { Id = 13, Position = new(120, 100) },
            Proof = new("rival", [], 0, 600, new(120, 100), new(120, 100)) };
        review.Add(a.Item.Source, .5, [Seen(800, 94, "rival", 120)]);
        links.Clear();
        review.MatchMap([intersection, rival, distant], links, default);
        Check(!links.ContainsKey(distant.Item.Id), "two possible anchors keep the bearing independent");
        var separated = new PatrolSurvey(atlas, .5, []);
        foreach (var sample in near) separated.Add(sample);
        for (int i = 0; i < 3; i++)
            separated.Add(At(2000 + 300 * i, 45 + 2 * i, 100,
                Mark("short", 69, 0, special, true) with { Range = 32, Verified = true }));
        Check(separated.Solve().Count(f => f.Kind == special) == 2,
            "the first route join also respects repeated distance conflicts");
        SpecialContinuationGeometry();
    }

    private static void SpecialContinuationGeometry()
    {
        const string special = "discovery.special", source = "patrol:17";
        var atlas = new AtlasInfo("felis");
        double scale = .5, unit = atlas.UnitsPerMeter;
        var habitat = new WorldPoint(100, 100);
        var creature = new WorldPoint(100 + 24 * unit, 100);
        KiboSite[] sites = [Site("habitat", habitat.X)];
        PatrolSample Seen(int at, double x, double y, string track, WorldPoint point, int? range = null)
        {
            var origin = new WorldPoint(100 + x * unit, 100 + y * unit);
            var mark = new PatrolMark(track, special, (point.X - origin.X) / scale, (point.Y - origin.Y) / scale,
                .8, true, true) { Range = range };
            return new(at, DateTimeOffset.UnixEpoch.AddMilliseconds(at), origin, .8, 0, null, [mark], WorldSpecials: 1);
        }
        PatrolSample[] readings = [Seen(100, -42.5, 0, "spawn", habitat, 53), Seen(400, -44, 0, "spawn", habitat, 52),
            Seen(1000, 6, -20, "spawn", habitat), Seen(1300, 8.5, -20, "spawn", habitat), Seen(1600, 11, -20, "spawn", habitat),
            Seen(1837, 13.5, -20, "loaded", creature), Seen(2100, 16, -20, "loaded", creature), Seen(2400, 18, -20, "loaded", creature),
            Seen(4000, 65, 0, "loaded", creature, 54), Seen(4200, 67, 0, "loaded", creature, 55)];
        var patrol = new PatrolSurvey(atlas, scale, sites);
        foreach (var reading in readings) patrol.Add(reading);
        var fixes = patrol.Solve();
        var links = patrol.MatchSpecialContinuations(fixes, patrol.Samples);
        Check(fixes.Count == 2 && links.GetValueOrDefault("spawn") == "loaded",
            "a measured discontinuity keeps both fixes and associates their independently valid ranges");

        var live = new PatrolSurvey(atlas, scale, sites);
        foreach (var reading in readings.Take(5)) live.Add(reading);
        PatrolSample Reviewing(PatrolSample sample) => sample with
        {
            Reviewing = true,
            Marks = [sample.Marks[0] with { Verified = false }]
        };
        Check(live.Add(Reviewing(readings[5])).Count == 0,
            "an unresolved handoff retains the previous pin");
        var preview = live.Add(Reviewing(readings[6]));
        Check(preview is [{ Proof: { Track: "loaded", Aliases: ["spawn"] } }],
            "a reversible live handoff uses the earlier accepted track before the new range becomes available");
        var divided = live.Add(readings[7] with { WorldSpecials = 2, Reviewing = true });
        Check(divided is [{ Proof: { Track: "loaded", Aliases: null, Peers: ["spawn"] }, RefreshPreview: true }],
            "two world markers restore the earlier preview");

        PatrolSample Rim(int ms, WorldPoint origin, string track, WorldPoint point, int? range = null)
        {
            double dx = point.X - origin.X, dy = point.Y - origin.Y;
            double factor = 70 / double.Hypot(dx, dy);
            return new(ms, DateTimeOffset.UnixEpoch.AddMilliseconds(ms), origin, .8, 0, null,
                [new(track, special, dx * factor, dy * factor, .8, true, true) { Range = range }], WorldSpecials: 1);
        }
        var entityRim = Rim(4100, new(136, 55), "loaded", creature, 60);
        var habitatRim = Rim(4321, new(137, 55), "spawn", habitat);
        Check(patrol.MatchSpecialContinuations(fixes, [.. readings.Take(8), entityRim, habitatRim])
            .GetValueOrDefault("spawn") == "loaded" &&
            patrol.MatchSpecialContinuations(fixes, [.. readings.Take(8), entityRim,
                Rim(4321, new(137, 55), "spawn", creature)]).Count == 0,
            "a single discriminating range needs an independently supported return to the habitat bearing");

        var noise = readings[5] with { WorldSpecials = 2 };
        var doubleIcon = readings[5] with { Marks = [.. readings[5].Marks, Seen(1837, 13.5, -20, "jpeg", habitat).Marks[0]] };
        var waiting = new Dictionary<string, string>();
        var noEntityRange = readings.Select((s, i) => i < 8 ? s : s with { Marks = [s.Marks[0] with { Range = null }] }).ToArray();
        Check(patrol.MatchSpecialContinuations(fixes, noEntityRange, waiting).Count == 0 && waiting.Count == 1 &&
            waiting.GetValueOrDefault("loaded") == "spawn", "an independently located successor with missing range stays pending");
        waiting.Clear();
        var distinct = new List<(string Earlier, string Later)>();
        Check(patrol.MatchSpecialContinuations(fixes, noEntityRange.Select((s, i) => i == 5 ? doubleIcon : s), waiting, distinct).Count == 0 &&
            waiting.Count == 0 && distinct is [("spawn", "loaded")], "retain co-visible conflicts even when the successor has no range");
        Check(patrol.MatchSpecialContinuations(fixes, noEntityRange.Select((s, i) => i < 5 ? s : s with { Segment = 1 }), waiting).Count == 0 &&
            waiting.Count == 0, "a position reset cannot defer the confirmation of a new target");
        var archived = fixes.Select((fix, index) => new DiscoveryMeasurement(
            new(index + 1, fix.Time, fix.Kind, fix.Position, atlas.Id, source, fix.Detail), fix.Quality, fix.Proof)
            { ContinuationAnchor = fix.Proof.Track == "spawn" ? 2 : null }).ToArray();
        bool Conflicts(PatrolSample conflicting)
        {
            var review = new PatrolSpecialReview(atlas, sites);
            review.Add(source, scale, readings.Select((reading, index) => index == 5 ? conflicting : reading));
            var split = new HashSet<long>();
            return review.MatchContinuations(archived, split, default).Count == 0 && split.SetEquals([1L]);
        }
        Check(Conflicts(noise) && Conflicts(doubleIcon) && !Conflicts(doubleIcon with { DuringSwitch = true }),
            "simultaneous world or replayed minimap targets invalidate an earlier association, switch frames cannot");
        Check(patrol.MatchSpecialContinuations(fixes, readings.Select((s, i) => i < 8 ? s :
            s with { Marks = [s.Marks[0] with { Range = 30 }] })).Count == 0 &&
            patrol.MatchSpecialContinuations(fixes, readings.Select((s, i) => i is 3 or 4 ? s with { Marks = [] } : s)).Count == 0 &&
            new PatrolSurvey(atlas, scale, [.. sites, Site("rival", creature.X)])
                .MatchSpecialContinuations(fixes, readings).Count == 0,
            "distance conflict, a position reset, an unseen handoff or a competing habitat leave the two targets independent");
    }
}
