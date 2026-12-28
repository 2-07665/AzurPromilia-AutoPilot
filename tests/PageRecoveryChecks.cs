using Apap.Games.AzurPromilia;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void CheckPageRecovery()
    {
        var recovery = new PageRecovery();
        recovery.Begin(100, 7);
        Check(recovery.Waiting(300, 7), "duplicate capture after loss");
        Check(!recovery.Waiting(350, 8), "fresh frame resumes observation");
        recovery.Begin(500, 9);
        Check(!recovery.Waiting(1700, 9), "static window cannot hang recovery");
        Check(!recovery.WaitForBoss(0, false, true, 10) && !recovery.WaitForBoss(0, true, true, 80), "only near boss");
        Check(recovery.WaitForBoss(100, true, true, 10) && recovery.WaitForBoss(30099, true, true, null), "boss intro survives lost pose");
        Check(!recovery.WaitForBoss(30100, true, true, 10), "boss intro deadline cannot slide");
        Check(!recovery.WaitForBoss(30200, true, false, 10) && recovery.WaitForBoss(30300, true, true, 10), "HUD resumes immediately");
        recovery.Reset();
        Check(!recovery.WaitForBoss(30400, true, true, null), "reset clears intro wait");
        var pixels = new byte[1280 * 180];
        Array.Fill(pixels, (byte)255, 175 * 1280, 5 * 1280);
        Check(PageRecovery.Black(pixels, 1280, new(0, 0, 320, 180)), "black transition with bottom HUD");
        Array.Fill(pixels, (byte)64, 80 * 1280, 20 * 1280);
        Check(!PageRecovery.Black(pixels, 1280, new(0, 0, 320, 180)), "visible page content");
    }
}
