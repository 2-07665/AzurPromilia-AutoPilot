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
        Check(CodexCards.Slot(1280, 720, 23) is { X: 1005, Y: 473 } &&
            CodexCards.At(1280, 720, 1664, 956) == new Pixel(1109, 637), "scale picker and arrow");
    }
}
