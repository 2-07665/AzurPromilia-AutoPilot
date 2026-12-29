using Apap.Core;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void CodexCardChecks()
    {
        var houses = new CodexHouses();
        var room = houses.Add([11, 21], "A");
        var other = houses.Add([11, 90], "A");
        Check(houses.Find([12, 21]) == room && houses.Find([11, 90]) == other && houses.Find([70, 33]) == null,
            "house titles need not be unique and unknown views cannot be skipped");
        var eligible = new HashSet<string> { "A", "B" };
        room.ObserveTop(["A"], more: true);
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Read, "recheck a cached target before selecting");
        eligible.Remove("A");
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Scroll, "inspect a previously unseen lower half");
        room.ObserveBottom(["B"]);
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Scroll, "seek a remaining lower target");
        eligible.Remove("B");
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Skip &&
            other.Plan(eligible.Contains) == CodexHouses.Search.Read, "pass completed houses and stop at the first unknown one");
        room.ObserveTop(null, more: false);
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Read && !room.NeedsLowerRead(eligible.Contains),
            "missing names leave the top pending without inventing a lower row");
        room.ObserveTop([], more: true);
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Scroll, "empty slots above a visible lower row do not end the search");
        room.ObserveTop(["A", "B", "C", "D", "E", "F"], more: false);
        Check(room.Plan(eligible.Contains) == CodexHouses.Search.Skip, "a blank lower edge ends the search even with many names");
        houses.Clear();
        Check(houses.Find([11, 21]) == null, "a fresh search does not reuse stale house contents");

        Check(CodexHouses.ReadTitle("０１   常用") == (1, "常用") &&
            CodexHouses.ReadTitle("20 房2") == (20, "房2") && CodexHouses.ReadTitle("21") == null,
            "house number is a separate leading field, not a suffix in a custom name");
        for (int i = 1; i <= 20; i++) houses.Record(i, i is 6 or 7 ? "same" : $"room{i}");
        Check(houses.NumberFor("same") == 0 && houses.NumberFor("same", 7) == 7,
            "a duplicate house title needs a known adjacent number");
        for (int i = 1; i <= 3; i++) houses.Add([(byte)(10 * i)], $"room{i}").ObserveTop([], false);
        var seen = new HashSet<int> { 2 };
        Check(houses.Steps(2, seen, eligible.Contains) == 2, "seek the first unread room beyond an exhausted page");
        houses.Add([50], "room19").ObserveTop(["target"], false);
        Check(houses.Steps(2, seen, n => n == "target") == -3 && CodexHouses.Advance(2, -3) == 19,
            "prefer a known candidate and take the shorter route across 01 and 20");
        Check(houses.Steps(2, seen, eligible.Contains) == 2 && CodexHouses.Advance(19, 3) == 2,
            "eligibility changes invalidate a cached target without erasing the directory");
        houses.Clear();
        Check(houses.NumberFor("room19") == 19 && houses.Steps(2, seen, eligible.Contains) == 1,
            "a full recheck retains numbering and discards negative search results");

        var ids = Enumerable.Range(1, 32).Select(i => $"NO.{i}").ToList();
        ids.Insert(12, "NO.12A");
        ids.Add("NO.32A");
        var cards = new CodexCards(ids);
        static TextHit Label(string text, int x) => new(text, new(x, 0, 50, 22));
        Check(CodexCards.Label("NO.0012a") == "NO.12A" && CodexCards.Label("94") == null,
            "suffix preserved and truncated label ignored");
        TextHit[] row = [Label("NO.1", 352), Label("NO.3", 684), Label("NO.4", 849), Label("NO.7", 1345)];
        var first = cards.ReadStrip(row, 1920)!.Value;
        Check(first.Center(3) is >= 895 and <= 915 && first.Visible(0) && first.Visible(6),
            "visible card follows the observed strip, independent of the detail");
        Check(!first.Visible(7) && first.Drag(7) < 0 && !first.Distant(7) && first.Distant(32),
            "slide for a clipped badge and avoid expanding for nearby cards");
        TextHit[] end = [Label("NO.31", 1104), Label("NO.32", 1268), Label("NO.32A", 1436)];
        var last = cards.ReadStrip(end, 1920)!.Value;
        Check(last.Visible(cards.Count - 1) && last.Center(cards.Count - 1) is >= 1480 and <= 1495 &&
            last.Center(cards.Count - 2) is >= 1315 and <= 1330, "final variant and base card remain distinct");
        Check(last.Drag(cards.Count - 8) is > 0 and < 400, "correct overshoot with a shorter drag");
        Check(cards.ReadStrip([row[0], row[1] with { Text = "NO.8" }], 1920) == null &&
            cards.ReadStrip([row[0], row[0]], 1920) == null, "require independent, consistent anchors");
        var boundary = cards.ReadStrip([Label("NO.21", 352), Label("NO.23", 683)], 1920)!.Value;
        Check(boundary.Visible(24) && boundary.Drag(24) == 0 && !boundary.Distant(24),
            "cross a picker page without opening it");
        var small = cards.ReadStrip([Label("NO.1", 236), Label("NO.4", 566)], 1280)!.Value;
        Check(small.Visible(0) && CodexCards.At(1280, 720, small.Center(3), 957).X is >= 595 and <= 610,
            "scale the strip without assuming its selected card");
        Check(cards.PageStart([Label("NO.24", 345), Label("NO.25", 504)], 1920) == 24 &&
            cards.PageStart([Label("NO.25", 345), Label("NO.26", 504)], 1920) == null,
            "expanded pages use catalogue order including inserted variants");
        var tail = new CodexCards(Enumerable.Range(1, 168).Select(i => $"ID{i}")
            .Concat(["NO.157", "NO.158", "NO.159", "NO.159A", "NO.160", "NO.161", "NO.162", "NO.163",
                "NO.164", "NO.165A", "NO.166", "NO.166A"])
            .Concat(Enumerable.Range(167, 18).Select(i => $"NO.{i}")).Append("NO.184A")
            .Concat(Enumerable.Range(185, 16).Select(i => $"NO.{i}")).Append("NO.200A").Append("NO.201"));
        var middle = tail.ReadStrip([Label("NO.159", 352), Label("NO.159A", 518), Label("NO.161", 849)], 1920);
        Check(middle?.Visible(172) == true && tail[172] == "NO.160", "continue across a suffix and a missed label");
        Check(tail.PageStart([Label("NO.159A", 822), Label("NO.160", 981)], 1920) == 168 &&
            tail.PageStart([Label("NO.165A", 504), Label("NO.166", 663)], 1920, 1) == 168,
            "recover the same picker page from either row despite a missing base number");
        Check(tail.PageStart([Label("NO.159", 663), Label("NO.159", 665)], 1920) == null,
            "duplicate reads of one column cannot verify a page");
        var scanned = new HashSet<string> { "NO.159A" };
        Check(tail.NextOnPage(171, [(0, true), (3, false), (4, false), (5, true)], scanned) == 172 &&
            tail.NextOnPage(172, [(0, true), (3, false), (6, false)], scanned) == 174,
            "resume at the first pending owned card without revisiting the start of the page");
        Check(tail.NextOnPage(172, [(0, true), (3, false)], scanned) == 192, "advance past an empty page tail");
        Check(tail.NextOnPage(192, [], scanned) == 216, "advance past a confirmed empty page");
        Check(tail.Count == 217 && tail.NextOnPage(216, [(1, true)], scanned) == tail.Count,
            "ignore slots after the dynamic catalogue end");
        Check(CodexCards.Slot(1280, 720, 23) is { X: 1005, Y: 473 } &&
            CodexCards.At(1280, 720, 1664, 956) == new Pixel(1109, 637), "scale picker and arrow");
    }
}
