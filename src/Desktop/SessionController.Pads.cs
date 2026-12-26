using System.Windows.Interop;
using Apap.Windows;

namespace Apap.Desktop;

internal sealed partial class SessionController
{
    internal SessionPads Pads { get; } = new(root);

    internal async Task RestorePads()
    {
        if (_transition != null || _local == null || _childId != 0) throw new DataError("session.guard.busy");
        await Task.Run(() => Pads.Restore(manual: true));
    }

    private void WatchPads(Shell shell)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(shell).Handle);
        bool busy = false, again = false;
        source.AddHook(Changed);
        // Cover devices attached during the transition from the old shell.
        _ = Check();

        nint Changed(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == 0x219 && wParam == 7) // WM_DEVICECHANGE / DBT_DEVNODES_CHANGED
            {
                if (busy) again = true;
                else _ = Check();
            }
            return 0;
        }

        async Task Check()
        {
            busy = true;
            try
            {
                do
                {
                    again = false;
                    bool added = await Task.Run(Pads.Refresh);
                    // A driver rule cannot revoke a handle opened before the broadcast.
                    if (added && shell == _shell && _remote != null)
                    {
                        Lost(_remote, "session.padNewDevice");
                        return;
                    }
                } while (again && shell == _shell);
            }
            catch (Exception)
            {
                if (shell == _shell && _remote != null) Lost(_remote, "session.padFailed");
            }
            finally { busy = false; }
        }
    }
}
