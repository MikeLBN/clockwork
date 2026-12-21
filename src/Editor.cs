// Clockwork - creating and editing a task, as a form or as raw XML.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace Clockwork
{
    /// <summary>A drop-down entry: what you see, what is stored.</summary>
    public class Choice
    {
        public string Text, Value;
        public Choice(string text, string value) { Text = text; Value = value; }
        public override string ToString() { return Text; }

        /// <summary>A value that isn't on the list gets its own entry, so opening a task never changes it.</summary>
        public static ComboBox Box(string value, Func<string, string> name, Action<string> changed, params string[] pairs)
        {
            var c = new ComboBox { MinWidth = 170 };
            for (int i = 0; i < pairs.Length; i += 2) c.Items.Add(new Choice(pairs[i], pairs[i + 1]));
            Choice now = c.Items.Cast<Choice>().FirstOrDefault(x => x.Value == value);
            if (now == null) { now = new Choice(name(value), value); c.Items.Add(now); }
            c.SelectedItem = now;
            c.SelectionChanged += (s, e) => { if (c.SelectedItem != null) changed(((Choice)c.SelectedItem).Value); };
            return c;
        }
    }

    public class EditorWindow : Window
    {
        public string SavedPath;
        readonly TaskDoc doc;
        readonly string oldPath;
        readonly List<TriggerModel> triggers;
        readonly StackPanel body = new StackPanel { Margin = new Thickness(24, 4, 20, 24) };
        readonly StackPanel triggerList = new StackPanel();
        readonly TextBox name = new TextBox { Tag = "What is this task called?" }, about = new TextBox { Tag = "Optional", TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 110, Padding = new Thickness(8, 6, 8, 6) };
        readonly TextBox command = new TextBox { Tag = "Program, script or file" }, args = new TextBox { Tag = "Optional" }, dir = new TextBox { Tag = "Optional" };
        readonly ComboBox folder = new ComboBox { IsEditable = true };
        readonly PasswordBox password = new PasswordBox { MinWidth = 220 };
        readonly TextBlock error = UI.Text("", 14, "Bad");
        readonly HashSet<TextBox> badTimes = new HashSet<TextBox>();
        FrameworkElement passwordRow;
        Button save;

        public EditorWindow(TaskDoc d, string inFolder, string taskName, string path, List<string> folders)
        {
            doc = d; oldPath = path;
            triggers = d.ReadTriggers();
            if (path == null && taskName == "") triggers.Add(new TriggerModel { Start = DateTime.Today.AddHours(9) });
            Title = path == null ? "New task" : "Edit " + taskName;
            Icon = UI.AppIcon();
            Width = 720; Height = Math.Min(820, SystemParameters.WorkArea.Height - 40); MinWidth = 560; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Theme.Attach(this);

            // ---- name
            name.Text = taskName; about.Text = d.Description;
            foreach (string f in folders) folder.Items.Add(f);
            folder.Text = inFolder;
            Section("General");
            Border c = Card();
            var g = (StackPanel)c.Child;
            g.Children.Add(Field("Name", name));
            g.Children.Add(Field("Folder", folder));
            g.Children.Add(Field("Description", about));

            // ---- action
            Section("Run");
            g = (StackPanel)Card().Child;
            if (d.Exec == null)
                g.Children.Add(UI.Text(d.ActionCount == 0 ? "This task has no action. Use \"Edit as XML\" to add one."
                    : "This task runs a built-in Windows component, so there is no program to choose. It stays as it is."));
            else
            {
                command.Text = d.Command; args.Text = d.Arguments; dir.Text = d.WorkDir;
                g.Children.Add(Field("Program", WithButton(command, "Browse", Browse)));
                g.Children.Add(Field("Arguments", args));
                g.Children.Add(Field("Start in", dir));
                if (d.ActionCount > 1) g.Children.Add(Note("This task has " + d.ActionCount + " actions. The first program is shown; the others stay as they are."));
            }

            // ---- triggers
            Section("When");
            body.Children.Add(triggerList);
            Button add = UI.Button("Add a trigger", null, () => { triggers.Add(new TriggerModel { Start = DateTime.Today.AddHours(9) }); ShowTriggers(); }, "iPlus");
            add.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(add);
            ShowTriggers();

            // ---- account
            Section("Account");
            g = (StackPanel)Card().Child;
            var modes = new List<string> { "Me, while I'm signed in", "me", "Me, even when signed out", "s4u", "Me, even when signed out (with password)", "password", "Windows (SYSTEM account)", "system" };
            g.Children.Add(Row("Run as", "Without a password, a task that runs while you're signed out can't use network shares.",
                Choice.Box(d.Account, v => d.GroupId != "" ? "Members of " + Who.Short(d.GroupId) : d.UserId == "" ? "As it is now" : Who.Short(d.UserId),
                    v => { d.Account = v; ShowPassword(); }, modes.ToArray())));
            passwordRow = Row("Windows password", "Handed to Windows for this task. Clockwork doesn't keep it.", password);
            g.Children.Add(passwordRow);
            g.Children.Add(Switch("Run as administrator", "Skips the permission prompt each time it runs.", d.Highest, v => d.Highest = v));
            ShowPassword();

            // ---- rules
            Section("Rules");
            g = (StackPanel)Card().Child;
            g.Children.Add(Switch("Catch up after a missed start", "Runs as soon as it can if the PC was off.", d.CatchUp, v => d.CatchUp = v));
            g.Children.Add(Switch("Wake the PC to run", null, d.Wake, v => d.Wake = v));
            g.Children.Add(Switch("Only while plugged in", null, d.OnlyPluggedIn, v => d.OnlyPluggedIn = v));
            g.Children.Add(Switch("Only with a network connection", null, d.NeedNetwork, v => d.NeedNetwork = v));
            g.Children.Add(Row("Stop it if it runs longer than", null, Choice.Box(d.TimeLimit, Fmt.Duration, v => d.TimeLimit = v,
                "Never stop it", "PT0S", "15 minutes", "PT15M", "1 hour", "PT1H", "4 hours", "PT4H", "12 hours", "PT12H", "1 day", "P1D", "3 days", "PT72H")));
            g.Children.Add(Row("If it's already running", null, Choice.Box(d.Overlap, v => v, v => d.Overlap = v,
                "Skip the new run", "IgnoreNew", "Run after it finishes", "Queue", "Run both", "Parallel", "Stop the old one", "StopExisting")));
            g.Children.Add(Row("If it can't start", null, Choice.Box(d.Retry, v => Fmt.Plural(int.Parse(v.Split('|')[1]), "retry").Replace("retrys", "retries") + ", every " + Fmt.Every(v.Split('|')[0]), v => d.Retry = v,
                "Don't retry", "", "Retry 3 times, every minute", "PT1M|3", "Retry 3 times, every 5 minutes", "PT5M|3", "Retry 3 times, every 15 minutes", "PT15M|3", "Retry 3 times, every hour", "PT1H|3")));
            g.Children.Add(Switch("Hide in Windows Task Scheduler", null, d.Hidden, v => d.Hidden = v));

            // ---- frame
            var root = new DockPanel();
            var foot = new DockPanel { Margin = new Thickness(24, 14, 24, 18) };
            Button cancel = UI.Button("Cancel", null, Close);
            cancel.IsCancel = true; cancel.MinWidth = 100; cancel.Margin = new Thickness(8, 0, 0, 0);
            save = UI.Button("Save", "Primary", Save);
            save.IsDefault = true; save.MinWidth = 100; save.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(save, Dock.Right);
            foot.Children.Add(cancel); foot.Children.Add(save); foot.Children.Add(error);
            var line = new Border { Child = foot, BorderThickness = new Thickness(0, 1, 0, 0) };
            line.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            DockPanel.SetDock(line, Dock.Bottom);
            root.Children.Add(line);
            root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            Content = root;
            Loaded += (s, e) => { if (name.Text == "") name.Focus(); };
        }

        // ---- building blocks

        void Section(string s)
        {
            TextBlock t = UI.Text(s, 14, "Text", true);
            t.Margin = new Thickness(0, 18, 0, 8);
            body.Children.Add(t);
        }

        static Border NewCard()
        {
            var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 8, 16, 8), Child = new StackPanel() };
            b.SetResourceReference(Border.BackgroundProperty, "Card");
            b.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
            return b;
        }
        Border Card() { Border b = NewCard(); body.Children.Add(b); return b; }

        static Grid Field(string label, UIElement field)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            TextBlock t = UI.Text(label);
            t.VerticalAlignment = VerticalAlignment.Top; t.Margin = new Thickness(0, 6, 0, 0);
            g.Children.Add(t);
            Grid.SetColumn(field, 1);
            g.Children.Add(field);
            return g;
        }

        static DockPanel WithButton(UIElement field, string text, Action click)
        {
            var p = new DockPanel();
            Button b = UI.Button(text, null, click);
            b.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(b, Dock.Right);
            p.Children.Add(b); p.Children.Add(field);
            return p;
        }

        static DockPanel Row(string label, string hint, FrameworkElement control)
        {
            var p = new DockPanel { Margin = new Thickness(0, 6, 0, 6), MinHeight = 32 };
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            p.Children.Add(control);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(UI.Text(label));
            if (hint != null) t.Children.Add(UI.Text(hint, 12, "Text2"));
            p.Children.Add(t);
            return p;
        }

        static DockPanel Switch(string label, string hint, bool on, Action<bool> changed)
        {
            var c = new CheckBox { Style = UI.Res<Style>("Switch"), IsChecked = on };
            System.Windows.Automation.AutomationProperties.SetName(c, label);
            c.Click += (s, e) => changed(c.IsChecked == true);
            return Row(label, hint, c);
        }

        static TextBlock Note(string s) { TextBlock t = UI.Text(s, 12, "Text2"); t.Margin = new Thickness(0, 6, 0, 6); return t; }

        void ShowPassword()
        {
            passwordRow.Visibility = NeedsPassword ? Visibility.Visible : Visibility.Collapsed;
        }
        bool NeedsPassword { get { return doc.LogonType == "Password"; } }

        void Browse()
        {
            var d = new OpenFileDialog { Filter = "Programs and scripts|*.exe;*.bat;*.cmd;*.ps1;*.vbs;*.py;*.com|All files|*.*" };
            if (d.ShowDialog(this) != true) return;
            // Windows would open a .ps1 in an editor, so run it through PowerShell
            if (d.FileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            {
                command.Text = "powershell.exe";
                args.Text = "-NoProfile -ExecutionPolicy Bypass -File \"" + d.FileName + "\"";
            }
            else command.Text = d.FileName;
            if (name.Text == "") name.Text = System.IO.Path.GetFileNameWithoutExtension(d.FileName);
        }

        // ---- triggers

        void ShowTriggers()
        {
            triggerList.Children.Clear();
            badTimes.Clear();
            if (triggers.Count == 0) triggerList.Children.Add(Note("No triggers: the task runs only when you start it."));
            foreach (TriggerModel t in triggers) triggerList.Children.Add(TriggerCard(t));
        }

        Border TriggerCard(TriggerModel t)
        {
            Border card = NewCard();
            card.Margin = new Thickness(0, 0, 0, 8);
            var p = (StackPanel)card.Child;
            var sum = UI.Text(t.Describe(), 12, "Text2");
            Action changed = () => { sum.Text = t.Problem() ?? t.Describe(); };

            var top = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            Button del = UI.Button("", "Ghost", () => { triggers.Remove(t); ShowTriggers(); }, "iTrash");
            del.ToolTip = "Remove this trigger"; del.Margin = new Thickness(8, 0, -8, 0);
            var on = new CheckBox { Style = UI.Res<Style>("Switch"), IsChecked = t.Enabled, ToolTip = "Turn this trigger on or off" };
            on.Click += (s, e) => { t.Enabled = on.IsChecked == true; changed(); };
            DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(on, Dock.Right);
            top.Children.Add(del); top.Children.Add(on);
            p.Children.Add(top);
            if (t.Kind == TriggerKind.Other)
            {
                top.Children.Add(UI.Text(t.Describe()));
                p.Children.Add(Note("Clockwork can't change this kind of trigger here. Use \"Edit as XML\" for its details."));
                return card;
            }

            var w = new WrapPanel();
            top.Children.Add(w);
            ComboBox kind = Choice.Box(t.Kind.ToString(), v => v, v => { t.Kind = (TriggerKind)Enum.Parse(typeof(TriggerKind), v); if (v == "Logon") t.LogonUser = Who.MySid; ShowTriggers(); },
                "Once", "Once", "Daily", "Daily", "Weekly", "Weekly", "Monthly", "Monthly", "At sign-in", "Logon", "When Windows starts", "Startup");
            kind.Margin = new Thickness(0, 0, 8, 0);
            w.Children.Add(kind);
            bool timed = t.Kind != TriggerKind.Logon && t.Kind != TriggerKind.Startup;
            if (timed)
            {
                var date = new DateBox { Date = t.Start, Margin = new Thickness(0, 0, 8, 0) };
                date.ToolTip = t.Kind == TriggerKind.Once ? "The day it runs" : "The first day";
                date.Changed += () => { t.Start = date.Date + t.Start.TimeOfDay; changed(); };
                var time = new TextBox { Text = Fmt.Time(t.Start), Width = 84, ToolTip = "Time" };
                time.TextChanged += (s, e) =>
                {
                    TimeSpan v;
                    if (Fmt.TryTime(time.Text, out v)) { t.Start = t.Start.Date + v; badTimes.Remove(time); changed(); }
                    else { badTimes.Add(time); sum.Text = "Enter a time, for example " + Fmt.Time(DateTime.Today.AddHours(18.5)) + "."; }
                };
                time.LostFocus += (s, e) => { if (!badTimes.Contains(time)) time.Text = Fmt.Time(t.Start); };
                w.Children.Add(date); w.Children.Add(time);
            }

            if (t.Kind == TriggerKind.Daily || t.Kind == TriggerKind.Weekly)
            {
                string u = t.Kind == TriggerKind.Daily ? "day" : "week";
                var o = new List<string>();
                foreach (int n in new[] { 1, 2, 3, 4, 5, 6, 7, 10, 14, 30 }) { o.Add(n == 1 ? "Every " + u : "Every " + n + " " + u + "s"); o.Add(n.ToString()); }
                p.Children.Add(Row("Repeat", null, Choice.Box(t.Interval.ToString(), v => "Every " + v + " " + u + "s", v => { t.Interval = int.Parse(v); changed(); }, o.ToArray())));
            }
            if (t.Kind == TriggerKind.Weekly)
            {
                var days = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                foreach (DayOfWeek d in Fmt.Week()) { DayOfWeek day = d; days.Children.Add(Chip(Fmt.DayName(d), t.Days.Contains(d), v => { if (v) t.Days.Add(day); else t.Days.Remove(day); changed(); })); }
                p.Children.Add(days);
            }
            if (t.Kind == TriggerKind.Monthly)
            {
                var md = t.MonthDays.Select(d => d.ToString()).ToList();
                if (t.LastDay) md.Add("last");
                var box = new TextBox { Text = string.Join(", ", md.ToArray()), Width = 170 };
                box.TextChanged += (s, e) =>
                {
                    string[] parts = Regex.Split(box.Text.Trim().ToLowerInvariant(), "[ ,;]+").Where(x => x != "").ToArray();
                    int n;
                    t.MonthDays = new SortedSet<int>(parts.Where(x => int.TryParse(x, out n) && n >= 1 && n <= 31).Select(int.Parse));
                    t.LastDay = parts.Contains("last");
                    bool ok = parts.All(x => x == "last" || (int.TryParse(x, out n) && n >= 1 && n <= 31));
                    if (ok) { badTimes.Remove(box); changed(); } else { badTimes.Add(box); sum.Text = "Use days from 1 to 31, or \"last\"."; }
                };
                p.Children.Add(Row("Days of the month", "For example 1, 15, last", box));
                var months = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                for (int m = 1; m <= 12; m++) { int mo = m; months.Children.Add(Chip(Fmt.MonthName(m), t.Months.Contains(m), v => { if (v) t.Months.Add(mo); else t.Months.Remove(mo); changed(); })); }
                p.Children.Add(months);
            }
            if (t.Kind == TriggerKind.Logon)
            {
                p.Children.Add(Row("Who signs in", null, Choice.Box(t.LogonUser != "" && Who.IsMe(t.LogonUser) ? Who.MySid : t.LogonUser, Who.Short, v => { t.LogonUser = v; changed(); }, "Me", Who.MySid, "Anyone", "")));
            }
            if (!timed)
                p.Children.Add(Row("Wait first", null, Choice.Box(t.Delay, Fmt.Duration, v => { t.Delay = v; changed(); },
                    "No delay", "", "30 seconds", "PT30S", "1 minute", "PT1M", "5 minutes", "PT5M", "15 minutes", "PT15M", "30 minutes", "PT30M", "1 hour", "PT1H")));

            ComboBox span = Choice.Box(t.RepeatFor, v => "for " + Fmt.Duration(v), v => { t.RepeatFor = v; changed(); },
                "without end", "", "for 1 hour", "PT1H", "for 8 hours", "PT8H", "for 12 hours", "PT12H", "for 1 day", "P1D");
            span.MinWidth = 130; span.Margin = new Thickness(8, 0, 0, 0);
            span.Visibility = t.Repeat == "" ? Visibility.Collapsed : Visibility.Visible;
            ComboBox rep = Choice.Box(t.Repeat, v => "Every " + Fmt.Every(v), v => { t.Repeat = v; span.Visibility = v == "" ? Visibility.Collapsed : Visibility.Visible; changed(); },
                "No", "", "Every minute", "PT1M", "Every 5 minutes", "PT5M", "Every 10 minutes", "PT10M", "Every 15 minutes", "PT15M", "Every 30 minutes", "PT30M", "Every hour", "PT1H", "Every 2 hours", "PT2H", "Every 6 hours", "PT6H", "Every 12 hours", "PT12H");
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(rep); both.Children.Add(span);
            p.Children.Add(Row("Then run again", null, both));

            sum.Margin = new Thickness(0, 4, 0, 6);
            p.Children.Add(sum);
            return card;
        }

        static ToggleButton Chip(string text, bool on, Action<bool> changed)
        {
            var c = new ToggleButton { Style = UI.Res<Style>("Chip"), Content = text, IsChecked = on };
            c.Click += (s, e) => changed(c.IsChecked == true);
            return c;
        }

        // ---- saving

        string Problem()
        {
            string n = name.Text.Trim();
            if (n == "") return "Give the task a name.";
            if (n.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0) return "The name can't contain \\ / : * ? \" < > |";
            if (folder.Text.IndexOfAny("/:*?\"<>|".ToCharArray()) >= 0) return "The folder can't contain / : * ? \" < > |";
            if (doc.Exec != null && command.Text.Trim() == "") return "Choose a program to run.";
            if (badTimes.Count > 0) return "One of the triggers has a time or day that isn't valid.";
            string t = triggers.Select(x => x.Problem()).FirstOrDefault(x => x != null);
            if (t != null) return t;
            if (NeedsPassword && password.Password == "") return "Enter the Windows password for this account.";
            return null;
        }

        /// <summary>The path and XML to register.</summary>
        public string Collect(out string path)
        {
            string f = "\\" + folder.Text.Trim().Trim('\\');
            path = (f == "\\" ? "" : f) + "\\" + name.Text.Trim();
            doc.Description = about.Text.Trim();
            // Explorer's "Copy as path" adds quotes, which Task Scheduler doesn't want around the program
            if (doc.Exec != null) doc.SetExec(command.Text.Trim().Trim('"'), args.Text.Trim(), dir.Text.Trim().Trim('"'));
            doc.WriteTriggers(triggers);
            if (oldPath != path) doc.RemoveUri();
            return doc.Xml;
        }

        async void Save()
        {
            error.Text = Problem() ?? "";
            if (error.Text != "") return;
            string path, xml = Collect(out path), user = Who.IsMe(doc.UserId) ? Who.MyName : Who.Name(doc.UserId), pw = NeedsPassword ? password.Password : null;
            bool same = oldPath != null && oldPath.Equals(path, StringComparison.OrdinalIgnoreCase);
            string old = oldPath;
            save.IsEnabled = false;
            int hr = await Task.Run(() =>
            {
                int r = Engine.Change(same ? "save" : "create", new[] { path }, xml, user, pw);
                if (r == 0 && old != null && !same) r = Engine.Change("delete", new[] { old }, null, null, null);   // renamed or moved
                return r;
            });
            save.IsEnabled = true;
            if (hr == 0) { SavedPath = path; Close(); return; }
            error.Text = hr == Engine.Cancelled ? "Not saved: this needs administrator permission." : Engine.Explain(hr);
        }
    }

    /// <summary>The whole definition, for everything the form doesn't cover.</summary>
    public class XmlWindow : Window
    {
        public string SavedPath;

        public XmlWindow(string path, string xml)
        {
            Title = path.Substring(path.LastIndexOf('\\') + 1) + " as XML";
            Icon = UI.AppIcon();
            Width = 820; Height = Math.Min(760, SystemParameters.WorkArea.Height - 40); MinWidth = 480; MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Theme.Attach(this);
            var box = new TextBox { Text = xml, AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Margin = new Thickness(20, 12, 20, 0),
                Padding = new Thickness(10, 8, 4, 8), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            TextBlock error = UI.Text("", 14, "Bad");
            var foot = new DockPanel { Margin = new Thickness(20, 14, 20, 18) };
            Button cancel = UI.Button("Cancel", null, Close), save = null;
            save = UI.Button("Save", "Primary", async () =>
            {
                TaskDoc d;
                try { d = new TaskDoc(box.Text); } catch (Exception e) { error.Text = e.Message; return; }
                if (d.LogonType == "Password") { error.Text = "This task needs a password. Save it from the normal editor."; return; }
                string text = box.Text;
                save.IsEnabled = false;
                int hr = await Task.Run(() => Engine.Change("save", new[] { path }, text, null, null));
                save.IsEnabled = true;
                if (hr == 0) { SavedPath = path; Close(); }
                else error.Text = hr == Engine.Cancelled ? "Not saved: this needs administrator permission." : Engine.Explain(hr);
            });
            cancel.IsCancel = true; cancel.MinWidth = 100; cancel.Margin = new Thickness(8, 0, 0, 0);
            save.MinWidth = 100; save.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(save, Dock.Right); DockPanel.SetDock(foot, Dock.Bottom);
            foot.Children.Add(cancel); foot.Children.Add(save); foot.Children.Add(error);
            var root = new DockPanel();
            root.Children.Add(foot); root.Children.Add(box);
            Content = root;
        }
    }
}
