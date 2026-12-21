// Clockwork - the task definition (Task Scheduler XML): reading, describing in words, and editing.
// Edits change only what the user touched; everything Clockwork doesn't know about stays in the XML.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Clockwork
{
    public enum TriggerKind { Once, Daily, Weekly, Monthly, Logon, Startup, Other }

    /// <summary>Dates, times and durations in plain American English; 12 or 24 h follows Windows.</summary>
    public static class Fmt
    {
        static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        public static bool Use24h = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains("H");

        public static string Time(DateTime t) { return t.ToString(Use24h ? "HH:mm" : "h:mm tt", En); }
        public static string Date(DateTime t) { return t.ToString(t.Year == DateTime.Now.Year ? "ddd, MMM d" : "MMM d, yyyy", En); }
        public static string FullDate(DateTime t) { return t.ToString("ddd, MMM d, yyyy", En); }
        public static string MonthYear(DateTime t) { return t.ToString("MMMM yyyy", En); }

        public static string When(DateTime? v)
        {
            if (v == null) return "";
            DateTime t = v.Value;
            int d = (int)(t.Date - DateTime.Today).TotalDays;
            if (d == 0) return "Today, " + Time(t);
            if (d == 1) return "Tomorrow, " + Time(t);
            if (d == -1) return "Yesterday, " + Time(t);
            return Date(t) + ", " + Time(t);
        }

        public static bool TryTime(string s, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            DateTime d;
            string[] f = { "H:mm", "HH:mm", "H:mm:ss", "H.mm", "Hmm", "HHmm", "%H", "h:mm tt", "h:mmtt", "h tt", "htt" };
            if (!DateTime.TryParseExact((s ?? "").Trim(), f, En, DateTimeStyles.NoCurrentDateDefault, out d)) return false;
            t = d.TimeOfDay;
            return true;
        }

        public static TimeSpan? Span(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return null;
            try { return XmlConvert.ToTimeSpan(iso); } catch { return null; }
        }

        public static string Duration(string iso)
        {
            TimeSpan? t = Span(iso);
            return t == null ? iso : Duration(t.Value);
        }

        public static string Duration(TimeSpan t)
        {
            var p = new List<string>();
            if (t.Days > 0) p.Add(Plural(t.Days, "day"));
            if (t.Hours > 0) p.Add(Plural(t.Hours, "hour"));
            if (t.Minutes > 0) p.Add(Plural(t.Minutes, "minute"));
            if (t.Seconds > 0 && t.TotalHours < 1) p.Add(Plural(t.Seconds, "second"));
            return p.Count == 0 ? "less than a second" : string.Join(" ", p.ToArray());
        }

        public static string Plural(int n, string unit) { return n + " " + unit + (n == 1 ? "" : "s"); }

        /// <summary>"15 minutes", but "minute" for one: reads right after "Every".</summary>
        public static string Every(string iso)
        {
            string s = Duration(iso) ?? "";
            return s.StartsWith("1 ") && s.IndexOf(' ', 2) < 0 ? s.Substring(2) : s;
        }

        public static string DayName(DayOfWeek d) { return En.DateTimeFormat.GetAbbreviatedDayName(d); }
        public static string MonthName(int m) { return En.DateTimeFormat.GetAbbreviatedMonthName(m); }

        public static DayOfWeek[] Week()
        {
            int first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            return Enumerable.Range(0, 7).Select(i => (DayOfWeek)((first + i) % 7)).ToArray();
        }
    }

    static class X
    {
        public static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        static readonly string[] TriggerOrder = { "Repetition", "StartBoundary", "EndBoundary", "ExecutionTimeLimit", "Enabled",
            "RandomDelay", "UserId", "Delay", "ScheduleByDay", "ScheduleByWeek", "ScheduleByMonth", "ScheduleByMonthDayOfWeek" };
        static readonly string[] TaskOrder = { "RegistrationInfo", "Triggers", "Principals", "Settings", "Data", "Actions" };
        static readonly string[] ExecOrder = { "Command", "Arguments", "WorkingDirectory" };
        static readonly string[] RepeatOrder = { "Interval", "Duration", "StopAtDurationEnd" };

        public static string Get(XElement e, string name)
        {
            if (e == null) return null;
            XElement c = e.Element(Ns + name);
            return c == null ? null : c.Value.Trim();
        }

        public static bool Bool(XElement e, string name, bool def)
        {
            string s = Get(e, name);
            if (string.IsNullOrEmpty(s)) return def;
            return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The child element, created in the place the Task Scheduler schema wants it.</summary>
        public static XElement Child(XElement parent, string name)
        {
            XElement c = parent.Element(Ns + name);
            if (c != null) return c;
            c = new XElement(Ns + name);
            string[] order = Order(parent.Name.LocalName);
            int at = order == null ? -1 : Array.IndexOf(order, name);
            XElement next = at < 0 ? null : parent.Elements().FirstOrDefault(e => Array.IndexOf(order, e.Name.LocalName) > at);
            if (next != null) next.AddBeforeSelf(c); else parent.Add(c);
            return c;
        }

        static string[] Order(string parent)
        {
            if (parent == "Task") return TaskOrder;
            if (parent == "Exec") return ExecOrder;
            if (parent == "Repetition") return RepeatOrder;
            return parent.EndsWith("Trigger") ? TriggerOrder : null;
        }

        /// <summary>Sets a child's text; null or "" removes the child.</summary>
        public static void Set(XElement parent, string name, string value)
        {
            if (string.IsNullOrEmpty(value)) { XElement c = parent.Element(Ns + name); if (c != null) c.Remove(); }
            else Child(parent, name).Value = value;
        }

        public static void Set(XElement parent, string name, bool value) { Set(parent, name, value ? "true" : "false"); }
    }

    public class TriggerModel
    {
        public TriggerKind Kind = TriggerKind.Daily;
        public bool Enabled = true;
        public DateTime Start = DateTime.Today.AddHours(DateTime.Now.Hour + 1);
        public int Interval = 1;                     // every N days / weeks
        public HashSet<DayOfWeek> Days = new HashSet<DayOfWeek>();
        public SortedSet<int> MonthDays = new SortedSet<int>();   // 1-31
        public bool LastDay;
        public SortedSet<int> Months = new SortedSet<int>(Enumerable.Range(1, 12));
        public string Repeat = "";                   // ISO duration, "" = no
        public string RepeatFor = "";                // ISO duration, "" = without end
        public string Delay = "";                    // logon / startup
        public string LogonUser = "";                // "" = anyone
        XElement source;
        string loaded;

        static readonly string[] MonthTags = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray();

        public TriggerModel()
        {
            Days.Add(Start.DayOfWeek);
            MonthDays.Add(1);
        }

        public static TriggerModel Read(XElement e)
        {
            var t = new TriggerModel();
            t.source = e;
            t.Enabled = X.Bool(e, "Enabled", true);
            DateTime d;
            if (DateTime.TryParse(X.Get(e, "StartBoundary"), CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) t.Start = d;
            XElement rep = e.Element(X.Ns + "Repetition");
            t.Repeat = X.Get(rep, "Interval") ?? "";
            t.RepeatFor = X.Get(rep, "Duration") ?? "";
            t.Delay = X.Get(e, "Delay") ?? "";
            t.Kind = TriggerKind.Other;
            switch (e.Name.LocalName)
            {
                case "TimeTrigger": t.Kind = TriggerKind.Once; break;
                case "LogonTrigger": t.Kind = TriggerKind.Logon; t.LogonUser = X.Get(e, "UserId") ?? ""; break;
                case "BootTrigger": t.Kind = TriggerKind.Startup; break;
                case "CalendarTrigger":
                    XElement s;
                    if ((s = e.Element(X.Ns + "ScheduleByDay")) != null)
                    {
                        t.Kind = TriggerKind.Daily;
                        t.Interval = Int(X.Get(s, "DaysInterval"));
                    }
                    else if ((s = e.Element(X.Ns + "ScheduleByWeek")) != null)
                    {
                        t.Kind = TriggerKind.Weekly;
                        t.Interval = Int(X.Get(s, "WeeksInterval"));
                        t.Days = new HashSet<DayOfWeek>(Names(s, "DaysOfWeek").Select(n => (DayOfWeek)Enum.Parse(typeof(DayOfWeek), n)));
                    }
                    else if ((s = e.Element(X.Ns + "ScheduleByMonth")) != null)
                    {
                        t.Kind = TriggerKind.Monthly;
                        t.MonthDays.Clear();
                        XElement dm = s.Element(X.Ns + "DaysOfMonth");
                        if (dm != null) foreach (XElement x in dm.Elements())
                        {
                            int n;
                            if (int.TryParse(x.Value.Trim(), out n)) t.MonthDays.Add(n); else t.LastDay = true;
                        }
                        t.Months = new SortedSet<int>(Names(s, "Months").Select(n => Array.IndexOf(MonthTags, n) + 1).Where(n => n > 0));
                    }
                    break;
            }
            t.loaded = t.Signature();
            return t;
        }

        static int Int(string s) { int n; return int.TryParse(s, out n) && n > 0 ? n : 1; }

        static IEnumerable<string> Names(XElement s, string list)
        {
            XElement e = s.Element(X.Ns + list);
            return e == null ? new string[0] : e.Elements().Select(x => x.Name.LocalName).ToArray();
        }

        string Signature()
        {
            return string.Join("|", new[] { Kind.ToString(), Enabled.ToString(), Start.ToString("s"), Interval.ToString(),
                string.Join(",", Days.OrderBy(d => d).Select(d => d.ToString()).ToArray()),
                string.Join(",", MonthDays.Select(d => d.ToString()).ToArray()), LastDay.ToString(),
                string.Join(",", Months.Select(d => d.ToString()).ToArray()), Repeat, RepeatFor, Delay, LogonUser });
        }

        static string Tag(TriggerKind k)
        {
            return k == TriggerKind.Once ? "TimeTrigger" : k == TriggerKind.Logon ? "LogonTrigger" : k == TriggerKind.Startup ? "BootTrigger" : "CalendarTrigger";
        }

        public XElement ToXml()
        {
            if (source != null && Signature() == loaded) return new XElement(source);
            if (Kind == TriggerKind.Other)
            {
                var o = new XElement(source);
                X.Set(o, "Enabled", Enabled);
                return o;
            }
            string tag = Tag(Kind);
            var e = source != null && source.Name.LocalName == tag ? new XElement(source) : new XElement(X.Ns + tag);
            X.Set(e, "Enabled", Enabled);
            bool timed = Kind != TriggerKind.Logon && Kind != TriggerKind.Startup;
            if (timed) X.Set(e, "StartBoundary", Start.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

            if (Repeat == "") X.Set(e, "Repetition", null);
            else
            {
                XElement r = X.Child(e, "Repetition");
                X.Set(r, "Interval", Repeat);
                X.Set(r, "Duration", RepeatFor);
                if (r.Element(X.Ns + "StopAtDurationEnd") == null) X.Set(r, "StopAtDurationEnd", false);
            }
            if (!timed) X.Set(e, "Delay", Delay);
            if (Kind == TriggerKind.Logon) X.Set(e, "UserId", LogonUser);

            foreach (string n in new[] { "ScheduleByDay", "ScheduleByWeek", "ScheduleByMonth", "ScheduleByMonthDayOfWeek" }) X.Set(e, n, null);
            if (Kind == TriggerKind.Daily)
                X.Child(e, "ScheduleByDay").Add(new XElement(X.Ns + "DaysInterval", Interval));
            if (Kind == TriggerKind.Weekly)
                X.Child(e, "ScheduleByWeek").Add(new XElement(X.Ns + "WeeksInterval", Interval),
                    new XElement(X.Ns + "DaysOfWeek", Days.OrderBy(d => d).Select(d => new XElement(X.Ns + d.ToString()))));
            if (Kind == TriggerKind.Monthly)
                X.Child(e, "ScheduleByMonth").Add(
                    new XElement(X.Ns + "DaysOfMonth", MonthDays.Select(d => new XElement(X.Ns + "Day", d)),
                        LastDay ? new XElement(X.Ns + "Day", "Last") : null),
                    new XElement(X.Ns + "Months", Months.Select(m => new XElement(X.Ns + MonthTags[m - 1]))));
            return e;
        }

        public string Problem()
        {
            if (Kind == TriggerKind.Weekly && Days.Count == 0) return "Pick at least one day of the week.";
            if (Kind == TriggerKind.Monthly && MonthDays.Count == 0 && !LastDay) return "Enter at least one day of the month.";
            if (Kind == TriggerKind.Monthly && Months.Count == 0) return "Pick at least one month.";
            TimeSpan? every = Fmt.Span(Repeat), span = Fmt.Span(RepeatFor);
            if (every != null && span != null && every.Value > span.Value) return "The repeat interval is longer than the time it repeats for.";
            return null;
        }

        public string Describe()
        {
            string at = " at " + Fmt.Time(Start), s;
            switch (Kind)
            {
                case TriggerKind.Once: s = "Once, " + Fmt.Date(Start) + at; break;
                case TriggerKind.Daily: s = (Interval == 1 ? "Every day" : "Every " + Interval + " days") + at; break;
                case TriggerKind.Weekly:
                    string days = Days.Count == 7 ? "Every day"
                        : Days.Count == 5 && !Days.Contains(DayOfWeek.Saturday) && !Days.Contains(DayOfWeek.Sunday) ? "Weekdays"
                        : string.Join(", ", Fmt.Week().Where(d => Days.Contains(d)).Select(d => Fmt.DayName(d)).ToArray());
                    s = days + at + (Interval > 1 ? ", every " + Interval + " weeks" : "");
                    break;
                case TriggerKind.Monthly:
                    var md = MonthDays.Select(d => d.ToString()).ToList();
                    if (LastDay) md.Add("last");
                    s = (Months.Count == 12 ? "Monthly" : string.Join(", ", Months.Select(m => Fmt.MonthName(m)).ToArray()))
                        + (md.Count == 1 && LastDay ? " on the last day" : " on day " + string.Join(", ", md.ToArray())) + at;
                    break;
                case TriggerKind.Logon: s = LogonUser == "" ? "When anyone signs in" : Who.IsMe(LogonUser) ? "When you sign in" : "When " + Who.Short(LogonUser) + " signs in"; break;
                case TriggerKind.Startup: s = "When Windows starts"; break;
                default: s = DescribeOther(); break;
            }
            if (Repeat != "")
            {
                string every = "every " + Fmt.Every(Repeat);
                if ((Kind == TriggerKind.Once || (Kind == TriggerKind.Daily && Interval == 1)) && (RepeatFor == "" || RepeatFor == "P1D"))
                    s = "Every " + Fmt.Every(Repeat);
                else s += ", then " + every + (RepeatFor == "" ? "" : " for " + Fmt.Duration(RepeatFor));
            }
            if (Delay != "") s += ", after " + Fmt.Duration(Delay);
            return Enabled ? s : s + " (off)";
        }

        string DescribeOther()
        {
            switch (source.Name.LocalName)
            {
                case "IdleTrigger": return "When the computer is idle";
                case "EventTrigger": return "When a Windows event is logged";
                case "RegistrationTrigger": return "When the task is created or changed";
                case "WnfStateChangeTrigger": return "When Windows signals a change";
                case "SessionStateChangeTrigger":
                    string c = X.Get(source, "StateChange") ?? "";
                    return c == "SessionLock" ? "When the PC is locked" : c == "SessionUnlock" ? "When the PC is unlocked"
                        : c.EndsWith("Disconnect") ? "When a session disconnects" : "When a session connects";
                case "CalendarTrigger":
                    XElement m = source.Element(X.Ns + "ScheduleByMonthDayOfWeek");
                    if (m != null)
                    {
                        XElement w = m.Element(X.Ns + "Weeks");
                        string weeks = w == null ? "" : string.Join(", ", w.Elements().Select(x => Ordinal(x.Value.Trim())).ToArray());
                        string days = string.Join(", ", Names(m, "DaysOfWeek").Select(n => n.Substring(0, 3)).ToArray());
                        return "Monthly on the " + weeks + " " + days + " at " + Fmt.Time(Start);
                    }
                    break;
            }
            return "Custom trigger";
        }

        static string Ordinal(string n)
        {
            return n == "1" ? "first" : n == "2" ? "second" : n == "3" ? "third" : n == "4" ? "fourth" : "last";
        }
    }

    /// <summary>Accounts: SIDs to names, and the current user.</summary>
    public static class Who
    {
        public const string System = "S-1-5-18";
        static readonly Dictionary<string, string> names = new Dictionary<string, string>();

        public static string MySid { get { using (var i = WindowsIdentity.GetCurrent()) return i.User.Value; } }
        public static string MyName { get { using (var i = WindowsIdentity.GetCurrent()) return i.Name; } }

        public static string Name(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            lock (names)
            {
                string n;
                if (names.TryGetValue(id, out n)) return n;
                n = id;
                if (id.StartsWith("S-1-"))
                    try { n = new SecurityIdentifier(id).Translate(typeof(NTAccount)).Value; } catch { }
                names[id] = n;
                return n;
            }
        }

        public static string Short(string id)
        {
            string n = Name(id);
            return n.Substring(n.LastIndexOf('\\') + 1);
        }

        public static bool IsMe(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            string me = MyName;
            return id.Equals(MySid, StringComparison.OrdinalIgnoreCase) || id.Equals(me, StringComparison.OrdinalIgnoreCase)
                || (id.IndexOf('\\') < 0 && id.Equals(Short(me), StringComparison.OrdinalIgnoreCase));
        }
    }

    public class TaskDoc
    {
        public readonly XDocument Doc;
        public TaskDoc(string xml)
        {
            using (var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true }))
                Doc = XDocument.Load(r);
            if (Doc.Root.Name != X.Ns + "Task") throw new FormatException("This isn't a Task Scheduler task.");
        }

        public XElement Root { get { return Doc.Root; } }
        XElement Part(string name) { return Root.Element(X.Ns + name); }
        public XElement Settings { get { return X.Child(Root, "Settings"); } }
        XElement Principal
        {
            get
            {
                XElement p = X.Child(Root, "Principals"), c = p.Element(X.Ns + "Principal");
                if (c == null) { c = new XElement(X.Ns + "Principal"); p.Add(c); }
                return c;
            }
        }

        public static TaskDoc New()
        {
            return new TaskDoc("<Task version=\"1.2\" xmlns=\"" + X.Ns + "\"><RegistrationInfo/><Triggers/>"
                + "<Principals><Principal id=\"Author\"><UserId>" + Who.MySid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
                + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable><Enabled>true</Enabled>"
                + "<ExecutionTimeLimit>PT72H</ExecutionTimeLimit></Settings><Actions Context=\"Author\"><Exec><Command/></Exec></Actions></Task>");
        }

        public string Xml { get { return Doc.ToString(); } }

        // ---- general
        public string Description
        {
            get
            {
                string s = X.Get(Part("RegistrationInfo"), "Description") ?? "";
                return s.StartsWith("$(@") ? "" : s;      // text that lives in a DLL
            }
            set { if ((value ?? "") != Description) X.Set(X.Child(Root, "RegistrationInfo"), "Description", value); }
        }
        public string Author { get { string s = X.Get(Part("RegistrationInfo"), "Author") ?? ""; return s.StartsWith("$(@") ? "" : s; } }
        public void RemoveUri() { XElement r = Part("RegistrationInfo"); if (r != null) X.Set(r, "URI", null); }

        // ---- triggers
        public List<TriggerModel> ReadTriggers()
        {
            XElement t = Part("Triggers");
            return t == null ? new List<TriggerModel>() : t.Elements().Select(e => TriggerModel.Read(e)).ToList();
        }
        public void WriteTriggers(IEnumerable<TriggerModel> list)
        {
            var all = list.Select(t => t.ToXml()).ToArray();
            X.Child(Root, "Triggers").ReplaceNodes(all);
        }
        public string Schedule
        {
            get
            {
                var t = ReadTriggers();
                if (t.Count == 0) return "Manual";
                return t[0].Describe() + (t.Count > 1 ? "  +" + (t.Count - 1) + " more" : "");
            }
        }

        // ---- actions
        public XElement Exec
        {
            get { XElement a = Part("Actions"); return a == null ? null : a.Element(X.Ns + "Exec"); }
        }
        public int ActionCount { get { XElement a = Part("Actions"); return a == null ? 0 : a.Elements().Count(); } }
        public string Command { get { return X.Get(Exec, "Command") ?? ""; } }
        public string Arguments { get { return X.Get(Exec, "Arguments") ?? ""; } }
        public string WorkDir { get { return X.Get(Exec, "WorkingDirectory") ?? ""; } }
        public void SetExec(string command, string args, string dir)
        {
            XElement e = Exec;
            if (e == null) return;
            X.Set(e, "Command", command); X.Set(e, "Arguments", args); X.Set(e, "WorkingDirectory", dir);
        }
        public List<string> Actions
        {
            get
            {
                XElement a = Part("Actions");
                var l = new List<string>();
                if (a != null) foreach (XElement e in a.Elements())
                    switch (e.Name.LocalName)
                    {
                        case "Exec": l.Add((X.Get(e, "Command") + " " + X.Get(e, "Arguments")).Trim()); break;
                        case "ComHandler": l.Add("Built-in Windows component"); break;
                        case "SendEmail": l.Add("Send an e-mail (no longer supported by Windows)"); break;
                        case "ShowMessage": l.Add("Show a message (no longer supported by Windows)"); break;
                        default: l.Add(e.Name.LocalName); break;
                    }
                return l;
            }
        }

        // ---- account
        public string UserId { get { return X.Get(Principal, "UserId") ?? ""; } }
        public string GroupId { get { return X.Get(Principal, "GroupId") ?? ""; } }
        public string LogonType { get { return X.Get(Principal, "LogonType") ?? ""; } }
        public bool Highest
        {
            get { return X.Get(Principal, "RunLevel") == "HighestAvailable"; }
            set { if (value != Highest) X.Set(Principal, "RunLevel", value ? "HighestAvailable" : "LeastPrivilege"); }
        }
        /// <summary>me, s4u, password, system, or keep (someone else, a group, a service account).</summary>
        public string Account
        {
            get
            {
                string u = UserId;
                if (u == Who.System || u.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) || u.Equals(@"NT AUTHORITY\SYSTEM", StringComparison.OrdinalIgnoreCase)) return "system";
                if (!Who.IsMe(u)) return "keep";
                return LogonType == "S4U" ? "s4u" : LogonType == "Password" ? "password" : LogonType == "InteractiveToken" || LogonType == "" ? "me" : "keep";
            }
            set
            {
                if (value == "keep" || value == Account) return;
                XElement p = Principal;
                bool high = Highest;
                string id = (string)p.Attribute("id");
                p.RemoveNodes();
                if (id == null) p.SetAttributeValue("id", "Author");
                p.Add(new XElement(X.Ns + "UserId", value == "system" ? Who.System : Who.MySid));
                if (value != "system") p.Add(new XElement(X.Ns + "LogonType", value == "s4u" ? "S4U" : value == "password" ? "Password" : "InteractiveToken"));
                p.Add(new XElement(X.Ns + "RunLevel", high ? "HighestAvailable" : "LeastPrivilege"));
            }
        }
        public string RunsAs
        {
            get
            {
                string g = GroupId, u = UserId, a = Account;
                string s = g != "" ? "Any member of " + Who.Short(g) : a == "system" ? "Windows (SYSTEM account)"
                    : a == "me" ? "You, while signed in" : a == "s4u" || a == "password" ? "You, even when signed out"
                    : u == "" ? "Not set" : Who.Short(u);
                return s + (Highest && a != "system" ? ", as administrator" : "");
            }
        }

        // ---- settings
        public bool Enabled { get { return X.Bool(Settings, "Enabled", true); } set { SetBool("Enabled", value, true); } }
        public bool Hidden { get { return X.Bool(Settings, "Hidden", false); } set { SetBool("Hidden", value, false); } }
        public bool CatchUp { get { return X.Bool(Settings, "StartWhenAvailable", false); } set { SetBool("StartWhenAvailable", value, false); } }
        public bool Wake { get { return X.Bool(Settings, "WakeToRun", false); } set { SetBool("WakeToRun", value, false); } }
        public bool NeedNetwork { get { return X.Bool(Settings, "RunOnlyIfNetworkAvailable", false); } set { SetBool("RunOnlyIfNetworkAvailable", value, false); } }
        public bool OnlyPluggedIn
        {
            get { return X.Bool(Settings, "DisallowStartIfOnBatteries", true); }
            set { if (value == OnlyPluggedIn) return; X.Set(Settings, "DisallowStartIfOnBatteries", value); X.Set(Settings, "StopIfGoingOnBatteries", value); }
        }
        public string TimeLimit { get { return X.Get(Settings, "ExecutionTimeLimit") ?? "PT72H"; } set { if (value != TimeLimit) X.Set(Settings, "ExecutionTimeLimit", value); } }
        public string Overlap { get { return X.Get(Settings, "MultipleInstancesPolicy") ?? "IgnoreNew"; } set { if (value != Overlap) X.Set(Settings, "MultipleInstancesPolicy", value); } }
        /// <summary>"interval|count", "" = no retry.</summary>
        public string Retry
        {
            get { XElement r = Settings.Element(X.Ns + "RestartOnFailure"); return r == null ? "" : X.Get(r, "Interval") + "|" + X.Get(r, "Count"); }
            set
            {
                if (value == Retry) return;
                X.Set(Settings, "RestartOnFailure", null);
                if (value == "") return;
                string[] p = value.Split('|');
                Settings.Add(new XElement(X.Ns + "RestartOnFailure", new XElement(X.Ns + "Interval", p[0]), new XElement(X.Ns + "Count", p[1])));
            }
        }
        void SetBool(string name, bool value, bool def) { if (X.Bool(Settings, name, def) != value) X.Set(Settings, name, value); }

        public List<string> Conditions
        {
            get
            {
                var l = new List<string>();
                if (OnlyPluggedIn) l.Add("Only while plugged in");
                if (NeedNetwork) l.Add("Only when there is a network connection");
                if (X.Bool(Settings, "RunOnlyIfIdle", false)) l.Add("Only while the computer is idle");
                if (Wake) l.Add("Wakes the computer");
                if (CatchUp) l.Add("Catches up after a missed start");
                if (Retry != "") l.Add("Retries " + Fmt.Plural(int.Parse(Retry.Split('|')[1]), "time") + ", every " + Fmt.Every(Retry.Split('|')[0]));
                TimeSpan? t = Fmt.Span(TimeLimit);
                if (t != null && t.Value > TimeSpan.Zero) l.Add("Stopped if it runs longer than " + Fmt.Duration(t.Value));
                return l;
            }
        }
    }
}
