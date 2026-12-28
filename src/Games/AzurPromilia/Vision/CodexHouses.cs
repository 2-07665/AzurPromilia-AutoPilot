using System.Text.RegularExpressions;

namespace Apap.Games.AzurPromilia.Vision;

// One run, including replacements after a challenge. No click coordinates survive a page change.
public sealed class CodexHouses
{
    public const int Limit = 20;
    internal const int RowBytes = 640;
    public static bool Empty(byte[] stamp) => !stamp.AsSpan(RowBytes).ContainsAnyInRange((byte)0, (byte)95);
    public enum Search { Read, Scroll, Skip }

    private readonly Dictionary<int, string> _titles = [];
    public IReadOnlyDictionary<int, string> Titles => _titles;

    public static (int Number, string Title)? ReadTitle(string line)
    {
        string text = Regex.Replace(line.Normalize(System.Text.NormalizationForm.FormKC), @"\s+", "");
        if (text.Length <= 2 || !int.TryParse(text.AsSpan(0, 2), out int n) || n is < 1 or > Limit) return null;
        return (n, text[2..]);
    }

    public void Record(int number, string title) => _titles[number] = title;

    // A custom title can occur on several adjacent houses. Only the observed
    // sequence can disambiguate those numbers, never the title by itself.
    public int NumberFor(string title, int expected = 0)
    {
        if (expected > 0 && _titles.GetValueOrDefault(expected) == title) return expected;
        int only = 0;
        foreach (var (n, name) in _titles)
        {
            if (name != title) continue;
            if (only != 0) return 0;
            only = n;
        }
        return only;
    }

    public sealed class Page(byte[] stamp, string title, int number)
    {
        public int Number { get; } = number;
        public string Title { get; } = number > 0 ? $"{number:D2} {title}" : title;
        public byte[] Stamp { get; } = stamp;
        private string[]? _top;
        private string[]? _bottom;

        public void ObserveTop(string[]? names, bool more)
        {
            _top = names;
            _bottom = more ? null : [];
        }

        public void ObserveBottom(string[]? names) => _bottom = names;

        // A selection may end a scan before the lower half has ever been seen.
        // Re-evaluate the names against the current team and progress on every visit.
        public bool HasCandidate(Func<string, bool> eligible) =>
            _top?.Any(eligible) == true || _bottom?.Any(eligible) == true;

        public bool NeedsLowerRead(Func<string, bool> eligible) => _bottom == null || _bottom.Any(eligible);

        public Search Plan(Func<string, bool> eligible)
        {
            if (_top == null || _top.Any(eligible)) return Search.Read;
            return NeedsLowerRead(eligible) ? Search.Scroll : Search.Skip;
        }
    }

    private readonly List<Page> _pages = [];
    public Page? ByNumber(int number) => number > 0 ? _pages.FindLast(p => p.Number == number) : null;
    public Page? Find(byte[] stamp) => _pages.FindLast(page => SameView(page.Stamp, stamp));

    public Page Add(byte[] stamp, string title, int expected = 0)
    {
        // A selection overlay or a reordered house may have changed a previous view.
        if (_pages.Count >= Limit * 2) _pages.RemoveAt(0);
        int number = NumberFor(title, expected);
        if (number != 0) _pages.RemoveAll(p => p.Number == number);
        var page = new Page(stamp, title, number);
        _pages.Add(page);
        return page;
    }

    public static int Advance(int number, int steps) => (number - 1 + Limit + steps) % Limit + 1;

    // Signed number of arrow presses on the circular list. Prefer a known
    // match, then the nearest unread house (including unfinished lower halves).
    public int Steps(int from, IReadOnlySet<int> seen, Func<string, bool> eligible)
    {
        if (from == 0 || _titles.Count != Limit) return 1;
        int unread = 0;
        for (int distance = 1; distance <= Limit / 2; distance++)
        foreach (int step in new[] { distance, -distance })
        {
            int number = Advance(from, step);
            if (seen.Contains(number)) continue;
            var page = ByNumber(number);
            if (page?.HasCandidate(eligible) == true) return step;
            if (unread == 0 && page?.Plan(eligible) != Search.Skip) unread = step;
        }
        return unread;
    }

    public void Clear() => _pages.Clear();

    // Compare the title and each grid row separately so a different last card is
    // not diluted by the rest of the page. Identical titles alone never imply a wrap.
    public static bool SameView(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return false;
        for (int offset = 0; offset < a.Length; offset += RowBytes)
        {
            int end = Math.Min(offset + RowBytes, a.Length);
            int diff = 0;
            for (int i = offset; i < end; i++) diff += Math.Abs(a[i] - b[i]);
            if (diff > (offset == 0 ? 2 : 3) * (end - offset)) return false;
        }
        return true;
    }
}
