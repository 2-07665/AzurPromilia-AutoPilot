using System.Runtime.InteropServices;
using Apap.Core;

namespace Apap.Windows;

// Read only the route controls, and only while the bound game owns the foreground.
// No global keyboard hook; in particular MapGesture keeps its own mouse registration.
public sealed class FarmRecordingButtons(Dictionary<string, string> bindings)
{
    private readonly int[] _keys = [0x04, NativeInput.Key(bindings["formation"]), NativeInput.Key(bindings["map"]),
        NativeInput.Key(bindings["jump"]), NativeInput.Key(bindings["descend"]), NativeInput.Key(bindings["mount"]),
        NativeInput.Key(bindings["forward"])];

    public int Read(DeviceStatus device)
    {
        if (!device.Foreground || device.WindowId == 0 || WindowTarget.GetForegroundWindow() != (nint)device.WindowId)
            return -1;
        int mask = 0;
        for (int i = 0; i < _keys.Length; i++)
            if (_keys[i] > 0 && GetAsyncKeyState(_keys[i]) < 0) mask |= 1 << i;
        return mask;
    }

    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
}
