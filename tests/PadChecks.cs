using Apap.Windows;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void PadChecks()
    {
        Check(PadRules.GameControl("HID_DEVICE_UP:0001_U:0005") && PadRules.GameControl("hid_device_system_game"), "pad usages");
        Check(!PadRules.GameControl("HID_DEVICE_UP:0001_U:0002") && !PadRules.GameControl("HID_DEVICE_UP:0001_U:0006"), "exclude mouse and keyboard");
        var journal = new PadRules(["A!1", "B!1"], ["A!1", "B!1", "C!1"]);
        Check(journal.CanRestore(["B!1", "A!1"], true) && journal.CanRestore(["C!1", "A!1", "B!1"], false), "pad interrupted writes");
        Check(!journal.CanRestore(["A!1"], true) && !journal.CanRestore(["A!1", "B!2"], true), "pad restore rejects changed ownership");
        Check(!journal.CanRestore([], true) && journal.CanRestore([], false), "pad restore does not disable unrelated active rules");
    }
}
