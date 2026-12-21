// Clockwork - triggers: reading, writing, describing, checking, and working out when they fire next.
//
// Task Scheduler itself can't repeat faster than once a minute. Clockwork writes such a schedule as a few
// ordinary triggers that take turns: "every 15 seconds" = 4 triggers, each repeating every minute, 15 seconds apart.
// Windows runs them on its own; Clockwork shows them as the one trigger they are.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Clockwork
{
    public enum TriggerKind { Once, Daily, Weekly, Monthly, MonthlyDow, Logon, Startup, Session, Idle, AfterTask, Event, Created, Other }

    public class TriggerModel
    {
        public const int MaxPerTask = 48;               // Windows' limit
        const string GroupPrefix = "clockwork-";
        static readonly string[] MonthTags = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray();

        public TriggerKind Kind = TriggerKind.Daily;
        public bool Enabled = true;
        public DateTime Start = DateTime.Today.AddHours(9);
        public int Interval = 1;                        // every N days / weeks
        public HashSet<DayOfWeek> Days = new HashSet<DayOfWeek>();
        public SortedSet<int> MonthDays = new SortedSet<int>();
        public bool LastDay;
        public SortedSet<int> Weeks = new SortedSet<int>();     // 1-4, 5 = last
        public SortedSet<int> Months = new SortedSet<int>(Enumerable.Range(1, 12));
        public string Repeat = "", RepeatFor = "";      // ISO durations, "" = no / without end
        public bool StopAtEnd;                          // stop a running copy when repeating ends
        public string Delay = "";                       // sign-in, startup, events ...
        public string RandomDelay = "";                 // timed triggers
        public string Limit = "";                       // stop a run started by this trigger after ...
        public DateTime? From, Until;                   // From: only for triggers without a time
        public bool Utc;                                // same instant in every time zone
        public string User = "";                        // sign-in / lock: "" = anyone
        public string State = "SessionUnlock";
        public string Log = "System", Source = "", EventIds = "", Query = "";      // Query set: a custom one
        public string AfterPath = "", AfterResult = "ok";       // ok, bad, any

        List<XElement> source;
        string loaded;

        public TriggerModel() { Days.Add(Start.DayOfWeek); MonthDays.Add(1); Weeks.Add(1); }

        public bool Timed { get { return Kind <= TriggerKind.MonthlyDow; } }
        public bool HasDelay { get { return !Timed && Kind != TriggerKind.Idle && Kind != TriggerKind.Other; } }
        public bool HasUser { get { return Kind == TriggerKind.Logon || Kind == TriggerKind.Session; } }

        // ---- reading

        public static List<TriggerModel> ReadAll(IEnumerable<XElement> all)
        {
            var list = new List<TriggerModel>();
            var e = all.ToList();
            for (int i = 0; i < e.Count; )
            {
                string g = Group(e[i]);
                int n = 1;
                while (g != null && i + n < e.Count && Group(e[i + n]) == g) n++;
                TriggerModel t = n > 1 ? Join(e.GetRange(i, n)) : null;
                if (t != null) { list.Add(t); i += n; } else list.Add(Read(e[i++]));
            }
            return list;
        }

        static string Group(XElement e)
        {
            string id = (string)e.Attribute("id");
            int at = id == null || !id.StartsWith(GroupPrefix) ? -1 : id.LastIndexOf('-');
            return at <= GroupPrefix.Length ? null : id.Substring(0, at);
        }

        /// <summary>Several triggers taking turns, as one. Null when somebody changed one of them.</summary>
        static TriggerModel Join(List<XElement> e)
        {
            List<TriggerModel> m = e.Select(x => Read(x)).ToList();
            TimeSpan? every = Fmt.Span(m[0].Repeat);
            if (every == null || every.Value.TotalSeconds % e.Count != 0) return null;
            TimeSpan step = TimeSpan.FromSeconds(every.Value.TotalSeconds / e.Count);
            for (int i = 1; i < m.Count; i++)
            {
                TimeSpan off = TimeSpan.FromTicks(step.Ticks * i);
                if (m[i].Kind != m[0].Kind || m[i].Repeat != m[0].Repeat || m[i].RepeatFor != m[0].RepeatFor || m[i].Enabled != m[0].Enabled) return null;
                if (m[0].Timed ? m[i].Start - m[0].Start != off : (Fmt.Span(m[i].Delay) ?? TimeSpan.Zero) - (Fmt.Span(m[0].Delay) ?? TimeSpan.Zero) != off) return null;
            }
            TriggerModel t = m[0];
            t.source = e;
            t.Repeat = Fmt.Iso(step);
            t.loaded = t.Signature();
            return t;
        }

        static DateTime? Moment(string s)
        {
            DateTime d;
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null;
        }

        public static TriggerModel Read(XElement e)
        {
            var t = new TriggerModel { source = new List<XElement> { e }, Kind = TriggerKind.Other };
            t.Enabled = X.Bool(e, "Enabled", true);
            string sb = X.Get(e, "StartBoundary") ?? "";
            DateTime? start = Moment(sb);
            t.Until = Moment(X.Get(e, "EndBoundary"));
            t.Utc = Regex.IsMatch(sb, @"(Z|[+-]\d\d:\d\d)$");
            XElement rep = e.Element(X.Ns + "Repetition"), s;
            t.Repeat = X.Get(rep, "Interval") ?? "";
            t.RepeatFor = X.Get(rep, "Duration") ?? "";
            t.StopAtEnd = X.Bool(rep, "StopAtDurationEnd", false);
            t.Limit = X.Get(e, "ExecutionTimeLimit") ?? "";
            t.Delay = X.Get(e, "Delay") ?? "";
            t.RandomDelay = X.Get(e, "RandomDelay") ?? "";
            t.User = X.Get(e, "UserId") ?? "";
            switch (e.Name.LocalName)
            {
                case "TimeTrigger": t.Kind = TriggerKind.Once; break;
                case "LogonTrigger": t.Kind = TriggerKind.Logon; break;
                case "BootTrigger": t.Kind = TriggerKind.Startup; break;
                case "IdleTrigger": t.Kind = TriggerKind.Idle; break;
                case "RegistrationTrigger": t.Kind = TriggerKind.Created; break;
                case "SessionStateChangeTrigger": t.Kind = TriggerKind.Session; t.State = X.Get(e, "StateChange") ?? ""; break;
                case "EventTrigger": t.ReadEvent(X.Get(e, "Subscription") ?? ""); break;
                case "CalendarTrigger":
                    if ((s = e.Element(X.Ns + "ScheduleByDay")) != null) { t.Kind = TriggerKind.Daily; t.Interval = Int(X.Get(s, "DaysInterval")); }
                    else if ((s = e.Element(X.Ns + "ScheduleByWeek")) != null)
                    {
                        t.Kind = TriggerKind.Weekly;
                        t.Interval = Int(X.Get(s, "WeeksInterval"));
                        t.Days = DaySet(s);
                    }
                    else if ((s = e.Element(X.Ns + "ScheduleByMonth")) != null)
                    {
                        t.Kind = TriggerKind.Monthly;
                        t.MonthDays.Clear();
                        foreach (string d in Values(s, "DaysOfMonth")) { int n; if (int.TryParse(d, out n)) t.MonthDays.Add(n); else t.LastDay = true; }
                        t.Months = MonthSet(s);
                    }
                    else if ((s = e.Element(X.Ns + "ScheduleByMonthDayOfWeek")) != null)
                    {
                        t.Kind = TriggerKind.MonthlyDow;
                        t.Weeks = new SortedSet<int>(Values(s, "Weeks").Select(w => w == "Last" ? 5 : Int(w)));
                        t.Days = DaySet(s);
                        t.Months = MonthSet(s);
                    }
                    break;
            }
            if (t.Timed) t.Start = start ?? t.Start; else t.From = start;
            t.loaded = t.Signature();
            return t;
        }

        static int Int(string s) { int n; return int.TryParse(s, out n) && n > 0 ? n : 1; }
        static IEnumerable<XElement> Kids(XElement s, string list) { XElement e = s.Element(X.Ns + list); return e == null ? new XElement[0] : e.Elements().ToArray(); }
        static IEnumerable<string> Values(XElement s, string list) { return Kids(s, list).Select(x => x.Value.Trim()); }
        static HashSet<DayOfWeek> DaySet(XElement s) { return new HashSet<DayOfWeek>(Kids(s, "DaysOfWeek").Select(n => (DayOfWeek)Enum.Parse(typeof(DayOfWeek), n.Name.LocalName))); }
        static SortedSet<int> MonthSet(XElement s) { return new SortedSet<int>(Kids(s, "Months").Select(n => Array.IndexOf(MonthTags, n.Name.LocalName) + 1).Where(n => n > 0)); }

        // ---- Windows events

        const string TaskLog = "Microsoft-Windows-TaskScheduler/Operational";

        void ReadEvent(string sub)
        {
            Kind = TriggerKind.Event;
            Query = sub;
            string log, path;
            try
            {
                XElement q = XElement.Parse(sub);
                List<XElement> sel = q.Descendants("Select").ToList();
                if (q.Descendants("Suppress").Any() || sel.Count != 1) return;
                log = (string)sel[0].Attribute("Path") ?? (string)sel[0].Parent.Attribute("Path");
                path = sel[0].Value.Trim();
            }
            catch (XmlException) { return; }
            foreach (string r in new[] { "ok", "bad", "any" })
            {
                Match a = Regex.Match(path, "TaskName'\\]=(['\"])(.+?)\\1\\]");
                if (log == TaskLog && a.Success && path == AfterXPath(a.Groups[2].Value, r)) { Kind = TriggerKind.AfterTask; AfterPath = a.Groups[2].Value; AfterResult = r; Query = ""; return; }
            }
            Match src = Regex.Match(path, @"@Name='([^']+)'"), ids = Regex.Match(path, @"\bEventID=(\d+)");
            string s = src.Success ? src.Groups[1].Value : "", i = string.Join(", ", Regex.Matches(path, @"\bEventID=(\d+)").Cast<Match>().Select(m => m.Groups[1].Value).ToArray());
            // simple enough for the form only when the form would write the very same condition
            if (Regex.Replace(path, @"\s", "") == Regex.Replace(EventXPath(s, i), @"\s", "")) { Log = log; Source = s; EventIds = i; Query = ""; }
        }

        static string EventXPath(string source, string ids)
        {
            var c = new List<string>();
            if (source != "") c.Add("Provider[@Name='" + source + "']");
            string[] n = Numbers(ids);
            if (n.Length > 0) c.Add(n.Length == 1 ? "EventID=" + n[0] : "(" + string.Join(" or ", n.Select(x => "EventID=" + x).ToArray()) + ")");
            return c.Count == 0 ? "*" : "*[System[" + string.Join(" and ", c.ToArray()) + "]]";
        }

        static string[] Numbers(string s) { return Regex.Split(s ?? "", "[ ,;]+").Where(x => x != "").ToArray(); }

        static string AfterXPath(string task, string result)
        {
            string q = task.Contains("'") ? "\"" : "'", name = "Data[@Name='TaskName']=" + q + task + q;
            if (result == "any") return "*[System[EventID=102] and EventData[" + name + "]]";
            return "*[System[EventID=201] and EventData[" + name + "] and EventData[Data[@Name='ResultCode']" + (result == "ok" ? "=" : "!=") + "'0']]";
        }

        public string Subscription
        {
            get
            {
                if (Kind == TriggerKind.Event && Query != "") return Query;
                string log = Kind == TriggerKind.AfterTask ? TaskLog : Log, x = Kind == TriggerKind.AfterTask ? AfterXPath(AfterPath, AfterResult) : EventXPath(Source, EventIds);
                return new XElement("QueryList", new XElement("Query", new XAttribute("Id", "0"), new XAttribute("Path", log), new XElement("Select", new XAttribute("Path", log), x))).ToString(SaveOptions.DisableFormatting);
            }
        }

        // ---- writing

        string Signature()
        {
            return string.Join("|", new[] { Kind.ToString(), Enabled.ToString(), Start.ToString("s"), Interval.ToString(),
                string.Join(",", Days.OrderBy(d => d).Select(d => d.ToString()).ToArray()), Join(MonthDays), LastDay.ToString(), Join(Weeks), Join(Months),
                Repeat, RepeatFor, StopAtEnd.ToString(), Delay, RandomDelay, Limit, From + "", Until + "", Utc.ToString(), User, State, Log, Source, EventIds, Query, AfterPath, AfterResult });
        }
        static string Join(IEnumerable<int> n) { return string.Join(",", n.Select(x => x.ToString()).ToArray()); }

        /// <summary>How many native triggers this takes; more than one only below a minute.</summary>
        public int Parts
        {
            get
            {
                TimeSpan? r = Fmt.Span(Repeat);
                return r == null || r.Value.TotalSeconds < 1 || r.Value.TotalSeconds >= 60 ? 1 : (int)Math.Ceiling(60 / r.Value.TotalSeconds);
            }
        }

        public List<XElement> ToXml()
        {
            if (source != null && Signature() == loaded) return source.Select(e => new XElement(e)).ToList();
            int n = Parts;
            var l = new List<XElement>();
            string group = source != null && source.Count > 1 ? Group(source[0]) : GroupPrefix + Guid.NewGuid().ToString("N").Substring(0, 8);
            TimeSpan step = Fmt.Span(Repeat) ?? TimeSpan.Zero;
            for (int i = 0; i < n; i++)
            {
                XElement e = One(TimeSpan.FromTicks(step.Ticks * i), n == 1 ? Repeat : Fmt.Iso(TimeSpan.FromTicks(step.Ticks * n)));
                if (n > 1) e.SetAttributeValue("id", group + "-" + i);
                else if (Group(e) != null) e.SetAttributeValue("id", null);
                l.Add(e);
            }
            return l;
        }

        string Stamp(DateTime? d)
        {
            if (d == null) return null;
            return Utc ? DateTime.SpecifyKind(d.Value, DateTimeKind.Local).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                : d.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
        }

        XElement One(TimeSpan offset, string repeat)
        {
            if (Kind == TriggerKind.Other) { var o = new XElement(source[0]); X.Set(o, "Enabled", Enabled); return o; }
            string tag = Kind == TriggerKind.Once ? "TimeTrigger" : Kind == TriggerKind.Logon ? "LogonTrigger" : Kind == TriggerKind.Startup ? "BootTrigger"
                : Kind == TriggerKind.Session ? "SessionStateChangeTrigger" : Kind == TriggerKind.Idle ? "IdleTrigger" : Kind == TriggerKind.Created ? "RegistrationTrigger"
                : Kind == TriggerKind.Event || Kind == TriggerKind.AfterTask ? "EventTrigger" : "CalendarTrigger";
            // start from what was there, so parts Clockwork doesn't know survive
            XElement e = source != null && source[0].Name.LocalName == tag ? new XElement(source[0]) : new XElement(X.Ns + tag);
            X.Set(e, "Enabled", Enabled);
            X.Set(e, "StartBoundary", Stamp(Timed ? Start + offset : From));
            X.Set(e, "EndBoundary", Stamp(Until));
            X.Set(e, "ExecutionTimeLimit", Limit);
            if (repeat == "") X.Set(e, "Repetition", null);
            else
            {
                XElement r = X.Child(e, "Repetition");
                X.Set(r, "Interval", repeat); X.Set(r, "Duration", RepeatFor); X.Set(r, "StopAtDurationEnd", StopAtEnd);
            }
            if (HasDelay) X.Set(e, "Delay", offset > TimeSpan.Zero ? Fmt.Iso((Fmt.Span(Delay) ?? TimeSpan.Zero) + offset) : Delay);
            if (Kind != TriggerKind.Idle) X.Set(e, "RandomDelay", Timed ? RandomDelay : null);
            if (HasUser) X.Set(e, "UserId", User);
            if (Kind == TriggerKind.Session) X.Set(e, "StateChange", State);
            if (tag == "EventTrigger") X.Set(e, "Subscription", Subscription);

            foreach (string n in new[] { "ScheduleByDay", "ScheduleByWeek", "ScheduleByMonth", "ScheduleByMonthDayOfWeek" }) X.Set(e, n, null);
            var days = new XElement(X.Ns + "DaysOfWeek", Days.OrderBy(d => d).Select(d => new XElement(X.Ns + d.ToString())));
            var months = new XElement(X.Ns + "Months", Months.Select(m => new XElement(X.Ns + MonthTags[m - 1])));
            if (Kind == TriggerKind.Daily) X.Child(e, "ScheduleByDay").Add(new XElement(X.Ns + "DaysInterval", Interval));
            if (Kind == TriggerKind.Weekly) X.Child(e, "ScheduleByWeek").Add(new XElement(X.Ns + "WeeksInterval", Interval), days);
            if (Kind == TriggerKind.Monthly)
                X.Child(e, "ScheduleByMonth").Add(new XElement(X.Ns + "DaysOfMonth", MonthDays.Select(d => new XElement(X.Ns + "Day", d)), LastDay ? new XElement(X.Ns + "Day", "Last") : null), months);
            if (Kind == TriggerKind.MonthlyDow)
                X.Child(e, "ScheduleByMonthDayOfWeek").Add(new XElement(X.Ns + "Weeks", Weeks.Select(w => new XElement(X.Ns + "Week", w == 5 ? "Last" : w.ToString()))), days, months);
            return e;
        }

        // ---- checking

        public string Problem()
        {
            if (Kind == TriggerKind.Other) return null;
            if ((Kind == TriggerKind.Weekly || Kind == TriggerKind.MonthlyDow) && Days.Count == 0) return "Pick at least one day of the week.";
            if (Kind == TriggerKind.Monthly && MonthDays.Count == 0 && !LastDay) return "Enter at least one day of the month.";
            if (Kind == TriggerKind.MonthlyDow && Weeks.Count == 0) return "Pick at least one week of the month.";
            if ((Kind == TriggerKind.Monthly || Kind == TriggerKind.MonthlyDow) && Months.Count == 0) return "Pick at least one month.";
            if ((Kind == TriggerKind.Daily && Interval > 365) || (Kind == TriggerKind.Weekly && Interval > 52)) return "Windows allows at most 365 days or 52 weeks between runs.";
            if (Kind == TriggerKind.AfterTask && AfterPath == "") return "Choose the task to wait for.";
            if (Kind == TriggerKind.Event && Query == "")
            {
                if (Log.Trim() == "") return "Choose an event log.";
                if (Source.Contains("'")) return "The event source can't contain an apostrophe.";
                int n;
                if (Numbers(EventIds).Any(x => !int.TryParse(x, out n) || n < 0 || n > 65535)) return "Event IDs are numbers from 0 to 65535.";
            }
            TimeSpan? every = Fmt.Span(Repeat), span = Fmt.Span(RepeatFor);
            if (every != null)
            {
                if (every.Value.TotalSeconds < 2) return "The fastest repeat is every 2 seconds.";
                if (every.Value.TotalDays > 31) return "The slowest repeat is every 31 days.";
                if (every.Value.TotalMinutes < 1 && every.Value.TotalSeconds % 1 != 0) return "Use whole seconds.";
                if (span != null && Parts > 1 && span.Value.TotalMinutes < 2) return "Repeating in seconds has to go on for at least 2 minutes.";
                if (span != null && every.Value > span.Value) return "The repeat interval is longer than the time it repeats for.";
                // the later triggers of a group would land on a day that isn't picked
                if (Parts > 1 && Kind >= TriggerKind.Weekly && Timed && (Start + TimeSpan.FromMinutes(1)).Date != Start.Date) return "To repeat in seconds, start a minute before midnight at the latest.";
            }
            if (Until != null && Until.Value <= (Timed ? Start : From ?? DateTime.MinValue)) return "It expires before it starts.";
            return null;
        }

        // ---- in words

        public string Describe()
        {
            string at = " at " + Fmt.Time(Start), s;
            bool sub = false;
            string months = Months.Count == 12 ? "" : " in " + string.Join(", ", Months.Select(m => Fmt.MonthName(m)).ToArray());
            switch (Kind)
            {
                case TriggerKind.Once: s = "Once, " + Fmt.Date(Start) + at; break;
                case TriggerKind.Daily: s = (Interval == 1 ? "Every day" : "Every " + Interval + " days") + at; break;
                case TriggerKind.Weekly: s = DayText() + at + (Interval > 1 ? ", every " + Interval + " weeks" : ""); break;
                case TriggerKind.Monthly:
                    var md = MonthDays.Select(d => d.ToString()).ToList();
                    if (LastDay) md.Add("last");
                    s = "Monthly" + (md.Count == 1 && LastDay ? " on the last day" : " on day " + string.Join(", ", md.ToArray())) + at + months;
                    break;
                case TriggerKind.MonthlyDow:
                    s = "Monthly on the " + string.Join(", ", Weeks.Select(w => WeekName(w).ToLowerInvariant()).ToArray()) + " " + (Days.Count == 7 ? "day of the week" : DayText()) + at + months;
                    break;
                case TriggerKind.Logon: s = "When " + Person() + " in"; break;
                case TriggerKind.Startup: s = "When Windows starts"; break;
                case TriggerKind.Idle: s = "When the PC is idle"; break;
                case TriggerKind.Created: s = "When the task is created or changed"; break;
                case TriggerKind.Session:
                    s = "When " + (User == "" ? "anyone" : Who.IsMe(User) ? "you" : Who.Short(User)) + " " + StateText();
                    break;
                case TriggerKind.AfterTask:
                    s = "After \"" + AfterPath.Substring(AfterPath.LastIndexOf('\\') + 1) + "\" " + (AfterResult == "ok" ? "succeeds" : AfterResult == "bad" ? "fails" : "finishes");
                    break;
                case TriggerKind.Event:
                    EventPreset p = EventPreset.All.FirstOrDefault(x => x.Matches(this));
                    s = p != null ? "When " + p.Phrase : Query != "" ? "On a custom Windows event" : "On event " + (EventIds == "" ? "" : EventIds + " ") + "from " + (Source != "" ? Source : Log);
                    break;
                default: s = source != null && source[0].Name.LocalName == "WnfStateChangeTrigger" ? "When Windows signals a change" : "Custom trigger"; break;
            }
            if (Repeat != "")
            {
                string every = "every " + Fmt.Every(Repeat);
                sub = (Kind == TriggerKind.Once || (Kind == TriggerKind.Daily && Interval == 1)) && (RepeatFor == "" || RepeatFor == "P1D" || RepeatFor == "PT24H");
                s = sub ? "Every " + Fmt.Every(Repeat) : s + ", then " + every + (RepeatFor == "" ? "" : " for " + Fmt.Duration(RepeatFor));
            }
            if (Delay != "" && Fmt.Span(Delay) != TimeSpan.Zero) s += ", after " + Fmt.Duration(Delay);
            if (RandomDelay != "" && Fmt.Span(RandomDelay) != TimeSpan.Zero) s += ", up to " + Fmt.Duration(RandomDelay) + " later";
            if (Timed && Start > DateTime.Now && Kind != TriggerKind.Once && Start.Date > DateTime.Today.AddDays(1)) s += ", from " + Fmt.Date(Start);
            if (Until != null) s += (Until < DateTime.Now ? ", expired " : ", until ") + Fmt.Date(Until.Value);
            return Enabled ? s : s + " (off)";
        }

        string Person() { return User == "" ? "anyone signs" : Who.IsMe(User) ? "you sign" : Who.Short(User) + " signs"; }

        string StateText()
        {
            bool me = User != "" && Who.IsMe(User);
            string v = me ? "" : "s";
            switch (State)
            {
                case "SessionLock": return "lock" + v + " the PC";
                case "SessionUnlock": return "unlock" + v + " the PC";
                case "RemoteConnect": return "connect" + v + " by remote desktop";
                case "RemoteDisconnect": return "disconnect" + v + " from remote desktop";
                case "ConsoleConnect": return "switch" + (me ? "" : "es") + " to this PC's screen";
                default: return "leave" + v + " this PC's screen";
            }
        }

        string DayText()
        {
            if (Days.Count == 7) return "Every day";
            bool sat = Days.Contains(DayOfWeek.Saturday), sun = Days.Contains(DayOfWeek.Sunday);
            if (Days.Count == 5 && !sat && !sun) return "Weekdays";
            if (Days.Count == 2 && sat && sun) return "Weekends";
            return string.Join(", ", Fmt.Week().Where(d => Days.Contains(d)).Select(d => Fmt.DayName(d)).ToArray());
        }

        public static string WeekName(int w) { return new[] { "", "First", "Second", "Third", "Fourth", "Last" }[w]; }

        // ---- when it fires

        bool Falls(DateTime d)
        {
            switch (Kind)
            {
                case TriggerKind.Once: return d == Start.Date;
                case TriggerKind.Daily: return (d - Start.Date).Days % Interval == 0;
                case TriggerKind.Weekly:
                    if (!Days.Contains(d.DayOfWeek)) return false;
                    // Windows counts calendar weeks (from Sunday), beginning with the week of the first run
                    DateTime a = Start.Date;
                    while (!Days.Contains(a.DayOfWeek)) a = a.AddDays(1);
                    return (d.AddDays(-(int)d.DayOfWeek) - a.AddDays(-(int)a.DayOfWeek)).Days / 7 % Interval == 0;
                case TriggerKind.Monthly:
                    return Months.Contains(d.Month) && (MonthDays.Contains(d.Day) || (LastDay && d.AddDays(1).Month != d.Month));
                case TriggerKind.MonthlyDow:
                    return Months.Contains(d.Month) && Days.Contains(d.DayOfWeek) && (Weeks.Contains((d.Day - 1) / 7 + 1) || (Weeks.Contains(5) && d.AddDays(7).Month != d.Month));
            }
            return false;
        }

        /// <summary>The first runs after 'now', in order. Nothing for triggers that wait for something to happen.</summary>
        public IEnumerable<DateTime> Next(DateTime now)
        {
            if (!Timed || !Enabled) yield break;
            TimeSpan time = Start.TimeOfDay, every = Fmt.Span(Repeat) ?? TimeSpan.Zero, span = Fmt.Span(RepeatFor) ?? TimeSpan.MaxValue;
            DateTime day = now.Date > Start.Date ? now.Date : Start.Date, end = Until ?? DateTime.MaxValue;
            DateTime? begun = null;
            if (every > TimeSpan.Zero)                   // a run that is still repeating may have begun long ago
            {
                DateTime? was = null;
                if (Kind == TriggerKind.Once) was = Start <= now ? Start : (DateTime?)null;
                else for (DateTime d = day; was == null && d >= Start.Date && (day - d).Days < 800; d = d.AddDays(-1)) if (Falls(d) && d + time <= now) was = d + time;
                if (was != null)
                {
                    begun = was;
                    day = was.Value.Date > now.Date.AddDays(-1) ? was.Value.Date : now.Date.AddDays(-1);
                }
            }
            int quiet = 0;
            for (DateTime d = day; quiet < 3000 && d.Year < 2200; d = d.AddDays(1), quiet++)
            {
                if (!Falls(d) && !(begun != null && every > TimeSpan.Zero)) { if (Kind == TriggerKind.Once && d > Start.Date) yield break; continue; }
                if (Falls(d)) begun = d + time;
                DateTime from = begun.Value;
                if (every == TimeSpan.Zero) { if (from > end) yield break; if (from > now) { quiet = 0; yield return from; } continue; }
                // repeats belonging to this calendar day (from its start time to the next day's)
                DateTime a = d + time, z = a.AddDays(1), stop = span == TimeSpan.MaxValue ? DateTime.MaxValue : from + span;
                if (a >= stop) { if (Kind == TriggerKind.Once) yield break; continue; }
                DateTime first = a > now ? a.AddTicks(-1) : now;
                long k = Math.Max(0, (first - from).Ticks / every.Ticks);
                for (DateTime t = from.AddTicks(k * every.Ticks); t < z && t < stop; t = t.Add(every))
                {
                    if (t > end) yield break;
                    if (t > now && t >= a) { quiet = 0; yield return t; }
                }
            }
        }
    }

    /// <summary>Windows events people actually want, without having to know their numbers.</summary>
    public class EventPreset
    {
        public string Name, Phrase, Log, Source, Ids;
        public static readonly EventPreset[] All = {
            new EventPreset { Name = "PC wakes from sleep", Phrase = "the PC wakes from sleep", Log = "System", Source = "Microsoft-Windows-Power-Troubleshooter", Ids = "1" },
            new EventPreset { Name = "PC goes to sleep", Phrase = "the PC goes to sleep", Log = "System", Source = "Microsoft-Windows-Kernel-Power", Ids = "42" },
            new EventPreset { Name = "Network connects", Phrase = "a network connects", Log = "Microsoft-Windows-NetworkProfile/Operational", Source = "Microsoft-Windows-NetworkProfile", Ids = "10000" },
            new EventPreset { Name = "Network disconnects", Phrase = "a network disconnects", Log = "Microsoft-Windows-NetworkProfile/Operational", Source = "Microsoft-Windows-NetworkProfile", Ids = "10001" },
            new EventPreset { Name = "A program crashes", Phrase = "a program crashes", Log = "Application", Source = "Application Error", Ids = "1000" },
            new EventPreset { Name = "A Windows update is installed", Phrase = "a Windows update is installed", Log = "System", Source = "Microsoft-Windows-WindowsUpdateClient", Ids = "19" },
            new EventPreset { Name = "Windows wasn't shut down properly", Phrase = "Windows restarts after a crash or power cut", Log = "System", Source = "Microsoft-Windows-Kernel-Power", Ids = "41" } };

        public bool Matches(TriggerModel t) { return t.Query == "" && t.Log == Log && t.Source == Source && t.EventIds == Ids; }
        public void Apply(TriggerModel t) { t.Query = ""; t.Log = Log; t.Source = Source; t.EventIds = Ids; }
    }

    /// <summary>Turns "every 90 seconds", "weekdays at 8:30" or "first Monday at 9" into a trigger.</summary>
    public static class Quick
    {
        static readonly string[] DayKeys = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };
        static readonly string[] MonthKeys = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        const string DayRx = @"\b(sun|mon|tue|tues|wed|weds|thu|thur|thurs|fri|sat)(day|sday|nesday|rsday|urday)?s?\b";
        const string TimeRx = @"\b(?:at\s+)?(\d{1,2}[:.]\d{2}(?::\d{2})?\s*(?:am|pm)?|\d{1,2}\s*(?:am|pm))(?=\s|$|,)|\bat\s+(\d{1,2})(?=\s|$|,)|\b(noon|midday|midnight)\b";

        public static TriggerModel Parse(string text)
        {
            string s = Regex.Replace((text ?? "").Trim().ToLowerInvariant().TrimEnd('.'), @"\s+", " ");
            if (s == "") return null;
            var t = new TriggerModel();

            // things that happen
            if (Regex.IsMatch(s, @"^(when |on |at |after )?(i |my )?(log ?[io]n|sign[- ]?in)\b.*$")) { t.Kind = TriggerKind.Logon; t.User = Who.MyId; return Delayed(t, s); }
            if (Regex.IsMatch(s, @"^(when |on |at |after )?(windows |the )?(pc |computer )?(start ?up|starts?|boots?|restart)$")) { t.Kind = TriggerKind.Startup; return t; }
            if (Regex.IsMatch(s, @"\bunlock")) { t.Kind = TriggerKind.Session; t.State = "SessionUnlock"; t.User = Who.MyId; return t; }
            if (Regex.IsMatch(s, @"\block(s|ed|ing)?\b")) { t.Kind = TriggerKind.Session; t.State = "SessionLock"; t.User = Who.MyId; return t; }
            if (Regex.IsMatch(s, @"\bidle\b")) { t.Kind = TriggerKind.Idle; return t; }
            string[] keys = { @"\bwak(e|es|ing)\b", @"\bsleeps?\b", @"\b(network|wi-?fi|internet) connects?\b", @"\b(network|wi-?fi|internet) disconnects?\b", @"\bcrash" };
            for (int i = 0; i < keys.Length; i++) if (Regex.IsMatch(s, keys[i])) { t.Kind = TriggerKind.Event; EventPreset.All[i].Apply(t); return t; }

            // time of day
            TimeSpan time = TimeSpan.Zero;
            bool timed = false;
            Match m = Regex.Match(s, TimeRx);
            if (m.Success)
            {
                string v = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
                if (v == "midnight") time = TimeSpan.Zero;
                else if (v == "noon" || v == "midday") time = TimeSpan.FromHours(12);
                else if (!Fmt.TryTime(v, out time)) return null;
                timed = true;
                s = (s.Remove(m.Index, m.Length)).Trim(' ', ',');
            }

            // "for 2 hours"
            m = Regex.Match(s, @"\bfor (.+)$");
            if (m.Success)
            {
                string iso;
                if (!Fmt.TryDuration(m.Groups[1].Value, out iso)) return null;
                t.RepeatFor = iso;
                s = s.Remove(m.Index).Trim(' ', ',');
            }

            // "every 90 seconds", "hourly"
            s = Regex.Replace(s, @"^(repeat|run|runs)\s+", "");
            string rep = null, rest = s;
            if (Regex.IsMatch(s, @"^(hourly|every hour)\b")) { rep = "PT1H"; rest = Regex.Replace(s, @"^(hourly|every hour)", ""); }
            else if (Regex.IsMatch(s, @"^(half[- ]hourly|every half( an)? hour)\b")) { rep = "PT30M"; rest = ""; }
            else if ((m = Regex.Match(s, @"^every (minute|second)\b")).Success) { rep = m.Groups[1].Value == "minute" ? "PT1M" : "PT1S"; rest = s.Substring(m.Length); }
            else if ((m = Regex.Match(s, @"^(?:every )?((?:\d+(?:\.\d+)?\s*(?:hours?|hrs?|h|minutes?|mins?|min|m|seconds?|secs?|sec|s)\b[ ,]*(?:and )?)+)")).Success)
            { if (!Fmt.TryDuration(m.Groups[1].Value.Replace("and", " "), out rep)) return null; rest = s.Substring(m.Length); }
            if (rep != null)
            {
                rest = rest.Trim(' ', ',');
                t.Repeat = rep;
                if (Regex.IsMatch(rest, @"\bweekdays?\b|" + DayRx)) { t.Kind = TriggerKind.Weekly; t.Days = Days(rest); if (t.RepeatFor == "") t.RepeatFor = "P1D"; }
                else if (rest != "" && !Regex.IsMatch(rest, @"^(starting|from|every day|daily|all day)$")) return null;
                else if (t.RepeatFor == "") t.Kind = TriggerKind.Once;
                t.Start = DateTime.Today + time;
                return t;
            }

            t.Start = DateTime.Today + (timed ? time : TimeSpan.FromHours(9));
            if (!timed && !Regex.IsMatch(s, @"day|daily|week|month|" + DayRx)) return null;

            if ((m = Regex.Match(s, @"^every (\d+) (day|week)s?")).Success)
            {
                t.Kind = m.Groups[2].Value == "day" ? TriggerKind.Daily : TriggerKind.Weekly;
                t.Interval = Math.Max(1, int.Parse(m.Groups[1].Value));
                if (t.Kind == TriggerKind.Weekly && Regex.IsMatch(s, DayRx)) t.Days = Days(s);
                return t;
            }
            if ((m = Regex.Match(s, @"^every (\d+) months?\b(?:.*?\b(\d{1,2})(?:st|nd|rd|th)?$)?")).Success)
            {
                int step = int.Parse(m.Groups[1].Value), on = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1;
                if (step < 1 || 12 % step != 0 || on < 1 || on > 31) return null;
                t.Kind = TriggerKind.Monthly;
                t.MonthDays = new SortedSet<int> { on };
                t.Months = new SortedSet<int>(Enumerable.Range(1, 12).Where(x => (x - DateTime.Today.Month + 12) % step == 0));
                return t;
            }
            var weeks = new SortedSet<int>();
            string[] ord = { @"\b(first|1st)\b", @"\b(second|2nd)\b", @"\b(third|3rd)\b", @"\b(fourth|4th)\b", @"\blast\b" };
            for (int i = 0; i < 5; i++) if (Regex.IsMatch(s, ord[i])) weeks.Add(i + 1);
            for (int i = 0; i < 12; i++) if (Regex.IsMatch(s, @"\b" + MonthKeys[i])) { if (t.Months.Count == 12) t.Months.Clear(); t.Months.Add(i + 1); }
            if (weeks.Count > 0 && Regex.IsMatch(s, DayRx)) { t.Kind = TriggerKind.MonthlyDow; t.Weeks = weeks; t.Days = Days(s); return t; }
            if (Regex.IsMatch(s, @"\blast day\b")) { t.Kind = TriggerKind.Monthly; t.MonthDays.Clear(); t.LastDay = true; return t; }
            if (Regex.IsMatch(s, @"\bmonth|\bday \d"))
            {
                t.Kind = TriggerKind.Monthly;
                int[] n = Regex.Matches(s, @"\b(\d{1,2})(st|nd|rd|th)?\b").Cast<Match>().Select(x => int.Parse(x.Groups[1].Value)).ToArray();
                if (n.Any(x => x < 1 || x > 31)) return null;
                if (n.Length > 0) t.MonthDays = new SortedSet<int>(n);
                return t;
            }
            if (Regex.IsMatch(s, @"\bweekdays?\b|\bweekends?\b|" + DayRx)) { t.Kind = TriggerKind.Weekly; t.Days = Days(s); return t; }
            if (Regex.IsMatch(s, @"^(once )?tomorrow$")) { t.Kind = TriggerKind.Once; t.Start = t.Start.AddDays(1); return t; }
            if (Regex.IsMatch(s, @"^(once( today)?|today)$")) { t.Kind = TriggerKind.Once; if (t.Start < DateTime.Now) t.Start = t.Start.AddDays(1); return t; }
            if (Regex.IsMatch(s, @"^(weekly|every week)$")) { t.Kind = TriggerKind.Weekly; return t; }
            if (Regex.IsMatch(s, @"^(every ?day|daily|each day|)$")) return t;
            return null;
        }

        static TriggerModel Delayed(TriggerModel t, string s)
        {
            Match m = Regex.Match(s, @"(?:after|wait) (\d.*)$");
            string iso;
            if (m.Success && Fmt.TryDuration(m.Groups[1].Value, out iso)) t.Delay = iso;
            return t;
        }

        static HashSet<DayOfWeek> Days(string s)
        {
            var d = new HashSet<DayOfWeek>();
            if (Regex.IsMatch(s, @"\bweekdays?\b")) for (int i = 1; i <= 5; i++) d.Add((DayOfWeek)i);
            if (Regex.IsMatch(s, @"\bweekends?\b")) { d.Add(DayOfWeek.Saturday); d.Add(DayOfWeek.Sunday); }
            MatchCollection all = Regex.Matches(s, DayRx);
            int last = -1, end = 0;
            foreach (Match m in all)
            {
                int n = Array.IndexOf(DayKeys, m.Value.Substring(0, 3));
                // "mon-fri", "Monday to Friday"
                if (last >= 0 && Regex.IsMatch(s.Substring(end, m.Index - end), @"^\s*(-|to|through)\s*$")) for (int i = last; i != n; i = (i + 1) % 7) d.Add((DayOfWeek)i);
                d.Add((DayOfWeek)n);
                last = n; end = m.Index + m.Length;
            }
            return d;
        }
    }
}
