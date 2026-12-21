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
        try { Words(); Real(); } catch (Exception e) { Console.WriteLine(e); failed++; }
        finally { Clean(); }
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
        if (hr != 0) Console.WriteLine("        0x" + hr.ToString("X8") + " " + Engine.LastError + "\r\n" + d.Xml);
        return hr;
    }

    static TaskDoc Doc(string cmd, string args, params TriggerModel[] t) { var d = TaskDoc.New(); d.SetExec(cmd, args, null); d.WriteTriggers(t); return d; }

    static void Words()
    {
        Console.WriteLine("Words");
        var at = new DateTime(2030, 1, 5, 8, 30, 0);
        Eq(new TriggerModel { Start = at }.Describe(), "Every day at 08:30", "daily");
        Eq(new TriggerModel { Start = at, Repeat = "PT15M" }.Describe(), "Every 15 minutes", "every 15 minutes");
        Eq(new TriggerModel { Start = at, Repeat = "PT1H" }.Describe(), "Every hour", "every hour");
        Eq(new TriggerModel { Start = at, Kind = TriggerKind.Weekly, Days = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday } }.Describe(), "Weekdays at 08:30", "weekdays");
        Eq(new TriggerModel { Start = at, Kind = TriggerKind.Monthly, LastDay = true }.Describe(), "Monthly on day 1, last at 08:30", "monthly");
        Eq(new TriggerModel { Start = at, Kind = TriggerKind.Once }.Describe(), "Once, Jan 5, 2030 at 08:30", "once");
        TimeSpan t;
        foreach (string s in new[] { "18:30", "1830", "18.30", "6:30 PM", "6:30pm" }) Ok(Fmt.TryTime(s, out t) && t == new TimeSpan(18, 30, 0), "time " + s);
        Ok(!Fmt.TryTime("25:00", out t) && !Fmt.TryTime("", out t), "bad times refused");
        Ok(!Results.IsBad(3, @"C:\Windows\System32\robocopy.exe") && Results.IsBad(8, "robocopy") && Results.IsBad(1, "cmd.exe") && !Results.IsBad(Results.NeverRan, ""), "robocopy's 1-7 are not failures");
        Eq(Results.Describe(unchecked((int)0x80070002)), "File not found", "result words");
        string big = "\\Zażółć 'x'\n\\b\0<Task/>";
        Eq(Engine.Unpack(Engine.Pack(big)), big, "elevation arguments survive");
        Eq(Engine.Elevated("enable", Engine.Pack("\\NoSuchTask\0")), unchecked((int)0x80070002), "elevated copy reports errors");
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
            string t = r.StatusText + r.RunsAs + string.Join("", r.Conditions.ToArray());
            var d = new TaskDoc(i.Xml); string before = d.Xml;
            d.WriteTriggers(d.ReadTriggers()); d.Account = d.Account; d.Highest = d.Highest; d.Description = d.Description; d.OnlyPluggedIn = d.OnlyPluggedIn; d.Retry = d.Retry; d.TimeLimit = d.TimeLimit;
            n++; if (System.Xml.Linq.XNode.DeepEquals(System.Xml.Linq.XDocument.Parse(before), System.Xml.Linq.XDocument.Parse(d.Xml))) same++; else Console.WriteLine("        changed: " + i.Path);
        }
        Eq(same, n, "opening and saving without edits changes nothing, all tasks");

        // every kind of trigger is accepted and reads back the same
        var at = DateTime.Today.AddDays(1).AddHours(7);
        var kinds = new[] {
            new TriggerModel { Kind = TriggerKind.Once, Start = at, Repeat = "PT10M", RepeatFor = "PT1H" },
            new TriggerModel { Kind = TriggerKind.Daily, Start = at, Interval = 3, Enabled = false },
            new TriggerModel { Kind = TriggerKind.Weekly, Start = at, Interval = 2, Days = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Friday } },
            new TriggerModel { Kind = TriggerKind.Monthly, Start = at, LastDay = true, Months = new SortedSet<int> { 1, 6 }, Repeat = "PT5M", RepeatFor = "P1D" },
            new TriggerModel { Kind = TriggerKind.Logon, LogonUser = Who.MySid, Delay = "PT1M" },
            new TriggerModel { Kind = TriggerKind.Logon, Repeat = "PT1H" },
            new TriggerModel { Kind = TriggerKind.Startup, Delay = "PT30S" } };
        TaskDoc all = Doc("cmd.exe", "/c exit 0", kinds);
        all.Description = "Zażółć <&>"; all.Wake = true; all.NeedNetwork = true; all.OnlyPluggedIn = true; all.Hidden = true; all.Retry = "PT5M|3"; all.TimeLimit = "PT0S"; all.Overlap = "Queue"; all.Highest = true;
        Eq(Save("All", all), 0, "saves every trigger and setting");
        var back = new TaskDoc(Engine.Get(Dir + "\\All").Xml);
        Eq(string.Join(" / ", back.ReadTriggers().Select(x => x.Describe()).ToArray()), string.Join(" / ", kinds.Select(x => x.Describe()).ToArray()), "triggers read back");
        Ok(back.Description == "Zażółć <&>" && back.Wake && back.NeedNetwork && back.OnlyPluggedIn && back.Hidden && back.Retry == "PT5M|3" && back.TimeLimit == "PT0S" && back.Overlap == "Queue" && back.Highest && back.Account == "me", "settings read back");
        var tr = back.ReadTriggers(); tr[1].Interval = 1; tr[1].Enabled = true; tr[2].Kind = TriggerKind.Daily; tr[0].Repeat = ""; tr.RemoveAt(6);
        back.WriteTriggers(tr); back.Retry = ""; back.Highest = false;
        Eq(Save("All", back), 0, "saves edited triggers");
        Eq(new TaskDoc(Engine.Get(Dir + "\\All").Xml).ReadTriggers().Count, 6, "edits read back");

        foreach (string who in new[] { "s4u", "system", "me" })
        {
            TaskDoc d = Doc("cmd.exe", "/c exit 0", kinds[1]); d.Account = who;
            Eq(Save("As " + who, d), 0, "saves account " + who);
            Eq(new TaskDoc(Engine.Get(Dir + "\\As " + who).Xml).Account, who, "account " + who + " reads back");
        }

        Eq(Engine.Do("create", Dir + "\\All", back.Xml, null, null), unchecked((int)0x800700B7), "won't overwrite another task");
        Ok(Engine.Do("save", Dir + "\\Bad", back.Xml.Replace("<Interval>", "<Interval>x"), null, null) != 0, "bad XML refused: " + Engine.LastError);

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
        s.Tasks.Add(Demo("\\", "Mount network drives", @"C:\Scripts\mount.cmd", "", 3, true, 6, 0, 0, "", new TriggerModel { Kind = TriggerKind.Logon, LogonUser = Who.MySid, Delay = "PT30S" }));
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
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Start(app);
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
            w.Width = 1000; Shot(w, "narrow" + x);
            w.SelectView("failed"); Shot(w, "failed" + x);
            var d = new TaskDoc(DemoData().Tasks[2].Xml); var tr = d.ReadTriggers();
            tr.Add(new TriggerModel { Kind = TriggerKind.Monthly, Start = DateTime.Today.AddHours(9), LastDay = true }); tr.Add(new TriggerModel { Kind = TriggerKind.Logon, LogonUser = Who.MySid, Repeat = "PT1H" }); d.WriteTriggers(tr);
            var e = new EditorWindow(d, "\\Updaters", "Update ffmpeg", "\\Updaters\\Update ffmpeg", new List<string> { "\\", "\\Updaters" }) { Height = 700 };
            e.WindowStartupLocation = WindowStartupLocation.Manual; e.SizeToContent = SizeToContent.Height; e.MaxHeight = 4000; e.Show(); Shot(e, "editor" + x);
            Part((FrameworkElement)((DockPanel)e.Content).Children.OfType<ScrollViewer>().First().Content, "editor-all" + x);
            ComboBox cb = Find<ComboBox>(e).Last(); cb.IsDropDownOpen = true; Part((FrameworkElement)((System.Windows.Controls.Primitives.Popup)cb.Template.FindName("PART_Popup", cb)).Child, "list" + x); cb.IsDropDownOpen = false;
            DateBox db = Find<DateBox>(e).First(); Find<Button>(db).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Part((FrameworkElement)((Grid)db.Content).Children.OfType<System.Windows.Controls.Primitives.Popup>().First().Child, "calendar" + x);
            string path, xml = e.Collect(out path); Eq(path, "\\Updaters\\Update ffmpeg", "editor path");
            Eq(new TaskDoc(xml).ReadTriggers().Count, 3, "editor keeps triggers");
            var q = Dialogs.Create(null, "Delete \"Update ffmpeg\"?", "This can't be undone. Export first if you might want it back.", "Delete", "Danger"); q.Show(); Shot(q, "delete" + x);
            var m = new XmlWindow("\\Updaters\\Update ffmpeg", d.Xml); m.WindowStartupLocation = WindowStartupLocation.Manual; m.Show(); Shot(m, "xml" + x);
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
