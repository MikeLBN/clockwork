// Clockwork - the main window: views and folders, the task list, details of the selected task.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

namespace Clockwork
{
    /// <summary>One line of the task list.</summary>
    public class TaskRow : INotifyPropertyChanged
    {
        public TaskInfo Info;
        public TaskDoc Doc;
        string key;
        public event PropertyChangedEventHandler PropertyChanged;

        public TaskRow(TaskInfo i) { Update(i); }

        /// <summary>True when something visible changed.</summary>
        public bool Update(TaskInfo i)
        {
            string k = i.State + "|" + i.Enabled + "|" + i.LastRun + "|" + i.NextRun + "|" + i.LastResult + "|" + DateTime.Today.Ticks;
            bool sameXml = Info != null && Info.Xml == i.Xml;
            if (sameXml && k == key) return false;
            if (!sameXml) try { Doc = new TaskDoc(i.Xml); } catch (Exception) { Doc = TaskDoc.New(); }
            Info = i;
            key = k;
            Schedule = Doc.Schedule;
            Search = (i.Path + " " + Doc.Description + " " + string.Join(" ", Doc.Actions.ToArray())).ToLowerInvariant();
            Notify();
            return true;
        }

        public void Notify() { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(null)); }

        public string Search;
        public string Path { get { return Info.Path; } }
        public string Name { get { return Info.Name; } }
        public string Folder { get { return Info.Folder == "\\" ? "Main folder" : Info.Folder.Trim('\\').Replace("\\", " › "); } }
        public string Sub { get { return Info.Folder == "\\" ? "" : Folder; } }
        public bool IsWindows { get { return Info.Folder == "\\Microsoft" || Info.Folder.StartsWith("\\Microsoft\\"); } }
        public string Schedule { get; private set; }
        public bool Enabled { get { return Info.Enabled; } }
        public bool IsRunning { get { return Info.State == 4; } }
        public bool Failed { get { return !IsRunning && Info.LastRun != null && Results.IsBad(Info.LastResult, Doc.Command); } }
        public string NextText { get { return !Enabled ? "Off" : Info.NextRun == null ? "" : Fmt.When(Info.NextRun); } }
        public string LastText { get { return Info.LastRun == null ? "" : Fmt.When(Info.LastRun); } }
        public string ResultText
        {
            get
            {
                if (IsRunning) return "Running now";
                if (Info.LastRun == null) return "Never run";
                return Failed ? Results.Describe(Info.LastResult) : "Succeeded";
            }
        }
        public string Kind { get { return IsRunning ? "running" : !Enabled ? "off" : Failed ? "bad" : Info.LastRun == null ? "off" : "ok"; } }
        public string StatusText
        {
            get
            {
                string s = IsRunning ? "Running now" : Info.LastRun == null ? "Never run" : ResultText + " · " + LastText;
                return Enabled ? s : "Turned off · " + s;
            }
        }
        public string NextLine
        {
            get
            {
                if (!Enabled || Info.NextRun == null) return "";
                // Windows only tells the next run; the ones after it are worked out here
                List<DateTime> l = TaskDoc.NextRuns(Doc.ReadTriggers(), Info.NextRun.Value, 3);
                l.Insert(0, Info.NextRun.Value);
                return "Next: " + string.Join("\n", l.Select((d, i) => (i > 0 ? "then " : "") + Fmt.When(d)).ToArray());
            }
        }
        public string Description { get { return Doc.Description; } }
        public List<string> Actions { get { return Doc.Actions; } }
        public List<string> Triggers
        {
            get
            {
                var l = Doc.ReadTriggers().Select(t => t.Describe()).ToList();
                if (l.Count == 0) l.Add("Only when started by hand");
                return l;
            }
        }
        public string RunsAs { get { return Doc.RunsAs; } }
        public List<string> Conditions { get { var l = Doc.Conditions; if (l.Count == 0) l.Add("None"); return l; } }
    }

    public class NavItem : INotifyPropertyChanged
    {
        public string Id, FolderPath;
        public string Text { get; set; }
        public Geometry Icon { get; set; }
        public bool IsHeader { get; set; }
        int count;
        public int Count { set { if (count == value) return; count = value; if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("CountText")); } }
        public string CountText { get { return count == 0 ? "" : count.ToString(); } }
        public Func<TaskRow, bool> Test;
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public class MainWindow : Window
    {
        readonly ObservableCollection<TaskRow> rows = new ObservableCollection<TaskRow>();
        readonly ObservableCollection<NavItem> views = new ObservableCollection<NavItem>();
        readonly ListCollectionView view;
        readonly Grid root;
        readonly ListBox nav, list;
        readonly TextBox search;
        readonly Border details, toast;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        readonly bool demo;
        string sort = "name", select;
        bool down = true, loading, again, loaded;
        TaskRow shown;

        T F<T>(string name) where T : class { return (T)root.FindName(name); }

        public MainWindow(Snapshot demoData, string selectPath)
        {
            demo = demoData != null;
            select = selectPath;
            Title = "Clockwork" + (Engine.IsAdmin && !demo ? " (administrator)" : "");
            Icon = UI.AppIcon();
            MinWidth = 820; MinHeight = 480;
            Width = Math.Min(1320, SystemParameters.WorkArea.Width - 40);
            Height = Math.Min(780, SystemParameters.WorkArea.Height - 40);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Theme.Attach(this);
            Content = root = (Grid)Theme.LoadXaml("main.xaml");
            // next to the details, a narrow list drops "Next run" (the details show it)
            var star = new GridLength(3, GridUnitType.Star);
            root.Resources["colNext"] = star;
            F<Border>("middle").SizeChanged += (s, e) =>
            {
                GridLength g = e.NewSize.Width < 620 ? new GridLength(0) : star;
                if (!g.Equals(root.Resources["colNext"])) root.Resources["colNext"] = g;
            };
            nav = F<ListBox>("nav"); list = F<ListBox>("list"); search = F<TextBox>("search");
            details = F<Border>("details"); toast = F<Border>("toast");

            view = (ListCollectionView)CollectionViewSource.GetDefaultView(rows);
            view.Filter = o => Shown((TaskRow)o);
            view.CustomSort = Comparer<object>.Create((a, b) => Compare((TaskRow)a, (TaskRow)b));
            list.ItemsSource = view;
            BuildViews(new List<string>());
            nav.ItemsSource = views;
            nav.SelectedIndex = 0;

            Wire();
            Heads();
            if (demo) { Merge(demoData); return; }
            F<Button>("bAdmin").Visibility = Engine.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
            Loaded += (s, e) => { Reload(true); if (Program.Version != "0.0.0") CheckUpdate(false); };
            Activated += (s, e) => { if (loaded) Reload(true); timer.Start(); };
            Deactivated += (s, e) => timer.Stop();         // nothing runs while you're elsewhere
            timer.Tick += (s, e) => Poll();
        }

        void Wire()
        {
            nav.SelectionChanged += (s, e) => { Refilter(); if (list.Items.Count > 0) list.ScrollIntoView(list.Items[0]); };
            nav.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => NewFolder("")));      // the + next to Folders
            nav.PreviewMouseRightButtonUp += (s, e) => FolderMenu(e);
            search.TextChanged += (s, e) => Refilter();
            list.SelectionChanged += (s, e) => ShowDetails();
            list.MouseDoubleClick += (s, e) => { if (RowAt(e.OriginalSource) != null && !(OverSwitch(e.OriginalSource))) Edit(); };
            list.PreviewMouseRightButtonDown += (s, e) =>
            {
                TaskRow r = RowAt(e.OriginalSource);
                if (r != null && !list.SelectedItems.Contains(r)) list.SelectedItem = r;
            };
            list.PreviewMouseRightButtonUp += (s, e) => { if (RowAt(e.OriginalSource) != null) { Open(Menu(), null); e.Handled = true; } };
            list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                TaskRow r = RowAt(e.OriginalSource);
                if (r != null) Do(r.Enabled ? "disable" : "enable", new[] { r });
            }));
            foreach (Button b in F<Grid>("heads").Children) b.Click += (s, e) => SortBy((string)((Button)s).Tag);

            F<Button>("bRefresh").Click += (s, e) => Reload(true);
            F<Button>("bNew").Click += (s, e) => New();
            F<Button>("bImport").Click += (s, e) => ImportDialog();
            F<TextBlock>("updateText").Text = "v" + Program.Version;
            F<Button>("bUpdate").Click += (s, e) => { if (update == null) CheckUpdate(true); else InstallUpdate(); };
            F<Button>("bPc").Click += (s, e) => PickPc();
            F<Button>("bAdmin").Click += (s, e) => { if (Program.RestartAsAdmin(shown == null ? null : shown.Path)) Close(); };
            F<Button>("bRun").Click += (s, e) => { if (shown != null) Do(shown.IsRunning ? "stop" : "run", Picked()); };
            F<Button>("bEdit").Click += (s, e) => Edit();
            F<Button>("bMore").Click += (s, e) => Open(Menu(), F<Button>("bMore"));
            F<Button>("bEmpty").Click += (s, e) => EmptyAction();
            F<Button>("bHistory").Click += (s, e) => Run(() => Engine.Change("history", new[] { "\\" }, null, null, null), "History is on. New runs will show up here.");
            F<Button>("mRun").Click += (s, e) => Do("run", Picked());
            F<Button>("mOn").Click += (s, e) => Do("enable", Picked());
            F<Button>("mOff").Click += (s, e) => Do("disable", Picked());
            F<Button>("mDelete").Click += (s, e) => Delete();
            F<Button>("mExport").Click += (s, e) => Export();
            toastTimer.Tick += (s, e) => { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; };
            toast.MouseLeftButtonUp += (s, e) => toast.Visibility = Visibility.Collapsed;

            AllowDrop = true;
            DragOver += (s, e) => { e.Effects = Xmls(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += (s, e) => { string[] f = Xmls(e); if (f.Length > 0) Dispatcher.BeginInvoke(new Action(() => Import(f))); };
            PreviewKeyDown += Keys;
        }

        static string[] Xmls(DragEventArgs e)
        {
            var f = e.Data.GetData(DataFormats.FileDrop) as string[];
            return f == null ? new string[0] : f.Where(x => x.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        void Keys(object s, KeyEventArgs e)
        {
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, inList = list.IsKeyboardFocusWithin;
            if (e.Key == Key.F5) Reload(true);
            else if (ctrl && e.Key == Key.F) { search.Focus(); search.SelectAll(); }
            else if (ctrl && e.Key == Key.N) New();
            else if (ctrl && e.Key == Key.R && shown != null) Do(shown.IsRunning ? "stop" : "run", Picked());
            else if (e.Key == Key.Escape && search.IsKeyboardFocused && search.Text != "") search.Clear();
            else if (e.Key == Key.Down && search.IsKeyboardFocused && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                list.ScrollIntoView(list.SelectedItem); list.UpdateLayout();
                var c = list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListBoxItem;
                if (c != null) c.Focus();
            }
            else if (inList && e.Key == Key.Delete) Delete();
            else if (inList && e.Key == Key.Enter) Edit();
            else if (inList && e.Key == Key.Space && Picked().Length > 0) Do(Picked()[0].Enabled ? "disable" : "enable", Picked());
            else return;
            e.Handled = true;
        }

        static TaskRow RowAt(object source)
        {
            var f = source as FrameworkElement;
            return f == null ? null : f.DataContext as TaskRow;
        }

        static bool OverSwitch(object source)
        {
            for (var d = source as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d)) if (d is CheckBox) return true;
            return false;
        }

        // ---- views

        void BuildViews(List<string> folders)
        {
            string was = nav.SelectedItem == null ? null : ((NavItem)nav.SelectedItem).Id;
            views.Clear();
            AddView("mine", "My tasks", "iUser", r => !r.IsWindows);
            AddView("running", "Running", "iPlay", r => r.IsRunning);
            AddView("failed", "Failed", "iAlert", r => !r.IsWindows && r.Failed && r.Enabled);
            AddView("off", "Turned off", "iOff", r => !r.IsWindows && !r.Enabled);
            AddView("windows", "Windows", "iWindows", r => r.IsWindows);
            AddView("all", "All tasks", "iAll", r => true);
            var own = folders.Where(f => f != "\\" && f != "\\Microsoft" && !f.StartsWith("\\Microsoft\\")).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();
            views.Add(new NavItem { IsHeader = true, Text = "Folders" });
            {
                foreach (string f in own)
                {
                    string p = f;
                    AddView("f:" + p, p.Trim('\\').Replace("\\", " › "), "iFolder", r => r.Info.Folder == p || r.Info.Folder.StartsWith(p + "\\"));
                    views[views.Count - 1].FolderPath = p;
                }
            }
            nav.SelectedItem = views.FirstOrDefault(v => v.Id == was) ?? views[0];
            foreach (NavItem v in views) if (v.Test != null) v.Count = rows.Count(v.Test);
        }

        void AddView(string id, string text, string icon, Func<TaskRow, bool> test)
        {
            views.Add(new NavItem { Id = id, Text = text, Icon = UI.Res<Geometry>(icon), Test = test });
        }

        public void SelectView(string id) { nav.SelectedItem = views.FirstOrDefault(v => v.Id == id); }
        public void SelectTask(string path) { list.SelectedItem = rows.FirstOrDefault(r => r.Path == path); if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem); }

        bool Shown(TaskRow r)
        {
            var v = nav.SelectedItem as NavItem;
            if (v == null || v.Test == null || !v.Test(r)) return false;
            return search.Text.Trim().ToLowerInvariant().Split(' ').All(w => r.Search.Contains(w));
        }

        int Compare(TaskRow a, TaskRow b)
        {
            int c = 0;
            if (sort == "schedule") c = StringComparer.CurrentCultureIgnoreCase.Compare(a.Schedule, b.Schedule);
            if (sort == "next") c = Date(a.Enabled ? a.Info.NextRun : null, a.Enabled).CompareTo(Date(b.Enabled ? b.Info.NextRun : null, b.Enabled));
            if (sort == "last") c = (b.Info.LastRun ?? DateTime.MinValue).CompareTo(a.Info.LastRun ?? DateTime.MinValue);
            if (!down) c = -c;
            if (c != 0) return c;
            c = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            if (c == 0) c = string.CompareOrdinal(a.Path, b.Path);
            return sort == "name" && !down ? -c : c;
        }
        static DateTime Date(DateTime? d, bool on) { return d ?? (on ? DateTime.MaxValue.AddDays(-1) : DateTime.MaxValue); }

        void SortBy(string key)
        {
            if (sort == key) down = !down; else { sort = key; down = true; }
            Heads();
            view.Refresh();
        }

        void Heads()
        {
            foreach (Button b in F<Grid>("heads").Children)
            {
                string k = (string)b.Tag, t = k == "name" ? "Name" : k == "schedule" ? "Schedule" : k == "next" ? "Next run" : "Last run";
                b.Content = t + (k == sort ? (down ? "  ↓" : "  ↑") : "");
            }
        }

        void Refilter()
        {
            view.Refresh();
            ShowEmpty();
            ShowDetails();
        }

        void ShowEmpty()
        {
            bool none = view.Count == 0;
            F<StackPanel>("empty").Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            if (!none) return;
            var v = nav.SelectedItem as NavItem;
            string id = v == null ? "" : v.Id;
            bool q = search.Text.Trim() != "";
            F<TextBlock>("emptyText").Text = !loaded && !demo ? "Loading tasks…" : q ? "Nothing here matches \"" + search.Text.Trim() + "\""
                : id == "running" ? "Nothing is running right now" : id == "failed" ? "No failed tasks" : id == "off" ? "No tasks are turned off" : "No tasks here yet";
            Button b = F<Button>("bEmpty");
            b.Content = q ? "Search all tasks" : "New task";
            b.Visibility = (loaded || demo) && (q ? id != "all" : id == "mine" || id.StartsWith("f:")) ? Visibility.Visible : Visibility.Collapsed;
        }

        void EmptyAction() { if (search.Text.Trim() != "") SelectView("all"); else New(); }

        // ---- loading

        string running = "";
        bool polling;

        /// <summary>Looks again only at tasks that started, ended or came due.</summary>
        async void Poll()
        {
            if (loading || polling) return;
            DateTime t = DateTime.Now;
            var due = new HashSet<string>(rows.Where(r => r.Enabled && r.Info.NextRun != null && r.Info.NextRun < t).Select(r => r.Path));
            string was = running, now = was;
            var fresh = new List<TaskInfo>();
            polling = true;
            try
            {
                await Task.Run(() =>
                {
                    now = Engine.Running();
                    if (now != was) { var a = new HashSet<string>(was.Split('|')); a.SymmetricExceptWith(now.Split('|')); due.UnionWith(a.Where(x => x != "")); }
                    foreach (string p in due) try { fresh.Add(Engine.Get(p)); } catch (Exception) { }
                });
            }
            catch (Exception) { return; }
            finally { polling = false; }
            running = now;
            if (loading || fresh.Count == 0) return;
            bool changed = false, detail = false;
            foreach (TaskInfo i in fresh)
            {
                TaskRow r = rows.FirstOrDefault(x => x.Path == i.Path);
                if (r != null && r.Update(i)) { changed = true; detail |= r == shown; }
            }
            if (changed) Changed(detail);
        }

        async void Reload(bool full)
        {
            if (demo) return;
            if (loading) { again |= full; return; }
            loading = true;
            try
            {
                do
                {
                    full |= again; again = false;
                    Dictionary<string, string> known = null;
                    if (!full)
                    {
                        known = new Dictionary<string, string>();
                        foreach (TaskRow r in rows) known[r.Path] = r.Info.Xml;
                    }
                    Snapshot s = await Task.Run(() => Engine.Load(known));
                    loaded = true;
                    Merge(s);
                } while (again);
            }
            catch (Exception e) { Toast("Can't reach Task Scheduler: " + e.Message); }
            finally { loading = false; }
        }

        void Merge(Snapshot s)
        {
            bool changed = false, detail = false;
            var now = new Dictionary<string, TaskInfo>();
            foreach (TaskInfo i in s.Tasks) now[i.Path] = i;
            for (int n = rows.Count - 1; n >= 0; n--)
            {
                TaskInfo i;
                if (!now.TryGetValue(rows[n].Path, out i)) { rows.RemoveAt(n); changed = true; continue; }
                now.Remove(i.Path);
                if (rows[n].Update(i)) { changed = true; detail |= rows[n] == shown; }
            }
            foreach (TaskInfo i in now.Values) { rows.Add(new TaskRow(i)); changed = true; }

            var own = s.Folders.Where(f => f != "\\" && f != "\\Microsoft" && !f.StartsWith("\\Microsoft\\")).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);
            if (!own.SequenceEqual(views.Where(v => v.FolderPath != null).Select(v => v.FolderPath))) BuildViews(s.Folders);
            if (changed) Changed(false); else ShowEmpty();
            if (newView != null) { search.Clear(); if (views.Any(v => v.Id == newView)) SelectView(newView); newView = null; }
            if (select != null)
            {
                TaskRow r = rows.FirstOrDefault(x => x.Path.Equals(select, StringComparison.OrdinalIgnoreCase));
                select = null;
                if (r != null) { if (!Shown(r)) { search.Clear(); SelectView(r.IsWindows ? "windows" : "mine"); } SelectTask(r.Path); }
            }
            if (detail) { shown = null; ShowDetails(); }
        }

        void Changed(bool detail)
        {
            foreach (NavItem v in views) if (v.Test != null) v.Count = rows.Count(v.Test);
            view.Refresh();
            ShowEmpty();
            if (detail) { shown = null; ShowDetails(); }
        }

        // ---- details

        TaskRow[] Picked() { return list.SelectedItems.Cast<TaskRow>().ToArray(); }

        void ShowDetails()
        {
            TaskRow[] p = Picked();
            details.Visibility = p.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            F<ScrollViewer>("one").Visibility = p.Length == 1 ? Visibility.Visible : Visibility.Collapsed;
            F<StackPanel>("many").Visibility = p.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("manyText").Text = p.Length + " tasks selected";
            TaskRow r = p.Length == 1 ? p[0] : null;
            if (r == shown) return;
            bool other = shown == null || r == null || shown.Path != r.Path;
            shown = r;
            if (r == null) return;
            details.DataContext = r;
            F<TextBlock>("runText").Text = r.IsRunning ? "Stop" : "Run now";
            F<Path>("runIcon").Data = UI.Res<Geometry>(r.IsRunning ? "iStop" : "iPlay");
            F<Button>("bRun").IsEnabled = r.Enabled || r.IsRunning;
            if (other) { F<ScrollViewer>("one").ScrollToTop(); F<ItemsControl>("history").ItemsSource = null; }
            if (!demo) LoadHistory(r);
        }

        async void LoadHistory(TaskRow r)
        {
            string path = r.Path;
            History h = await Task.Run(() => Engine.ReadHistory(path));
            if (shown != null && shown.Path == path) ShowHistory(h);
        }

        public void ShowHistory(History h)
        {
            F<ItemsControl>("history").ItemsSource = h.Runs;
            TextBlock n = F<TextBlock>("histNote");
            n.Text = h.Error ?? (!h.On ? "Windows isn't recording task history." : h.Runs.Count == 0 ? "No runs recorded yet." : "");
            n.Visibility = n.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            F<Button>("bHistory").Visibility = h.On || h.Error != null ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---- updates

        Release update;
        bool updating;

        async void CheckUpdate(bool asked)
        {
            if (updating) return;
            updating = true;
            if (asked) Toast("Checking for updates…");
            try
            {
                Release r = await Task.Run(() => Updater.Latest());
                if (r.Version > Updater.Current) { ShowUpdate(r); if (asked) InstallUpdate(); }
                else if (asked) Toast("You have the newest version.");
            }
            catch (Exception e) { if (asked) Toast("Couldn't check for updates: " + e.Message); }   // offline at start: say nothing
            finally { updating = false; }
        }

        public void ShowUpdate(Release r)
        {
            update = r;
            Button b = F<Button>("bUpdate");
            b.Style = UI.Res<Style>("Primary");
            b.ToolTip = "You have v" + Program.Version;
            F<TextBlock>("updateText").Text = "Update to v" + r.Version;
        }

        async void InstallUpdate()
        {
            Release r = update;
            string notes = r.Notes.Length > 600 ? r.Notes.Substring(0, 600).TrimEnd() + "…" : r.Notes;
            if (!Dialogs.Ask(this, "Update to v" + r.Version + "?", (notes == "" ? "" : notes + "\n\n") + "Clockwork closes and opens again. Your tasks aren't affected.", "Update", false)) return;
            Button b = F<Button>("bUpdate");
            b.IsEnabled = false;
            F<TextBlock>("updateText").Text = "Updating…";
            try
            {
                if (await Task.Run(() => Updater.InstallHere(r)))
                {
                    string sel = shown == null || Engine.Server != null ? "" : " --select \"" + shown.Path + "\"";
                    Process.Start(new ProcessStartInfo(Updater.ExePath, "--updated" + sel) { UseShellExecute = false }).Dispose();
                    Application.Current.Shutdown();
                    return;
                }
                Toast("Canceled: this folder needs administrator permission.");
            }
            catch (Exception e) { Dialogs.Tell(this, "The update didn't work", e.Message + " You still have v" + Program.Version + "."); }
            b.IsEnabled = true;
            ShowUpdate(r);
        }

        // ---- menus

        void Open(ContextMenu m, UIElement at)
        {
            if (m == null) return;
            if (at != null) { m.PlacementTarget = at; m.Placement = PlacementMode.Bottom; } else m.Placement = PlacementMode.MousePoint;
            m.IsOpen = true;
        }

        public ContextMenu Menu()
        {
            TaskRow[] p = Picked();
            if (p.Length == 0) return null;
            var m = new ContextMenu();
            bool one = p.Length == 1;
            m.Items.Add(UI.Item("Run now", "iPlay", "Ctrl+R", p.Any(r => r.Enabled && !r.IsRunning), () => Do("run", p.Where(r => r.Enabled && !r.IsRunning).ToArray())));
            if (p.Any(r => r.IsRunning)) m.Items.Add(UI.Item("Stop", "iStop", "", true, () => Do("stop", p.Where(r => r.IsRunning).ToArray())));
            bool on = p[0].Enabled;
            m.Items.Add(UI.Item(on ? "Turn off" : "Turn on", "iOff", "Space", true, () => Do(on ? "disable" : "enable", p)));
            m.Items.Add(new Separator());
            m.Items.Add(UI.Item("Edit", "iEdit", "Enter", one, Edit));
            m.Items.Add(UI.Item("Edit as XML", "iCode", "", one, () => EditXml(p[0])));
            m.Items.Add(UI.Item("Duplicate", "iCopy", "", one, () => Duplicate(p[0])));
            m.Items.Add(UI.Item("Export", "iExport", "", true, Export));
            if (one)
            {
                string cmd = p[0].Doc.Command, line = string.Join("\r\n", p[0].Actions.ToArray());
                m.Items.Add(new Separator());
                m.Items.Add(UI.Item("Copy command", "iTerminal", "", cmd != "", () => { try { Clipboard.SetText(line); Toast("Command copied"); } catch (Exception) { Toast("The clipboard is busy. Try again."); } }));
                string file = Engine.Server != null ? "" : Environment.ExpandEnvironmentVariables(cmd.Trim('"', ' '));
                m.Items.Add(UI.Item("Open file location", "iFolder", "", System.IO.Path.IsPathRooted(SafePath(file)) && File.Exists(file),
                    () => Process.Start("explorer.exe", "/select,\"" + file + "\"")));
            }
            m.Items.Add(new Separator());
            m.Items.Add(UI.Item("Delete", "iTrash", "Del", true, Delete));
            return m;
        }

        static string SafePath(string s) { return s.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0 ? "" : s; }

        void FolderMenu(MouseButtonEventArgs e)
        {
            var f = e.OriginalSource as FrameworkElement;
            var v = f == null ? null : f.DataContext as NavItem;
            if (v == null || v.FolderPath == null) return;
            bool empty = !rows.Any(v.Test) && !views.Any(o => o.FolderPath != null && o.FolderPath.StartsWith(v.FolderPath + "\\"));
            var m = new ContextMenu();
            m.Items.Add(UI.Item("New task in this folder", "iPlus", "", true, () => New(v.FolderPath)));
            m.Items.Add(UI.Item("New folder inside", "iFolder", "", true, () => NewFolder(v.FolderPath)));
            m.Items.Add(UI.Item("Delete empty folder", "iTrash", "", empty, () => Run(() => Engine.Change("rmdir", new[] { v.FolderPath }, null, null, null), "Folder deleted")));
            Open(m, null);
        }

        async void NewFolder(string parent)
        {
            string name = Dialogs.Prompt(this, parent == "" ? "New folder" : "New folder in " + parent.Trim('\\').Replace("\\", " › "), "Folder name", "Create", n => FolderProblem(parent, n));
            if (name == null) return;
            string path = parent + "\\" + name;
            int hr = await Task.Run(() => Engine.Change("mkdir", new[] { path }, null, null, null));
            if (hr == Engine.Cancelled) Toast("Canceled: this needs administrator permission.");
            else if (hr != 0) Dialogs.Tell(this, "Couldn't create the folder", Engine.Explain(hr));
            else { newView = "f:" + path; Reload(true); }
        }

        string newView;

        public string FolderProblem(string parent, string name)
        {
            if (name == "") return "Give the folder a name.";
            if (name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0) return "The name can't contain \\ / : * ? \" < > |";
            if (views.Any(v => v.FolderPath != null && v.FolderPath.Equals(parent + "\\" + name, StringComparison.OrdinalIgnoreCase)) || (parent == "" && name.Equals("Microsoft", StringComparison.OrdinalIgnoreCase))) return "This folder already exists.";
            return null;
        }

        // ---- actions

        public void Toast(string s)
        {
            F<TextBlock>("toastText").Text = s;
            toast.Visibility = Visibility.Visible;
            toastTimer.Stop(); toastTimer.Start();
        }

        async void Run(Func<int> work, string done)
        {
            int hr = await Task.Run(work);
            if (hr == Engine.Cancelled) Toast("Canceled: this needs administrator permission.");
            else if (hr != 0) Dialogs.Tell(this, "That didn't work", Engine.Explain(hr));
            else if (done != null) Toast(done);
            foreach (TaskRow r in rows) r.Notify();        // puts a switch back if nothing changed
            Reload(true);
            if (shown != null) LoadHistory(shown);
        }

        void Do(string op, TaskRow[] p)
        {
            if (p.Length == 0 || demo) return;
            string[] paths = p.Select(r => r.Path).ToArray();
            string what = p.Length == 1 ? p[0].Name : p.Length + " tasks";
            string done = op == "run" ? "Started " + what : op == "stop" ? "Stopped " + what : op == "enable" ? "Turned on " + what
                : op == "disable" ? "Turned off " + what : "Deleted " + what;
            Run(() => Engine.Change(op, paths, null, null, null), done);
        }

        void Delete()
        {
            TaskRow[] p = Picked();
            if (p.Length == 0) return;
            string text = "This can't be undone. Export first if you might want it back.";
            if (p.Any(r => r.IsWindows)) text = "This is part of Windows, and removing it can break updates or maintenance. Turning it off is safer. " + text;
            if (Dialogs.Ask(this, p.Length == 1 ? "Delete \"" + p[0].Name + "\"?" : "Delete " + p.Length + " tasks?", text, "Delete", true)) Do("delete", p);
        }

        List<string> Folders()
        {
            var l = views.Where(v => v.FolderPath != null).Select(v => v.FolderPath).ToList();
            l.Insert(0, "\\");
            return l;
        }

        List<string> TaskPaths() { return rows.OrderBy(r => r.IsWindows).ThenBy(r => r.Path, StringComparer.CurrentCultureIgnoreCase).Select(r => r.Path).ToList(); }

        void PickPc()
        {
            var w = new ConnectWindow { Owner = this };
            if (w.ShowDialog() != true) return;
            F<TextBlock>("pcText").Text = Engine.Server ?? "This PC";
            F<Button>("bAdmin").Visibility = Engine.IsAdmin || Engine.Server != null ? Visibility.Collapsed : Visibility.Visible;
            rows.Clear(); running = ""; loaded = false; search.Clear(); SelectView("mine");
            ShowEmpty();
            Reload(true);
        }

        void New() { var v = nav.SelectedItem as NavItem; New(v == null ? null : v.FolderPath); }
        void New(string folder) { Edit(new EditorWindow(TaskDoc.New(), folder ?? "\\", "", null, Folders(), TaskPaths())); }

        void Edit()
        {
            if (shown == null) return;
            Edit(new EditorWindow(new TaskDoc(shown.Info.Xml), shown.Info.Folder, shown.Name, shown.Path, Folders(), TaskPaths()));
        }

        void Duplicate(TaskRow r)
        {
            var d = new TaskDoc(r.Info.Xml);
            d.RemoveUri();
            string name = r.Name + " copy";
            for (int n = 2; rows.Any(x => x.Info.Folder == r.Info.Folder && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); n++) name = r.Name + " copy " + n;
            Edit(new EditorWindow(d, r.Info.Folder, name, null, Folders(), TaskPaths()));
        }

        void Edit(Window w)
        {
            w.Owner = this;
            var e = w as EditorWindow;
            var x = w as XmlWindow;
            w.ShowDialog();
            string saved = e != null ? e.SavedPath : x.SavedPath;
            if (saved == null) return;
            select = saved;
            Toast("Saved " + saved.Substring(saved.LastIndexOf('\\') + 1));
            Reload(true);
        }

        void EditXml(TaskRow r) { Edit(new XmlWindow(r.Path, new TaskDoc(r.Info.Xml).Xml)); }

        void Export()
        {
            TaskRow[] p = Picked();
            if (p.Length == 0) return;
            try
            {
                if (p.Length == 1)
                {
                    var d = new SaveFileDialog { FileName = p[0].Name + ".xml", Filter = "Task (*.xml)|*.xml" };
                    if (d.ShowDialog(this) != true) return;
                    Write(d.FileName, p[0]);
                    Toast("Exported " + p[0].Name);
                    return;
                }
                var f = new SaveFileDialog { Title = "Choose a folder", FileName = "Tasks go in this folder", Filter = "Folder|*.none", OverwritePrompt = false };
                if (f.ShowDialog(this) != true) return;
                string dir = System.IO.Path.GetDirectoryName(f.FileName);
                foreach (TaskRow r in p)
                {
                    string file = System.IO.Path.Combine(dir, r.Name);
                    string to = file + ".xml";
                    for (int n = 2; File.Exists(to); n++) to = file + " (" + n + ").xml";
                    Write(to, r);
                }
                Toast("Exported " + p.Length + " tasks");
            }
            catch (Exception e) { Dialogs.Tell(this, "Couldn't export", e.Message); }
        }

        static void Write(string file, TaskRow r)
        {
            File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" + new TaskDoc(r.Info.Xml).Xml, System.Text.Encoding.Unicode);
        }

        void ImportDialog()
        {
            var d = new OpenFileDialog { Filter = "Task (*.xml)|*.xml", Multiselect = true };
            if (d.ShowDialog(this) == true) Import(d.FileNames);
        }

        /// <summary>Each file opens in the editor first, so nothing is added unseen.</summary>
        void Import(string[] files)
        {
            var v = nav.SelectedItem as NavItem;
            foreach (string f in files)
                try
                {
                    var d = new TaskDoc(File.ReadAllText(f));
                    d.RemoveUri();
                    Edit(new EditorWindow(d, (v == null ? null : v.FolderPath) ?? "\\", System.IO.Path.GetFileNameWithoutExtension(f), null, Folders(), TaskPaths()));
                }
                catch (Exception e) { Dialogs.Tell(this, "Couldn't import " + System.IO.Path.GetFileName(f), e.Message); }
        }
    }
}
