namespace Apap.Windows;

internal sealed record PadRules(string[] Previous, string[] Applied)
{
    internal static bool GameControl(string type) => type.ToUpperInvariant() is "HID_DEVICE_SYSTEM_GAME" or
        "HID_DEVICE_UP:0001_U:0004" or "HID_DEVICE_UP:0001_U:0005" || type.StartsWith("HID_DEVICE_UP:0005_", StringComparison.OrdinalIgnoreCase);

    // A crash can leave either side of the list write. Any third state belongs to someone else.
    internal bool CanRestore(string[] actual, bool active)
    {
        if (actual.Length == 0) return !active;
        if (Applied.Length == 0 || Applied.Any(id => id.Split('!') is not [_, var sid] || !int.TryParse(sid, out int n) || n <= 0))
            return false;
        var current = new HashSet<string>(actual, StringComparer.OrdinalIgnoreCase);
        return current.SetEquals(Applied) || current.SetEquals(Previous) && current.IsSubsetOf(Applied);
    }
}
