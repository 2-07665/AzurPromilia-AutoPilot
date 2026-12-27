using Apap.Plugins.DailyChests;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void AmountChecks()
    {
        static int? Parse(string text) => ChestAmountParser.ParseYuniAmount([new(text, default)]);
        foreach (var text in new[] { "200", "x200", "×200", "+200", " 2 O o ", "X 2O0" })
            Check(Parse(text) == 200, "currency prefix and OCR normalization");
        Check(Parse("I,2O0") == 1200 && Parse("l 2 0 0") == 1200 && Parse("999,999") == 999999,
            "grouped amounts and upper bound");
        foreach (var text in new[] { "", "O", "-200", "1,00", "1,000,000", "200.5", "x+20", "no 20", "4/5" })
            Check(Parse(text) == null, "invalid currency");
        Check(ChestAmountParser.ParseYuniAmount([]) == null &&
            ChestAmountParser.ParseYuniAmount([new("17", default), new("200", default)]) == null, "ambiguous OCR");
        Check(ChestAmountParser.ValidHeights(1080, 1800) && ChestAmountParser.ValidHeights(1080, 1080) &&
            !ChestAmountParser.ValidHeights(1079, 1800) && !ChestAmountParser.ValidHeights(1080, 1079), "digit height bounds");
    }
}
