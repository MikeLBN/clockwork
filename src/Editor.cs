// Clockwork - creating and editing a task, as a form or as raw XML; connecting to another PC.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
            var c = new ComboBox { MinWidth = 190 };
            for (int i = 0; i < pairs.Length; i += 2) c.Items.Add(new Choice(pairs[i], pairs[i + 1]));
            Choice now = c.Items.Cast<Choice>().FirstOrDefault(x => x.Value == value);
            if (now == null) { now = new Choice(name(value), value); c.Items.Add(now); }
            c.SelectedItem = now;
            c.SelectionChanged += (s, e) => { if (c.SelectedItem != null) changed(((Choice)c.SelectedItem).Value); };
            return c;
        }

        /// <summary>A drop-down you can also type in.</summary>
        public static ComboBox Free(string text, IEnumerable<string> items, Action<string> changed)
        {
            var c = new ComboBox { IsEditable = true, MinWidth = 190, IsTextSearchEnabled = false, StaysOpenOnEdit = true };
            foreach (string i in items) c.Items.Add(i);
            c.Text = text;
            string last = text;
            c.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => { if (c.Text == last) return; last = c.Text; changed(last); }));
            return c;
        }
    }

    public class EditorWindow : Window
    {
        public string SavedPath;
        public bool Quiet;                      // tests: close without asking
        readonly TaskDoc doc;
        readonly string oldPath, opened;
        readonly List<string> tasks;
        readonly List<TriggerModel> triggers;
        readonly List<ActionModel> actions;
        readonly HashSet<TriggerModel> open = new HashSet<TriggerModel>();
        readonly StackPanel body = new StackPanel { Margin = new Thickness(8, 4, 20, 24) };
        readonly StackPanel index = new StackPanel { Width = 148, Margin = new Thickness(12, 18, 0, 0) };
        readonly StackPanel triggerList = new StackPanel(), actionList = new StackPanel();
        readonly ScrollViewer scroll;
        readonly TextBox name = new TextBox { Tag = L.T("What is this task called?") }, about = new TextBox { Tag = L.T("Optional"), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 110, Padding = new Thickness(8, 6, 8, 6) };
        readonly TextBox quick = new TextBox { Tag = L.T("Or type it: every 90 seconds, weekdays at 8:30, first Monday at 9") };
        readonly TextBlock quickText = UI.Text("", 12, "Text2");
        readonly ComboBox folder = new ComboBox { IsEditable = true };
        readonly PasswordBox password = new PasswordBox { MinWidth = 220 };
        readonly TextBox otherName = new TextBox { Tag = L.T("User or group"), Width = 220 };
        readonly TextBlock error = UI.Text("", 14, "Bad");
        readonly Dictionary<object, string> bad = new Dictionary<object, string>(), badTrigger = new Dictionary<object, string>();
        FrameworkElement passwordRow, otherRow, otherLogonRow, idleRows, maintainRow;
        bool other;
        string otherLogon = "InteractiveToken";
        Button save;

        public EditorWindow(TaskDoc d, string inFolder, string taskName, string path, List<string> folders, List<string> allTasks)
        {
            doc = d; oldPath = path; tasks = allTasks;
            triggers = d.ReadTriggers();
            actions = d.ReadActions();
            if (path == null && taskName == "") triggers.Add(new TriggerModel());
            Title = path == null ? L.T("New task") : L.T("Edit {0}", taskName);
            Icon = UI.AppIcon();
            Width = Math.Min(900, SystemParameters.WorkArea.Width - 20); Height = Math.Min(860, SystemParameters.WorkArea.Height - 20); MinWidth = 720; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Theme.Attach(this);
            scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };

            // ---- name
            name.Text = taskName; about.Text = d.Description;
            foreach (string f in folders) folder.Items.Add(f);
            folder.Text = inFolder;
            StackPanel g = Section(L.T("General"), true);
            g.Children.Add(Field(L.T("Name"), name));
            g.Children.Add(Field(L.T("Folder"), folder));
            g.Children.Add(Field(L.T("Description"), about));

            // ---- actions
            Section(L.T("Run"), false);
            body.Children.Add(actionList);
            Button step = UI.Button(L.T("Add a step"), null, () => { actions.Add(new ActionModel(null)); ShowActions(); }, "iPlus");
            step.HorizontalAlignment = HorizontalAlignment.Left;
            step.ToolTip = L.T("Steps run one after another");
            body.Children.Add(step);
            ShowActions();

            // ---- triggers
            Section(L.T("When"), false);
            body.Children.Add(triggerList);
            Button add = UI.Button(L.T("Add a trigger"), null, () => { triggers.Add(new TriggerModel()); ShowTriggers(); }, "iPlus");
            var line = new DockPanel();
            DockPanel.SetDock(add, Dock.Left);
            quick.Margin = new Thickness(8, 0, 0, 0);
            line.Children.Add(add); line.Children.Add(quick);
            body.Children.Add(line);
            quickText.Margin = new Thickness(0, 6, 0, 0);
            quickText.Visibility = Visibility.Collapsed;
            body.Children.Add(quickText);
            quick.TextChanged += (s, e) =>
            {
                TriggerModel t = Quick.Parse(quick.Text);
                quickText.Visibility = quick.Text.Trim() == "" ? Visibility.Collapsed : Visibility.Visible;
                quickText.Text = t == null ? L.T("Keep typing. Other examples: every 15 minutes from 8:00 for 10 hours, last day of the month at 18:00, when I unlock, on startup.")
                    : t.Problem() ?? L.T("{0}. Press Enter to add it.", t.Describe());
            };
            quick.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter || quick.Text.Trim() == "") return;
                e.Handled = true;                       // Enter here must not save the task
                TriggerModel t = Quick.Parse(quick.Text);
                if (t == null || t.Problem() != null) return;
                triggers.Add(t);
                quick.Clear();
                ShowTriggers();
            };
            ShowTriggers();

            // ---- account
            g = Section(L.T("Account"), true);
            g.Children.Add(Row(L.T("Run as"), L.T("Without a password, a task that runs while you're signed out can't use network shares."),
                Choice.Box(d.Account, v => d.GroupId != "" ? L.T("Members of {0}", Who.Short(d.GroupId)) : d.UserId == "" ? L.T("As it is now") : Who.Short(d.UserId), v =>
                {
                    other = v == "other";
                    if (!other) d.Account = v;
                    ShowAccount();
                }, L.T("Me, while I'm signed in"), "me", L.T("Me, even when signed out"), "s4u", L.T("Me, even when signed out (with password)"), "password",
                L.T("Windows (SYSTEM account)"), "system", L.T("Local Service"), "localservice", L.T("Network Service"), "networkservice", L.T("Another user or group"), "other")));
            otherRow = Row(L.T("Account name"), L.T("For example Anna, Administrators or DOMAIN\\Anna"), otherName);
            otherLogonRow = Row(L.T("Run it"), L.T("Groups always run while a member is signed in."), Choice.Box(otherLogon, v => v, v => { otherLogon = v; ShowAccount(); },
                L.T("While they're signed in"), "InteractiveToken", L.T("Even when signed out"), "S4U", L.T("Even when signed out (with password)"), "Password"));
            passwordRow = Row(L.T("Windows password"), L.T("Handed to Windows for this task. Clockwork doesn't keep it."), password);
            g.Children.Add(otherRow); g.Children.Add(otherLogonRow); g.Children.Add(passwordRow);
            g.Children.Add(Switch(L.T("Run as administrator"), L.T("Skips the permission prompt each time it runs."), d.Highest, v => d.Highest = v));
            ShowAccount();

            // ---- conditions
            g = Section(L.T("Conditions"), true);
            g.Children.Add(Switch(L.T("Wake the PC to run"), null, d.Wake, v => d.Wake = v));
            g.Children.Add(Switch(L.T("Start only while plugged in"), null, d.OnlyPluggedIn, v => d.OnlyPluggedIn = v));
            g.Children.Add(Switch(L.T("Stop when unplugged"), L.T("Also ends it if the PC switches to battery while it runs."), d.StopOnBattery, v => d.StopOnBattery = v));
            var nets = new List<string> { L.T("Not needed"), "no", L.T("Any network"), "" };
            foreach (KeyValuePair<string, string> n in Engine.Networks()) { nets.Add(n.Value); nets.Add(n.Key + "|" + n.Value); }
            g.Children.Add(Row(L.T("Network connection"), L.T("Pick one of your networks to run only at home or only at work."),
                Choice.Box(d.NeedNetwork ? d.Network : "no", v => v.Substring(v.IndexOf('|') + 1), v => { d.NeedNetwork = v != "no"; d.Network = v == "no" ? "" : v; }, nets.ToArray())));
            g.Children.Add(Switch(L.T("Run only while the PC is idle"), L.T("Good for heavy jobs you don't want to notice."), d.OnlyIdle, v => { d.OnlyIdle = v; ShowIdle(); }));
            var idle = new StackPanel { Margin = new Thickness(20, 0, 0, 0) };
            idle.Children.Add(Row(L.T("Idle for at least"), null, Length(d.IdleFor, bad, v => d.IdleFor = v, null, "PT30S", "PT1M", "PT5M", "PT10M", "PT30M", "PT1H")));
            idle.Children.Add(Row(L.T("Wait for that up to"), null, Length(d.IdleWait, bad, v => d.IdleWait = v, null, "PT0S", "PT30M", "PT1H", "PT4H", "P1D")));
            idle.Children.Add(Switch(L.T("Stop when you're back"), null, d.IdleStop, v => d.IdleStop = v));
            idle.Children.Add(Switch(L.T("Start again when idle again"), null, d.IdleRestart, v => d.IdleRestart = v));
            idleRows = idle;
            g.Children.Add(idle);
            ShowIdle();

            // ---- rules
            g = Section(L.T("Rules"), true);
            g.Children.Add(Switch(L.T("Catch up after a missed start"), L.T("Runs as soon as it can if the PC was off."), d.CatchUp, v => d.CatchUp = v));
            g.Children.Add(Row(L.T("Stop it if it runs longer than"), null, Length(d.TimeLimit, bad, v => d.TimeLimit = v, L.T("Never stop it") + "|PT0S", "PT30S", "PT5M", "PT15M", "PT1H", "PT4H", "PT12H", "P1D", "P3D")));
            g.Children.Add(Row(L.T("If it's already running"), null, Choice.Box(d.Overlap, v => v, v => d.Overlap = v,
                L.T("Skip the new run"), "IgnoreNew", L.T("Run after it finishes"), "Queue", L.T("Run both"), "Parallel", L.T("Stop the old one"), "StopExisting")));
            Retry(g);
            g.Children.Add(Switch(L.T("Can be started by hand"), null, d.AllowManual, v => d.AllowManual = v));
            g.Children.Add(Switch(L.T("Force it to stop"), L.T("If the program ignores a polite request to close."), d.AllowKill, v => d.AllowKill = v));

            // ---- advanced
            g = Section(L.T("Advanced"), true);
            g.Children.Add(Row(L.T("Priority"), L.T("Windows runs tasks below normal priority unless you raise it. Normal can make backups and conversions faster."),
                Choice.Box(d.Priority, v => L.T("Level {0}", v), v => d.Priority = v, L.T("Lowest"), "10", L.T("Below normal (default)"), "7", L.T("Normal"), "5", L.T("Above normal"), "3", L.T("High"), "1", L.T("Realtime (can freeze the PC)"), "0")));
            g.Children.Add(Row(L.T("Delete the task after it expires"), L.T("Needs a trigger with an expiry date."), Length(d.DeleteAfter, bad, v => d.DeleteAfter = v, L.T("Keep it"), "PT0S", "P1D", "P7D", "P30D", "P90D")));
            g.Children.Add(Row(L.T("Part of automatic maintenance"), L.T("Windows picks a quiet moment by itself, usually at night, along with its own upkeep."),
                Length(d.MaintainEvery, bad, v => { d.MaintainEvery = v; ShowMaintain(); }, L.T("No"), "P1D", "P7D", "P14D", "P30D")));
            maintainRow = Row(L.T("Run it anyway after"), L.T("Longer than the interval above. Then Windows stops waiting for a quiet moment."), Length(d.MaintainBy, bad, v => { if (d.MaintainEvery != "") d.MaintainBy = v; }, L.T("Never"), "P2D", "P14D", "P30D", "P60D"));
            g.Children.Add(maintainRow);
            ShowMaintain();
            g.Children.Add(Switch(L.T("Forget it at the next restart"), L.T("For temporary tasks: Windows drops the task when it shuts down."), d.Volatile, v => d.Volatile = v));
            g.Children.Add(Switch(L.T("Hide in Windows Task Scheduler"), null, d.Hidden, v => d.Hidden = v));
            g.Children.Add(Switch(L.T("Not in RemoteApp sessions"), null, d.NotInRemoteApp, v => d.NotInRemoteApp = v));
            g.Children.Add(Row(L.T("Compatible with"), L.T("Only matters when you export the task to an older PC."), Choice.Box(d.Version, v => L.T("Version {0}", v), v => d.Version = v,
                L.T("Windows XP"), "1.1", L.T("Windows Vista"), "1.2", L.T("Windows 7"), "1.3", L.T("Windows 8"), "1.4", L.T("Windows 10 and 11"), "1.6")));

            // ---- frame
            var root = new DockPanel();
            var foot = new DockPanel { Margin = new Thickness(24, 14, 24, 18) };
            Button cancel = UI.Button(L.T("Cancel"), null, Close);
            cancel.IsCancel = true; cancel.MinWidth = 100; cancel.Margin = new Thickness(8, 0, 0, 0);
            save = UI.Button(L.T("Save"), "Primary", Save);
            save.IsDefault = true; save.MinWidth = 100; save.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(save, Dock.Right);
            foot.Children.Add(cancel); foot.Children.Add(save); foot.Children.Add(error);
            var rule = new Border { Child = foot, BorderThickness = new Thickness(0, 1, 0, 0) };
            rule.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            DockPanel.SetDock(rule, Dock.Bottom); DockPanel.SetDock(index, Dock.Left);
            root.Children.Add(rule); root.Children.Add(index); root.Children.Add(scroll);
            Content = root;
            opened = State();
            Loaded += (s, e) => { if (name.Text == "") name.Focus(); };
            Closing += (s, e) =>
            {
                if (SavedPath == null && !Quiet && State() != opened) e.Cancel = !Dialogs.Ask(this, L.T("Discard your changes?"), L.T("This task hasn't been saved."), L.T("Discard"), true);
            };
        }

        string State() { string p; return Collect(out p) + p + other + otherName.Text; }

        // ---- building blocks

        StackPanel Section(string s, bool card)
        {
            TextBlock t = UI.Text(s, 14, "Text", true);
            t.Margin = new Thickness(0, 18, 0, 8);
            body.Children.Add(t);
            Button b = UI.Button(s, "Ghost", () => scroll.ScrollToVerticalOffset(t.TranslatePoint(new Point(0, -14), body).Y));
            b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Padding = new Thickness(12, 0, 12, 0);
            index.Children.Add(b);
            if (!card) return null;
            Border c = NewCard();
            body.Children.Add(c);
            return (StackPanel)c.Child;
        }

        static Border NewCard()
        {
            var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 8, 16, 8), Child = new StackPanel() };
            b.SetResourceReference(Border.BackgroundProperty, "Card");
            b.SetResourceReference(Border.BorderBrushProperty, "ControlStroke");
            return b;
        }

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

        static string LengthHelp { get { return L.T("Type any length, down to the second: 90 seconds, 1h 30m, 1:30:00."); } }

        /// <summary>Any length of time: pick a common one or type it. none: what "" is called ("text|value" when it isn't ""), null = required.</summary>
        static ComboBox Length(string value, Dictionary<object, string> errors, Action<string> changed, string none, params string[] presets)
        {
            string noneText = none == null ? null : none.Split('|')[0], noneValue = none != null && none.Contains("|") ? none.Split('|')[1] : "";
            Func<string, string> show = v => none != null && v == noneValue ? noneText : Fmt.Duration(v);
            var items = presets.Select(show).ToList();
            if (none != null) items.Insert(0, noneText);
            ComboBox c = null;
            c = Choice.Free(show(value), items, text =>
            {
                string iso;
                errors.Remove(c);
                if (none != null && text.Trim().Equals(noneText, StringComparison.OrdinalIgnoreCase)) changed(noneValue);
                else if (Fmt.TryDuration(text, out iso)) changed(iso);
                else { errors[c] = L.T("\"{0}\" isn't a length of time. Try something like 90 seconds or 1h 30m.", text.Trim()); changed(null); }
            });
            c.ToolTip = LengthHelp;
            c.LostKeyboardFocus += (s, e) => { string iso; if (!c.IsKeyboardFocusWithin && Fmt.TryDuration(c.Text, out iso)) c.Text = show(iso); };
            return c;
        }

        void Retry(StackPanel g)
        {
            string[] p = doc.Retry == "" ? new[] { "", "3" } : doc.Retry.Split('|');
            var times = new TextBox { Text = p[1], Width = 56, ToolTip = L.T("How many times") };
            var often = new StackPanel { Orientation = Orientation.Horizontal };
            string every = p[0];
            Action set = () =>
            {
                int n;
                TimeSpan? t = Fmt.Span(every);
                often.Visibility = every == "" ? Visibility.Hidden : Visibility.Visible;
                bad.Remove(times);
                if (every == "") { doc.Retry = ""; return; }
                if (!int.TryParse(times.Text.Trim(), out n) || n < 1 || n > 999) bad[times] = L.T("Retry between 1 and 999 times.");
                else if (t == null) return;
                else if (t.Value.TotalMinutes < 1 || t.Value.TotalDays > 31) bad[times] = L.T("Windows can retry after 1 minute at the soonest and 31 days at the latest.");
                else doc.Retry = every + "|" + n;
            };
            often.Children.Add(times);
            TextBlock x = UI.Text(L.T("times, every")); x.Margin = new Thickness(8, 0, 8, 0);
            often.Children.Add(x);
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(often);
            both.Children.Add(Length(every, bad, v => { if (v != null) { every = v; set(); } }, L.T("Don't retry"), "PT1M", "PT5M", "PT15M", "PT1H"));
            times.TextChanged += (s, e) => set();
            often.Visibility = every == "" ? Visibility.Hidden : Visibility.Visible;
            g.Children.Add(Row(L.T("If it can't start, retry"), null, both));
        }

        void ShowAccount()
        {
            otherRow.Visibility = otherLogonRow.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
            passwordRow.Visibility = NeedsPassword ? Visibility.Visible : Visibility.Collapsed;
        }
        bool NeedsPassword { get { return other ? otherLogon == "Password" : doc.LogonType == "Password"; } }
        void ShowIdle() { idleRows.Visibility = doc.OnlyIdle || triggers.Any(t => t.Kind == TriggerKind.Idle) ? Visibility.Visible : Visibility.Collapsed; }
        void ShowMaintain() { if (maintainRow != null) maintainRow.Visibility = doc.MaintainEvery == "" ? Visibility.Collapsed : Visibility.Visible; }

        // ---- actions

        void ShowActions()
        {
            actionList.Children.Clear();
            for (int i = 0; i < actions.Count; i++) actionList.Children.Add(ActionCard(actions[i], i));
            if (actions.Count == 0) actionList.Children.Add(Note(L.T("Nothing to run yet.")));
        }

        Border ActionCard(ActionModel a, int i)
        {
            Border card = NewCard();
            card.Margin = new Thickness(0, 0, 0, 8);
            var p = (StackPanel)card.Child;
            if (actions.Count > 1)
            {
                var top = new DockPanel();
                Button del = UI.Button("", "Ghost", () => { actions.Remove(a); ShowActions(); }, "iTrash"), up = UI.Button("", "Ghost", () => Swap(i, i - 1), "iUp"), down = UI.Button("", "Ghost", () => Swap(i, i + 1), "iDown");
                del.ToolTip = L.T("Remove this step"); up.ToolTip = L.T("Move up"); down.ToolTip = L.T("Move down");
                up.IsEnabled = i > 0; down.IsEnabled = i < actions.Count - 1;
                foreach (Button b in new[] { del, down, up }) { DockPanel.SetDock(b, Dock.Right); top.Children.Add(b); }
                top.Children.Add(UI.Text(L.T("Step {0}", i + 1), 12, "Text2"));
                p.Children.Add(top);
            }
            if (!a.IsProgram) { p.Children.Add(UI.Text(a.Describe())); p.Children.Add(Note(L.T("Clockwork keeps this step as it is."))); return card; }
            var command = new TextBox { Tag = L.T("Program, script or file"), Text = a.Command };
            var args = new TextBox { Tag = L.T("Optional"), Text = a.Arguments };
            var dir = new TextBox { Tag = L.T("Optional"), Text = a.Dir };
            command.TextChanged += (s, e) => a.Command = command.Text;
            args.TextChanged += (s, e) => a.Arguments = args.Text;
            dir.TextChanged += (s, e) => a.Dir = dir.Text;
            p.Children.Add(Field(L.T("Program"), Engine.Server != null ? (UIElement)command : WithButton(command, L.T("Browse"), () => Browse(command, args))));
            p.Children.Add(Field(L.T("Arguments"), args));
            p.Children.Add(Field(L.T("Start in"), dir));
            p.Children.Add(Switch(L.T("No console window"), L.T("For scripts and command-line tools: nothing flashes on screen. Windows then reports every run as succeeded, even if the program fails."), a.Quiet, v => a.Quiet = v));
            return card;
        }

        void Swap(int a, int b) { ActionModel x = actions[a]; actions[a] = actions[b]; actions[b] = x; ShowActions(); }

        void Browse(TextBox command, TextBox args)
        {
            var d = new OpenFileDialog { Filter = L.T("Programs and scripts") + "|*.exe;*.bat;*.cmd;*.ps1;*.vbs;*.py;*.com|" + L.T("All files") + "|*.*" };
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
            badTrigger.Clear();
            if (triggers.Count == 0) triggerList.Children.Add(Note(L.T("No triggers: the task runs only when you start it.")));
            foreach (TriggerModel t in triggers) triggerList.Children.Add(TriggerCard(t));
            if (idleRows != null) ShowIdle();
        }

        Border TriggerCard(TriggerModel t)
        {
            Border card = NewCard();
            card.Margin = new Thickness(0, 0, 0, 8);
            var p = (StackPanel)card.Child;
            TextBlock sum = UI.Text(""), next = UI.Text("", 12, "Text2");
            var mine = new Dictionary<object, string>();
            Action changed = () =>
            {
                foreach (object k in badTrigger.Keys.Where(k => k is KeyValuePair<Border, object> && ((KeyValuePair<Border, object>)k).Key == card).ToList()) badTrigger.Remove(k);
                foreach (KeyValuePair<object, string> b in mine) badTrigger[new KeyValuePair<Border, object>(card, b.Key)] = b.Value;
                string wrong = mine.Values.FirstOrDefault() ?? t.Problem();
                sum.Text = wrong ?? t.Describe();
                sum.SetResourceReference(TextBlock.ForegroundProperty, wrong == null ? "Text" : "Bad");
                next.Text = wrong != null ? "" : Preview(t);
                next.Visibility = next.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            };

            var top = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            Button del = UI.Button("", "Ghost", () => { triggers.Remove(t); ShowTriggers(); }, "iTrash");
            del.ToolTip = L.T("Remove this trigger"); del.Margin = new Thickness(8, 0, -8, 0); del.VerticalAlignment = VerticalAlignment.Top;
            var on = new CheckBox { Style = UI.Res<Style>("Switch"), IsChecked = t.Enabled, ToolTip = L.T("Turn this trigger on or off"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) };
            on.Click += (s, e) => { t.Enabled = on.IsChecked == true; changed(); };
            DockPanel.SetDock(del, Dock.Right); DockPanel.SetDock(on, Dock.Right);
            top.Children.Add(del); top.Children.Add(on);
            p.Children.Add(top);
            if (t.Kind == TriggerKind.Other)
            {
                top.Children.Add(UI.Text(t.Describe()));
                p.Children.Add(Note(L.T("Clockwork keeps this trigger as it is. Use \"Edit as XML\" for its details.")));
                return card;
            }

            // ---- what kind, and the time
            var w = new WrapPanel();
            top.Children.Add(w);
            ComboBox kind = Choice.Box(t.Kind.ToString(), v => v, v =>
            {
                t.Kind = (TriggerKind)Enum.Parse(typeof(TriggerKind), v);
                if (t.HasUser && t.User == "") t.User = Who.MyId;
                if (t.Kind == TriggerKind.Event && t.Source == "" && t.Query == "" && t.EventIds == "") EventPreset.All[0].Apply(t);
                ShowTriggers();
            }, L.T("Once"), "Once", L.T("Daily"), "Daily", L.T("Weekly"), "Weekly", L.T("Monthly, by date"), "Monthly", L.T("Monthly, by weekday"), "MonthlyDow", L.T("At sign-in"), "Logon", L.T("When Windows starts"), "Startup",
                L.T("Lock, unlock, connect"), "Session", L.T("When the PC is idle"), "Idle", L.T("After another task"), "AfterTask", L.T("On a Windows event"), "Event", L.T("When created or changed"), "Created");
            kind.MaxDropDownHeight = 440; kind.Margin = new Thickness(0, 0, 8, 0);
            w.Children.Add(kind);
            if (t.Timed)
            {
                DateBox date = Date(t.Start, v => { t.Start = v + t.Start.TimeOfDay; changed(); });
                date.ToolTip = t.Kind == TriggerKind.Once ? L.T("The day it runs") : L.T("The first day");
                w.Children.Add(date);
                w.Children.Add(Clock(t.Start.TimeOfDay, mine, changed, v => t.Start = t.Start.Date + v));
            }

            // ---- details of each kind
            if (t.Kind == TriggerKind.Daily || t.Kind == TriggerKind.Weekly)
            {
                var n = new TextBox { Text = t.Interval.ToString(), Width = 64 };
                n.TextChanged += (s, e) => { int v; mine.Remove(n); if (int.TryParse(n.Text.Trim(), out v) && v > 0) t.Interval = v; else mine[n] = t.Kind == TriggerKind.Daily ? L.T("Enter a whole number of days.") : L.T("Enter a whole number of weeks."); changed(); };
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
                TextBlock a = UI.Text(L.T("Every")), b = UI.Text(t.Kind == TriggerKind.Daily ? L.T("day(s)") : L.T("week(s) on"));
                a.Margin = new Thickness(0, 0, 8, 0); b.Margin = new Thickness(8, 0, 0, 0);
                line.Children.Add(a); line.Children.Add(n); line.Children.Add(b);
                p.Children.Add(line);
            }
            if (t.Kind == TriggerKind.Monthly)
            {
                var md = t.MonthDays.Select(d => d.ToString()).ToList();
                if (t.LastDay) md.Add(L.T("last"));
                var box = new TextBox { Text = string.Join(", ", md.ToArray()), Width = 190 };
                box.TextChanged += (s, e) =>
                {
                    string[] parts = Regex.Split(box.Text.Trim().ToLower(L.Culture), "[ ,;]+").Where(x => x != "").ToArray();
                    int n;
                    mine.Remove(box);
                    if (parts.All(x => LastWord(x) || (int.TryParse(x, out n) && n >= 1 && n <= 31)))
                    {
                        t.LastDay = parts.Any(LastWord);
                        t.MonthDays = new SortedSet<int>(parts.Where(x => !LastWord(x)).Select(int.Parse));
                    }
                    else mine[box] = L.T("Use days from 1 to 31, or \"last\".");
                    changed();
                };
                p.Children.Add(Row(L.T("Days of the month"), L.T("For example 1, 15, last"), box));
            }
            if (t.Kind == TriggerKind.MonthlyDow)
                p.Children.Add(Chips(Enumerable.Range(1, 5), x => TriggerModel.WeekName(x), t.Weeks, changed));
            if (t.Kind == TriggerKind.Weekly || t.Kind == TriggerKind.MonthlyDow) p.Children.Add(Chips(Fmt.Week(), x => Fmt.DayName(x), t.Days, changed));
            if (t.Kind == TriggerKind.Monthly || t.Kind == TriggerKind.MonthlyDow) p.Children.Add(Chips(Enumerable.Range(1, 12), x => Fmt.MonthName(x), t.Months, changed));

            if (t.Kind == TriggerKind.Session)
                p.Children.Add(Row(L.T("What happens"), null, Choice.Box(t.State, v => v, v => { t.State = v; changed(); }, L.T("PC is unlocked"), "SessionUnlock", L.T("PC is locked"), "SessionLock",
                    L.T("Remote desktop connects"), "RemoteConnect", L.T("Remote desktop disconnects"), "RemoteDisconnect", L.T("Switched to this screen"), "ConsoleConnect", L.T("Switched away from this screen"), "ConsoleDisconnect")));
            if (t.HasUser)
                p.Children.Add(Row(L.T("Who"), null, Choice.Box(t.User != "" && Who.IsMe(t.User) ? Who.MyId : t.User, Who.Short, v => { t.User = v; changed(); }, L.T("Me"), Who.MyId, L.T("Anyone"), "")));
            if (t.Kind == TriggerKind.AfterTask)
            {
                ComboBox after = Choice.Free(t.AfterPath, tasks.Where(x => x != oldPath), v => { v = v.Trim(); t.AfterPath = v == "" || v.StartsWith("\\") ? v : "\\" + v; changed(); });
                after.MinWidth = 340;
                p.Children.Add(Row(L.T("Task"), null, after));
                p.Children.Add(Row(L.T("Run when it"), null, Choice.Box(t.AfterResult, v => v, v => { t.AfterResult = v; changed(); }, L.T("succeeds"), "ok", L.T("fails (exit code isn't 0)"), "bad", L.T("finishes, either way"), "any")));
                p.Children.Add(Note(L.T("This relies on Windows' task history, which Clockwork turns on when you save.")));
            }
            if (t.Kind == TriggerKind.Event) EventRows(t, p, mine, changed);
            if (t.Kind == TriggerKind.Idle) p.Children.Add(Note(L.T("How long the PC must be idle is under Conditions.")));

            // ---- repeating
            if (t.Kind != TriggerKind.Idle)
            {
                ComboBox span = Length(t.RepeatFor, mine, v => { if (v != null) t.RepeatFor = v; changed(); }, L.T("without end"), "PT5M", "PT1H", "PT8H", "PT12H", "P1D");
                span.MinWidth = 150;
                TextBlock x = UI.Text(L.T("for")); x.Margin = new Thickness(8, 0, 8, 0);
                Action show = () => { x.Visibility = span.Visibility = t.Repeat == "" ? Visibility.Collapsed : Visibility.Visible; };
                ComboBox rep = Length(t.Repeat, mine, v => { if (v != null) t.Repeat = v; show(); changed(); }, L.T("Don't repeat"), "PT1M", "PT5M", "PT15M", "PT30M", "PT1H", "PT12H");
                rep.MinWidth = 150;
                show();
                var both = new StackPanel { Orientation = Orientation.Horizontal };
                both.Children.Add(rep); both.Children.Add(x); both.Children.Add(span);
                p.Children.Add(Row(L.T("Repeat every"), L.T("Type any interval from 1 minute to 31 days, like 90s or 1h 30m."), both));
            }

            // ---- more
            var more = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            bool any = t.RandomDelay != "" || t.Delay != "" || t.Limit != "" || t.From != null || t.Until != null || t.Utc || t.StopAtEnd;
            if (any) open.Add(t);
            more.Visibility = open.Contains(t) ? Visibility.Visible : Visibility.Collapsed;
            Button toggle = UI.Button(L.T("More options"), "Ghost", () => { }, more.Visibility == Visibility.Visible ? "iUp" : "iDown");
            toggle.HorizontalAlignment = HorizontalAlignment.Left; toggle.Margin = new Thickness(-8, 0, 0, 0);
            toggle.Click += (s, e) =>
            {
                bool now = !open.Contains(t);
                if (now) open.Add(t); else open.Remove(t);
                more.Visibility = now ? Visibility.Visible : Visibility.Collapsed;
                ((System.Windows.Shapes.Path)((StackPanel)toggle.Content).Children[0]).Data = UI.Res<Geometry>(now ? "iUp" : "iDown");
            };
            p.Children.Add(toggle); p.Children.Add(more);
            if (t.HasDelay) more.Children.Add(Row(L.T("Wait first"), null, Length(t.Delay, mine, v => { if (v != null) t.Delay = v; changed(); }, L.T("No"), "PT5S", "PT30S", "PT1M", "PT5M", "PT15M")));
            if (t.Timed) more.Children.Add(Row(L.T("Random delay up to"), L.T("Spreads the load when several PCs run the same task."), Length(t.RandomDelay, mine, v => { if (v != null) t.RandomDelay = v; changed(); }, L.T("No"), "PT30S", "PT5M", "PT30M", "PT1H")));
            more.Children.Add(Row(L.T("Stop runs from this trigger after"), L.T("On top of the task's own time limit."), Length(t.Limit, mine, v => { if (v != null) t.Limit = v; changed(); }, L.T("No limit"), "PT30S", "PT5M", "PT30M", "PT1H", "PT4H", "P1D")));
            if (t.Kind != TriggerKind.Idle) more.Children.Add(Switch(L.T("Stop it when repeating ends"), L.T("If a copy is still running at that point."), t.StopAtEnd, v => { t.StopAtEnd = v; changed(); }));
            if (!t.Timed) more.Children.Add(Moment(L.T("Not before"), L.T("The trigger does nothing until then."), t.From, DateTime.Today.AddDays(1), mine, changed, v => t.From = v));
            more.Children.Add(Moment(L.T("Expires"), L.T("The trigger does nothing after that."), t.Until, DateTime.Today.AddMonths(1), mine, changed, v => t.Until = v));
            more.Children.Add(Switch(L.T("Same moment in every time zone"), L.T("Doesn't shift when the PC travels or the clocks change."), t.Utc, v => { t.Utc = v; changed(); }));

            sum.Margin = new Thickness(0, 6, 0, 2); next.Margin = new Thickness(0, 0, 0, 6);
            p.Children.Add(sum); p.Children.Add(next);
            changed();
            return card;
        }

        static bool LastWord(string s) { return s == "last" || s == L.T("last").ToLower(L.Culture); }

        static string Preview(TriggerModel t)
        {
            var l = t.Next(DateTime.Now).Take(4).ToList();
            if (!t.Timed) return "";
            if (l.Count == 0) return t.Enabled ? L.T("It won't run again.") : "";
            string s = "";
            for (int i = 0; i < l.Count; i++) s += i == 0 ? Fmt.When(l[i]) : l[i].Date == l[i - 1].Date ? ", " + Fmt.Time(l[i]) : "  ·  " + Fmt.When(l[i]);
            TimeSpan? every = Fmt.Span(t.Repeat), span = Fmt.Span(t.RepeatFor);
            if (every != null && every.Value.TotalMinutes < 5)
            {
                double day = Math.Min(86400, span == null ? 86400 : span.Value.TotalSeconds) / every.Value.TotalSeconds;
                s += "  ·  " + L.T("about {0} runs a day", ((int)Math.Round(day)).ToString("N0", L.Culture));
            }
            return L.T("Next: {0}", s);
        }

        void EventRows(TriggerModel t, StackPanel p, Dictionary<object, string> mine, Action changed)
        {
            EventPreset now = EventPreset.All.FirstOrDefault(x => x.Matches(t));
            var pairs = new List<string>();
            foreach (EventPreset x in EventPreset.All) { pairs.Add(L.T(x.Name)); pairs.Add(x.Name); }
            pairs.AddRange(new[] { L.T("Choose log and event ID"), "ids", L.T("Custom query"), "query" });
            string mode = t.Query != "" ? "query" : now != null && !open.Contains(t) ? now.Name : "ids";
            p.Children.Add(Row(L.T("Event"), null, Choice.Box(mode, v => v, v =>
            {
                EventPreset x = EventPreset.All.FirstOrDefault(y => y.Name == v);
                if (x != null) { x.Apply(t); open.Remove(t); }
                else if (v == "query") t.Query = System.Xml.Linq.XElement.Parse(t.Subscription).ToString();
                else { t.Query = ""; open.Add(t); }
                ShowTriggers();
            }, pairs.ToArray())));
            if (mode == "ids")
            {
                ComboBox log = Choice.Free(t.Log, Logs, v => { t.Log = v.Trim(); changed(); });
                var src = new TextBox { Text = t.Source, Tag = L.T("Any source") };
                var ids = new TextBox { Text = t.EventIds, Tag = L.T("Any event. For several: 1000, 1002") };
                src.TextChanged += (s, e) => { t.Source = src.Text.Trim(); changed(); };
                ids.TextChanged += (s, e) => { t.EventIds = ids.Text.Trim(); changed(); };
                p.Children.Add(Field(L.T("Log"), log)); p.Children.Add(Field(L.T("Source"), src)); p.Children.Add(Field(L.T("Event ID"), ids));
            }
            if (mode == "query")
            {
                var q = new TextBox { Text = t.Query, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12, Padding = new Thickness(8, 6, 8, 6), MinHeight = 90, VerticalContentAlignment = VerticalAlignment.Top };
                q.TextChanged += (s, e) =>
                {
                    t.Query = q.Text.Trim();
                    mine.Remove(q);
                    try { if (System.Xml.Linq.XElement.Parse(t.Query).Name != "QueryList") mine[q] = L.T("The query has to be a <QueryList>."); } catch (System.Xml.XmlException x) { mine[q] = L.T("The query isn't valid XML: {0}", x.Message); }
                    changed();
                };
                p.Children.Add(q);
                p.Children.Add(Note(L.T("The same query Event Viewer shows on the XML tab of \"Filter Current Log\".")));
            }
        }

        static List<string> logs;
        static string logsOf;
        static List<string> Logs
        {
            get
            {
                if (logs == null || logsOf != Engine.Server) { logs = Engine.Logs(); logsOf = Engine.Server; }
                return logs;
            }
        }

        static DateBox Date(DateTime d, Action<DateTime> changed)
        {
            var b = new DateBox { Date = d, Margin = new Thickness(0, 0, 8, 0) };
            b.Changed += () => changed(b.Date);
            return b;
        }

        static TextBox Clock(TimeSpan value, Dictionary<object, string> errors, Action changed, Action<TimeSpan> set)
        {
            var c = new TextBox { Text = Fmt.Time(DateTime.Today + value), Width = 104, ToolTip = L.T("Time. Add seconds if you like: 18:30:15") };
            c.TextChanged += (s, e) =>
            {
                TimeSpan v;
                errors.Remove(c);
                if (Fmt.TryTime(c.Text, out v)) set(v); else errors[c] = L.T("Enter a time, for example {0}.", Fmt.Time(DateTime.Today.AddSeconds(66615)));
                changed();
            };
            c.LostFocus += (s, e) => { TimeSpan v; if (Fmt.TryTime(c.Text, out v)) c.Text = Fmt.Time(DateTime.Today + v); };
            return c;
        }

        /// <summary>A switch that reveals a date and a time.</summary>
        static DockPanel Moment(string label, string hint, DateTime? value, DateTime first, Dictionary<object, string> errors, Action changed, Action<DateTime?> set)
        {
            DateTime v = value ?? first;
            var pick = new StackPanel { Orientation = Orientation.Horizontal, Visibility = value == null ? Visibility.Collapsed : Visibility.Visible, Margin = new Thickness(0, 0, 12, 0) };
            DateBox date = Date(v, d => { v = d + v.TimeOfDay; set(v); changed(); });
            TextBox clock = Clock(v.TimeOfDay, errors, changed, t => { v = v.Date + t; set(v); });
            pick.Children.Add(date); pick.Children.Add(clock);
            var on = new CheckBox { Style = UI.Res<Style>("Switch"), IsChecked = value != null };
            on.Click += (s, e) =>
            {
                bool x = on.IsChecked == true;
                pick.Visibility = x ? Visibility.Visible : Visibility.Collapsed;
                errors.Remove(clock);
                set(x ? v : (DateTime?)null);
                changed();
            };
            var both = new StackPanel { Orientation = Orientation.Horizontal };
            both.Children.Add(pick); both.Children.Add(on);
            return Row(label, hint, both);
        }

        static WrapPanel Chips<T>(IEnumerable<T> all, Func<T, string> text, ISet<T> set, Action changed)
        {
            var w = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (T x in all)
            {
                T v = x;
                var c = new ToggleButton { Style = UI.Res<Style>("Chip"), Content = text(x), IsChecked = set.Contains(x) };
                c.Click += (s, e) => { if (c.IsChecked == true) set.Add(v); else set.Remove(v); changed(); };
                w.Children.Add(c);
            }
            return w;
        }

        // ---- saving

        string Problem()
        {
            string n = name.Text.Trim();
            if (n == "") return L.T("Give the task a name.");
            if (n.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0) return L.T("The name can't contain \\ / : * ? \" < > |");
            if (folder.Text.IndexOfAny("/:*?\"<>|".ToCharArray()) >= 0) return L.T("The folder can't contain / : * ? \" < > |");
            if (actions.Count == 0) return L.T("Add something to run.");
            if (actions.Count > 32) return L.T("Windows allows at most 32 steps.");
            if (actions.Any(a => a.IsProgram && a.Command.Trim() == "")) return L.T("Choose a program to run.");
            string t = badTrigger.Values.FirstOrDefault() ?? triggers.Select(x => x.Problem()).FirstOrDefault(x => x != null) ?? bad.Values.FirstOrDefault();
            if (t != null) return t;
            if (triggers.Count > TriggerModel.MaxPerTask) return L.T("Windows allows at most {0} triggers per task.", TriggerModel.MaxPerTask);
            if (doc.DeleteAfter != "" && !triggers.Any(x => x.Until != null)) return L.T("To delete the task after it expires, give a trigger an expiry date (under More options).");
            TimeSpan? every = Fmt.Span(doc.MaintainEvery), by = Fmt.Span(doc.MaintainBy);
            if (every != null && every.Value.TotalDays < 1) return L.T("Automatic maintenance runs at most once a day.");
            if (every != null && !doc.AllowManual) return L.T("Automatic maintenance only takes tasks that can be started by hand. Turn that on under Rules.");
            if (every != null && by != null && by.Value <= every.Value) return "\"Run it anyway after\" has to be longer than the maintenance interval.";
            if (other)
            {
                string sid;
                int kind = Who.Lookup(otherName.Text.Trim(), out sid);
                if (otherName.Text.Trim() == "" || kind == 0) return L.T("Windows doesn't know an account called \"{0}\".", otherName.Text.Trim());
                if (kind == 2 && otherLogon == "Password") return L.T("Groups don't have a password. Choose \"While they're signed in\".");
                doc.SetOther(Engine.Server != null ? otherName.Text.Trim() : sid, kind == 2, otherLogon);
            }
            if (NeedsPassword && password.Password == "") return L.T("Enter the Windows password for this account.");
            return null;
        }

        /// <summary>The path and XML to register.</summary>
        public string Collect(out string path)
        {
            string f = "\\" + folder.Text.Trim().Trim('\\');
            path = (f == "\\" ? "" : f) + "\\" + name.Text.Trim();
            doc.Description = about.Text.Trim();
            foreach (ActionModel a in actions)
                // Explorer's "Copy as path" adds quotes, which Task Scheduler doesn't want around the program
                if (a.IsProgram && a.Command.Trim().StartsWith("\"") && a.Command.Trim().EndsWith("\"")) a.Command = a.Command.Trim().Trim('"');
            doc.WriteActions(actions);
            doc.WriteTriggers(triggers.Where(t => t.Problem() == null));
            return doc.Xml;
        }

        async void Save()
        {
            error.Text = Problem() ?? "";
            if (error.Text != "") return;
            string path, was = Collect(out path);
            if (oldPath != path) doc.RemoveUri();
            string xml = doc.Xml, user = Who.IsMe(doc.UserId) ? Who.MyName : Who.Name(doc.UserId), pw = NeedsPassword ? password.Password : null;
            bool same = oldPath != null && oldPath.Equals(path, StringComparison.OrdinalIgnoreCase), log = triggers.Any(t => t.Kind == TriggerKind.AfterTask);
            string old = oldPath;
            save.IsEnabled = false;
            int hr = await Task.Run(() =>
            {
                int r = log && !Engine.HistoryOn() ? Engine.Change("history", new[] { "\\" }, null, null, null) : 0;
                if (r == 0) r = Engine.Change(same ? "save" : "create", new[] { path }, xml, user, pw);
                if (r == 0 && old != null && !same) r = Engine.Change("delete", new[] { old }, null, null, null);   // renamed or moved
                return r;
            });
            save.IsEnabled = true;
            if (hr == 0) { SavedPath = path; Close(); return; }
            error.Text = hr == Engine.Cancelled ? L.T("Not saved: this needs administrator permission.") : Engine.Explain(hr);
        }
    }

    /// <summary>The whole definition, for everything the form doesn't cover.</summary>
    public class XmlWindow : Window
    {
        public string SavedPath;

        public XmlWindow(string path, string xml)
        {
            Title = L.T("{0} as XML", path.Substring(path.LastIndexOf('\\') + 1));
            Icon = UI.AppIcon();
            Width = 820; Height = Math.Min(760, SystemParameters.WorkArea.Height - 40); MinWidth = 480; MinHeight = 320;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Theme.Attach(this);
            var box = new TextBox { Text = xml, AcceptsReturn = true, AcceptsTab = true, FontFamily = new FontFamily("Consolas"), FontSize = 13, Margin = new Thickness(20, 12, 20, 0),
                Padding = new Thickness(10, 8, 4, 8), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            TextBlock error = UI.Text("", 14, "Bad");
            var foot = new DockPanel { Margin = new Thickness(20, 14, 20, 18) };
            Button cancel = UI.Button(L.T("Cancel"), null, Close), save = null;
            save = UI.Button(L.T("Save"), "Primary", async () =>
            {
                TaskDoc d;
                try { d = new TaskDoc(box.Text); } catch (Exception e) { error.Text = e.Message; return; }
                if (d.LogonType == "Password") { error.Text = L.T("This task needs a password. Save it from the normal editor."); return; }
                string text = box.Text;
                save.IsEnabled = false;
                int hr = await Task.Run(() => Engine.Change("save", new[] { path }, text, null, null));
                save.IsEnabled = true;
                if (hr == 0) { SavedPath = path; Close(); }
                else error.Text = hr == Engine.Cancelled ? L.T("Not saved: this needs administrator permission.") : Engine.Explain(hr);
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

    /// <summary>Which PC to manage.</summary>
    public class ConnectWindow : Window
    {
        public ConnectWindow()
        {
            Title = "Clockwork"; Icon = UI.AppIcon(); Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Theme.Attach(this);
            var p = new StackPanel { Margin = new Thickness(24, 16, 24, 20) };
            p.Children.Add(UI.Text(L.T("Manage another PC"), 20, "Text", true));
            TextBlock t = UI.Text(L.T("Its firewall has to allow \"Remote Scheduled Tasks Management\", and the account has to be an administrator there."), 12, "Text2");
            t.Margin = new Thickness(0, 6, 0, 12);
            p.Children.Add(t);
            var pc = new TextBox { Tag = L.T("PC name or address"), Text = Engine.Server ?? "" };
            var user = new TextBox { Tag = L.T("User name. Empty: the account you're using now"), Margin = new Thickness(0, 8, 0, 0) };
            var pw = new PasswordBox { Margin = new Thickness(0, 8, 0, 0), ToolTip = L.T("Password. Forgotten when Clockwork closes") };
            TextBlock pwLabel = UI.Text(L.T("Password (forgotten when Clockwork closes)"), 12, "Text2");
            pwLabel.Margin = new Thickness(0, 10, 0, -2);
            pwLabel.Visibility = pw.Visibility = Visibility.Collapsed;
            user.TextChanged += (s, e) => pwLabel.Visibility = pw.Visibility = user.Text.Trim() == "" ? Visibility.Collapsed : Visibility.Visible;
            TextBlock error = UI.Text("", 14, "Bad");
            error.Margin = new Thickness(0, 10, 0, 10);
            p.Children.Add(pc); p.Children.Add(user); p.Children.Add(pwLabel); p.Children.Add(pw); p.Children.Add(error);
            var g = new UniformGrid { Rows = 1 };
            Button ok = null, local = null;
            Action<bool> go = async here =>
            {
                string s = here ? null : pc.Text, u = user.Text, w = pw.Password;
                if (!here && s.Trim() == "") { error.Text = L.T("Enter the PC's name."); return; }
                error.Text = here ? "" : L.T("Connecting…");
                ok.IsEnabled = local.IsEnabled = false;
                string wrong = await Task.Run(() =>
                {
                    try { Engine.Use(s, u, w); return null; }
                    catch (UnauthorizedAccessException) { return L.T("That PC refused this account."); }
                    catch (Exception e) { return e.HResult == unchecked((int)0x80070035) || e.HResult == unchecked((int)0x800706BA) ? L.T("Can't reach that PC. Check its name, that it's on, and its firewall.") : e.Message.Trim(); }
                });
                ok.IsEnabled = local.IsEnabled = true;
                if (wrong == null) DialogResult = true; else error.Text = wrong;
            };
            ok = UI.Button(L.T("Connect"), "Primary", () => go(false));
            local = UI.Button(L.T("Use this PC"), null, () => { if (Engine.Server == null) Close(); else go(true); });
            ok.IsDefault = true; ok.Margin = new Thickness(0, 0, 4, 0); local.Margin = new Thickness(4, 0, 0, 0); local.IsCancel = Engine.Server == null;
            g.Children.Add(ok); g.Children.Add(local);
            p.Children.Add(g);
            Content = new Border { Child = p };
            Loaded += (s, e) => pc.Focus();
        }
    }
}
