using Apap.Games.AzurPromilia.Farm;
using Apap.Games.AzurPromilia.Vision;
using OpenCvSharp;

namespace Apap.Desktop;

internal sealed partial class Workbench
{
    // The numbered dropdown belongs to the world formation screen. A run
    // started in stage prep must not back out of that screen to collect it.
    private async Task<bool> IndexCodexHousesAsync(long runId, DeviceOptions dev, GameVision vision,
        Mat? starTpl, CodexHouses houses, string locale, CancellationToken cancel)
    {
        var read = CodexReader(vision, locale, cards: true);
        string back = _settings.Bindings["menu"];
        bool team;
        using (var first = GrabCodexFrame(dev, cancel))
        {
            team = FormationPage.Visible(first);
            if (!team && !vision.HasWorldCompass(first))
            {
                if (await FindStarCodexButtonAsync(first, starTpl, read, locale, cancel).ConfigureAwait(false) == null)
                    return true;
                SendCodexTap(runId, back, 140);
                if (!await WaitAsync(vision.HasWorldCompass, 6000).ConfigureAwait(false)) return false;
            }
        }

        CodexLog(Program.Text("codex.houseIndex"));
        if (!team) SendCodexTap(runId, _settings.Bindings["formation"], 80);
        if (!await WaitAsync(f => FormationPage.Visible(f) && FormationPage.TabsReady(f), 12000).ConfigureAwait(false))
        {
            using var check = GrabCodexFrame(dev, cancel);
            return vision.HasWorldCompass(check);
        }

        using (var overview = GrabCodexFrame(dev, cancel))
            SendCodexClick(runId, CodexCards.At(overview.Width, overview.Height, 248, 445));

        bool hasButton = await PollScreenAsync<bool>(dev, async (f, ct) =>
            await HasButton(f, ct).ConfigureAwait(false) ? true : null, 4500, 220, cancel).ConfigureAwait(false) == true;
        if (hasButton)
        {
            using (var picker = GrabCodexFrame(dev, cancel))
                SendCodexClick(runId, CodexCards.At(picker.Width, picker.Height, 592, 829));

            bool expanded = false;
            for (int move = 0; move < 5; move++)
            {
                await WaitForScreenStableAsync(dev, cancel, .185, .21, .14, .53, 420, 1600, sampleMs: 110).ConfigureAwait(false);
                using var frame = GrabCodexFrame(dev, cancel);
                var rows = await CodexPicker.HouseRows(frame, true, read, locale, cancel).ConfigureAwait(false);
                if (rows.Length < 2)
                {
                    if (!expanded && move == 0) continue;
                    break;
                }
                expanded = true;
                foreach (var (number, title) in rows) houses.Record(number, title);
                _log.Add("codex.farmLog", $"directory={string.Join(',', rows.Select(row => row.Number))}");
                if (houses.Titles.Count == CodexHouses.Limit || move == 4) break;
                int direction = rows[0].Number > 1 && !houses.Titles.ContainsKey(1) ? 1 : -1;
                if (direction < 0 && rows[^1].Number == CodexHouses.Limit) break;
                var center = CodexCards.At(frame.Width, frame.Height, 500, 510);
                SendCodexAction(runId, new(InputKind.Scroll, From: center, Value: direction * 720));
            }

            // With the list open Esc normally returns to the character strip.
            // Some clients can leave the house selector visible instead.
            if (expanded)
            {
                SendCodexTap(runId, back, 120);
                // The first Esc animates the portraits into the bottom strip.
                // The tabs are already visible while the game ignores the next Esc.
                await WaitForScreenStableAsync(dev, cancel, .18, .80, .66, .17, 820, 2400, sampleMs: 150)
                    .ConfigureAwait(false);
                if (await PollScreenAsync<bool>(dev, async (f, ct) =>
                    FormationPage.TabsReady(f) &&
                    (await CodexPicker.HouseRows(f, true, read, locale, ct).ConfigureAwait(false)).Length < 2
                        ? true : null, 3500, 200, cancel).ConfigureAwait(false) != true) return false;
            }
        }
        using (var current = GrabCodexFrame(dev, cancel))
        {
            if (!FormationPage.Visible(current) && FormationPage.TabsReady(current))
                SendCodexTap(runId, back, 120);
        }
        CodexLog(string.Format(Program.Text("codex.houseIndexed"), houses.Titles.Count));
        if (!await WaitAsync(f => FormationPage.Visible(f) && FormationPage.TabsReady(f), 2400).ConfigureAwait(false))
        {
            using var still = GrabCodexFrame(dev, cancel);
            if (vision.HasWorldCompass(still)) return true;
            if (!FormationPage.TabsReady(still) || FormationPage.Visible(still)) return false;
            SendCodexTap(runId, back, 140);
            if (!await WaitAsync(f => FormationPage.Visible(f) && FormationPage.TabsReady(f), 3500).ConfigureAwait(false))
                return false;
        }
        // Quick setup appears before the overview transition accepts input.
        await Task.Delay(750, cancel).ConfigureAwait(false);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var overview = GrabCodexFrame(dev, cancel);
            if (vision.HasWorldCompass(overview)) return true;
            if (!FormationPage.Visible(overview) || !FormationPage.TabsReady(overview)) return false;
            SendCodexTap(runId, back, 140);
            if (await WaitAsync(vision.HasWorldCompass, 6000).ConfigureAwait(false)) return true;
        }
        return false;

        async Task<bool> WaitAsync(Func<Frame, bool> matches, int timeout) =>
            await PollScreenAsync<bool>(dev, (frame, _) => Task.FromResult<bool?>(matches(frame) ? true : null),
                timeout, 180, cancel).ConfigureAwait(false) == true;

        async Task<bool> HasButton(Frame f, CancellationToken ct) =>
            FormationPage.TabsReady(f) && !FormationPage.Visible(f) &&
            (await CodexPicker.HouseRows(f, false, read, locale, ct).ConfigureAwait(false)).Length == 1;
    }
}
