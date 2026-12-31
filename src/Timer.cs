// Holds the Windows timer at 0.5 ms while running. Started by the SharixTimer task at logon.
using System.Runtime.InteropServices;
using System.Threading;

static class SharixTimer
{
    [DllImport("ntdll.dll")] static extern int NtSetTimerResolution(uint desired, bool set, out uint current);
    static void Main()
    {
        bool first;
        using (new Mutex(true, "SharixTimer", out first))
        {
            if (!first) return;
            uint cur;
            NtSetTimerResolution(5000, true, out cur);
            Thread.Sleep(Timeout.Infinite);
        }
    }
}
