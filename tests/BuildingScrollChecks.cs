using Apap.Games.AzurPromilia;
using Apap.Plugins.Home;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void BuildingScrollChecks()
    {
        var survey = new HomeBuildings();
        var previous = new HomeIndex();
        Check(survey.NewScanFrame(10) && !survey.NewScanFrame(10), "one observation per captured frame");
        survey.ObservePosition("row.1", 400, 6);
        survey.ObservePosition("row.1", 398, 6);
        survey.ObservePosition("row.1", 260, 6);
        for (int i = 0; i < 8; i++) survey.ObservePosition("row.1", 261, 6);
        Check(survey.ObserveRows(null, false) && !survey.Complete && survey.Save(previous, DateTimeOffset.UnixEpoch) == previous,
            "stalled scrolling ends incomplete without publishing an inventory");
        survey.Clear();
        Check(survey.NewScanFrame(10) && !survey.ObserveRows(null, false), "a fresh scan clears stalled state");
    }
}
