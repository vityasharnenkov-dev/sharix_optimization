// SharixCores.exe: waits for a listed game, reserves cores while it runs, releases them when it exits.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace Sharix
{
    static class CoresHelper
    {
        static void Main(string[] a)
        {
            ulong keep, only; string[] games;
            using (var r = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = r.OpenSubKey(@"SOFTWARE\SharixOptimization\" + (a.Length > 0 ? a[0] : "Cores")))
            {
                if (k == null || !ulong.TryParse(Convert.ToString(k.GetValue("Background")), out keep) || (keep & CpuSets.Full) == 0) return;
                ulong.TryParse(Convert.ToString(k.GetValue("Game")), out only); games = ((string[])k.GetValue("Games", new string[0])).Select(g => g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g.Substring(0, g.Length - 4) : g).ToArray();
            }
            CpuSets.Release();                                   // clears leftovers of a killed copy
            var granted = new HashSet<int>(); bool on = false;
            while (true)
            {
                var now = new List<int>();
                foreach (var g in games) foreach (var p in Process.GetProcessesByName(g)) using (p) now.Add(p.Id);
                granted.RemoveWhere(id => !now.Contains(id));
                foreach (var id in now) if (!granted.Contains(id) && (only != 0 ? CpuSets.Give(id, only) : CpuSets.Grant(id))) granted.Add(id);
                bool want = only == 0 && now.Count > 0 && now.All(granted.Contains);
                if (want != on) { if (want) CpuSets.Limit(keep); else CpuSets.Release(); on = want; }
                Thread.Sleep(2000);
            }
        }
    }
}