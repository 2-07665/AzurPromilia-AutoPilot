using Apap.Games.AzurPromilia.Vision;

namespace Apap.Desktop;

internal sealed partial class Workbench
{
    private async Task<bool> ReadCodexCardAsync(long runId, DeviceOptions dev, Pixel at, string? expected, bool gold,
        bool switching, HashSet<string> scanned, ReadText ocr, string locale, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        SendCodexClick(runId, at);
        await Task.Delay(switching ? 230 : 330, cancel).ConfigureAwait(false);
        string? expectedName = switching && expected != null ? FindCodexNameById(expected) : null;
        long sequence = -1;
        return await PollScreenAsync<bool>(dev, async (frame, token) =>
        {
            if (sequence == frame.Sequence || !CodexPicker.InDetail(frame)) return null;
            sequence = frame.Sequence;
            var detail = await ParseCodexDetailAsync(frame, ocr, locale, token, expectedName).ConfigureAwait(false);
            if (detail.Count is not int count) return null;
            // The carousel can keep the old detail visible while the card selection changes.
            // Do not use a predicted card as evidence that the click succeeded.
            string? id = ResolveCodexId(detail.Id, switching ? null : expected, detail.Name, detail.RawText);
            if (id == null || switching && (id != expected || detail.Id != null && detail.Id != expected)) return null;
            token.ThrowIfCancellationRequested();
            if (!scanned.Add(id)) return true;
            int val = gold ? CodexSkillGoalMax : Math.Clamp(count, 0, CodexSkillGoalMax);
            int rem = IsVariantId(id) ? 0 : Math.Clamp(detail.StarBondRemaining, 0, CodexStarBondMax);
            lock (_codexLock)
            {
                var progress = LoadCodexProgress();
                progress[id] = new CodexProgressItem(true, val, CodexSkillGoalMax, rem);
                SaveCodexProgress(progress);
            }
            string tag = val >= CodexSkillGoalMax ? Program.Text("codex.term14") : Program.Text("codex.term15");
            string star = rem == 0 ? Program.Text("codex.term16") : string.Format(Program.Text("codex.message17"), rem);
            string note = gold ? Program.Text("codex.term18") : detail.Note;
            string name = string.IsNullOrEmpty(detail.Name) ? FindCodexNameById(id) : detail.Name;
            CodexLog(string.Format(Program.Text("codex.message19"), tag, id, name, val, CodexSkillGoalMax, note, star));
            return true;
        }, switching ? 1650 : 3500, 135, cancel).ConfigureAwait(false) == true;
    }

    private async Task<int> ScanCodexPickerAsync(long runId, DeviceOptions dev, CodexCards cards, int next,
        HashSet<string> scanned, HashSet<string> unread, ReadText ocr, string locale, CancellationToken cancel)
    {
        int clicks = 0, drags = 0, jumps = 0;
        int misses = 0, moves = 0, failedClicks = 0;
        while (next < cards.Count)
        {
            cancel.ThrowIfCancellationRequested();
            while (next < cards.Count && scanned.Contains(cards[next])) next++;
            if (next >= cards.Count) break;
            using var frame = GrabCodexFrame(dev, cancel);
            var observed = CodexPicker.InDetail(frame)
                ? cards.ReadStrip(await CodexPicker.Labels(frame, false, ocr, locale, cancel).ConfigureAwait(false), frame.Width)
                : null;
            if (observed == null && ++misses < 4)
            {
                await Task.Delay(180, cancel).ConfigureAwait(false);
                continue;
            }
            misses = 0;
            // Use the verified expanded page for a long jump or a stalled strip.
            // Read the pending card itself so a bad strip cannot strand this scan again.
            if (observed is not { } strip || strip.Distant(next) || (!strip.Visible(next) && moves >= 3) || failedClicks >= 2)
            {
                string reason = observed == null ? "labels" : failedClicks >= 2 ? "detail" : moves >= 3 ? "drag" : "jump";
                _log.Add("codex.scanLog", $"picker={reason} next={cards[next]} updated={scanned.Count}");
                moves = 0;
                int start = next / CodexCards.PageSize * CodexCards.PageSize;
                using var page = await OpenPageAsync(start).ConfigureAwait(false);
                if (page == null) break;
                var owned = CodexPicker.Owned(page);
                int target = cards.NextOnPage(next, owned, scanned);
                int end = Math.Min(start + CodexCards.PageSize, cards.Count);
                if (target == end)
                {
                    // Recheck an empty tail after the card fade-in, on the same verified page.
                    await Task.Delay(260, cancel).ConfigureAwait(false);
                    using var check = GrabCodexFrame(dev, cancel);
                    if (await ReadPageAsync(check).ConfigureAwait(false) != start) break;
                    owned = CodexPicker.Owned(check);
                    target = cards.NextOnPage(next, owned, scanned);
                }
                CodexLog(string.Format(Program.Text("codex.pickerPage"), cards[start], owned.Count));
                if (target != next)
                {
                    if (failedClicks > 0) unread.Add(cards[next]);
                    failedClicks = 0;
                }
                next = target;
                if (next == end) continue;
                int slot = next - start;
                var at = CodexCards.Slot(page.Width, page.Height, slot);
                bool gold = owned.First(x => x.Slot == slot).Gold;
                jumps++;
                if (!await ReadCodexCardAsync(runId, dev, at, cards[next], gold, true, scanned, ocr, locale, cancel)
                    .ConfigureAwait(false))
                {
                    if (++failedClicks < 2) continue;
                    unread.Add(cards[next]);
                    CodexLog(string.Format(Program.Text("codex.message13"), at.X, at.Y, cards[next]));
                }
                failedClicks = 0;
                next++;
                continue;
            }

            if (!strip.Visible(next))
            {
                moves++;
                int dx = strip.Drag(next);
                if (dx > 0) CodexLog(string.Format(Program.Text("codex.stripBack"), cards[next]));
                int duration = Math.Clamp(Math.Abs(dx) / 2, 230, 420);
                const int hold = 500;
                const int sampleMs = 75;
                drags++;
                cancel.ThrowIfCancellationRequested();
                SendCodexAction(runId, new InputAction(InputKind.Drag, DurationMs: duration,
                    From: CodexCards.At(frame.Width, frame.Height, 960 - dx / 2d, 957),
                    To: CodexCards.At(frame.Width, frame.Height, 960 + dx / 2d, 957)) { DragEndHoldMs = hold });
                // Sample across release. The number row moves with the strip but the sprites below it animate.
                await WaitForScreenStableAsync(dev, cancel, .17, .82, .66, .019,
                    minDelayMs: duration + hold + 70 - sampleMs, maxWaitMs: 1550, sampleMs: sampleMs)
                    .ConfigureAwait(false);
                continue;
            }

            // Inspect all consecutive unowned cards on this frame. A click may recenter
            // the strip, so always locate it again after clicking.
            moves = 0;
            while (next < cards.Count && strip.Visible(next))
            {
                double x = strip.Center(next);
                if (scanned.Contains(cards[next]) || CodexPicker.StripBadge(frame, x) is not bool gold)
                {
                    if (failedClicks > 0)
                    {
                        failedClicks = 2;
                        break;
                    }
                    next++;
                    continue;
                }
                var at = CodexCards.At(frame.Width, frame.Height, x, 957);
                clicks++;
                if (!await ReadCodexCardAsync(runId, dev, at, cards[next], gold, true, scanned, ocr, locale, cancel)
                    .ConfigureAwait(false))
                {
                    failedClicks++;
                    break;
                }
                failedClicks = 0;
                next++;
                break;
            }
        }
        CodexLog(string.Format(Program.Text("codex.pickerSummary"), clicks, drags, jumps));
        return next;

        async Task<int?> ReadPageAsync(Frame frame)
        {
            if (CodexPicker.InDetail(frame)) return null;
            for (int row = 0; row < CodexCards.PageSize / CodexCards.Columns; row++)
            {
                var labels = await CodexPicker.Labels(frame, true, ocr, locale, cancel, row).ConfigureAwait(false);
                if (cards.PageStart(labels, frame.Width, row) is int start) return start;
            }
            return null;
        }

        async Task<Frame?> OpenPageAsync(int wanted)
        {
            using (var frame = GrabCodexFrame(dev, cancel))
            {
                if (CodexPicker.InDetail(frame))
                    SendCodexClick(runId, CodexCards.At(frame.Width, frame.Height, 1664, 956));
            }
            int previous = -1;
            bool retry = true;
            for (int step = 0; step < cards.Count + CodexCards.PageSize; step += CodexCards.PageSize)
            {
                await WaitForScreenStableAsync(dev, cancel, .17, .26, .66, .47, 230, 1700).ConfigureAwait(false);
                using var frame = GrabCodexFrame(dev, cancel);
                if (await ReadPageAsync(frame).ConfigureAwait(false) is not int actual || actual == previous)
                {
                    // Allow a delayed transition without clicking the arrow twice.
                    if (!retry) return null;
                    retry = false;
                    continue;
                }
                if (actual == wanted) return frame.Retain();
                previous = actual;
                SendCodexClick(runId, CodexCards.At(frame.Width, frame.Height, actual < wanted ? 1860 : 60, 540));
            }
            return null;
        }
    }
}
