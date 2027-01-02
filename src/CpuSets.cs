// Temporary core reservation: everything runs on the "background" cores, chosen processes may use all of them.
// Nothing is written to the boot configuration; a restart always clears it.
using System;
using System.Runtime.InteropServices;

namespace Sharix
{
    public static class CpuSets
    {
        [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int cls, ulong[] v, int len);
        [DllImport("ntdll.dll")] static extern int NtSetInformationProcess(IntPtr h, int cls, ulong[] v, int len);
        [DllImport("ntdll.dll")] static extern int RtlAdjustPrivilege(int p, bool on, bool thread, out bool old);
        [DllImport("kernel32.dll")] static extern bool GetSystemCpuSetInformation(IntPtr b, int len, out int ret, IntPtr p, uint f);
        [DllImport("kernel32.dll")] static extern bool SetProcessDefaultCpuSets(IntPtr p, uint[] ids, uint n);
        [DllImport("kernel32.dll")] static extern bool GetProcessDefaultCpuSets(IntPtr p, uint[] ids, uint n, out uint need);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public static ulong Full { get { int n = Environment.ProcessorCount; return n >= 64 ? ulong.MaxValue : (1UL << n) - 1; } }

        static void Each(Action<IntPtr> act)
        {
            int n; GetSystemCpuSetInformation(IntPtr.Zero, 0, out n, IntPtr.Zero, 0);
            var b = Marshal.AllocHGlobal(n);
            try { if (GetSystemCpuSetInformation(b, n, out n, IntPtr.Zero, 0)) for (int o = 0; o < n; o += Marshal.ReadInt32(b, o)) act(IntPtr.Add(b, o)); }
            finally { Marshal.FreeHGlobal(b); }
        }
        // logical CPUs that ordinary programs may not use now
        public static ulong Reserved()
        {
            ulong m = 0; Each(p => { if ((Marshal.ReadByte(p, 19) & 2) != 0) m |= 1UL << Marshal.ReadByte(p, 14); }); return m;
        }
        // everyone else is limited to this mask
        public static bool Limit(ulong mask)
        {
            bool old; RtlAdjustPrivilege(14, true, false, out old);
            return NtSetSystemInformation(168, new[] { mask }, 8) == 0;
        }
        public static bool Release() { return Limit(Full); }
        // one thread of every core except core 0
        public static ulong OneEach(int cores, int perCore) { ulong m = 0; for (int c = 1; c < cores; c++) m |= 1UL << (c * perCore); return m; }
        // asks Windows to run this process on the given logical CPUs only; it ends together with the process
        public static bool Give(int pid, ulong mask)
        {
            var h = OpenProcess(0x2000, false, pid); if (h == IntPtr.Zero) return false;
            try { var ids = new System.Collections.Generic.List<uint>(); Each(p => { if ((mask >> Marshal.ReadByte(p, 14) & 1) != 0) ids.Add((uint)Marshal.ReadInt32(p, 8)); }); return ids.Count > 0 && SetProcessDefaultCpuSets(h, ids.ToArray(), (uint)ids.Count); } finally { CloseHandle(h); }
        }
        // the logical CPUs a process was given, 0 = no choice made
        public static ulong Of(int pid)
        {
            var h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return 0; try { var ids = new uint[64]; uint n; ulong m = 0; if (!GetProcessDefaultCpuSets(h, ids, 64, out n)) return 0; Each(p => { if (Array.IndexOf(ids, (uint)Marshal.ReadInt32(p, 8), 0, (int)n) >= 0) m |= 1UL << Marshal.ReadByte(p, 14); }); return m; } finally { CloseHandle(h); }
        }
        // must succeed before Limit, otherwise the game itself would be squeezed
        public static bool Grant(int pid)
        {
            var h = OpenProcess(0x0200 | 0x2000, false, pid); if (h == IntPtr.Zero) return false;
            try
            {
                var ids = new uint[Environment.ProcessorCount]; int i = 0;
                Each(p => { if (i < ids.Length) ids[i++] = (uint)Marshal.ReadInt32(p, 8); });
                return i == ids.Length && NtSetInformationProcess(h, 67, new[] { Full }, 8) == 0 && SetProcessDefaultCpuSets(h, ids, (uint)i);
            }
            finally { CloseHandle(h); }
        }
    }
}