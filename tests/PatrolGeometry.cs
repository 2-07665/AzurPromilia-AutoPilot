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
        Check(reviewed.Solve() is [{ Kind: KiboResources.SuspectSpecial, Proof.Estimate: not null }],
            "a verified icon without parallax is preserved, but cannot prove an independent target");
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
        // Keep the displayed midpoint outside the common coverage for these
        // direction-only tests. Circle constraints are exercised separately.
        var rim = b with { Quality = 3, Item = b.Item with { Position = new(171, 100) },
            Proof = new("rim", [], 0, 600, null, null, Estimate: new(new(77, 100), new(220, 100))) };
        var bearings = Enumerable.Range(0, 3).Select(i => At(300 * i, 45 + 2 * i, 100,
            Mark("rim", 69, 0, special))).ToArray();
        var drift = Enumerable.Range(0, 4).Select(i => At(300 * i, 45 + 2 * i, 106.5,
            Mark("rim", 69, 0, special))).ToArray();
        var reversed = At(1200, 52, 100, Mark("rim", -69, 0, special));
        Check(Combined(near, bearings, rim) && !Combined(near, bearings[..1], rim) &&
            !Combined(near, [.. bearings, reversed], rim) && Combined(near, [.. drift, reversed], rim) &&
            !Combined(near, [bearings[0], bearings[1], bearings[2] with { Segment = 1 }], rim) &&
            !Combined(near, bearings.Select(s => s with { Image = "same" }).ToArray(), rim) &&
            !Combined(near, bearings.Select(s => s with { Marks = [s.Marks[0] with { Range = 30 }] }).ToArray(), rim),
            "rim needs three distinct moving views in one segment, 80% agreement, and compatible range");
        PatrolSample Back(double distance, int time = 900) => At(time, 100 + distance, 100, Mark("a", -69, 0, special));
        Check(Combined([Back(70, -300), near[0], near[1]], bearings, rim) &&
            !Combined([Back(71, -300), near[0], near[1]], bearings, rim) &&
            Combined([near[0], near[1], Back(100)], bearings, rim) &&
            !Combined([near[0], near[1], Back(101)], bearings, rim) &&
            !Combined([near[0], near[1], Back(90) with { Segment = 1 }], bearings, rim) &&
            !Combined([near[0] with { DuringSwitch = true }, Back(90, 100), near[1], near[2]], bearings, rim),
            "only a prior eligible sighting in the same segment extends the count range from 70 to 100 metres");
        var triangulated = rim with { Quality = 108, Proof = rim.Proof! with { Estimate = null } };
        var savedSite = rim with { Quality = 50,
            Proof = rim.Proof! with { Estimate = new(rim.Item.Position, rim.Item.Position) } };
        Check(Combined(near, bearings, triangulated) && Combined(near, bearings, savedSite),
            "raw outer observations take precedence over an earlier intersection or catalog assignment");
        var crowded = bearings.Select(s => s with { Marks = [s.Marks[0], Mark("other", 69, 1, special)] }).ToArray();
        Check(!Combined(near, crowded, rim) && !Combined(near, bearings,
            rim with { Proof = rim.Proof! with { Peers = ["a"] }, Item = rim.Item with { Source = a.Item.Source } }),
            "two competing bearings cannot both consume a slot, and observed peers remain distinct");

        var mixed = new PatrolSpecialReview(atlas);
        mixed.Add(a.Item.Source, .5, near);
        mixed.Add(rim.Item.Source, .5, [.. bearings, reversed]);
        var revised = new List<DiscoveryMeasurement>();
        mixed.MatchMap([a, triangulated], [], default, revised);
        Check(revised is [{ Item.Kind: KiboResources.SuspectSpecial, Quality: 108, Proof.Track: "rim" }],
            "ambiguous map evidence keeps the outer measurement and its proof without another confirmation");

        var possible = rim with { Item = rim.Item with { Kind = KiboResources.SuspectSpecial,
            Detail = "discovery.patrolUncertain|3|2", Position = new(130, 100) } };
        var loose = new[] { bearings[0], bearings[1], At(600, 49, 110, Mark("rim", 69, 0, special)) };
        var spare = At(900, 96, 100, Mark("a", 8, 0, special), Mark("jpeg", 69, 0, special));
        var edge = At(0, 60, 100, Mark("a", 69, 0, special));
        Check(Combined(near, loose, possible) && Combined(near, loose, possible with {
                Item = possible.Item with { Kind = special } }) &&
            !Combined(near, loose, possible with { Item = possible.Item with { Position = new(130.1, 100) } }) &&
            Combined([edge, near[1], near[2]], loose, possible) &&
            !Combined([edge with { Position = new(59.9, 100) }, near[1], near[2]], loose, possible) &&
            !Combined([.. near, spare], loose, possible) &&
            Combined([.. near, spare with { DuringSwitch = true }], loose, possible) &&
            !Combined([near[0], near[1], near[2] with { Segment = 2 }], loose, possible) &&
            !Combined(near, loose, possible with { Item = possible.Item with { Review = "caught" } }),
            "70 m footprint and 30 m diameter respect their boundaries, peaks, segments, switching and reviews");
        var split = new PatrolSpecialReview(atlas);
        split.Add(a.Item.Source, .5, near[..2]);
        split.Add("patrol:100", .5, [near[2]]);
        split.Add(possible.Item.Source, .5, loose);
        var separateRuns = new Dictionary<long, long>();
        split.MatchMap([a, possible], separateRuns, default);
        Check(separateRuns.Count == 0 && !Combined(near[..2], [shifted], b),
            "different routes cannot supply each other with a continuous count or a direct match");

        bool ThreeCircles(bool shared, bool thirdIcon)
        {
            var right = b with { Item = b.Item with { Source = a.Item.Source, Position = new(150, 100) },
                Proof = new("b", ["a"], 0, 600, new(150, 100), new(150, 100)) };
            var middle = possible with { Item = possible.Item with { Id = 13, Position = new(125, 100) } };
            var review = new PatrolSpecialReview(atlas);
            var views = new List<PatrolSample>();
            foreach (int x in shared ? new[] { 120, 122, 124 } : [74, 76, 78, 172, 174, 176])
            {
                var leftMark = Mark("a", 100 - x, 0, special);
                var rightMark = Mark("b", 150 - x, 0, special);
                var middleMark = Mark("extra", 125 - x, 0, special);
                views.Add(At(views.Count * 300, x, 100,
                    x > 170 ? middleMark : leftMark, x < 80 ? middleMark : rightMark));
            }
            if (thirdIcon) views.Add(At(900, 121, 100, Mark("a", -21, 0, special),
                Mark("b", 29, 0, special), Mark("extra", 4, 0, special)));
            review.Add(a.Item.Source, 1, views);
            review.Add(middle.Item.Source, 1, [At(0, 245, 100, Mark("rim", -69, 0, special))]);
            var links = new Dictionary<long, long>();
            review.MatchMap([middle, right, a], links, default);
            return links.Count == 1 && links.ContainsKey(13);
        }
        Check(ThreeCircles(true, false) && !ThreeCircles(true, true) && !ThreeCircles(false, false),
            "three circles with a shared two-icon peak retain two targets, but pairwise overlaps cannot invent a triple");

        var noise = spare with { Marks = [spare.Marks[0], spare.Marks[1] with { Score = .65 }] };
        var elsewhere = spare with { Marks = [spare.Marks[0], Mark("north", 0, -69, special)] };
        Check(Combined([.. near, noise], loose, possible) && Combined([.. near, elsewhere], loose, possible),
            "a weak hit or a bearing in another direction cannot inflate the local peak");
        var foreign = new PatrolSpecialReview(atlas);
        foreign.Add(a.Item.Source, .5, near[..1]);
        foreign.Add(possible.Item.Source, .5, loose[..1]);
        foreign.Add("patrol:outside", .5, Enumerable.Range(0, 3).Select(i =>
            At(1000 + 300 * i, 105 + 2 * i, 100, Mark("remote", 0, -69, special))));
        var foreignLinks = new Dictionary<long, long>();
        foreign.MatchMap([a, possible], foreignLinks, default);
        Check(foreignLinks.Count == 0, "three views of an unrelated icon cannot merge two points 30 m apart");

        var aligned = new PatrolSpecialReview(atlas);
        var distant = a with { Item = a.Item with { Id = 17, Source = "patrol:far", Position = new(155, 100) },
            Proof = new("far", [], 0, 1200, new(155, 100), new(155, 100)) };
        aligned.Add(a.Item.Source, .5, near[..1]);
        aligned.Add(possible.Item.Source, .5, loose[..1]);
        aligned.Add(distant.Item.Source, .5, [Seen(0, 165, "far", 155),
            At(300, 60, 100, Mark("far", 69, 0, special)),
            At(600, 62, 100, Mark("far", 69, 0, special)),
            At(900, 64, 100, Mark("far", 69, 0, special))]);
        var alignedLinks = new Dictionary<long, long>();
        aligned.MatchMap([a, possible, distant], alignedLinks, default);
        Check(alignedLinks.Count == 0, "a known remote icon cannot vote in a collinear local group");

        // First merge the two nearer positions. The third point is only 25 m
        // from the stronger middle fix, but 50 m from the other end.
        PatrolFix Fixed(string track, double x, int quality) => new(special, new(x, 100), quality, "discovery.moving|3|3",
            new(track, [], 0, 600, new(x, 100), new(x, 100)), DateTimeOffset.UnixEpoch);
        var chain = new List<PatrolFix> { Fixed("middle", 125, 205), Fixed("west", 100, 201), Fixed("east", 150, 201) };
        var chainViews = new List<PatrolSample>();
        foreach (var fix in chain)
            for (int i = 0; i < 3; i++)
                chainViews.Add(Seen(chainViews.Count * 300, fix.Position.X - 10 + 2 * i, fix.Proof.Track, fix.Position.X));
        PatrolSpecialReview.Reconcile(atlas, .5, chainViews, chain);
        Check(chain is [{ Proof.Track: "middle", Proof.OverlapPoints: [{ X: 100 }] }, { Proof.Track: "east" }],
            "a 25 + 25 m chain cannot form a 50 m group");
        var mapChain = new PatrolSpecialReview(atlas);
        mapChain.Add(a.Item.Source, .5, chainViews);
        var chainLinks = new Dictionary<long, long>();
        mapChain.MatchMap(chain.Select((fix, i) => new DiscoveryMeasurement(
            a.Item with { Id = 100 + i, Position = fix.Position }, fix.Quality, fix.Proof)).ToArray(), chainLinks, default);
        Check(chainLinks.Count == 0, "map review keeps the original route members when checking group diameter");

        var isolated = new PatrolSurvey(atlas, .5, [Site("habitat", 130), Site("nest", 145, kind: "egg")]);
        foreach (var sample in bearings)
            isolated.Add(sample with { Marks = [sample.Marks[0] with { Verified = true }] });
        Check(isolated.Solve() is [{ Kind: special, Site: null, Proof.Estimate: { } range }] &&
            range.Start != range.End, "neither a habitat nor a nest supplies distance to a lone special bearing");

        PatrolFix[] Project(KiboSite[] sites, bool paired)
        {
            var route = new PatrolSurvey(atlas, .5, sites);
            foreach (var sample in near) route.Add(sample);
            for (int i = 0; i < 5; i++)
            {
                var mark = Mark("outer", 69, 0, special, true) with { Verified = true };
                route.Add(At(1000 + 300 * i, 40 + 2 * i, 100, paired ?
                    [mark, Mark("a", 69, 1, special, true)] : [mark]));
            }
            return [.. route.Solve()];
        }
        var alone = Project([], false);
        var catalogued = Project([Site("far", 160)], false);
        Check(alone is [{ Kind: special, Proof.Aliases: ["outer"] }] &&
            catalogued is [{ Kind: special, Proof.Aliases: ["outer"], Site: null }] &&
            alone[0].Position == catalogued[0].Position &&
            Project([Site("far", 160)], true).Count(f => f.Kind == special) == 2,
            "an inner fix claims one icon per frame independent of habitats, leaving a repeated extra visible");
    }
}
