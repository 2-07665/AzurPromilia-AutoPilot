using Apap.Core;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void CodexCardChecks()
    {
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
