using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Apap.Core;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Apap.Windows;

// HidHide 1.5.230: an instance ID suffixed by !N exempts session N from the block.
// Only borrow an empty, inactive configuration. Never replace a user's device or app list.
public sealed class SessionPads(string root)
{
    private readonly string _journal = Path.Combine(root, "session-pads.json");
    private readonly object _gate = new();
    private string[]? _owned;
    public bool Active => Volatile.Read(ref _owned) != null;

    public string Status()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(_journal) && (_owned == null || SessionExit.SlotId() == "empty")) return "session.padRecovery";
                using var driver = Open();
                Verify(driver, _owned);
                if (_owned != null) return "session.padActive";
                return Devices().Length == 0 ? "session.padNone" : "session.padReady";
            }
            catch (DataError ex) { return ex.Key; }
            catch (Exception) { return "session.padFailed"; }
        }
    }

    public void Begin()
    {
        lock (_gate)
        {
            if (File.Exists(_journal) || _owned != null) throw new DataError("session.padRecovery");
            using var driver = Open();
            Verify(driver, null);
            var rules = Devices();
            if (rules.Length == 0) throw new DataError("session.padNone");
            Apply(driver, rules);
        }
    }

    public bool Refresh()
    {
        lock (_gate)
        {
            if (_owned == null) return false;
            using var driver = Open();
            Verify(driver, _owned);
            var rules = _owned.Union(Devices(), StringComparer.OrdinalIgnoreCase).ToArray();
            if (rules.Length == _owned.Length) return false;
            Apply(driver, rules);
            return true;
        }
    }

    private void Apply(SafeFileHandle driver, string[] rules)
    {
        // The journal also covers interruption between the two independent driver writes.
        JsonFile.Save(_journal, new PadRules(_owned ?? [], rules));
        Verify(driver, _owned);
        _owned = rules;
        Write(driver, 2051, Encoding.Unicode.GetBytes(string.Join('\0', rules) + "\0\0"));
        if (!Flag(driver, 2052)) Write(driver, 2053, [1]);
        Verify(driver, rules);
    }

    public void Restore(bool manual)
    {
        lock (_gate)
        {
            if (manual && _owned != null) throw new DataError("session.guard.busy");
            if (!manual) _owned = null;
            if (SessionExit.SlotId() != "empty") throw new DataError("session.padRecovery");
            var rules = JsonFile.Read<PadRules>(_journal);
            using var driver = Open();
            var actual = List(driver, 2050);
            if (!rules.CanRestore(actual, Flag(driver, 2052)) || List(driver, 2048).Length != 0 || Flag(driver, 2054))
                throw new DataError("session.padConflict");
            if (Flag(driver, 2052)) Write(driver, 2053, [0]);
            if (actual.Length != 0) Write(driver, 2051, new byte[4]);
            Verify(driver, null);
            File.Delete(_journal);
        }
    }

    private static void Verify(SafeFileHandle driver, string[]? expected)
    {
        if (Flag(driver, 2054) || List(driver, 2048).Length != 0 || Flag(driver, 2052) != (expected != null) ||
            !new HashSet<string>(List(driver, 2050)).SetEquals(expected ?? [])) throw new DataError("session.padConflict");
    }

    private static string[] Devices()
    {
        using var owner = Process.GetCurrentProcess();
        int session = owner.SessionId;
        if (session <= 0 || session != WTSGetActiveConsoleSessionId()) throw new DataError("session.padConsole");
        const string hid = "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}";
        List<string> ids = [];
        // Include previously paired devices so reconnecting them needs no live intervention.
        foreach (var group in new[] { hid, "{05f5cfe2-4733-4950-a6bb-07aad01a3a84}", "{d61ca365-5af4-4486-998b-9db4734c6ca3}" })
        {
            const int byClass = 0x200;
            if (CM_Get_Device_ID_List_SizeW(out int length, group, byClass) != 0 || length < 1)
                throw new DataError("session.padFailed");
            var chars = new char[length];
            if (CM_Get_Device_ID_ListW(group, chars, length, byClass) != 0) throw new DataError("session.padFailed");
            int before = ids.Count;
            foreach (var id in new string(chars).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (group == hid)
                {
                    using var device = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + id);
                    if (!(device?.GetValue("HardwareID") is string[] hardware && hardware.Any(PadRules.GameControl)) &&
                        !(device?.GetValue("CompatibleIDs") is string[] types && types.Any(PadRules.GameControl))) continue;
                }
                if (id.Contains('!')) throw new DataError("session.padFailed");
                ids.Add($"{id}!{session}");
            }
            if (ids.Count != before)
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + group);
                if (key?.GetValue("UpperFilters") is not string[] filters || !filters.Contains("HidHide", StringComparer.OrdinalIgnoreCase))
                    throw new DataError("session.padDriver");
            }
        }
        return ids.ToArray();
    }

    private static SafeFileHandle Open()
    {
        string path = Path.Combine(Environment.SystemDirectory, "drivers", "HidHide.sys");
        if (!File.Exists(path)) throw new DataError("session.padDriver");
        var version = FileVersionInfo.GetVersionInfo(path);
        if (new Version(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart) < new Version(1, 5, 230))
            throw new DataError("session.padDriver");
        var handle = CreateFileW(@"\\.\HidHide", 0x80000000, 7, 0, 3, 0, 0);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        throw new DataError("session.padDriver");
    }

    private static bool Flag(SafeFileHandle driver, int command)
    {
        byte[] value = new byte[1];
        if (Io(driver, command, null, value) != 1) throw new DataError("session.padFailed");
        return value[0] != 0;
    }

    private static string[] List(SafeFileHandle driver, int command)
    {
        int length = Io(driver, command, null, null);
        if (length == 0) return [];
        var buffer = new byte[length];
        if (Io(driver, command, null, buffer) != length) throw new DataError("session.padFailed");
        return Encoding.Unicode.GetString(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static void Write(SafeFileHandle driver, int command, byte[] bytes) => Io(driver, command, bytes, null);
    private static int Io(SafeFileHandle driver, int command, byte[]? input, byte[]? output)
    {
        uint code = 0x80014000u | ((uint)command << 2);
        if (!DeviceIoControl(driver, code, input, input?.Length ?? 0, output, output?.Length ?? 0, out var size, 0))
            throw new DataError("session.padFailed");
        return size;
    }

    [DllImport("kernel32.dll")] private static extern int WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, int share, nint security, int mode, int flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool DeviceIoControl(SafeFileHandle driver, uint command,
        byte[]? input, int inputSize, [Out] byte[]? output, int outputSize, out int size, nint overlapped);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int length, int flags);
}
