// The installation before sign-in on a pretend PC: pretend registry, installer, restarts and power cuts. Nothing real is changed.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Sharix
{
    class PowerCut : Exception { }
    class FakePc : SetupIo
    {
        public Dictionary<string, object> R = new Dictionary<string, object>(); public SetupFacts F = new SetupFacts();
        public string Driver = "610.47", Works = "610.47"; public List<string> Inf = new List<string> { "oem5.inf", "oem6.inf" }; public bool Kept = true, On = true;
        public int Restarts, Runs, SetupCode, Changes, SettingsRuns, CutAt = -1, Ops; public bool Hang, BadSetup, BadBack, BadSettings, Stuck; public string FilesWhy; public double Clock, Worst; public DateTime Time = new DateTime(2030, 1, 1);
        public List<string> Did = new List<string>(); public int LastPercent = -1; public bool Backwards;
        public List<CleanItem> Things = new List<CleanItem>(); public string OldWhy, NoErase; public bool EraseThrows, LookThrows, Lost; public int Code = 3010; public double Slow;
        public override List<string> Packs(SetupState s) { return Inf.ToList(); } public override string BadOld(SetupState s) { return OldWhy; } public override List<CleanItem> Look(SetupState s) { if (!On) throw new PowerCut(); if (LookThrows) throw new Exception("look"); return Things.Where(i => i.Kind != "package" || Inf.Count > 0).ToList(); } public override void Quiet(SetupState s) { Op("quiet"); } public override bool Visible() { return !Lost; }
        public override string Erase(SetupState s, CleanItem i, double minutes) { Op("erase " + i.Kind + " " + i.Path); Changes++; Clock += Slow; if (EraseThrows) throw new Exception("erase"); if (NoErase != null && i.Path != null && i.Path.Contains(NoErase)) return "busy"; Things.RemoveAll(x => x.Id == i.Id); return null; }
        // every action is a place where the power can go
        void Op(string what) { if (!On) throw new PowerCut(); if (Ops++ == CutAt) { On = false; throw new PowerCut(); } Did.Add(what); }
        public override object Read(string p, string n) { if (!On) throw new PowerCut(); object v; return R.TryGetValue(p + "|" + n, out v) ? v : null; }
        public override void Write(string p, string n, object v) { Op("write " + n + "=" + (n == "State" ? "" : v)); if (Stuck && n == "Start") return; if (v == null) R.Remove(p + "|" + n); else R[p + "|" + n] = v; }
        public override int Run(string exe, string args, double minutes)
        {
            if (minutes <= 0) throw new Exception("no time given"); Op("run " + exe + " " + args); Runs++; Changes++;
            if (args.StartsWith("/delete-driver")) { Inf.Remove(args.Split(' ')[1]); if (Inf.Count == 0) { Driver = null; Things.RemoveAll(x => x.Kind == "package"); } Clock += 0.5; return Code; }
            if (args == "/scan-devices") { Clock += 0.1; return 0; }
            if (args.StartsWith("/add-driver")) { Clock += 1; if (BadBack) return 5; Driver = "610.47"; Inf.Add("oem5.inf"); return 0; }
            if (Hang) { Clock += minutes; return -1; } Clock += 4; if (SetupCode == 0 || SetupCode == 1) { Driver = BadSetup ? null : "617.14"; Inf.Add("oem9.inf"); } return SetupCode;
        }
        public override SetupFacts Facts() { return F; } public override string BadFiles(SetupState s) { return FilesWhy; } public override string Card() { return Driver; } public override List<string> Infs() { return Inf.ToList(); }
        public override void Settings(SetupState s) { Op("settings"); SettingsRuns++; if (BadSettings) throw new Exception("settings"); }
        public override void CreateService() { Op("create"); R[DrvSetup.Svc + "|Start"] = 2; R[DrvSetup.Svc + "|ImagePath"] = "x"; } public override void RemoveService() { Op("delete service"); R.Remove(DrvSetup.Svc + "|Start"); R.Remove(DrvSetup.Svc + "|ImagePath"); }
        public override void Settle() { } public override void Wait(double s) { Op("wait"); Clock += s / 60; } public override void Restart() { Restarts++; }
        public override void Tell(int step, int from, int to, double m, string t) { if (from < LastPercent && step < 4) Backwards = true; LastPercent = from; } public override void Log(string s) { }
        public override double Minutes { get { return Clock; } } public override DateTime Now { get { return Time; } } public override string New { get { return "new"; } } public override string OldDir { get { return "old"; } } public override bool HasOld { get { return Kept; } }

        public bool Armed { get { return Engine.Same(Read(DrvSetup.Svc, "Start"), 2); } }
        // Windows starts: the service runs only when it is set to start by itself. Returns how many starts in a row ended with a restart
        public int PowerOn() { int loops = 0; for (int i = 0; i < 10; i++) { On = true; Clock = 0; if (!Armed) return loops; try { bool go = DrvSetup.Boot(this); Worst = Math.Max(Worst, Clock); if (!On) throw new PowerCut(); if (!go) return loops; } catch (PowerCut) { CutAt = -1; } loops++; } return loops; }
    }

    public static class DrvSetupTest
    {
        const string S = DrvSetup.Search + "|SearchOrderConfig";
        static FakePc Ready() { var f = new FakePc(); f.R[S] = 1; DrvSetup.Arm(f, new SetupState { Version = "617.14", Old = "610.47", Tweaks = true }); f.Did.Clear(); f.Ops = 0; return f; }
        static bool Normal(FakePc f) { return !f.Armed && Engine.Same(f.Read(DrvSetup.Search, "SearchOrderConfig"), 1); }
        static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }

        public static void Run(Action<string, bool> ck, StringBuilder o)
        {
            // normal run
            var f = Ready(); ck("armed", f.Armed && DrvSetup.Load(f).Phase == "armed" && f.Changes == 0); int loops = f.PowerOn(); var s = DrvSetup.Load(f);
            ck("normal run: installed, one restart", s.Phase == "done" && f.Driver == "617.14" && loops == 1 && f.SettingsRuns == 1); ck("normal run: start-up values back", Normal(f));
            ck("first action switches the service off", f.Did[0] == "write Start=4"); int off = f.Did.FindIndex(x => x.StartsWith("run ")); ck("the driver is touched after the service is gone", f.Did.IndexOf("delete service") < off && f.Did.IndexOf("delete service") > 0);
            ck("old removed before the new", f.Did.FindIndex(x => x.Contains("/delete-driver")) < f.Did.FindIndex(x => x.Contains("setup.exe"))); ck("progress never goes back", !f.Backwards); ck("report says done", DrvSetup.Report(DrvSetup.Recover(f, false), f.Card()).Contains("617.14 встановлено"));
            f = Ready(); f.SetupCode = 1; f.PowerOn(); ck("code 1 (restart needed) is a success", DrvSetup.Load(f).Phase == "done");
            f = Ready(); f.BadSettings = true; f.PowerOn(); ck("failed settings do not undo the driver", DrvSetup.Load(f).Phase == "done" && Normal(f));

            // installer failure
            f = Ready(); f.SetupCode = 5; loops = f.PowerOn(); s = DrvSetup.Load(f); ck("installer failure: old driver back", s.Phase == "restored" && f.Driver == "610.47" && loops == 1 && Normal(f) && s.Message.Contains("5"));
            f = Ready(); f.BadSetup = true; f.PowerOn(); ck("installed but the card does not work: old driver back", DrvSetup.Load(f).Phase == "restored" && f.Driver == "610.47" && Normal(f));
            f = Ready(); f.SetupCode = 5; f.BadBack = true; loops = f.PowerOn(); ck("going back fails too: Windows still starts", DrvSetup.Load(f).Phase == "failed" && loops == 1 && Normal(f));
            f = Ready(); f.SetupCode = 5; f.Kept = false; f.PowerOn(); ck("no copy of the old driver: reported", DrvSetup.Load(f).Phase == "failed" && Normal(f) && DrvSetup.Bad(DrvSetup.Load(f)));

            // time limit
            f = Ready(); f.Hang = true; loops = f.PowerOn(); s = DrvSetup.Load(f); ck("time limit: stopped, old driver back, one restart", s.Phase == "restored" && loops == 1 && Normal(f) && f.Worst > 20 && f.Worst < DrvSetup.Limit); o.AppendLine("     pretend minutes: " + f.Worst);
            f = Ready(); f.Hang = true; f.BadBack = true; f.PowerOn(); ck("time limit without a way back", DrvSetup.Load(f).Phase == "limit" && Normal(f));

            // the power goes at every single action
            f = Ready(); f.PowerOn(); int all = f.Ops, untouched = 0, midway = 0; bool start = true, loop = true, search = true, told = true, again = true;
            for (int i = 0; i < all; i++)
            {
                f = Ready(); f.CutAt = i; loops = f.PowerOn(); if (f.Armed) start = false; if (loops > 2) loop = false;
                int installs = f.Did.Count(x => x.Contains("setup.exe")); if (installs > 1) again = false;
                f.On = true; s = DrvSetup.Recover(f, false); if (!Normal(f)) search = false; if (s == null || s.Phase == "running" || s.Phase == "armed" || DrvSetup.Report(s, f.Card()) == "") told = false; if (f.Changes == 0) untouched++; else midway++;
            }
            ck("power cut at each of " + all + " actions: next start is normal", start && all > 12); ck("power cut: no restart loop", loop); ck("power cut: never a second installation", again); ck("power cut: Windows Update setting back after the program starts", search); ck("power cut: always reported", told); o.AppendLine("     cuts before the driver was touched " + untouched + ", later " + midway);
            f = Ready(); f.CutAt = f.Did.Count + 8; f.PowerOn(); f.On = true; s = DrvSetup.Recover(f, false); if (s.Phase == "interrupted") { DrvSetup.Back(f, s, 60); ck("after a crash the old driver can be put back", f.Driver == "610.47"); } else ck("the cut was in the middle", false);

            // never touches the driver when something is off
            f = Ready(); f.Stuck = true; ck("start value cannot be written: driver untouched", !DrvSetup.Boot(f) && f.Changes == 0);
            f = Ready(); f.R[DrvSetup.Reg + "|Attempts"] = 1; f.PowerOn(); ck("second attempt refused", f.Changes == 0 && DrvSetup.Load(f).Phase == "refused" && Normal(f));
            f = Ready(); f.Time = f.Time.AddMinutes(61); f.PowerOn(); ck("late start refused", f.Changes == 0 && DrvSetup.Load(f).Phase == "refused" && Normal(f));
            f = Ready(); f.Time = f.Time.AddDays(-400); f.PowerOn(); ck("wrong clock refused", f.Changes == 0 && Normal(f));
            f = Ready(); f.FilesWhy = "неповні"; ck("incomplete files refused without a restart", f.PowerOn() == 0 && f.Changes == 0 && DrvSetup.Load(f).Message == "неповні");
            f = Ready(); f.F.Updates = true; f.PowerOn(); ck("updates still running after the restart: refused", f.Changes == 0 && Normal(f));
            f = Ready(); f.F.BitLocker = 1; f.PowerOn(); ck("BitLocker that came back after the restart does not stop it", DrvSetup.Load(f).Phase == "done");
            f = Ready(); f.R.Remove(DrvSetup.Reg + "|State"); ck("lost plan: nothing done", f.PowerOn() == 0 && f.Changes == 0 && !f.Armed);
            f = Ready(); f.R[DrvSetup.Reg + "|State"] = "{broken"; ck("broken plan: nothing done", f.PowerOn() == 0 && f.Changes == 0 && !f.Armed);
            f = Ready(); f.R.Remove(DrvSetup.Svc + "|Start"); ck("service never ran: reported", DrvSetup.Recover(f, false).Phase == "refused"); f = Ready(); ck("waiting for the restart is left alone", DrvSetup.Recover(f, false).Phase == "armed" && f.Armed); DrvSetup.Cancel(f); ck("cancelled", !f.Armed && DrvSetup.Load(f) == null && f.PowerOn() == 0);

            // rehearsal
            f = new FakePc(); f.R[S] = 1; f.FilesWhy = "no package"; Action arm = () => { DrvSetup.Arm(f, new SetupState { Rehearsal = true, Version = "r", Old = "610.47" }); f.Did.Clear(); f.Ops = 0; }; arm(); loops = f.PowerOn(); s = DrvSetup.Recover(f, false);
            ck("rehearsal: one restart, nothing changed", s.Phase == "rehearsed" && loops == 1 && f.Changes == 0 && f.SettingsRuns == 0 && Normal(f) && f.Driver == "610.47" && f.Did[0] == "write Start=4" && !f.Did.Any(x => x.Contains("SearchOrderConfig"))); all = f.Ops; ck("rehearsal: report", DrvSetup.Report(s, f.Card()).StartsWith("Репетиція пройшла"));
            bool calm = true; for (int i = 0; i < all; i++) { f = new FakePc(); f.R[S] = 1; arm(); f.CutAt = i; loops = f.PowerOn(); f.On = true; s = DrvSetup.Recover(f, false); if (f.Changes != 0 || f.Armed || loops > 2 || s.Phase == "running" || s.Phase == "armed") calm = false; } ck("rehearsal: power cut at each of " + all + " actions is harmless", calm && all > 8);
            ck("rehearsal question says the driver stays", Shell.RehearsalAsk.Contains("Драйвер не чіпаємо") && Msg.Verb(Shell.RehearsalAsk) == "Перезапустити");

            // reasons to refuse
            Func<Action<SetupFacts>, string> why = a => { var x = new SetupFacts(); a(x); return DrvSetup.Why(x, false); }; ck("allowed on a good PC", why(x => { }) == null);
            ck("every reason refuses", new Action<SetupFacts>[] { x => x.Card = false, x => x.OnBattery = true, x => x.Updates = true, x => x.Free = 1L << 30, x => x.BitLocker = 1, x => x.BitLocker = 2, x => x.Cs2 = true, x => x.SafeMode = true }.Select(why).Where(x => x != null).Distinct().Count() == 8);
            f = new FakePc(); f.F.BitLocker = 1; ck("refused PC gets no service", Throws(() => DrvSetup.Arm(f, new SetupState { Version = "617.14" })) && !f.Armed && f.Did.Count == 0);

            // small parts
            string inf = "[Version]\r\nClass=Display\r\nClassGuid={4D36E968-E325-11CE-BFC1-08002BE10318}\r\nProvider=%NVIDIA%\r\nDriverVer=11/02/2026, 32.0.16.1714\r\n[Strings]\r\nNVIDIA=\"NVIDIA\"\r\n";
            ck("display inf recognised", SetupPc.OurInf(inf) && SetupPc.OurInf(inf.Replace("ClassGuid=", "ClassGUID   = ").Replace("Provider=", "Provider    = "))); ck("another maker left alone", !SetupPc.OurInf(inf.Replace("=\"NVIDIA\"", "=\"Advanced Micro Devices\""))); ck("NVIDIA USB driver left alone", !SetupPc.OurInf(inf.Replace("4D36E968", "36FC9E60"))); ck("NVIDIA HDMI sound recognised, virtual sound not", SetupPc.OurInf(inf.Replace("4D36E968", "4D36E96C") + "HDAUDIO\\FUNC_01") && !SetupPc.OurInf(inf.Replace("4D36E968", "4D36E96C")));
            ck("progress slows down and stays inside the step", SetupPc.Ease(25, 88, 5, 0) == 25 && SetupPc.Ease(25, 88, 5, 5) > 60 && SetupPc.Ease(25, 88, 5, 60) <= 88); ck("the service command does nothing for a person", SetupPc.Service() == 1);
            string ask = Shell.SetupAsk("617.14", "610.47", "драйвер", true, "Sharix Optimization: x", true); ck("the question names restarts, time and the way out", ask.Contains("2 перезапуски") && ask.Contains("45") && ask.Contains("кнопку живлення") && ask.Contains("а не більше FPS") && Msg.Verb(ask) == "Перезапустити");

            // the real PC, reading only
            var pc = new SetupPc(); var facts = pc.Facts(); o.AppendLine("     this PC: card " + pc.Card() + ", bitlocker " + facts.BitLocker + ", updates " + facts.Updates + ", battery " + facts.OnBattery + ", free GB " + (facts.Free >> 30) + ", infs " + string.Join(" ", pc.Infs()) + ", now: " + (DrvSetup.Why(facts, false) ?? "allowed"));
            ck("a working NVIDIA driver has its files found", pc.Card() == null || pc.Infs().Count > 0);
            var left = DrvSetup.Load(pc); ck("no service left on this PC", pc.Read(DrvSetup.Svc, "ImagePath") == null && (left == null || left.Phase != "armed" && left.Phase != "running"));
        }
    }
}
