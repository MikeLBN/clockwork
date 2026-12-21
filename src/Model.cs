// Clockwork - the task definition (Task Scheduler XML): reading, describing in words, and editing.
// Edits change only what the user touched; everything Clockwork doesn't know about stays in the XML.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Clockwork
{
    /// <summary>Dates, times and durations in plain American English; 12 or 24 h follows Windows.</summary>
    public static class Fmt
    {
        static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        public static bool Use24h = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains("H");

        public static string Time(DateTime t) { return t.ToString(Use24h ? (t.Second == 0 ? "HH:mm" : "HH:mm:ss") : t.Second == 0 ? "h:mm tt" : "h:mm:ss tt", En); }
        public static string Date(DateTime t) { return t.Year == DateTime.Now.Year ? D(t, L.T("ddd, MMM d"), "ddd, MMM d") : D(t, L.T("MMM d, yyyy"), "MMM d, yyyy"); }
        static string D(DateTime t, string format, string english) { try { return t.ToString(format, L.Culture); } catch (FormatException) { return t.ToString(english, L.Culture); } }
        public static string FullDate(DateTime t) { return D(t, L.T("ddd, MMM d, yyyy"), "ddd, MMM d, yyyy"); }
        public static string MonthYear(DateTime t) { return D(t, L.T("MMMM yyyy"), "MMMM yyyy"); }

        public static string When(DateTime? v)
        {
            if (v == null) return "";
            DateTime t = v.Value;
            int d = (int)(t.Date - DateTime.Today).TotalDays;
            if (d == 0) return L.T("Today, {0}", Time(t));
            if (d == 1) return L.T("Tomorrow, {0}", Time(t));
            if (d == -1) return L.T("Yesterday, {0}", Time(t));
            return Date(t) + ", " + Time(t);
        }

        public static bool TryTime(string s, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            DateTime d;
            string[] f = { "H:mm", "HH:mm", "H:mm:ss", "H.mm", "Hmm", "HHmm", "%H", "h:mm tt", "h:mmtt", "h:mm:ss tt", "h:mm:sstt", "h tt", "htt" };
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
            if (t.Days > 0) p.Add(L.N(t.Days, "{0} day", "{0} days"));
            if (t.Hours > 0) p.Add(L.N(t.Hours, "{0} hour", "{0} hours"));
            if (t.Minutes > 0) p.Add(L.N(t.Minutes, "{0} minute", "{0} minutes"));
            if (t.Seconds > 0) p.Add(L.N(t.Seconds, "{0} second", "{0} seconds"));
            return p.Count == 0 ? L.N(0, "{0} second", "{0} seconds") : string.Join(" ", p.ToArray());
        }

        public static string Iso(TimeSpan t) { return XmlConvert.ToString(t); }

        /// <summary>"90 seconds", "1h 30m", "1:30:00", "2 days" to an ISO duration.</summary>
        public static bool TryDuration(string s, out string iso)
        {
            iso = null;
            s = (s ?? "").Trim().ToLower(L.Culture);
            TimeSpan t = TimeSpan.Zero;
            Match c = Regex.Match(s, @"^(\d{1,3}):([0-5]?\d)(?::([0-5]?\d))?$");
            if (c.Success) t = new TimeSpan(int.Parse(c.Groups[1].Value), int.Parse(c.Groups[2].Value), c.Groups[3].Success ? int.Parse(c.Groups[3].Value) : 0);
            else
            {
                // the units in English and in the language in use: what Duration writes can always be typed back
                var unit = new Dictionary<string, int>();
                foreach (string w in new[] { "w", "week", "weeks" }) unit[w] = 604800;
                Action<int, string, IEnumerable<string>> add = (n, more, forms) => { foreach (string w in more.Split(' ').Concat(forms.Select(f => f.Replace("{0}", "").Trim().ToLower(L.Culture)))) if (w != "" && !unit.ContainsKey(w)) unit[w] = n; };
                add(86400, "d", L.Forms("{0} day", "{0} days")); add(3600, "h hr hrs", L.Forms("{0} hour", "{0} hours"));
                add(60, "m min mins", L.Forms("{0} minute", "{0} minutes")); add(1, "s sec secs", L.Forms("{0} second", "{0} seconds"));
                string part = @"(\d{1,7}(?:[.,]\d{1,3})?|an?(?=\s))\s*(" + string.Join("|", unit.Keys.OrderByDescending(w => w.Length).Select(w => Regex.Escape(w)).ToArray()) + @")(?!\p{L})";
                if (!Regex.IsMatch(s, "^(" + part + @"[\s,]*(and\s+)?)+$")) return false;
                double sec = 0;
                foreach (Match m in Regex.Matches(s, part))
                {
                    string n = m.Groups[1].Value;
                    sec += (n[0] == 'a' ? 1 : double.Parse(n.Replace(',', '.'), CultureInfo.InvariantCulture)) * unit[m.Groups[2].Value];
                }
                if (sec > 86400.0 * 3650) return false;
                t = TimeSpan.FromSeconds(Math.Round(sec));
            }
            iso = Iso(t);
            return true;
        }

        /// <summary>"Every 15 minutes", "Every hour".</summary>
        public static string Every(string iso)
        {
            TimeSpan t = Span(iso) ?? TimeSpan.Zero;
            return t == TimeSpan.FromMinutes(1) ? L.T("Every minute") : t == TimeSpan.FromHours(1) ? L.T("Every hour") : t == TimeSpan.FromDays(1) ? L.T("Every day") : L.T("Every {0}", Duration(t));
        }

        public static string DayName(DayOfWeek d) { return L.Culture.DateTimeFormat.GetAbbreviatedDayName(d); }
        public static string MonthName(int m) { return L.Culture.DateTimeFormat.GetAbbreviatedMonthName(m); }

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
            "RandomDelay", "Subscription", "UserId", "Delay", "StateChange", "ScheduleByDay", "ScheduleByWeek", "ScheduleByMonth", "ScheduleByMonthDayOfWeek" };
        static readonly string[] TaskOrder = { "RegistrationInfo", "Triggers", "Principals", "Settings", "Data", "Actions" };
        static readonly string[] ExecOrder = { "Command", "Arguments", "WorkingDirectory" };
        static readonly string[] IdleOrder = { "Duration", "WaitTimeout", "StopOnIdleEnd", "RestartOnIdle" };
        static readonly string[] MaintenanceOrder = { "Period", "Deadline", "Exclusive" };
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
            if (parent == "IdleSettings") return IdleOrder;
            if (parent == "MaintenanceSettings") return MaintenanceOrder;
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

    /// <summary>Accounts: SIDs to names, and the current user.</summary>
    public static class Who
    {
        public const string System = "S-1-5-18";
        static readonly Dictionary<string, string> names = new Dictionary<string, string>();

        public const string LocalService = "S-1-5-19", NetworkService = "S-1-5-20";

        /// <summary>On another PC: the account you connected with there.</summary>
        public static string Remote;
        public static string MySid { get { using (var i = WindowsIdentity.GetCurrent()) return i.User.Value; } }
        public static string MyName { get { if (Remote != null) return Remote; using (var i = WindowsIdentity.GetCurrent()) return i.Name; } }
        public static string MyId { get { return Remote ?? MySid; } }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool LookupAccountName(string system, string name, byte[] sid, ref int sidLen, StringBuilder domain, ref int domainLen, out int use);

        /// <summary>0 = no such account, 1 = user, 2 = group. Finds the SID too.</summary>
        public static int Lookup(string name, out string sid)
        {
            sid = null;
            var b = new byte[256]; var d = new StringBuilder(256);
            int bl = b.Length, dl = d.Capacity, use;
            if (!LookupAccountName(Engine.Server, name.StartsWith(".\\") ? name.Substring(2) : name, b, ref bl, d, ref dl, out use)) return 0;
            sid = new SecurityIdentifier(b, 0).Value;
            return use == 2 || use == 4 || use == 5 ? 2 : 1;
        }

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
            return id.Equals(MyId, StringComparison.OrdinalIgnoreCase) || id.Equals(me, StringComparison.OrdinalIgnoreCase)
                || (id.IndexOf('\\') < 0 && id.Equals(Short(me), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>One step of a task. Programs can be edited; anything else is kept as it is.</summary>
    public class ActionModel
    {
        const string Conhost = @"%SystemRoot%\System32\conhost.exe", Headless = "--headless ";
        readonly XElement source;
        public string Command = "", Arguments = "", Dir = "";
        public bool Quiet;                  // started through conhost --headless: no console window

        public ActionModel(XElement e)
        {
            source = e;
            if (e == null || !IsProgram) return;
            Command = X.Get(e, "Command") ?? ""; Arguments = X.Get(e, "Arguments") ?? ""; Dir = X.Get(e, "WorkingDirectory") ?? "";
            Match m = Command.TrimEnd('"').EndsWith("conhost.exe", StringComparison.OrdinalIgnoreCase) ? Regex.Match(Arguments, "^--headless\\s+(?:\"([^\"]+)\"|(\\S+))\\s*(.*)$", RegexOptions.Singleline) : Match.Empty;
            if (!m.Success) return;
            Quiet = true;
            Command = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            Arguments = m.Groups[3].Value;
        }

        public bool IsProgram { get { return source == null || source.Name.LocalName == "Exec"; } }

        public XElement ToXml()
        {
            if (!IsProgram) return new XElement(source);
            var same = new ActionModel(source);
            if (source != null && same.Command == Command && same.Arguments == Arguments && same.Dir == Dir && same.Quiet == Quiet) return new XElement(source);
            XElement e = source == null ? new XElement(X.Ns + "Exec") : new XElement(source);
            X.Set(e, "Command", Quiet ? Conhost : Command);
            X.Set(e, "Arguments", Quiet ? (Headless + "\"" + Command + "\" " + Arguments).Trim() : Arguments);
            X.Set(e, "WorkingDirectory", Dir);
            return e;
        }

        public string Describe()
        {
            if (IsProgram) return (Command + " " + Arguments).Trim();
            switch (source.Name.LocalName)
            {
                case "ComHandler": return L.T("Built-in Windows component");
                case "SendEmail": return L.T("Send an e-mail (no longer supported by Windows)");
                case "ShowMessage": return L.T("Show a message (no longer supported by Windows)");
                default: return source.Name.LocalName;
            }
        }
    }

    public class TaskDoc
    {
        public readonly XDocument Doc;
        public TaskDoc(string xml)
        {
            using (var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true }))
                Doc = XDocument.Load(r);
            if (Doc.Root.Name != X.Ns + "Task") throw new FormatException(L.T("This isn't a Task Scheduler task."));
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
                + "<Principals><Principal id=\"Author\"><UserId>" + Who.MyId + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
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
                if (t.Count == 0) return L.T("Manual");
                return t.Count == 1 ? t[0].Describe() : L.T("{0}  +{1} more", t[0].Describe(), t.Count - 1);
            }
        }

        // ---- actions
        public XElement Exec
        {
            get { XElement a = Part("Actions"); return a == null ? null : a.Element(X.Ns + "Exec"); }
        }
        public int ActionCount { get { XElement a = Part("Actions"); return a == null ? 0 : a.Elements().Count(); } }
        ActionModel First { get { return ReadActions().FirstOrDefault(x => x.IsProgram); } }
        public string Command { get { ActionModel a = First; return a == null ? "" : a.Command; } }
        public string Arguments { get { ActionModel a = First; return a == null ? "" : a.Arguments; } }

        public List<ActionModel> ReadActions()
        {
            XElement a = Part("Actions");
            return a == null ? new List<ActionModel>() : a.Elements().Select(e => new ActionModel(e)).ToList();
        }
        public void WriteActions(IEnumerable<ActionModel> list)
        {
            var all = list.Select(x => x.ToXml()).ToArray();
            X.Child(Root, "Actions").ReplaceNodes(all);
        }
        public void SetExec(string command, string args, string dir) { WriteActions(new[] { new ActionModel(null) { Command = command, Arguments = args ?? "", Dir = dir ?? "" } }); }
        public List<string> Actions { get { return ReadActions().Select(a => a.Describe()).ToList(); } }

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
                if (u == Who.LocalService || u.EndsWith("LOCAL SERVICE", StringComparison.OrdinalIgnoreCase)) return "localservice";
                if (u == Who.NetworkService || u.EndsWith("NETWORK SERVICE", StringComparison.OrdinalIgnoreCase)) return "networkservice";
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
                p.Add(new XElement(X.Ns + "UserId", value == "system" ? Who.System : value == "localservice" ? Who.LocalService : value == "networkservice" ? Who.NetworkService : Who.MyId));
                if (!value.EndsWith("service") && value != "system") p.Add(new XElement(X.Ns + "LogonType", value == "s4u" ? "S4U" : value == "password" ? "Password" : "InteractiveToken"));
                p.Add(new XElement(X.Ns + "RunLevel", high ? "HighestAvailable" : "LeastPrivilege"));
            }
        }
        /// <summary>Another user or a group. logon: InteractiveToken, S4U or Password; ignored for groups.</summary>
        public void SetOther(string id, bool group, string logon)
        {
            XElement p = Principal;
            bool high = Highest;
            p.RemoveNodes();
            p.Add(new XElement(X.Ns + (group ? "GroupId" : "UserId"), id));
            if (!group) p.Add(new XElement(X.Ns + "LogonType", logon));
            p.Add(new XElement(X.Ns + "RunLevel", high ? "HighestAvailable" : "LeastPrivilege"));
        }
        public string RunsAs
        {
            get
            {
                string g = GroupId, u = UserId, a = Account;
                string s = g != "" ? L.T("Any member of {0}", Who.Short(g)) : a == "system" ? L.T("Windows (SYSTEM account)") : a == "localservice" ? L.T("Local Service") : a == "networkservice" ? L.T("Network Service")
                    : a == "me" ? L.T("You, while signed in") : a == "s4u" || a == "password" ? L.T("You, even when signed out")
                    : u == "" ? L.T("Not set") : Who.Short(u);
                return Highest && a != "system" ? L.T("{0}, as administrator", s) : s;
            }
        }

        // ---- settings
        public bool Enabled { get { return X.Bool(Settings, "Enabled", true); } set { SetBool("Enabled", value, true); } }
        public bool Hidden { get { return X.Bool(Settings, "Hidden", false); } set { SetBool("Hidden", value, false); } }
        public bool CatchUp { get { return X.Bool(Settings, "StartWhenAvailable", false); } set { SetBool("StartWhenAvailable", value, false); } }
        public bool Wake { get { return X.Bool(Settings, "WakeToRun", false); } set { SetBool("WakeToRun", value, false); } }
        public bool NeedNetwork { get { return X.Bool(Settings, "RunOnlyIfNetworkAvailable", false); } set { SetBool("RunOnlyIfNetworkAvailable", value, false); } }
        public bool OnlyPluggedIn { get { return X.Bool(Settings, "DisallowStartIfOnBatteries", true); } set { SetBool("DisallowStartIfOnBatteries", value, true); } }
        public bool StopOnBattery { get { return X.Bool(Settings, "StopIfGoingOnBatteries", true); } set { SetBool("StopIfGoingOnBatteries", value, true); } }
        public bool AllowManual { get { return X.Bool(Settings, "AllowStartOnDemand", true); } set { SetBool("AllowStartOnDemand", value, true); } }
        public bool AllowKill { get { return X.Bool(Settings, "AllowHardTerminate", true); } set { SetBool("AllowHardTerminate", value, true); } }
        public bool NotInRemoteApp { get { return X.Bool(Settings, "DisallowStartOnRemoteAppSession", false); } set { SetBool("DisallowStartOnRemoteAppSession", value, false); if (value) AtLeast(3); } }
        public bool Volatile { get { return X.Bool(Settings, "Volatile", false); } set { SetBool("Volatile", value, false); if (value) AtLeast(4); } }
        public bool OnlyIdle { get { return X.Bool(Settings, "RunOnlyIfIdle", false); } set { SetBool("RunOnlyIfIdle", value, false); } }
        XElement Idle { get { return Settings.Element(X.Ns + "IdleSettings"); } }
        public string IdleFor { get { return X.Get(Idle, "Duration") ?? "PT10M"; } set { if (value != IdleFor) X.Set(X.Child(Settings, "IdleSettings"), "Duration", value); } }
        public string IdleWait { get { return X.Get(Idle, "WaitTimeout") ?? "PT1H"; } set { if (value != IdleWait) X.Set(X.Child(Settings, "IdleSettings"), "WaitTimeout", value); } }
        public bool IdleStop { get { return X.Bool(Idle, "StopOnIdleEnd", true); } set { if (value != IdleStop) X.Set(X.Child(Settings, "IdleSettings"), "StopOnIdleEnd", value); } }
        public bool IdleRestart { get { return X.Bool(Idle, "RestartOnIdle", false); } set { if (value != IdleRestart) X.Set(X.Child(Settings, "IdleSettings"), "RestartOnIdle", value); } }
        public string Priority { get { return X.Get(Settings, "Priority") ?? "7"; } set { if (value != Priority) X.Set(Settings, "Priority", value); } }
        /// <summary>"" = keep it.</summary>
        public string DeleteAfter { get { return X.Get(Settings, "DeleteExpiredTaskAfter") ?? ""; } set { if (value != DeleteAfter) X.Set(Settings, "DeleteExpiredTaskAfter", value); } }

        /// <summary>"{id}|name" of the one network it may run on, "" = any.</summary>
        public string Network
        {
            get { XElement n = Settings.Element(X.Ns + "NetworkSettings"); return n == null || X.Get(n, "Id") == null ? "" : X.Get(n, "Id") + "|" + X.Get(n, "Name"); }
            set
            {
                if (value == Network) return;
                X.Set(Settings, "NetworkSettings", null);
                if (value == "") return;
                string[] p = value.Split(new[] { '|' }, 2);
                Settings.Add(new XElement(X.Ns + "NetworkSettings", new XElement(X.Ns + "Name", p[1]), new XElement(X.Ns + "Id", p[0])));
            }
        }

        XElement Maintenance { get { return Settings.Element(X.Ns + "MaintenanceSettings"); } }
        /// <summary>How often automatic maintenance should run it, "" = it doesn't.</summary>
        public string MaintainEvery
        {
            get { return X.Get(Maintenance, "Period") ?? ""; }
            set
            {
                if (value == MaintainEvery) return;
                if (value == "") { X.Set(Settings, "MaintenanceSettings", null); return; }
                X.Set(X.Child(Settings, "MaintenanceSettings"), "Period", value);
                AtLeast(4);
            }
        }
        public string MaintainBy { get { return X.Get(Maintenance, "Deadline") ?? ""; } set { if (value != MaintainBy) X.Set(X.Child(Settings, "MaintenanceSettings"), "Deadline", value); } }

        /// <summary>The oldest Windows this task is written for: 1.2 = Vista ... 1.6 = Windows 10.</summary>
        public string Version { get { return (string)Root.Attribute("version") ?? "1.0"; } set { if (value != Version) Root.SetAttributeValue("version", value); } }
        void AtLeast(int minor) { int n; if (!Version.StartsWith("1.") || !int.TryParse(Version.Substring(2), out n) || n < minor) Version = "1." + minor; }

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
        int Retries { get { int n; int.TryParse(Retry.Substring(Retry.IndexOf('|') + 1), out n); return n; } }
        void SetBool(string name, bool value, bool def) { if (X.Bool(Settings, name, def) != value) X.Set(Settings, name, value); }

        string PriorityText { get { int p; int.TryParse(Priority, out p); return p == 0 ? L.T("Realtime") : p == 1 ? L.T("High") : p <= 3 ? L.T("Above normal") : p <= 6 ? L.T("Normal") : p <= 8 ? L.T("Below normal") : L.T("Lowest"); } }

        /// <summary>The next runs of all timed triggers together.</summary>
        public static List<DateTime> NextRuns(IEnumerable<TriggerModel> triggers, DateTime now, int count)
        {
            return triggers.SelectMany(t => t.Next(now).Take(count)).Distinct().OrderBy(d => d).Take(count).ToList();
        }

        public List<string> Conditions
        {
            get
            {
                var l = new List<string>();
                if (OnlyPluggedIn) l.Add(L.T("Only while plugged in"));
                if (NeedNetwork) l.Add(Network == "" ? L.T("Only with a network connection") : L.T("Only on the network \"{0}\"", Network.Split('|')[1]));
                if (OnlyIdle) l.Add(L.T("Only while the PC is idle"));
                if (MaintainEvery != "") l.Add(L.T("Part of automatic maintenance, {0}", L.Lower(Fmt.Every(MaintainEvery))));
                if (Priority != "7") l.Add(L.T("{0} priority", PriorityText));
                if (Overlap != "IgnoreNew") l.Add(Overlap == "Parallel" ? L.T("Several copies may run at once") : Overlap == "Queue" ? L.T("Waits for the previous run") : L.T("Replaces the previous run"));
                if (DeleteAfter != "") l.Add(L.T("Deletes itself after it expires"));
                if (Volatile) l.Add(L.T("Gone after a restart"));
                if (!AllowManual) l.Add(L.T("Can't be started by hand"));
                if (Wake) l.Add(L.T("Wakes the computer"));
                if (CatchUp) l.Add(L.T("Catches up after a missed start"));
                if (Retry != "") l.Add(L.N(Retries, "Retries {0} time, {1}", "Retries {0} times, {1}", L.Lower(Fmt.Every(Retry.Split('|')[0]))));
                TimeSpan? t = Fmt.Span(TimeLimit);
                if (t != null && t.Value > TimeSpan.Zero) l.Add(L.T("Stopped if it runs longer than {0}", Fmt.Duration(t.Value)));
                return l;
            }
        }
    }
}
