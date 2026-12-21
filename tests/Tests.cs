// Clockwork tests: real tasks in the real Task Scheduler (folder \ClockworkTests), plus pictures of the windows.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Clockwork;

static class Tests
{
    static int failed;
    const string Dir = "\\ClockworkTests";

    static void Ok(bool ok, string what) { Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what); if (!ok) failed++; }
    static void Eq(object a, object b, string what) { Ok(Equals(a, b), what + (Equals(a, b) ? "" : "  got <" + a + "> wanted <" + b + ">")); }

    [STAThread]
    static int Main(string[] args)
    {
        Fmt.Use24h = true;
        Directory.CreateDirectory(@"build\shots");
        if (args.Length > 0) { Screen(); return 0; }
        try { Words(); Updates(); Real(); } catch (Exception e) { Console.WriteLine(e); failed++; }
        finally { Clean(); }
        try { Languages(); } catch (Exception e) { Console.WriteLine(e); failed++; }
        finally { L.Use("en"); }
        try { Pictures(); } catch (Exception e) { Console.WriteLine(e); failed++; }
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        return failed == 0 ? 0 : 1;
    }

    static void Clean()
    {
        foreach (TaskInfo t in Engine.Load(null).Tasks.Where(t => t.Folder.StartsWith(Dir))) { Engine.Do("stop", t.Path, null, null, null); Engine.Do("delete", t.Path, null, null, null); }
        Engine.Do("rmdir", Dir + "\\Sub", null, null, null); Engine.Do("rmdir", Dir, null, null, null);
    }

    static int Save(string name, TaskDoc d)
    {
        int hr = Engine.Do("save", Dir + "\\" + name, d.Xml, null, null);
        if (hr != 0) Console.WriteLine("        0x" + hr.ToString("X8") + " " + Engine.LastError);
        return hr;
    }

    static TaskDoc Doc(string cmd, string args, params TriggerModel[] t) { var d = TaskDoc.New(); d.SetExec(cmd, args, null); d.WriteTriggers(t); return d; }

    static void Words()
    {
        Console.WriteLine("Words");
        var at = new DateTime(2030, 1, 5, 8, 30, 0);
        at = new DateTime(2020, 1, 5, 8, 30, 0);
        Eq(new TriggerModel { Start = at }.Describe(), "Every day at 08:30", "daily");
        Eq(new TriggerModel { Start = at, Repeat = "PT15M" }.Describe(), "Every 15 minutes", "every 15 minutes");
        Eq(new TriggerModel { Start = at, Repeat = "PT1H" }.Describe(), "Every hour", "every hour");
        Eq(new TriggerModel { Start = at, Kind = TriggerKind.Weekly, Days = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday } }.Describe(), "Weekdays at 08:30", "weekdays");
        Eq(new TriggerModel { Start = at, Kind = TriggerKind.Monthly, LastDay = true }.Describe(), "Monthly on day 1, last at 08:30", "monthly");
        Eq(new TriggerModel { Start = new DateTime(2030, 1, 5, 8, 30, 0), Kind = TriggerKind.Once }.Describe(), "Once, Jan 5, 2030 at 08:30", "once");
        // typed schedules
        string[] typed = { "every 90 seconds", "Every 1 minute 30 seconds", "every 75s", "Every 1 minute 15 seconds", "every 1.5 hours", "Every 1 hour 30 minutes", "hourly", "Every hour", "every half hour", "Every 30 minutes",
            "weekdays at 8:30", "Weekdays at 08:30", "mon-fri 8:30:15", "Weekdays at 08:30:15", "Mon, Wed at 7", "Mon, Wed at 07:00", "every tuesday at 6pm", "Tue at 18:00", "weekends at noon", "Weekends at 12:00",
            "every day at 20:00", "Every day at 20:00", "8:30", "Every day at 08:30", "every 3 days at 9", "Every 3 days at 09:00", "every 2 weeks on friday at 10", "Fri at 10:00, every 2 weeks",
            "first monday at 9", "Monthly on the first Mon at 09:00", "last friday of june at 17:00", "Monthly on the last Fri at 17:00 in Jun", "last day of the month at 18:00", "Monthly on the last day at 18:00", "monthly on 1, 15 at 9", "Monthly on day 1, 15 at 09:00",
            "every 15 minutes from 8:00 for 10 hours", "Every day at 08:00, then every 15 minutes for 10 hours", "every 90 seconds on weekdays from 9:00 for 8h", "Weekdays at 09:00, then every 1 minute 30 seconds for 8 hours",
            "on startup", "When Windows starts", "when i unlock", "When you unlock the PC", "lock", "When you lock the PC", "at logon", "When you sign in", "when idle", "When the PC is idle", "wakes from sleep", "When the PC wakes from sleep" };
        for (int i = 0; i < typed.Length; i += 2) { TriggerModel q = Quick.Parse(typed[i]); Eq(q == null ? "?" : q.Describe(), typed[i + 1], "\"" + typed[i] + "\""); }
        foreach (string bad in new[] { "", "asdf", "every", "every banana", "at 25:00", "every 5 bananas" }) Ok(Quick.Parse(bad) == null, "not a schedule: \"" + bad + "\"");
        string iso;
        string[] len = { "90 seconds", "PT1M30S", "90s", "PT1M30S", "1h 30m", "PT1H30M", "1:30:05", "PT1H30M5S", "1.5 hours", "PT1H30M", "2 days and 3 seconds", "P2DT3S", "a minute", "PT1M", "1 week", "P7D", "0s", "PT0S" };
        for (int i = 0; i < len.Length; i += 2) Eq(Fmt.TryDuration(len[i], out iso) ? iso : "?", len[i + 1], "length " + len[i]);
        foreach (string x in new[] { "", "5", "5 bananas", "h", "-5s" }) Ok(!Fmt.TryDuration(x, out iso), "not a length: \"" + x + "\"");
        foreach (string x in new[] { "PT1M30S", "PT1H30M5S", "P2DT3S", "P7D" }) Ok(Fmt.TryDuration(Fmt.Duration(x), out iso) && Fmt.Span(iso) == Fmt.Span(x), "length text reads back " + x);

        // next runs
        var now = new DateTime(2026, 12, 21, 14, 0, 7);
        Func<string, string> nx = q => string.Join(" ", Quick.Parse(q).Next(now).Take(3).Select(d => d.ToString("MMdd-HHmmss")).ToArray());
        TriggerModel fast = Quick.Parse("every 75 seconds"); fast.Start = new DateTime(2016, 1, 1);
        Eq(string.Join(" ", fast.Next(now).Take(3).Select(d => d.ToString("HHmmss")).ToArray()), "140115 140230 140345", "next: every 75 seconds, started 10 years ago");
        TriggerModel win = Quick.Parse("every 4 hours on weekdays from 8:00 for 10 hours"); win.Start = new DateTime(2026, 12, 1, 8, 0, 0);
        Eq(string.Join(" ", win.Next(now).Take(4).Select(d => d.ToString("MMdd-HH")).ToArray()), "1221-16 1222-08 1222-12 1222-16", "next: a window on weekdays");
        TriggerModel dow = Quick.Parse("last friday at 9"); dow.Start = new DateTime(2026, 12, 1, 9, 0, 0);
        Eq(string.Join(" ", dow.Next(now).Take(3).Select(d => d.ToString("MMdd")).ToArray()), "1225 0129 0226", "next: last Friday");
        dow.Until = new DateTime(2027, 2, 1); Eq(dow.Next(now).Count(), 2, "next: stops at expiry");

        Ok(Quick.Parse("every 30 seconds").Problem() != null && Quick.Parse("every 1 minute").Problem() == null, "one minute is the fastest repeat");
        TimeSpan t;
        foreach (string s in new[] { "18:30", "1830", "18.30", "6:30 PM", "6:30pm" }) Ok(Fmt.TryTime(s, out t) && t == new TimeSpan(18, 30, 0), "time " + s);
        Ok(!Fmt.TryTime("25:00", out t) && !Fmt.TryTime("", out t), "bad times refused");
        Ok(!Results.IsBad(3, @"C:\Windows\System32\robocopy.exe") && Results.IsBad(8, "robocopy") && Results.IsBad(1, "cmd.exe") && !Results.IsBad(Results.NeverRan, ""), "robocopy's 1-7 are not failures");
        Eq(Results.Describe(unchecked((int)0x80070002)), "File not found", "result words");
        string big = "\\Zażółć 'x'\n\\b\0<Task/>";
        Eq(Engine.Unpack(Engine.Pack(big)), big, "elevation arguments survive");
        Eq(Engine.Elevated("enable", Engine.Pack("\\NoSuchTask\0")), unchecked((int)0x80070002), "elevated copy reports errors");
    }

    /// <summary>A made-up language: every translated text gets accents, so one that is still plain was missed.</summary>
    static string Fake(string s)
    {
        return System.Text.RegularExpressions.Regex.Replace(s, @"\{\d\}|[aeiouy]", m => m.Value[0] == '{' ? m.Value : "áéíóúý"["aeiouy".IndexOf(m.Value[0])].ToString());
    }

    static void Languages()
    {
        Console.WriteLine("Languages");
        Eq(string.Join(" ", new[] { 1, 2, 5, 12, 22, 25, 112 }.Select(n => L.Form("pl", n).ToString()).ToArray()), "0 1 2 2 1 2 2", "Polish plurals");
        Eq(string.Join(" ", new[] { 1, 2, 5, 11, 21, 22 }.Select(n => L.Form("ru", n).ToString()).ToArray()), "0 1 2 2 0 1", "Russian plurals");
        Eq(L.Form("ja", 5) + " " + L.Form("fr", 0) + " " + L.Form("de", 0) + " " + L.Form("sl", 102), "0 0 1 1", "other plurals");

        Directory.CreateDirectory(@"build\lang");
        var days = new HashSet<string> { "ddd, MMM d", "MMM d, yyyy", "ddd, MMM d, yyyy", "MMMM yyyy" };
        string[] file = File.ReadAllLines(@"lang\_template.json");
        var o = new System.Text.StringBuilder(); string key = null;
        var lit = new System.Text.RegularExpressions.Regex("^    (\"(?:\\\\.|[^\"\\\\])*\"): (\"\"|\\[)(,?)$");
        foreach (string l in file)
        {
            var m = lit.Match(l);
            if (m.Success)
            {
                key = m.Groups[1].Value; string raw = key.Trim('"'), t = days.Contains(raw) ? key : Fake(key).Replace("\\ú", "\\u").Replace("\\ń", "\\n");
                o.AppendLine("    " + key + ": " + (m.Groups[2].Value == "[" ? "[" : t + m.Groups[3].Value)); key = t;
            }
            else if (l == "      \"\",") o.AppendLine("      " + key + ",");
            else if (l == "      \"\"") o.AppendLine("      " + key);
            else o.AppendLine(l.Replace("\"language\": \"\"", "\"language\": \"Fáké\""));
        }
        File.WriteAllText(@"build\lang\qps-ploc.json", o.ToString());
        Ok(L.Available().ContainsKey("en") && L.Available()["qps-ploc"] == "Fáké", "finds a language file next to Clockwork");
        File.WriteAllText(@"build\lang\xx.json", "{ broken"); Ok(!L.Available().ContainsKey("xx"), "a broken file isn't offered"); L.Use("xx"); Eq(L.Code, "en", "and falls back to English"); File.Delete(@"build\lang\xx.json");
        L.Use("qps-ploc");
        Eq(L.T("New task"), "Néw tásk", "translates"); Eq(L.T("Not in the file {0}", 5), "Not in the file 5", "missing text stays English");
        Eq(L.N(3, "{0} task", "{0} tasks"), "3 tásks", "plural text");
        Eq(new TriggerModel { Start = new DateTime(2020, 1, 1, 8, 0, 0), Repeat = "PT1H", RepeatFor = "PT10H" }.Describe(), "Evérý dáý át 08:00, thén evérý hóúr fór 10 hóúrs", "a whole sentence");
        string iso;
        foreach (string x in new[] { "PT1M", "PT1M30S", "PT1H30M5S", "P2DT3S", "P7D" }) Ok(Fmt.TryDuration(Fmt.Duration(x), out iso) && Fmt.Span(iso) == Fmt.Span(x), "length can be typed back: " + Fmt.Duration(x));
        Ok(Fmt.TryDuration("90 seconds", out iso) && iso == "PT1M30S", "English units still work");

        // open every window and look for texts nobody translated
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Force = true; Theme.Start(app);
        var plain = new SortedSet<string>();
        var w = new MainWindow(DemoData(), null) { Width = 1240, Height = 760 }; w.Show(); w.SelectTask("\\Backups\\Back up documents");
        w.ShowHistory(new History { On = false }); Look(w, plain); Shot(w, "language-main");
        ContextMenu cm = w.Menu(); foreach (MenuItem i in cm.Items.OfType<MenuItem>()) Plain(i.Header as string, plain);
        cm = w.LanguageMenu(); cm.PlacementTarget = w; cm.IsOpen = true; Part(cm, "language-menu"); cm.IsOpen = false;
        w.SelectView("failed"); w.SelectTask("\\Updaters\\Update media player"); Look(w, plain);
        foreach (TriggerKind k in Enum.GetValues(typeof(TriggerKind)))
        {
            if (k == TriggerKind.Other) continue;
            TaskDoc d = Doc("x", "", new TriggerModel { Kind = k, Repeat = k == TriggerKind.Idle ? "" : "PT5M", RepeatFor = k == TriggerKind.Idle ? "" : "PT1H", Until = DateTime.Today.AddYears(2) }); d.OnlyIdle = true; d.MaintainEvery = "P2D"; d.Retry = "PT5M|3";
            Plain(d.ReadTriggers()[0].Describe(), plain); foreach (string c in d.Conditions) Plain(c, plain);
            var e = new EditorWindow(d, "\\", "x", null, new List<string> { "\\" }, new List<string>()) { Quiet = true, WindowStartupLocation = WindowStartupLocation.Manual }; e.Show();
            Look(e, plain); if (k == TriggerKind.Weekly) Shot(e, "language-editor"); e.Close();
        }
        var cw = new ConnectWindow(); cw.Show(); Look(cw, plain); cw.Close();
        for (uint c = 0x41300; c <= 0x41307; c++) Plain(Results.Describe((int)c), plain);
        w.Close();
        foreach (string p in plain) Console.WriteLine("        not translated: " + p);
        Eq(plain.Count, 0, "every text in every window is translated");
    }

    static void Look(Window w, ISet<string> plain)
    {
        w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        foreach (TextBlock t in Find<TextBlock>(w)) Plain(t.Text, plain);
        foreach (ComboBox c in Find<ComboBox>(w)) { if (c.Items.Count > 50) continue; foreach (object i in c.Items) Plain(i.ToString(), plain); }      // over 50: the event logs of the PC
        foreach (FrameworkElement f in Find<FrameworkElement>(w)) { Plain(f.ToolTip as string, plain); if (f is TextBox) Plain(f.Tag as string, plain); }
    }

    static readonly string[] Data = DemoData().Tasks.SelectMany(t => new[] { t.Name, t.Folder.Trim('\\'), new TaskDoc(t.Xml).Description }).Concat(new[] { "Clockwork", "Microsoft › Windows › Defrag", "PC", "Log", "xml", "XML", "Windows", "System", "Windows XP", "Windows 7", "Windows 8", "English" }).ToArray();

    static void Plain(string s, ISet<string> plain)
    {
        if (string.IsNullOrEmpty(s) || Data.Contains(s) || s.StartsWith("\\") || s.Contains("robocopy") || s.Contains("Microsoft-") || s.Contains(":\\") || s.Contains("/")) return;
        // one leftover English word with a plain vowel, that isn't a day, month, account or program name
        string r = System.Text.RegularExpressions.Regex.Replace(s, "\"[^\"]*\"|(Mon|Tue|Wed|Thu|Fri|Sat|Sun|Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*", "");
        foreach (string me in new[] { Who.Short(Who.MyId), Environment.MachineName, "System" }.Concat(Engine.Networks().Select(n => n.Value))) r = r.Replace(me, "");
        if (System.Text.RegularExpressions.Regex.Matches(r, @"\p{L}+").Cast<System.Text.RegularExpressions.Match>().Any(x => x.Length > 2 && x.Value.All(ch => ch < 128) && x.Value.Substring(1).Any(ch => "aeiouy".IndexOf(ch) >= 0))) plain.Add(s);
    }

    static void Updates()
    {
        Console.WriteLine("Updates");
        string sha = new string('a', 64), dl = "https://github.com/MikeLBN/clockwork/releases/download/v1.2.10/Clockwork.exe";
        Func<string, string, string, string> json = (tag, url, dig) => "{\"tag_name\":\"" + tag + "\",\"body\":\"New \\\"things\\\"\\nżółć\",\"assets\":[{\"name\":\"x.zip\"},{\"name\":\"Clockwork.exe\",\"digest\":\"sha256:" + dig + "\",\"browser_download_url\":\"" + url + "\"}]}";
        Release r = Updater.Parse(json("v1.2.10", dl, sha));
        Ok(r.Version > new Version("1.2.9") && r.Url == dl && r.Sha256 == sha && r.Notes == "New \"things\"\nżółć", "reads a release; 1.2.10 is newer than 1.2.9");
        foreach (string bad in new[] { json("v1.2.10", "https://example.com/Clockwork.exe", sha), json("v1.2.10", dl, "123"), json("build-7", dl, sha), "{\"tag_name\":\"v1.2.3\",\"assets\":[]}" })
            try { Updater.Parse(bad); Ok(false, "bad release refused"); } catch (InvalidDataException) { Ok(true, "bad release refused"); }

        string dir = Path.Combine(Path.GetTempPath(), "cw żółć " + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "My Clockwork.exe"), next = Path.Combine(dir, "next.bin");
        File.Copy(@"C:\Windows\System32\ping.exe", exe); File.WriteAllText(next, "new version");
        r.Url = new Uri(next).AbsoluteUri;
        using (Process p = Process.Start(new ProcessStartInfo(exe, "-n 30 127.0.0.1") { UseShellExecute = false, RedirectStandardOutput = true }))
        {
            byte[] before = File.ReadAllBytes(exe);
            try { Updater.Install(r, exe); Ok(false, "damaged download refused"); } catch (InvalidDataException) { Ok(File.ReadAllBytes(exe).SequenceEqual(before) && Directory.GetFiles(dir).Length == 2, "damaged download refused, old version untouched"); }
            using (var h = System.Security.Cryptography.SHA256.Create()) r.Sha256 = BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(next))).Replace("-", "").ToLowerInvariant();
            Updater.Install(r, exe);
            Ok(File.ReadAllText(exe) == "new version" && Directory.GetFiles(dir, "*.old-*").Length == 1 && !File.Exists(exe + ".new"), "replaces a program while it runs");
            p.Kill(); p.WaitForExit();
        }
        Directory.Delete(dir, true);
    }

    static void Real()
    {
        Console.WriteLine("Real Task Scheduler");
        var sw = Stopwatch.StartNew();
        Snapshot s = Engine.Load(null);
        Console.WriteLine("        " + s.Tasks.Count + " tasks in " + sw.ElapsedMilliseconds + " ms");
        sw.Restart(); Engine.Load(s.Tasks.ToDictionary(x => x.Path, x => x.Xml));
        Console.WriteLine("        quick refresh in " + sw.ElapsedMilliseconds + " ms");
        sw.Restart(); Engine.Running();
        Console.WriteLine("        running check in " + sw.ElapsedMilliseconds + " ms");
        Ok(s.Tasks.Count > 30, "lists the system's tasks");
        int custom = 0, same = 0, n = 0;
        foreach (TaskInfo i in s.Tasks)
        {
            var r = new TaskRow(i);
            if (r.Schedule.Contains("Custom trigger")) { custom++; Console.WriteLine("        custom: " + i.Path); }
            string t = r.StatusText + r.RunsAs + r.NextLine + string.Join("", r.Conditions.ToArray());
            var d = new TaskDoc(i.Xml); string before = d.Xml;
            d.WriteTriggers(d.ReadTriggers()); d.Account = d.Account; d.Highest = d.Highest; d.Description = d.Description; d.OnlyPluggedIn = d.OnlyPluggedIn; d.Retry = d.Retry; d.TimeLimit = d.TimeLimit;
            n++; if (System.Xml.Linq.XNode.DeepEquals(System.Xml.Linq.XDocument.Parse(before), System.Xml.Linq.XDocument.Parse(d.Xml))) same++; else Console.WriteLine("        changed: " + i.Path);
        }
        // our idea of the next run against Windows' own
        int right = 0, checkedRuns = 0;
        foreach (TaskInfo i in s.Tasks.Where(x => x.Enabled && x.NextRun != null))
        {
            var tr0 = new TaskDoc(i.Xml).ReadTriggers();
            if (tr0.Any(x => !x.Timed || x.RandomDelay != "" || x.Utc) || new TaskDoc(i.Xml).MaintainEvery != "") continue;
            List<DateTime> mineRuns = TaskDoc.NextRuns(tr0, DateTime.Now, 1);
            checkedRuns++;
            if (mineRuns.Count == 1 && Math.Abs((mineRuns[0] - i.NextRun.Value).TotalSeconds) < 61) right++; else Console.WriteLine("        next differs: " + i.Path + " Windows " + i.NextRun + " ours " + (mineRuns.Count == 0 ? "-" : mineRuns[0].ToString()) + " " + tr0[0].Describe());
        }
        Console.WriteLine("        next runs agree with Windows: " + right + " of " + checkedRuns);
        Eq(same, n, "opening and saving without edits changes nothing, all tasks");

        // every kind of trigger is accepted and reads back the same
        var at = DateTime.Today.AddDays(1).AddHours(7);
        var kinds = new[] {
            new TriggerModel { Kind = TriggerKind.Once, Start = at, Repeat = "PT10M", RepeatFor = "PT1H" },
            new TriggerModel { Kind = TriggerKind.Daily, Start = at, Interval = 3, Enabled = false },
            new TriggerModel { Kind = TriggerKind.Weekly, Start = at, Interval = 2, Days = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Friday } },
            new TriggerModel { Kind = TriggerKind.Monthly, Start = at, LastDay = true, Months = new SortedSet<int> { 1, 6 }, Repeat = "PT5M", RepeatFor = "P1D" },
            new TriggerModel { Kind = TriggerKind.Logon, User = Who.MySid, Delay = "PT1M" },
            new TriggerModel { Kind = TriggerKind.Logon, Repeat = "PT1H" },
            new TriggerModel { Kind = TriggerKind.Startup, Delay = "PT30S" },
            new TriggerModel { Kind = TriggerKind.MonthlyDow, Start = at, Weeks = new SortedSet<int> { 1, 5 }, Days = new HashSet<DayOfWeek> { DayOfWeek.Friday }, RandomDelay = "PT17S", Limit = "PT45S", Until = at.AddYears(1), Utc = true },
            new TriggerModel { Kind = TriggerKind.Session, State = "SessionLock", User = Who.MySid, Delay = "PT3S" },
            new TriggerModel { Kind = TriggerKind.Session, State = "RemoteConnect", Repeat = "PT1M7S", RepeatFor = "PT10M", StopAtEnd = true },
            new TriggerModel { Kind = TriggerKind.Idle, Limit = "PT1H" },
            new TriggerModel { Kind = TriggerKind.Created, Delay = "PT5M", From = at },
            new TriggerModel { Kind = TriggerKind.AfterTask, AfterPath = "\\It's here", AfterResult = "bad" },
            new TriggerModel { Kind = TriggerKind.Event, Source = "Application Error", Log = "Application", EventIds = "1000, 1001" },
            new TriggerModel { Kind = TriggerKind.Event, Query = "<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">*[System[Level=1]]</Select></Query></QueryList>" } };
        TaskDoc all = Doc("cmd.exe", "/c exit 0", kinds);
        all.Description = "Zażółć <&>"; all.Wake = true; all.NeedNetwork = true; all.OnlyPluggedIn = true; all.StopOnBattery = false; all.Priority = "5"; all.DeleteAfter = "PT0S"; all.OnlyIdle = true; all.IdleFor = "PT45S"; all.IdleWait = "PT2H"; all.IdleStop = false; all.IdleRestart = true; all.AllowKill = false; all.NotInRemoteApp = true; all.MaintainEvery = "P2D"; all.MaintainBy = "P7D"; all.Hidden = true; all.Retry = "PT5M|3"; all.TimeLimit = "PT0S"; all.Overlap = "Queue"; all.Highest = true;
        Eq(Save("All", all), 0, "saves every trigger and setting");
        var back = new TaskDoc(Engine.Get(Dir + "\\All").Xml);
        Eq(string.Join(" / ", back.ReadTriggers().Select(x => x.Describe()).ToArray()), string.Join(" / ", kinds.Select(x => x.Describe()).ToArray()), "triggers read back");
        Ok(back.Description == "Zażółć <&>" && back.Wake && back.NeedNetwork && back.OnlyPluggedIn && back.Hidden && back.Retry == "PT5M|3" && back.TimeLimit == "PT0S" && back.Overlap == "Queue" && back.Highest && back.Account == "me" && !back.StopOnBattery && back.Priority == "5" && back.DeleteAfter == "PT0S" && back.OnlyIdle && back.IdleFor == "PT45S" && back.IdleWait == "PT2H" && !back.IdleStop && back.IdleRestart && back.AllowManual && !back.AllowKill && back.NotInRemoteApp && back.MaintainEvery == "P2D" && back.MaintainBy == "P7D", "settings read back");
        var tr = back.ReadTriggers(); tr[1].Interval = 1; tr[1].Enabled = true; tr[2].Kind = TriggerKind.Daily; tr[0].Repeat = ""; tr.RemoveRange(8, 7);
        back.WriteTriggers(tr); back.Retry = ""; back.Highest = false;
        Eq(Save("All", back), 0, "saves edited triggers");
        Eq(new TaskDoc(Engine.Get(Dir + "\\All").Xml).ReadTriggers().Count, 8, "edits read back");

        TaskDoc hand = Doc("cmd.exe", "/c exit 0"); hand.AllowManual = false; Eq(Save("Hand", hand), 0, "saves: can't be started by hand");
        Ok(!new TaskDoc(Engine.Get(Dir + "\\Hand").Xml).AllowManual, "reads back"); hand.MaintainEvery = "P2D"; Ok(Save("Hand", hand) != 0, "Windows refuses that together with maintenance");

        // what we say comes next is what Windows says comes next
        int no = 0;
        foreach (string q in new[] { "every 1 minute", "every 90 seconds", "every 25 minutes", "every 7h", "every 15 minutes from 8:00 for 10 hours", "every 65 seconds on weekdays from 20:00 for 3h", "weekdays at 8:30", "every 3 days at 9", "every 2 weeks on friday at 10",
            "first monday at 9", "last friday at 23:59:58", "last day of the month at 18:00", "monthly on 5, 31 at 7", "second sunday of may at 4", "every 3 months on 15", "tomorrow at 6" })
        {
            TriggerModel m = Quick.Parse(q); if (m.Kind != TriggerKind.Once || m.Repeat != "") { } m.Start = m.Kind == TriggerKind.Once && m.Repeat == "" ? m.Start : m.Start.AddDays(-9);
            string n1 = "Next" + no++;
            if (Save(n1, Doc("cmd.exe", "/c exit 0", m)) != 0) { Ok(false, "saves " + q); continue; }
            DateTime t0 = DateTime.Now; DateTime? w = Engine.Get(Dir + "\\" + n1).NextRun; DateTime ours = m.Next(t0).First();
            Ok(w != null && Math.Abs((w.Value - ours).TotalSeconds) <= 1.5, "next run of \"" + q + "\": " + ours + (w == ours ? "" : ", Windows " + w));
            Engine.Do("delete", Dir + "\\" + n1, null, null, null);
        }

        for (int back0 = 1; back0 <= 16; back0++)
        {
            var m = new TriggerModel { Kind = TriggerKind.Weekly, Interval = back0 % 4 == 1 ? 2 : 3, Days = back0 % 2 == 1 ? new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Friday } : new HashSet<DayOfWeek> { DayOfWeek.Sunday, DayOfWeek.Wednesday }, Start = DateTime.Today.AddDays(-back0).AddHours(10) };
            Save("Weeks", Doc("cmd.exe", "/c exit 0", m));
            DateTime ours = m.Next(DateTime.Now).First(); DateTime? w = Engine.Get(Dir + "\\Weeks").NextRun;
            Ok(w == ours, "every " + m.Interval + " weeks on " + m.Days.Count + " days, begun on a " + m.Start.DayOfWeek + ": " + ours + (w == ours ? "" : ", Windows " + w));
        }

        foreach (string who in new[] { "s4u", "system", "localservice", "networkservice", "me" })
        {
            TaskDoc d = Doc("cmd.exe", "/c exit 0", kinds[1]); d.Account = who;
            Eq(Save("As " + who, d), 0, "saves account " + who);
            Eq(new TaskDoc(Engine.Get(Dir + "\\As " + who).Xml).Account, who, "account " + who + " reads back");
        }

        string gsid; TaskDoc grp = Doc("cmd.exe", "/c exit 0");
        Eq(Who.Lookup("Users", out gsid), 2, "finds a group"); grp.SetOther(gsid, true, null); Eq(Save("Group", grp), 0, "saves a task for a group");
        Eq(Who.Lookup("No such person", out gsid), 0, "unknown account");
        TaskDoc vol = Doc("cmd.exe", "/c exit 0"); vol.Volatile = true; Eq(Save("Volatile", vol), 0, "saves a temporary task");
        foreach (var net in Engine.Networks().Take(1)) { TaskDoc nd = Doc("cmd.exe", "/c exit 0"); nd.NeedNetwork = true; nd.Network = net.Key + "|" + net.Value; Eq(Save("Net", nd), 0, "saves one network"); Eq(new TaskDoc(Engine.Get(Dir + "\\Net").Xml).Network, net.Key + "|" + net.Value, "network reads back"); }
        TaskDoc many = TaskDoc.New(); var steps = new[] { new ActionModel(null) { Command = "cmd.exe", Arguments = "/c echo a>\"%TEMP%\\cw a.txt\"", Quiet = true, Dir = "C:\\" }, new ActionModel(null) { Command = "C:\\Windows\\System32\\cmd.exe", Arguments = "/c exit 0" } };
        many.WriteActions(steps); many.Account = "system"; Eq(Save("Steps", many), 0, "saves two steps, one without a window");
        var sb = new TaskDoc(Engine.Get(Dir + "\\Steps").Xml).ReadActions();
        Ok(sb.Count == 2 && sb[0].Quiet && sb[0].Command == "cmd.exe" && sb[0].Arguments == steps[0].Arguments && sb[0].Dir == "C:\\" && !sb[1].Quiet, "steps read back");

        Eq(Engine.Do("create", Dir + "\\All", back.Xml, null, null), unchecked((int)0x800700B7), "won't overwrite another task");
        Ok(Engine.Do("save", Dir + "\\Bad", back.Xml.Replace("<Interval>", "<Interval>x"), null, null) != 0, "bad XML refused: " + Engine.LastError);

        Eq(Engine.Do("mkdir", Dir + "\\Sub", null, null, null), 0, "creates an empty folder"); Ok(Engine.Load(null).Folders.Contains(Dir + "\\Sub"), "folder is listed");
        Eq(Engine.Do("rmdir", Dir + "\\Sub", null, null, null), 0, "deletes it"); Ok(!Engine.Load(null).Folders.Contains(Dir + "\\Sub"), "folder is gone");

        // one task after another
        Engine.Do("history", "\\", null, null, null);
        TaskDoc quickOne = Doc("cmd.exe", "/c exit 0", Quick.Parse("every 65 seconds")); quickOne.Account = "system"; Eq(Save("First", quickOne), 0, "saves the first task");
        TriggerModel after = new TriggerModel { Kind = TriggerKind.AfterTask, AfterPath = Dir + "\\First", AfterResult = "ok" }, never = new TriggerModel { Kind = TriggerKind.AfterTask, AfterPath = Dir + "\\First", AfterResult = "bad" };
        TaskDoc chain = Doc("cmd.exe", "/c exit 0", after); chain.Account = "system"; Eq(Save("Chain", chain), 0, "saves a chained task");
        TaskDoc chain2 = Doc("cmd.exe", "/c exit 0", never); chain2.Account = "system"; Save("Never", chain2);
        Engine.Do("run", Dir + "\\First", null, null, null);
        for (int i = 0; i < 40 && Engine.Get(Dir + "\\Chain").LastRun == null; i++) Thread.Sleep(500);
        Ok(Engine.Get(Dir + "\\Chain").LastRun != null, "chained task ran after it"); Ok(Engine.Get(Dir + "\\Never").LastRun == null, "the one waiting for a failure didn't");
        Engine.Do("disable", Dir + "\\First", null, null, null);

        // the same PC, over the network
        try { Engine.Use(Environment.MachineName, null, null); Ok(Engine.Load(null).Tasks.Count > 30 && Who.Remote != null, "lists a PC by name, as " + Who.Remote); Eq(Save("Remote", Doc("cmd.exe", "/c exit 0")), 0, "saves on a PC by name"); Ok(Engine.ReadHistory(Dir + "\\First").Runs.Count > 0, "history of a PC by name"); }
        finally { Engine.Use(null, null, null); }
        try { Engine.Use("no-such-pc-here", null, null); Ok(false, "missing PC"); } catch (Exception e) { Ok(Engine.Server == null, "missing PC reported: 0x" + e.HResult.ToString("X8")); }

        // run, results, stop, on / off, delete, history
        Engine.Do("history", "\\", null, null, null);
        TaskDoc run = Doc("cmd.exe", "/c exit 3"); run.Account = "system";
        Eq(Save("Sub's run", run), 0, "saves a task without triggers");
        Eq(Engine.Do("run", Dir + "\\Sub's run", null, null, null), 0, "runs it");
        TaskInfo info = null;
        for (int i = 0; i < 60; i++) { Thread.Sleep(500); info = Engine.Get(Dir + "\\Sub's run"); if (info.State != 4 && info.LastRun != null && info.LastResult != 0x41301) break; }
        Eq(info.LastResult, 3, "exit code comes back"); info.Folder = Dir;
        Ok(new TaskRow(info).Failed && new TaskRow(info).ResultText == "Exit code 3", "shown as failed");
        Thread.Sleep(2000);
        History h = Engine.ReadHistory(Dir + "\\Sub's run");
        foreach (RunRecord r in h.Runs) Console.WriteLine("        history: " + r.WhenText + "  " + r.Kind + "  " + r.Text);
        Ok(h.On && h.Runs.Any(r => r.Bad && r.Text.StartsWith("Exit code 3")), "history shows the run");

        run = Doc("ping.exe", "-n 60 127.0.0.1"); run.Account = "system"; Save("Long", run);
        Engine.Do("run", Dir + "\\Long", null, null, null); Thread.Sleep(2500);
        Eq(Engine.Get(Dir + "\\Long").State, 4, "shows as running"); Ok(Engine.Running().Contains(Dir + "\\Long"), "running check sees it");
        Eq(Engine.Do("stop", Dir + "\\Long", null, null, null), 0, "stops it"); Thread.Sleep(1500);
        Ok(Engine.Get(Dir + "\\Long").State != 4, "stopped");
        Engine.Do("disable", Dir + "\\Long", null, null, null); Ok(!Engine.Get(Dir + "\\Long").Enabled, "turns off");
        Ok(!new TaskDoc(Engine.Get(Dir + "\\Long").Xml).Enabled, "off is in the definition, so an edit keeps it");
        Engine.Do("enable", Dir + "\\Long", null, null, null); Ok(Engine.Get(Dir + "\\Long").Enabled, "turns on");
        Eq(Engine.Elevated("delete", Engine.Pack(Dir + "\\Long\n" + Dir + "\\All\0")), 0, "elevated copy deletes several");
        Eq(Engine.Do("delete", Dir + "\\Long", null, null, null), unchecked((int)0x80070002), "deleted");
    }

    // ---- pictures

    static TaskInfo Demo(string folder, string name, string cmd, string args, int state, bool on, double last, int result, double next, string about, params TriggerModel[] t)
    {
        TaskDoc d = Doc(cmd, args, t); d.Description = about; d.Enabled = on;
        DateTime now = DateTime.Today.AddHours(14);
        return new TaskInfo { Folder = folder, Name = name, Path = (folder == "\\" ? "" : folder) + "\\" + name, State = state, Enabled = on, LastResult = result, Xml = d.Xml,
            LastRun = last == 0 ? (DateTime?)null : now.AddHours(-last), NextRun = next == 0 ? (DateTime?)null : now.AddHours(next) };
    }

    static Snapshot DemoData()
    {
        DateTime d = DateTime.Today;
        var s = new Snapshot();
        s.Folders.AddRange(new[] { "\\", "\\Backups", "\\Updaters", "\\Microsoft" });
        s.Tasks.Add(Demo("\\Backups", "Back up documents", @"C:\Windows\System32\robocopy.exe", @"C:\Users\me\Documents \\server\backup /MIR /R:2", 3, true, 18, 3, 6, "Mirrors the documents folder to the server every night.", new TriggerModel { Start = d.AddHours(20) }));
        s.Tasks.Add(Demo("\\Backups", "Back up photos", @"C:\Tools\backup.exe", "--photos", 4, true, 0.1, 0x41301, 162, "", new TriggerModel { Kind = TriggerKind.Weekly, Start = d.AddHours(8), Days = new HashSet<DayOfWeek> { DayOfWeek.Sunday } }));
        s.Tasks.Add(Demo("\\Updaters", "Update ffmpeg", @"C:\Tools\ffmpeg-updater.exe", "/silent", 3, true, 30, 0, 90, "", new TriggerModel { Kind = TriggerKind.Weekly, Start = d.AddHours(12), Days = new HashSet<DayOfWeek> { DayOfWeek.Friday } }));
        s.Tasks.Add(Demo("\\Updaters", "Update media player", @"C:\Tools\mpc-updater.exe", "/silent", 3, true, 30, unchecked((int)0x80070002), 90, "", new TriggerModel { Kind = TriggerKind.Weekly, Start = d.AddHours(12), Days = new HashSet<DayOfWeek> { DayOfWeek.Friday } }));
        s.Tasks.Add(Demo("\\", "Clean temp files", "powershell.exe", "-File C:\\Scripts\\clean.ps1", 1, false, 900, 0, 0, "", new TriggerModel { Kind = TriggerKind.Monthly, Start = d.AddHours(3) }));
        s.Tasks.Add(Demo("\\", "Mount network drives", @"C:\Scripts\mount.cmd", "", 3, true, 6, 0, 0, "", new TriggerModel { Kind = TriggerKind.Logon, User = Who.MySid, Delay = "PT30S" }));
        s.Tasks.Add(Demo("\\", "Check disk space", "powershell.exe", "-File C:\\Scripts\\disk.ps1", 3, true, 0.25, 0, 0.25, "", new TriggerModel { Start = d, Repeat = "PT30M" }));
        s.Tasks.Add(Demo("\\Microsoft\\Windows\\Defrag", "ScheduledDefrag", "%windir%\\system32\\defrag.exe", "-c -h -o", 3, true, 60, 0, 0, ""));
        return s;
    }

    static IEnumerable<T> Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(o, i);
            if (c is T) yield return (T)c;
            foreach (T t in Find<T>(c)) yield return t;
        }
    }

    static void Shot(Window w, string name) { Part((FrameworkElement)w.Content, name); }

    static void Part(FrameworkElement v, string name)
    {
        v.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        var b = new RenderTargetBitmap((int)v.ActualWidth, (int)v.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (DrawingContext c = dv.RenderOpen())
        {
            var r = new Rect(0, 0, v.ActualWidth, v.ActualHeight);
            c.DrawRectangle((Brush)Application.Current.Resources["Bg"], null, r);
            c.DrawRectangle(new VisualBrush(v) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = r }, null, r);
        }
        b.Render(dv);
        Png(b, name);
    }

    static void Png(BitmapSource b, string name)
    {
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
        using (var f = File.Create(@"build\shots\" + name + ".png")) e.Save(f);
    }

    static void Pictures()
    {
        Console.WriteLine("Pictures");
        foreach (bool dark in new[] { false, true })
        {
            Theme.Force = dark; Theme.Apply();
            string x = dark ? "-dark" : "-light";
            var w = new MainWindow(DemoData(), null) { Width = 1240, Height = 760 };
            w.Show(); w.SelectTask("\\Backups\\Back up documents");
            DateTime n = DateTime.Today.AddHours(-4);
            w.ShowHistory(new History { On = true, Runs = new List<RunRecord> {
                new RunRecord { When = n, End = n.AddMinutes(4).AddSeconds(12), Result = 1 }, new RunRecord { When = n.AddDays(-1), End = n.AddDays(-1).AddSeconds(8), Result = 16, Bad = true }, new RunRecord { When = n.AddDays(-2), Note = "Task changed" } } });
            Shot(w, "main" + x);
            ContextMenu cm = w.Menu(); Ok(cm.Items.Count > 8, "menu builds");
            cm.PlacementTarget = w; cm.IsOpen = true; Part(cm, "menu" + x); cm.IsOpen = false;
            Ok(w.FolderProblem("", "backups") != null && w.FolderProblem("", "a/b") != null && w.FolderProblem("", "") != null && w.FolderProblem("\\Backups", "Photos") == null, "folder names are checked");
            TextBox pb; Window pw = Dialogs.CreatePrompt(null, "New folder", "Folder name", "Create", z => null, out pb); pw.Show(); Shot(pw, "folder" + x); pw.Close();
            w.Width = 1000; Shot(w, "narrow" + x);
            w.ShowUpdate(new Release { Version = new Version("1.0.9"), Notes = "" }); w.SelectView("failed"); Shot(w, "failed" + x);
            var d = new TaskDoc(DemoData().Tasks[2].Xml); var tr = d.ReadTriggers();
            tr.Add(new TriggerModel { Kind = TriggerKind.Monthly, Start = DateTime.Today.AddHours(9), LastDay = true }); tr.Add(new TriggerModel { Kind = TriggerKind.Daily, Start = DateTime.Today.AddHours(8), Repeat = "PT90S", RepeatFor = "PT10H", Until = DateTime.Today.AddMonths(6) }); tr.Add(new TriggerModel { Kind = TriggerKind.Event, Source = "x" }); EventPreset.All[2].Apply(tr[3]);
            tr.Add(new TriggerModel { Kind = TriggerKind.AfterTask, AfterPath = "\\Backups\\Back up documents" }); d.OnlyIdle = true; d.WriteTriggers(tr);
            var e = new EditorWindow(d, "\\Updaters", "Update ffmpeg", "\\Updaters\\Update ffmpeg", new List<string> { "\\", "\\Updaters" }, new List<string> { "\\Backups\\Back up documents" }) { Quiet = true };
            e.WindowStartupLocation = WindowStartupLocation.Manual; e.Show(); string p0, x0 = e.Collect(out p0);
            Ok(System.Xml.Linq.XNode.DeepEquals(System.Xml.Linq.XDocument.Parse(d.Xml).Root.Element(d.Root.Name.Namespace + "Settings"), System.Xml.Linq.XDocument.Parse(x0).Root.Element(d.Root.Name.Namespace + "Settings")), "opening the editor changes no setting"); Shot(e, "editor" + x);
            Part((FrameworkElement)((DockPanel)e.Content).Children.OfType<ScrollViewer>().First().Content, "editor-all" + x);
            ComboBox cb = Find<ComboBox>(e).Last(); cb.IsDropDownOpen = true; Part((FrameworkElement)((System.Windows.Controls.Primitives.Popup)cb.Template.FindName("PART_Popup", cb)).Child, "list" + x); cb.IsDropDownOpen = false;
            DateBox db = Find<DateBox>(e).First(); Find<Button>(db).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Part((FrameworkElement)((Grid)db.Content).Children.OfType<System.Windows.Controls.Primitives.Popup>().First().Child, "calendar" + x);
            string path, xml = e.Collect(out path); Eq(path, "\\Updaters\\Update ffmpeg", "editor path");
            Eq(new TaskDoc(xml).ReadTriggers().Count, 5, "editor keeps triggers");
            var q = Dialogs.Create(null, "Delete \"Update ffmpeg\"?", "This can't be undone. Export first if you might want it back.", "Delete", "Danger"); q.Show(); Shot(q, "delete" + x);
            var m = new XmlWindow("\\Updaters\\Update ffmpeg", d.Xml); m.WindowStartupLocation = WindowStartupLocation.Manual; m.Show(); Shot(m, "xml" + x);
            var cw = new ConnectWindow(); cw.WindowStartupLocation = WindowStartupLocation.Manual; cw.Show(); Shot(cw, "connect" + x); cw.Close();
            m.Close(); q.Close(); e.Close(); w.Close();
        }
    }

    /// <summary>The finished exe on the runner's real desktop, once light and once dark.</summary>
    static void Screen()
    {
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        foreach (int light in new[] { 1, 0 })
        {
            Microsoft.Win32.Registry.SetValue(key, "AppsUseLightTheme", light);
            using (Process p = Process.Start(@"build\Clockwork.exe", light == 1 ? "" : "--select \"\\Microsoft\\Windows\\Defrag\\ScheduledDefrag\""))
            {
                var sw = Stopwatch.StartNew(); p.WaitForInputIdle(20000);
                Console.WriteLine("window ready after " + sw.ElapsedMilliseconds + " ms");
                Thread.Sleep(6000); p.Refresh();
                Console.WriteLine("exited: " + p.HasExited + (p.HasExited ? "" : ", title " + p.MainWindowTitle + ", memory " + p.PrivateMemorySize64 / 1048576 + " MB"));
                Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"Add-Type -AssemblyName System.Windows.Forms,System.Drawing; $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; [Drawing.Graphics]::FromImage($i).CopyFromScreen(0,0,0,0,$i.Size); $i.Save('build\\shots\\screen-" + (light == 1 ? "light" : "dark") + ".png')\"") { UseShellExecute = false }).WaitForExit();
                if (!p.HasExited) p.Kill();
            }
        }
    }
}
