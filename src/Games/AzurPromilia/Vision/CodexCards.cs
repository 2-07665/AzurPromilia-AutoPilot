using Apap.Core;
using System.Text.RegularExpressions;

namespace Apap.Games.AzurPromilia.Vision;

// Coordinates here are in the 1920 x 1080 UI. The normal list and the expanded
// picker have different row lengths. Card numbers can be missing or have suffixes.
public sealed class CodexCards(IEnumerable<string> ids)
{
    public const int Columns = 8, PageSize = Columns * 3;
    private readonly string[] order = ids.ToArray();
    public int Count => order.Length;
    public string this[int index] => order[index];

    public static string? Label(string text)
    {
        string compact = Regex.Replace(text.Normalize(System.Text.NormalizationForm.FormKC), @"\s+", "");
        var match = Regex.Match(compact, @"N[O0()]+[.,]?0*(\d+[a-z]?)", RegexOptions.IgnoreCase);
        return match.Success ? "NO." + match.Groups[1].Value.ToUpperInvariant() : null;
    }

    // Use the left edge of each NO. label, not its variable-width text centre.
    private IEnumerable<(int Index, double X)> Read(IEnumerable<TextHit> hits, int width)
    {
        foreach (var hit in hits)
        {
            if (Label(hit.Text) is not { } label) continue;
            int index = Array.IndexOf(order, label);
            if (index >= 0) yield return (index, hit.Bounds.X * 1920d / width);
        }
    }

    public int? PageStart(IEnumerable<TextHit> hits, int width, int row = 0)
    {
        var votes = new Dictionary<int, HashSet<int>>();
        foreach (var (index, x) in Read(hits, width))
        {
            int col = (int)Math.Round((x - 345) / 159);
            int start = index - row * Columns - col;
            if (col < 0 || col >= Columns || Math.Abs(x - 345 - col * 159) > 23 ||
                start < 0 || start % PageSize != 0) continue;
            if (!votes.TryGetValue(start, out var columns)) votes[start] = columns = [];
            columns.Add(col);
        }
        return votes.Count == 1 && votes.First().Value.Count >= Math.Min(2, Count - votes.First().Key)
            ? votes.First().Key : null;
    }

    // The expanded page may contain earlier owned cards, including the one that stalled.
    // A confirmed empty tail advances to the next page, never back to its first slot.
    public int NextOnPage(int next, IEnumerable<(int Slot, bool Gold)> owned, IReadOnlySet<string> scanned)
    {
        int start = next / PageSize * PageSize;
        int candidate = Math.Min(start + PageSize, Count);
        foreach (var (slot, _) in owned)
        {
            int index = start + slot;
            if (index >= next && index < candidate && !scanned.Contains(order[index])) candidate = index;
        }
        return candidate;
    }

    public static Pixel At(int width, int height, double x, double y) =>
        new((int)Math.Round(x * width / 1920), (int)Math.Round(y * height / 1080));

    public static Pixel Slot(int width, int height, int slot) =>
        At(width, height, 395 + slot % Columns * 159, 364 + slot / Columns * 172.5);

    // Fit the whole strip to the catalogue, including cards whose own label is clipped.
    public readonly record struct Strip(double Origin)
    {
        public const double Pitch = 165.5;
        public double Center(int index) => Origin + index * Pitch;
        public bool Visible(int index) => Center(index) is >= 392 and <= 1508;
        public bool Distant(int index) => Math.Abs(Center(index) - 960) > Pitch * PageSize;

        // Advance by at most five cards, leaving overlap. After overshooting, bring
        // the missing card back just inside the left edge instead of reversing a full stroke.
        public int Drag(int index)
        {
            if (Visible(index)) return 0;
            double x = Center(index);
            return (int)Math.Round(Math.Clamp((x < 392 ? 630 : 735) - x, -820, 820));
        }
    }

    public Strip? ReadStrip(IEnumerable<TextHit> hits, int width)
    {
        var estimates = Read(hits, width)
            .DistinctBy(hit => hit.Index)
            .Select(hit => hit.X + 53 - hit.Index * Strip.Pitch).Order().ToArray();
        if (estimates.Length < 2) return null;
        double origin = estimates[estimates.Length / 2];
        var consistent = estimates.Where(v => Math.Abs(v - origin) < 19).ToArray();
        return consistent.Length > estimates.Length / 2 ? new Strip(consistent.Average()) : null;
    }
}
