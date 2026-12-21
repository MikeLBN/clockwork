// Clockwork - updates itself from the newest GitHub release.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Clockwork
{
    public class Release { public Version Version; public string Url, Sha256, Notes; }

    public static class Updater
    {
        const string Repo = "MikeLBN/clockwork";

        public static Version Current { get { return new Version(Program.Version); } }
        public static string ExePath { get { return Process.GetCurrentProcess().MainModule.FileName; } }

        class Client : WebClient
        {
            protected override WebRequest GetWebRequest(Uri u)
            {
                WebRequest r = base.GetWebRequest(u);
                r.Timeout = 20000;
                var h = r as HttpWebRequest;
                if (h != null) h.UserAgent = "Clockwork";
                return r;
            }
        }

        /// <summary>The newest release. Throws when GitHub can't be reached.</summary>
        public static Release Latest()
        {
            using (var c = new Client { Encoding = Encoding.UTF8 }) return Parse(c.DownloadString("https://api.github.com/repos/" + Repo + "/releases/latest"));
        }

        public static Release Parse(string json)
        {
            XElement x;
            using (XmlDictionaryReader r = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), XmlDictionaryReaderQuotas.Max)) x = XElement.Load(r);
            Match v = Regex.Match((string)x.Element("tag_name") ?? "", @"^v(\d+\.\d+\.\d+)$");
            XElement a = x.Elements("assets").Elements("item").FirstOrDefault(i => (string)i.Element("name") == "Clockwork.exe");
            string url = a == null ? "" : (string)a.Element("browser_download_url") ?? "", sha = a == null ? "" : (string)a.Element("digest") ?? "";
            if (!v.Success || !url.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(sha, "^sha256:[0-9a-f]{64}$"))
                throw new InvalidDataException(L.T("The newest release on GitHub isn't complete yet. Try again in a few minutes."));
            return new Release { Version = new Version(v.Groups[1].Value), Url = url, Sha256 = sha.Substring(7), Notes = ((string)x.Element("body") ?? "").Trim() };
        }

        /// <summary>Downloads next to the program, checks the file, then swaps. The running program is renamed, not overwritten:
        /// Windows allows that. If anything goes wrong, the old one stays in place.</summary>
        public static void Install(Release r, string exe)
        {
            string fresh = exe + ".new", old = exe + ".old-" + DateTime.Now.Ticks;
            try
            {
                using (File.Create(fresh)) { }          // fails here, before the download, if the folder is protected
                using (var c = new Client()) c.DownloadFile(r.Url, fresh);
                using (var s = File.OpenRead(fresh)) using (var h = SHA256.Create())
                    if (BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant() != r.Sha256) throw new InvalidDataException(L.T("The download was damaged. Try again."));
                File.Move(exe, old);
                try { File.Move(fresh, exe); }
                catch { File.Move(old, exe); throw; }
                MoveFileEx(old, null, 4);               // in a protected folder: removed at the next restart
            }
            finally { try { File.Delete(fresh); } catch (Exception) { } }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string from, string to, int flags);

        /// <summary>Installs; asks for administrator permission only when the folder needs it. False: the user said no.</summary>
        public static bool InstallHere(Release r)
        {
            try { Install(r, ExePath); return true; }
            catch (UnauthorizedAccessException) { if (Engine.IsAdmin) throw; }
            try
            {
                // the elevated copy downloads and checks the file itself, so nothing can slip it another one
                using (Process p = Process.Start(new ProcessStartInfo(ExePath, "--update") { Verb = "runas", UseShellExecute = true }))
                {
                    p.WaitForExit();
                    if (p.ExitCode != 0) throw new IOException(L.T("Clockwork couldn't be replaced in its folder."));
                    return true;
                }
            }
            catch (Win32Exception e) { if (e.NativeErrorCode == 1223) return false; throw; }
        }

        /// <summary>Clockwork.exe --update: no window. 0 = updated or already current, 1 = failed.</summary>
        public static int Silent()
        {
            try
            {
                Release r = Latest();
                if (r.Version > Current) Install(r, ExePath);
                return 0;
            }
            catch (Exception) { return 1; }
        }

        /// <summary>Removes the previous version once it has closed.</summary>
        public static void CleanUp()
        {
            string exe = ExePath;
            Task.Run(() =>
            {
                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        string[] old = Directory.GetFiles(Path.GetDirectoryName(exe), Path.GetFileName(exe) + ".old-*");
                        if (old.Length == 0) return;
                        foreach (string f in old) try { File.Delete(f); } catch (Exception) { }
                    }
                    catch (Exception) { return; }
                    Thread.Sleep(2000);
                }
            });
        }
    }
}
