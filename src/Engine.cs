// Clockwork - talks to the Windows Task Scheduler service (its COM API) and reads its history from the event log.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace Clockwork
{
    public class TaskInfo
    {
        public string Path, Name, Folder, Xml;
        public int State;               // 1 disabled, 2 queued, 3 ready, 4 running
        public bool Enabled;
        public DateTime? LastRun, NextRun;
        public int LastResult;
    }

    public class Snapshot
    {
        public List<TaskInfo> Tasks = new List<TaskInfo>();
        public List<string> Folders = new List<string>();
    }

    public class RunRecord
    {
        public DateTime When;
        public DateTime? End;
        public int? Result;
        public string Note;             // set when it isn't an ordinary run
        public bool Bad;
        public string WhenText { get { return Fmt.When(When); } }
        public string Text
        {
            get
            {
                if (Note != null) return Note;
                if (End == null) return L.T("Started");
                TimeSpan t = End.Value - When;
                return L.T("{0} in {1}", Bad ? Results.Describe(Result ?? 0) : L.T("Finished"), t.TotalSeconds < 1 ? L.T("under a second") : Fmt.Duration(TimeSpan.FromSeconds(Math.Floor(t.TotalSeconds))));
            }
        }
        public string Kind { get { return Bad ? "bad" : Note != null || End == null ? "off" : "ok"; } }
    }

    public class History { public bool On; public string Error; public List<RunRecord> Runs = new List<RunRecord>(); }

    /// <summary>What a task's last result code means.</summary>
    public static class Results
    {
        public const int NeverRan = 0x41303, Running = 0x41301;

        public static bool IsBad(int code, string command)
        {
            if (code == 0 || (code >= 0x41300 && code <= 0x41308 && code != 0x41306) || code == 0x41325) return false;
            // robocopy says "files were copied" with 1-7; only 8 and up are errors
            if (code > 0 && code < 8 && IsRobocopy(command)) return false;
            return true;
        }

        static bool IsRobocopy(string command)
        {
            string c = (command ?? "").Trim('"', ' ').ToLowerInvariant();
            c = c.Substring(c.LastIndexOf('\\') + 1);
            return c == "robocopy" || c == "robocopy.exe";
        }

        public static string Describe(int code)
        {
            switch (unchecked((uint)code))
            {
                case 0: return L.T("Succeeded");
                case 0x41300: return L.T("Ready");
                case 0x41301: return L.T("Running");
                case 0x41302: return L.T("Disabled");
                case 0x41303: return L.T("Never run");
                case 0x41304: return L.T("No more runs scheduled");
                case 0x41305: return L.T("Not fully set up");
                case 0x41306: return L.T("Stopped by a user");
                case 0x41307: return L.T("No active triggers");
                case 0x41325: return L.T("Queued");
                case 0x8004131F: return L.T("Already running");
                case 0x80041326: return L.T("Task is disabled");
                case 0x800710E0: return L.T("Refused: conditions not met");
                case 0xC000013A: return L.T("Closed before it finished");
                case 0xC0000005: return L.T("Crashed (access violation)");
                case 0xC0000142: return L.T("Couldn't start (0xC0000142)");
                case 0xE0434352: return L.T("Crashed (.NET error)");
                case 0x80070002: return L.T("File not found");
                case 0x80070003: return L.T("Folder not found");
                case 0x80070005: return L.T("Access denied");
                case 0x8007010B: return L.T("Start-in folder is not valid");
                case 0x800704DD: return L.T("User not signed in");
                case 0x8007052E: return L.T("Wrong user name or password");
                case 0x40010004: return L.T("Closed when Windows shut down");
            }
            if ((code & 0xFFFF0000) == 0x80070000) return new Win32Exception(code & 0xFFFF).Message;
            if (code > 0 && code < 65536) return L.T("Exit code {0}", code);
            return L.T("Error {0}", "0x" + code.ToString("X8"));
        }
    }

    public static class Engine
    {
        public const int AccessDenied = unchecked((int)0x80070005), Cancelled = unchecked((int)0x800704C7);

        public static bool IsAdmin
        {
            get { using (var i = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(i).IsInRole(WindowsBuiltInRole.Administrator); }
        }

        /// <summary>Another PC, or null for this one. The password lives only in memory.</summary>
        public static string Server;
        static string User, Domain, Password;

        /// <summary>Switches to another PC (null: back to this one). Throws, and stays where it was, if that fails.</summary>
        public static void Use(string server, string user, string password)
        {
            string s = Server, u = User, d = Domain, p = Password, r = Who.Remote;
            Server = string.IsNullOrWhiteSpace(server) ? null : server.Trim().TrimStart('\\');
            string[] a = (user ?? "").Trim().Split(new[] { '\\' }, 2);
            User = Server == null || a[a.Length - 1] == "" ? null : a[a.Length - 1];
            Domain = User == null ? null : a.Length == 2 && a[0] != "." ? a[0] : Server;
            Password = User == null ? null : password;
            try
            {
                dynamic c = Connect();
                Who.Remote = Server == null ? null : (string)c.ConnectedDomain + "\\" + (string)c.ConnectedUser;
            }
            catch (Exception) { Server = s; User = u; Domain = d; Password = p; Who.Remote = r; throw; }
        }

        static dynamic Connect()
        {
            dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            if (Server == null) s.Connect(); else s.Connect(Server, User, Domain, Password);
            return s;
        }

        static dynamic Find(string path) { return Connect().GetFolder("\\").GetTask(path); }

        /// <summary>Every task the user may see. Definitions already in 'known' aren't read again.</summary>
        public static Snapshot Load(IDictionary<string, string> known)
        {
            var snap = new Snapshot();
            Walk(Connect().GetFolder("\\"), snap, known);
            return snap;
        }

        /// <summary>Which tasks are running: cheap enough to ask every few seconds.</summary>
        public static string Running()
        {
            var l = new List<string>();
            foreach (dynamic t in Connect().GetRunningTasks(1)) try { l.Add((string)t.Path); } catch (Exception) { }
            l.Sort(StringComparer.Ordinal);
            return string.Join("|", l.ToArray());
        }

        static void Walk(dynamic folder, Snapshot snap, IDictionary<string, string> known)
        {
            string fp = folder.Path;
            snap.Folders.Add(fp);
            try
            {
                foreach (dynamic t in folder.GetTasks(1))
                    try
                    {
                        var i = new TaskInfo();
                        i.Path = t.Path; i.Name = t.Name; i.Folder = fp;
                        i.State = (int)t.State; i.Enabled = t.Enabled;
                        i.LastRun = Real(t, true); i.NextRun = Real(t, false);
                        i.LastResult = (int)t.LastTaskResult;
                        string x;
                        if (known == null || !known.TryGetValue(i.Path, out x)) x = t.Xml;
                        i.Xml = x;
                        snap.Tasks.Add(i);
                    }
                    catch (Exception) { }        // one unreadable task mustn't hide the others
            }
            catch (Exception) { }
            try { foreach (dynamic f in folder.GetFolders(0)) Walk(f, snap, known); } catch (Exception) { }
        }

        static DateTime? Real(dynamic t, bool last)
        {
            try { DateTime d = last ? t.LastRunTime : t.NextRunTime; return d.Year < 2000 ? (DateTime?)null : d; }
            catch (Exception) { return null; }
        }

        public static TaskInfo Get(string path)
        {
            dynamic t = Find(path);
            string full = t.Path, dir = full.Substring(0, full.LastIndexOf('\\'));
            return new TaskInfo { Path = full, Folder = dir == "" ? "\\" : dir, Name = t.Name, Xml = t.Xml, State = (int)t.State, Enabled = t.Enabled,
                LastRun = Real(t, true), NextRun = Real(t, false), LastResult = (int)t.LastTaskResult };
        }

        // ---- changes. Each returns 0 or an HRESULT.

        public static int Do(string op, string path, string xml, string user, string password)
        {
            try
            {
                switch (op)
                {
                    case "run": Find(path).Run(null); break;
                    case "stop": Find(path).Stop(0); break;
                    case "enable": Find(path).Enabled = true; break;
                    case "disable": Find(path).Enabled = false; break;
                    case "delete": Connect().GetFolder("\\").DeleteTask(path, 0); break;
                    case "mkdir": Connect().GetFolder("\\").CreateFolder(path, null); break;
                    case "rmdir": Connect().GetFolder("\\").DeleteFolder(path, 0); break;
                    case "history": using (EventLogSession ses = Session()) using (var c = new EventLogConfiguration(LogName, ses)) { c.IsEnabled = true; c.SaveChanges(); } break;
                    case "save": case "create": Register(path, xml, op == "create", user, password); break;
                    default: return unchecked((int)0x80070057);
                }
                return 0;
            }
            catch (UnauthorizedAccessException) { return AccessDenied; }
            catch (Exception e) { LastError = e.Message.Trim(); return e.HResult == 0 ? unchecked((int)0x80004005) : e.HResult; }
        }

        /// <summary>Message of the last failed Do: for XML mistakes it names the line and the element.</summary>
        public static string LastError = "";

        static void Register(string path, string xml, bool create, string user, string password)
        {
            var doc = new TaskDoc(xml);
            string lt = doc.LogonType;
            int logon = doc.GroupId != "" ? 4 : lt == "S4U" ? 2 : lt == "Password" ? 1 : lt == "InteractiveTokenOrPassword" ? 6
                : lt == "InteractiveToken" ? 3 : doc.Account == "system" || doc.Account.EndsWith("service") ? 5 : 3;
            object u = string.IsNullOrEmpty(password) ? null : user, p = string.IsNullOrEmpty(password) ? null : password;
            if (logon == 6 && p == null) logon = 3;
            Connect().GetFolder("\\").RegisterTask(path, doc.Xml, create ? 2 : 6, u, p, logon, null);
        }

        /// <summary>Tries as the current user; whatever Windows refuses is done once more by an elevated copy (one UAC prompt).</summary>
        public static int Change(string op, IList<string> paths, string xml, string user, string password)
        {
            LastError = "";
            var denied = new List<string>();
            int bad = 0;
            foreach (string p in paths)
            {
                int hr = Do(op, p, xml, user, password);
                if (hr == AccessDenied) denied.Add(p); else if (hr != 0) bad = hr;
            }
            if (denied.Count == 0) return bad;
            if (IsAdmin || Server != null || !string.IsNullOrEmpty(password)) return AccessDenied;   // a password never goes on a command line
            int e = Elevate(op, denied, xml);
            return e != 0 ? e : bad;
        }

        static int Elevate(string op, List<string> paths, string xml)
        {
            string all = string.Join("\n", paths.ToArray()) + "\0" + (xml ?? "");
            var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--do " + op + " " + Pack(all))
            { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            if (psi.Arguments.Length > 30000) return AccessDenied;
            try
            {
                using (Process p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception w) { return w.NativeErrorCode == 1223 ? Cancelled : unchecked((int)0x80070000) | w.NativeErrorCode; }
        }

        /// <summary>The elevated side of Elevate.</summary>
        public static int Elevated(string op, string packed)
        {
            string[] a = Unpack(packed).Split(new[] { '\0' }, 2);
            int bad = 0;
            foreach (string p in a[0].Split('\n')) { int hr = Do(op, p, a[1], null, null); if (hr != 0) bad = hr; }
            return bad;
        }

        public static string Pack(string s)
        {
            using (var ms = new MemoryStream())
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                using (var z = new DeflateStream(ms, CompressionMode.Compress, true)) z.Write(b, 0, b.Length);
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        public static string Unpack(string s)
        {
            using (var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(s)), CompressionMode.Decompress))
            using (var r = new StreamReader(z, Encoding.UTF8)) return r.ReadToEnd();
        }

        public static string Explain(int hr)
        {
            switch (unchecked((uint)hr))
            {
                case 0x80070005: return Server != null ? L.T("{0} didn't allow this. Connect with an account that is an administrator there.", Server) : L.T("Windows didn't allow this. Restart Clockwork as administrator and try again.");
                case 0x80070002: return L.T("The task no longer exists.");
                case 0x800700B7: return L.T("A task with this name already exists in that folder.");
                case 0x8007007B: return L.T("The name contains characters Windows doesn't allow.");
                case 0x8007052E: return L.T("The password isn't right.");
                case 0x80070569: return L.T("This account isn't allowed to run tasks while signed out (it needs the \"Log on as a batch job\" right).");
                case 0x80041326: return L.T("The task is turned off. Turn it on first.");
                case 0x80070091: return L.T("The folder isn't empty.");
                case 0x80070534: case 0x80070525: return L.T("Windows doesn't know this account.");
                case 0x80041318: case 0x8004131A: case 0x80041316: case 0x80041319:
                    return L.T("Task Scheduler didn't accept the definition: {0}", LastError);
            }
            string m = LastError;
            if (string.IsNullOrEmpty(m)) m = (hr & 0xFFFF0000) == 0x80070000 ? new Win32Exception(hr & 0xFFFF).Message : L.T("Task Scheduler reported an error.");
            return m + " (0x" + hr.ToString("X8") + ")";
        }

        // ---- history

        const string LogName = "Microsoft-Windows-TaskScheduler/Operational";

        static EventLogSession Session()
        {
            if (Server == null) return new EventLogSession();
            if (User == null) return new EventLogSession(Server);
            var pw = new System.Security.SecureString();
            foreach (char c in Password ?? "") pw.AppendChar(c);
            return new EventLogSession(Server, Domain, User, pw, SessionAuthentication.Default);
        }

        /// <summary>Is Windows recording what tasks do? Needed for history and for "after another task".</summary>
        public static bool HistoryOn()
        {
            try { using (EventLogSession s = Session()) using (var c = new EventLogConfiguration(LogName, s)) return c.IsEnabled; } catch (Exception) { return true; }
        }

        /// <summary>Names of the event logs on the PC, for picking one.</summary>
        public static List<string> Logs()
        {
            try { using (EventLogSession s = Session()) return s.GetLogNames().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(); } catch (Exception) { return new List<string>(); }
        }

        /// <summary>Networks this PC has been on: id, name.</summary>
        public static List<KeyValuePair<string, string>> Networks()
        {
            var l = new List<KeyValuePair<string, string>>();
            if (Server == null) try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList\Profiles"))
                    foreach (string id in k.GetSubKeyNames()) using (var n = k.OpenSubKey(id)) l.Add(new KeyValuePair<string, string>(id, (n.GetValue("ProfileName") as string) ?? id));
            }
            catch (Exception) { }
            return l.OrderBy(x => x.Value, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static History ReadHistory(string path)
        {
            var h = new History();
            try
            {
                EventLogSession ses = Session();
                using (var c = new EventLogConfiguration(LogName, ses)) h.On = c.IsEnabled;
                var q = new EventLogQuery(LogName, PathType.LogName, "*[EventData[Data[@Name='TaskName']=\"" + path + "\"]]") { ReverseDirection = true, Session = ses };
                var runs = new Dictionary<string, RunRecord>();
                using (var r = new EventLogReader(q))
                {
                    EventRecord e;
                    for (int n = 0; n < 400 && (e = r.ReadEvent()) != null; n++)
                        using (e) Add(h.Runs, runs, e);
                }
            }
            catch (EventLogNotFoundException) { }
            catch (UnauthorizedAccessException) { h.Error = L.T("Windows only lets administrators read this task's history."); }
            catch (EventLogException x) { h.Error = x.Message; }
            h.Runs = h.Runs.Where(r => r.When != DateTime.MinValue).OrderByDescending(r => r.When).Take(30).ToList();
            return h;
        }

        static void Add(List<RunRecord> list, Dictionary<string, RunRecord> runs, EventRecord e)
        {
            DateTime at = e.TimeCreated ?? DateTime.MinValue;
            var d = new Dictionary<string, string>();
            XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
            foreach (XElement x in XElement.Parse(e.ToXml()).Descendants(ns + "Data"))
                if (x.Attribute("Name") != null) d[x.Attribute("Name").Value] = x.Value;
            string id, code;
            if (!d.TryGetValue("InstanceId", out id)) d.TryGetValue("TaskInstanceId", out id);
            int result = 0;
            bool has = d.TryGetValue("ResultCode", out code) && ParseCode(code, out result);
            switch (e.Id)
            {
                case 100: Run(list, runs, id).When = at; break;
                case 102: Run(list, runs, id).End = at; break;
                case 201: case 203:
                    if (!has) break;
                    // "action completed" wraps the exit code in an HRESULT: 3 is logged as 0x80070003
                    if (e.Id == 201 && (result & 0xFFFF0000) == 0x80070000) result &= 0xFFFF;
                    RunRecord r = Run(list, runs, id);
                    string cmd;
                    d.TryGetValue("ActionName", out cmd);
                    if (r.Result == null || Results.IsBad(result, cmd)) r.Result = result;
                    r.Bad |= Results.IsBad(result, cmd);
                    if (e.Id == 203 && r.End == null) r.End = at;
                    break;
                case 101: list.Add(new RunRecord { When = at, Bad = true, Note = L.T("Couldn't start: {0}", Results.Describe(result)) }); break;
                case 111: list.Add(new RunRecord { When = at, Note = L.T("Stopped") }); break;
                case 322: list.Add(new RunRecord { When = at, Note = L.T("Skipped: still running") }); break;
                case 329: list.Add(new RunRecord { When = at, Bad = true, Note = L.T("Stopped: ran too long") }); break;
                case 332: list.Add(new RunRecord { When = at, Note = L.T("Skipped: user not signed in") }); break;
                case 140: list.Add(new RunRecord { When = at, Note = L.T("Task changed") }); break;
                case 106: list.Add(new RunRecord { When = at, Note = L.T("Task created") }); break;
            }
        }

        static bool ParseCode(string s, out int v)
        {
            uint u;
            bool ok = s.StartsWith("0x") ? uint.TryParse(s.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out u) : uint.TryParse(s, out u);
            v = unchecked((int)u);
            return ok;
        }

        static RunRecord Run(List<RunRecord> list, Dictionary<string, RunRecord> runs, string id)
        {
            RunRecord r;
            if (!runs.TryGetValue(id ?? "", out r)) { r = new RunRecord(); runs[id ?? ""] = r; list.Add(r); }
            return r;
        }
    }
}
