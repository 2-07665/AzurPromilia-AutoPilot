using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Apap.Core;
using Apap.Games.AzurPromilia.Vision;
using Apap.Windows;
using OpenCvSharp;

namespace Apap.Desktop;

internal sealed partial class Workbench
{
    private async Task<bool> SelectFarmCharactersAsync(
        long runId, DeviceOptions dev, Mat? char1Tpl, Mat? char2Tpl, Mat? char3Tpl, Mat? nextHouseTpl,
        ReadText ocr, string locale, CancellationToken cancel)
    {
        // Step 8: Click 1st character slot to open character picker (if not already open)
        bool pickerOpen = false;
        for (int attempt = 1; attempt <= 3 && !pickerOpen; attempt++)
        {
            using var frame = GrabCodexFrame(dev, cancel);
            if (await IsLeftPickerOpenAsync(frame, ocr, locale, cancel).ConfigureAwait(false)
                && !await IsKiboPickerOpenAsync(frame, nextHouseTpl, ocr, locale, cancel).ConfigureAwait(false))
            {
                pickerOpen = true;
                break;
            }
            var slot1 = new Pixel((int)(frame.Width * 0.633), (int)(frame.Height * 0.500));
            CodexLog(string.Format(Program.Text("codex.message137"), slot1.X, slot1.Y));
            SendCodexClick(runId, slot1);
            pickerOpen = await PollScreenAsync<bool>(
                dev,
                async (f, ct) => await IsLeftPickerOpenAsync(f, ocr, locale, ct).ConfigureAwait(false)
                    && !await IsKiboPickerOpenAsync(f, nextHouseTpl, ocr, locale, ct).ConfigureAwait(false) ? true : null,
                timeoutMs: 6000,
                intervalMs: 300,
                cancel).ConfigureAwait(false) == true;
        }
        if (!pickerOpen)
        {
            CodexLog(Program.Text("codex.message138"));
            return false;
        }

        await WaitForScreenStableAsync(dev, cancel, 0.03, 0.18, 0.40, 0.68, minDelayMs: 600, maxWaitMs: 2500).ConfigureAwait(false);

        // Step 9: Locate and click each of the 3 characters in order: 忒拉拉 -> 艾妮丝 -> 寒悠悠
        var targets = new (string Label, Mat? Tpl)[]
        {
            (Program.Text("codex.term139"), char1Tpl),
            (Program.Text("codex.term141"), char2Tpl),
            (Program.Text("codex.term140"), char3Tpl),
        };

        foreach (var (label, tpl) in targets)
        {
            (Pixel Pos, double Score)? found = null;
            for (int scroll = 0; scroll < 2 && !found.HasValue; scroll++)
            {
                using var frame = GrabCodexFrame(dev, cancel);
                var candidate = CodexPicker.Character(frame, tpl);
                found = candidate?.Score >= 0.65 ? candidate : null;
                _log.Add("codex.farmLog", $"{label} pass={scroll + 1} score={candidate?.Score:F3} target={found?.Pos}");
                if (!found.HasValue && scroll == 0)
                {
                    int w = frame.Width, h = frame.Height;
                    SendCodexAction(runId, new InputAction(InputKind.Drag, DurationMs: 420,
                        From: new Pixel((int)(w * 0.22), (int)(h * 0.72)),
                        To: new Pixel((int)(w * 0.22), (int)(h * 0.28))));
                    await WaitForScreenStableAsync(dev, cancel, 0.03, 0.18, 0.40, 0.68, minDelayMs: 550, maxWaitMs: 2200).ConfigureAwait(false);
                }
            }

            if (!found.HasValue)
            {
                CodexLog(string.Format(Program.Text("codex.message142"), label));
                return false;
            }

            CodexLog(string.Format(Program.Text("codex.message143"), label, found.Value.Pos.X, found.Value.Pos.Y, found.Value.Score));
            SendCodexClick(runId, found.Value.Pos);
            await Task.Delay(700, cancel).ConfigureAwait(false);
        }

        await WaitForScreenStableAsync(dev, cancel, 0.56, 0.42, 0.34, 0.18, minDelayMs: 300, maxWaitMs: 2000).ConfigureAwait(false);
        CodexLog(Program.Text("codex.message144"));
        return true;
    }

    private async Task<bool> OpenFirstKiboPickerAsync(
        long runId, DeviceOptions dev, Mat? nextHouseTpl, ReadText ocr, string locale, CancellationToken cancel)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            using var frame = GrabCodexFrame(dev, cancel);
            if (await IsKiboPickerOpenAsync(frame, nextHouseTpl, ocr, locale, cancel).ConfigureAwait(false))
            {
                CodexLog(Program.Text("codex.message145"));
                return true;
            }
            // Bottom-right Kibo slot on the 1st deployed character (x ≈ 66.5%, y ≈ 52.1%)
            var kiboBtn = new Pixel((int)(frame.Width * 0.665), (int)(frame.Height * 0.521));
            CodexLog(string.Format(Program.Text("codex.message146"), kiboBtn.X, kiboBtn.Y));
            SendCodexClick(runId, kiboBtn);

            bool opened = await PollScreenAsync<bool>(
                dev,
                async (f, ct) => await IsKiboPickerOpenAsync(f, nextHouseTpl, ocr, locale, ct).ConfigureAwait(false) ? true : null,
                timeoutMs: 6000,
                intervalMs: 300,
                cancel).ConfigureAwait(false) == true;

            if (opened)
            {
                await WaitForScreenStableAsync(dev, cancel, 0.03, 0.18, 0.40, 0.68, minDelayMs: 550, maxWaitMs: 2500).ConfigureAwait(false);
                CodexLog(Program.Text("codex.message145"));
                return true;
            }
        }
        return false;
    }

    private static bool IsShowNamesToggleOn(Frame frame)
    {
        using var bgr = FrameToBgr(frame);
        int h = bgr.Rows, w = bgr.Cols;
        int x1 = Math.Clamp((int)(w * 0.370), 0, w - 1);
        int x2 = Math.Clamp((int)(w * 0.415), x1 + 1, w);
        int y1 = Math.Clamp((int)(h * 0.155), 0, h - 1);
        int y2 = Math.Clamp((int)(h * 0.195), y1 + 1, h);
        using var patch = new Mat(bgr, new Rect(x1, y1, x2 - x1, y2 - y1));
        using var hsv = new Mat();
        Cv2.CvtColor(patch, hsv, ColorConversionCodes.BGR2HSV);
        using var yellow = new Mat();
        Cv2.InRange(hsv, new Scalar(15, 110, 170), new Scalar(35, 255, 255), yellow);
        double ratio = Cv2.CountNonZero(yellow) / (double)(patch.Rows * patch.Cols);
        return ratio >= 0.03;
    }

    private async Task<bool> EnsureShowNamesEnabledAsync(long runId, DeviceOptions dev, CancellationToken cancel)
    {
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            using var frame = GrabCodexFrame(dev, cancel);
            if (IsShowNamesToggleOn(frame))
            {
                CodexLog(Program.Text("codex.message147"));
                return true;
            }
            var togPos = new Pixel((int)(frame.Width * 0.392), (int)(frame.Height * 0.175));
            CodexLog(string.Format(Program.Text("codex.message148"), togPos.X, togPos.Y));
            SendCodexClick(runId, togPos);

            bool turnedOn = await PollScreenAsync<bool>(
                dev,
                (f, _) => Task.FromResult<bool?>(IsShowNamesToggleOn(f) ? true : null),
                timeoutMs: 4000,
                intervalMs: 250,
                cancel).ConfigureAwait(false) == true;

            if (turnedOn)
            {
                await Task.Delay(450, cancel).ConfigureAwait(false);
                CodexLog(Program.Text("codex.message149"));
                return true;
            }
        }
        return false;
    }

    private static string StripKiboTraitPrefixes(string raw)
    {
        string s = NormalizeKiboName(raw);
        s = System.Text.RegularExpressions.Regex.Replace(s, Program.Text("codex.message150"), "");
        s = s.Replace(Program.Text("codex.term151"), "", StringComparison.Ordinal)
             .Replace(Program.Text("codex.term152"), "", StringComparison.Ordinal)
             .Replace(Program.Text("codex.term153"), "", StringComparison.Ordinal);
        return s;
    }

    private (Dictionary<string, (string Id, string Name, int Skill)> Unreached, HashSet<string> AllCatalogNames) BuildUnreachedKiboLookup()
    {
        var map = new Dictionary<string, (string Id, string Name, int Skill)>(StringComparer.Ordinal);
        var allNames = new HashSet<string>(StringComparer.Ordinal);
        lock (_codexLock)
        {
            var catalog = LoadCodexCatalog();
            var progress = LoadCodexProgress();
            foreach (var item in catalog)
            {
                string key = NormalizeKiboName(item.Name);
                if (string.IsNullOrEmpty(key)) continue;
                allNames.Add(key);

                progress.TryGetValue(item.Id, out var p);
                int count = Math.Clamp(p?.SkillCount ?? 0, 0, CodexSkillGoalMax);
                if (count >= CodexSkillGoalMax) continue;
                if (!map.ContainsKey(key))
                    map[key] = (item.Id, item.Name, count);
            }
        }
        return (map, allNames);
    }

    private static (string Key, string Id, string Name, int Skill)? MatchUnreachedByName(
        string clean,
        Dictionary<string, (string Id, string Name, int Skill)> unreached,
        HashSet<string> allCatalogNames)
    {
        if (clean.Length < 2) return null;

        if (unreached.TryGetValue(clean, out var exact))
            return (clean, exact.Id, exact.Name, exact.Skill);

        // If clean is an exact match for a known catalog Kibo that is ALREADY reached (e.g. 库库尔克 / 夜蝠 50/50),
        // NEVER fuzzy-match it to a similar unreached sibling/pre-evolution (e.g. 库库尔 / 小夜蝠)!
        if (allCatalogNames.Contains(clean))
            return null;

        // Strict fuzzy fallback: same length (>= 4) and edit distance == 1 (1 single OCR typo, never cross-length)
        if (clean.Length >= 4)
        {
            string? bestKey = null;
            int bestDist = int.MaxValue;
            int secondDist = int.MaxValue;
            foreach (var kv in unreached)
            {
                if (kv.Key.Length != clean.Length) continue;
                int d = EditDistance(clean, kv.Key);
                if (d < bestDist)
                {
                    secondDist = bestDist;
                    bestDist = d;
                    bestKey = kv.Key;
                }
                else if (d < secondDist)
                {
                    secondDist = d;
                }
            }
            if (bestKey != null && bestDist <= 1 && bestDist < secondDist)
            {
                var hit = unreached[bestKey];
                return (bestKey, hit.Id, hit.Name, hit.Skill);
            }
        }

        return null;
    }

    private static Mat CropKiboHouseThumb(Frame frame)
    {
        using var bgr = FrameToBgr(frame);
        int h = bgr.Rows, w = bgr.Cols;
        int x = Math.Clamp((int)(w * 0.035), 0, w - 1);
        int y = Math.Clamp((int)(h * 0.24), 0, h - 1);
        int rw = Math.Clamp((int)(w * 0.385), 1, w - x);
        int rh = Math.Clamp((int)(h * 0.56), 1, h - y);
        using var crop = new Mat(bgr, new Rect(x, y, rw, rh));
        var thumb = new Mat();
        Cv2.Resize(crop, thumb, new OpenCvSharp.Size(200, 200), 0, 0, InterpolationFlags.Area);
        return thumb;
    }

    private static async Task<List<(Pixel ClickPos, string RawText)>> ReadVisibleKiboLabelsAsync(
        Frame frame, ReadText ocr, string locale, CancellationToken cancel)
    {
        int w = frame.Width, h = frame.Height;
        int rx = Math.Clamp((int)(w * 0.025), 0, w - 1);
        int rw = Math.Clamp((int)(w * 0.40), 1, w - rx);

        // OCR 4 native-resolution horizontal row strips instead of one huge upscaled grid:
        // PaddleOCR's det model downscales large images (>960px), which crushed short 2-char labels like 菜鸡/燃喵.
        (double Y1, double Y2)[] strips =
        [
            (0.22, 0.39),
            (0.37, 0.54),
            (0.52, 0.69),
            (0.67, 0.85),
        ];

        var rawList = new List<(int X, int Y, Pixel ClickPos, string RawText)>();
        foreach (var (y1f, y2f) in strips)
        {
            int sy = Math.Clamp((int)(h * y1f), 0, h - 1);
            int sh = Math.Clamp((int)(h * (y2f - y1f)), 1, h - sy);
            var hits = await ocr(frame, new PixelRect(rx, sy, rw, sh), locale, cancel).ConfigureAwait(false);
            foreach (var hit in hits)
            {
                string txt = CompactText(hit.Text);
                if (txt.Length < 2) continue;
                int gx = hit.Bounds.Center.X;
                int gy = hit.Bounds.Center.Y;
                // Deduplicate hits caught on strip overlap
                if (rawList.Any(p => Math.Abs(p.X - gx) < 30 && Math.Abs(p.Y - gy) < 25))
                    continue;
                int clickY = Math.Max((int)(h * 0.24), gy - (int)(h * 0.038));
                rawList.Add((gx, gy, new Pixel(gx, clickY), txt));
            }
        }

        return rawList
            .OrderBy(p => p.Y / 40)
            .ThenBy(p => p.X)
            .Select(p => (p.ClickPos, p.RawText))
            .ToList();
    }

    private static Pixel? FindHouseButton(Frame frame, Mat? nextHouseTpl, bool previous = false)
    {
        int w = frame.Width, h = frame.Height;
        if (nextHouseTpl != null && !nextHouseTpl.Empty())
        {
            using var bgr = FrameToBgr(frame);
            int rx = Math.Clamp((int)(w * (previous ? 0.13 : 0.24)), 0, w - 1);
            int ry = Math.Clamp((int)(h * 0.16), 0, h - 1);
            int rw = Math.Clamp((int)(w * 0.09), 1, w - rx);
            int rh = Math.Clamp((int)(h * 0.08), 1, h - ry);
            using var roi = new Mat(bgr, new Rect(rx, ry, rw, rh));

            double bestScore = 0;
            Pixel? bestPos = null;
            foreach (double s in new[] { 0.35, 0.45, 0.55, 0.65, 0.75, 0.85, 0.95, 1.05 })
            {
                int tw = Math.Max(10, (int)(nextHouseTpl.Cols * s));
                int th = Math.Max(10, (int)(nextHouseTpl.Rows * s));
                if (tw >= roi.Cols || th >= roi.Rows) continue;
                using var scaled = new Mat();
                Cv2.Resize(nextHouseTpl, scaled, new OpenCvSharp.Size(tw, th), 0, 0, InterpolationFlags.Area);
                if (previous) Cv2.Flip(scaled, scaled, FlipMode.Y);
                using var res = new Mat();
                Cv2.MatchTemplate(roi, scaled, res, TemplateMatchModes.CCoeffNormed);
                Cv2.MinMaxLoc(res, out _, out double mv, out _, out OpenCvSharp.Point ml);
                if (mv > bestScore)
                {
                    bestScore = mv;
                    bestPos = new Pixel(rx + ml.X + tw / 2, ry + ml.Y + th / 2);
                }
            }
            if (bestScore >= 0.60 && bestPos.HasValue)
                return bestPos.Value;
        }
        return null;
    }

    private static async Task<string> ReadHouseTitleAsync(
        Frame frame, ReadText ocr, string locale, CancellationToken cancel)
    {
        int w = frame.Width, h = frame.Height;
        var hits = await ocr(frame, new PixelRect((int)(w * 0.18), (int)(h * 0.187), (int)(w * 0.10), (int)(h * 0.029)), locale, cancel).ConfigureAwait(false);
        return string.Concat(hits.Select(t => CompactText(t.Text)));
    }

    private static readonly double[] KiboSlotXs = [0.665, 0.760, 0.854];
    private const double KiboSlotY = 0.521;

    private int GetCodexSkillCount(string id)
    {
        lock (_codexLock)
        {
            var prog = LoadCodexProgress();
            return prog.TryGetValue(NormalizeCodexId(id), out var p)
                ? Math.Clamp(p.SkillCount, 0, CodexSkillGoalMax)
                : 0;
        }
    }

    private async Task<bool> OpenKiboPickerForSlotAsync(
        long runId, DeviceOptions dev, int slotIndex, Mat? nextHouseTpl, ReadText ocr, string locale, CancellationToken cancel)
    {
        double sx = KiboSlotXs[Math.Clamp(slotIndex, 0, 2)];
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            using var frame = GrabCodexFrame(dev, cancel);
            var kiboBtn = new Pixel((int)(frame.Width * sx), (int)(frame.Height * KiboSlotY));
            CodexLog(string.Format(Program.Text("codex.message154"), slotIndex + 1, kiboBtn.X, kiboBtn.Y));
            SendCodexClick(runId, kiboBtn);

            bool opened = await PollScreenAsync<bool>(
                dev,
                async (f, ct) => await IsKiboPickerOpenAsync(f, nextHouseTpl, ocr, locale, ct).ConfigureAwait(false) ? true : null,
                timeoutMs: 6000,
                intervalMs: 300,
                cancel).ConfigureAwait(false) == true;

            if (opened)
            {
                await WaitForScreenStableAsync(dev, cancel, 0.03, 0.18, 0.40, 0.68, minDelayMs: 550, maxWaitMs: 2500).ConfigureAwait(false);
                return true;
            }
        }
        return false;
    }

    private (string Summary, List<int> NewlyReachedSlots) IncrementFarmedSkillCounts((string Id, string Name)?[] slotKibos)
    {
        var summary = new List<string>(3);
        var newlyReached = new List<int>();
        lock (_codexLock)
        {
            var prog = LoadCodexProgress();
            for (int i = 0; i < slotKibos.Length; i++)
            {
                if (!slotKibos[i].HasValue) continue;
                var (id, name) = slotKibos[i]!.Value;
                string key = NormalizeCodexId(id);
                prog.TryGetValue(key, out var existing);
                int cur = Math.Clamp(existing?.SkillCount ?? 0, 0, CodexSkillGoalMax);
                int next = Math.Min(CodexSkillGoalMax, cur + 1);
                if (cur < CodexSkillGoalMax && next >= CodexSkillGoalMax)
                    newlyReached.Add(i);
                bool isVariant = IsVariantId(key);
                int starRem = existing != null
                    ? existing.StarBondRemaining
                    : (isVariant ? 0 : CodexStarBondMax);
                prog[key] = new CodexProgressItem(true, next, CodexSkillGoalMax, starRem);
                summary.Add(string.Format(Program.Text("codex.message155"), i + 1, key, name, next, CodexSkillGoalMax));
            }
            SaveCodexProgress(prog);
        }
        return (string.Join("、", summary), newlyReached);
    }

    private async Task<int> FillKiboSlotsAsync(
        long runId, DeviceOptions dev, (string Id, string Name)?[] slotKibos, IReadOnlyList<int> slotsToFill,
        CodexHouses houses, Mat? nextHouseTpl, ReadText ocr, string locale, CancellationToken cancel)
    {
        var (unreached, allCatalogNames) = BuildUnreachedKiboLookup();
        if (unreached.Count == 0)
        {
            CodexLog(Program.Text("codex.message156"));
            return 0;
        }
        CodexLog(string.Format(Program.Text("codex.message157"), string.Join("、", slotsToFill.Select(s => s + 1)), unreached.Count));

        // Exclude Kibos that are already staying in untouched slots so we never pick duplicates
        var pickedNames = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < slotKibos.Length; i++)
        {
            if (slotKibos[i].HasValue && !slotsToFill.Contains(i))
                pickedNames.Add(NormalizeKiboName(slotKibos[i]!.Value.Name));
        }

        int filledCount = 0;
        for (int idx = 0; idx < slotsToFill.Count; idx++)
        {
            int slot = slotsToFill[idx];
            cancel.ThrowIfCancellationRequested();

            // First slot in slotsToFill was already opened by OpenKiboPickerForSlotAsync
            if (idx > 0)
            {
                using var sf = GrabCodexFrame(dev, cancel);
                var nextSlot = new Pixel((int)(sf.Width * KiboSlotXs[slot]), (int)(sf.Height * KiboSlotY));
                CodexLog(string.Format(Program.Text("codex.message158"), slot + 1, nextSlot.X, nextSlot.Y));
                SendCodexClick(runId, nextSlot);
                await WaitForScreenStableAsync(dev, cancel, 0.03, 0.18, 0.40, 0.68, minDelayMs: 650, maxWaitMs: 2500).ConfigureAwait(false);
            }

            bool slotFilled = false;
            bool Eligible(string name) => unreached.ContainsKey(name) && !pickedNames.Contains(name);
            int skipped = 0;
            // A cached miss must not permanently rule out a replacement. On exhaustion
            // only, make one uncached pass before declaring the houses exhausted.
            for (int pass = 0; pass < 2 && !slotFilled; pass++)
            {
                if (pass > 0)
                {
                    if (skipped == 0) break;
                    houses.Clear();
                    CodexLog(Program.Text("codex.houseRecheck"));
                }
                var visited = new HashSet<CodexHouses.Page>();
                var seen = new HashSet<int>();
                int expected = 0;
                for (int houseIdx = 0; houseIdx < CodexHouses.Limit; houseIdx++)
                {
                    cancel.ThrowIfCancellationRequested();
                    using var frame = GrabCodexFrame(dev, cancel);
                    var stamp = CodexPicker.HouseStamp(frame);
                    var page = houses.Find(stamp);
                    if (page == null)
                    {
                        string title = await ReadHouseTitleAsync(frame, ocr, locale, cancel).ConfigureAwait(false);
                        page = houses.Add(stamp, title.Length == 0 ? Program.Text("codex.houseUnknown") : title, expected);
                    }
                    if (page.Number > 0) seen.Add(page.Number);
                    if (!visited.Add(page))
                    {
                        CodexLog(string.Format(Program.Text("codex.message159"), page.Title));
                        break;
                    }

                    var plan = page.Plan(Eligible);
                    if (plan != CodexHouses.Search.Read) skipped++;
                    if (plan == CodexHouses.Search.Skip)
                    {
                        CodexLog(string.Format(Program.Text("codex.houseSkip"), page.Title));
                    }
                    else
                    {
                        CodexLog(string.Format(Program.Text("codex.message160"), slot + 1, page.Title));
                        if (plan == CodexHouses.Search.Read && CodexHouses.Empty(stamp))
                        {
                            page.ObserveTop([], false);
                            CodexLog(Program.Text("codex.message162"));
                        }
                        else
                        {
                            if (plan == CodexHouses.Search.Read)
                                slotFilled = await PickAsync(frame, page, false).ConfigureAwait(false);
                            if (!slotFilled && page.NeedsLowerRead(Eligible))
                            {
                                await ScrollKiboHouseAsync(runId, dev, frame, cancel).ConfigureAwait(false);
                                using var lower = GrabCodexFrame(dev, cancel);
                                slotFilled = await PickAsync(lower, page, true).ConfigureAwait(false);
                            }
                        }
                    }
                    if (slotFilled || houseIdx + 1 == CodexHouses.Limit) break;
                    int steps = houses.Steps(page.Number, seen, Eligible);
                    if (steps == 0)
                    {
                        if (seen.Count < CodexHouses.Limit) skipped++;
                        break;
                    }
                    if (Math.Abs(steps) > 1)
                    {
                        skipped++;
                        CodexLog(string.Format(Program.Text("codex.houseSeek"), page.Number,
                            CodexHouses.Advance(page.Number, steps), Math.Abs(steps)));
                    }
                    expected = await SeekKiboHouseAsync(runId, dev, nextHouseTpl, houses, page.Number, steps, cancel).ConfigureAwait(false);
                    if (expected < 0) break;
                }
            }

            async Task<bool> PickAsync(Frame current, CodexHouses.Page page, bool lower)
            {
                var labels = await ReadVisibleKiboLabelsAsync(current, ocr, locale, cancel).ConfigureAwait(false);
                var names = new List<string>(labels.Count);
                (Pixel At, string Raw, string Key, string Id, string Name, int Skill)? choice = null;
                foreach (var (at, raw) in labels)
                {
                    string clean = StripKiboTraitPrefixes(raw);
                    var hit = MatchUnreachedByName(clean, unreached, allCatalogNames);
                    if (hit is { } match)
                    {
                        names.Add(match.Key);
                        if (choice == null && !pickedNames.Contains(match.Key))
                            choice = (at, raw, match.Key, match.Id, match.Name, match.Skill);
                    }
                    else if (allCatalogNames.Contains(clean)) names.Add(clean);
                }

                // Save all visible names before selecting the first one. Zero reads
                // on a non-empty screen leave it pending, never a negative cache hit.
                if (lower) page.ObserveBottom(names.Count > 0 ? names.ToArray() : null);
                else page.ObserveTop(names.Count > 0 ? names.ToArray() : null, labels.Count > 5 || names.Count == 0);
                if (choice is not { } picked) return false;
                cancel.ThrowIfCancellationRequested();
                pickedNames.Add(picked.Key);
                CodexLog(string.Format(Program.Text("codex.message163"), slot + 1, picked.Id, picked.Name, picked.Skill, picked.Raw));
                SendCodexClick(runId, picked.At);
                await Task.Delay(750, cancel).ConfigureAwait(false);
                slotKibos[slot] = (picked.Id, picked.Name);
                filledCount++;
                return true;
            }

            if (!slotFilled)
            {
                CodexLog(string.Format(Program.Text("codex.message168"), slot + 1));
                break;
            }
        }

        return filledCount;
    }

    private async Task ScrollKiboHouseAsync(long runId, DeviceOptions dev, Frame frame, CancellationToken cancel)
    {
        int w = frame.Width, h = frame.Height;
        // Scroll down via mouse wheel (avoids triggering "长按奇波或角色可拖动")
        using var beforeThumb = CropKiboHouseThumb(frame);
        var wheelCenter = new Pixel((int)(w * 0.22), (int)(h * 0.52));
        CodexLog(Program.Text("codex.message165"));
        SendCodexAction(runId, new InputAction(InputKind.Scroll, From: wheelCenter, Value: -840));
        await WaitForScreenStableAsync(dev, cancel, 0.03, 0.24, 0.40, 0.58, minDelayMs: 650, maxWaitMs: 2500).ConfigureAwait(false);

        // Fallback: if mouse wheel didn't move the grid, drag along the right edge of the grid
        using var checkMoved = GrabCodexFrame(dev, cancel);
        using var afterThumb = CropKiboHouseThumb(checkMoved);
        using var diff = new Mat();
        Cv2.Absdiff(beforeThumb, afterThumb, diff);
        if (Cv2.Mean(diff).Val0 < 2.0)
        {
            var from = new Pixel((int)(w * 0.415), (int)(h * 0.76));
            var to = new Pixel((int)(w * 0.415), (int)(h * 0.24));
            SendCodexAction(runId, new InputAction(InputKind.Drag, DurationMs: 320, From: from, To: to));
            await WaitForScreenStableAsync(dev, cancel, 0.03, 0.24, 0.40, 0.58, minDelayMs: 650, maxWaitMs: 2500).ConfigureAwait(false);
        }
    }

    private async Task<int> SeekKiboHouseAsync(long runId, DeviceOptions dev, Mat? nextHouseTpl,
        CodexHouses houses, int from, int steps, CancellationToken cancel)
    {
        int direction = Math.Sign(steps);
        for (int remaining = Math.Abs(steps); remaining > 0; remaining--)
        {
            int target = from == 0 ? 0 : CodexHouses.Advance(from, direction);
            var known = houses.ByNumber(target);
            if (!await NextKiboHouseAsync(runId, dev, nextHouseTpl, direction < 0, known,
                cancel).ConfigureAwait(false)) return -1;
            from = target;
            if (remaining == 1 || known == null) break;
            using var current = GrabCodexFrame(dev, cancel);
            if (!CodexHouses.SameView(known.Stamp, CodexPicker.HouseStamp(current))) break;
        }
        return from;
    }

    private async Task<bool> NextKiboHouseAsync(long runId, DeviceOptions dev, Mat? nextHouseTpl,
        bool previous, CodexHouses.Page? known, CancellationToken cancel)
    {
        using var frame = GrabCodexFrame(dev, cancel);
        var before = CodexPicker.HouseStamp(frame);
        var next = FindHouseButton(frame, nextHouseTpl, previous)
            ?? new Pixel((int)(frame.Width * (previous ? .173 : .290)), (int)(frame.Height * .199));
        cancel.ThrowIfCancellationRequested();
        SendCodexClick(runId, next);
        // The title changes before the grid loads. A blank transition
        // must never become a cached empty house.
        if (known != null && !CodexHouses.SameView(before, known.Stamp))
        {
            await Task.Delay(180, cancel).ConfigureAwait(false);
            var arrived = await PollScreenAsync<bool>(dev, (f, _) =>
                Task.FromResult<bool?>(CodexHouses.SameView(known.Stamp, CodexPicker.HouseStamp(f)) ? true : null),
                650, 75, cancel).ConfigureAwait(false);
            if (arrived == true) return true;
        }
        await WaitForScreenStableAsync(dev, cancel, .03, .18, .40, .68, 700, 2500).ConfigureAwait(false);
        using var settled = GrabCodexFrame(dev, cancel);
        if (!CodexHouses.SameView(before, CodexPicker.HouseStamp(settled))) return true;
        CodexLog(Program.Text("codex.message167"));
        return false;
    }
}
