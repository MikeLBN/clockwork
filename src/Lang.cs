// Clockwork - languages. The English text in the code is the key; lang\<code>.json holds a translation of it.
// Anything a translation lacks is shown in English. See TRANSLATING.md.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Clockwork
{
    public static class L
    {
        const string Key = @"HKEY_CURRENT_USER\Software\Clockwork";
        static Dictionary<string, string[]> strings = new Dictionary<string, string[]>();
        public static string Code = "en";
        public static CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

        /// <summary>Translates a text and fills in {0}, {1} ...</summary>
        public static string T(string s, params object[] a)
        {
            string[] t;
            return Fill(strings.TryGetValue(s, out t) ? t[0] : s, s, a);
        }

        /// <summary>A text that depends on a number. {0} is the number; the rest are {1}, {2} ...</summary>
        public static string N(int n, string one, string many, params object[] a)
        {
            object[] all = new object[] { n }.Concat(a).ToArray();
            string english = n == 1 ? one : many;
            string[] t;
            return Fill(strings.TryGetValue(many, out t) ? t[Math.Min(Form(Code, n), t.Length - 1)] : english, english, all);
        }

        /// <summary>Marks a text that is translated later, where it is shown.</summary>
        public static string K(string s) { return s; }

        static string Fill(string s, string english, object[] a)
        {
            if (a.Length == 0) return s;
            try { return string.Format(s, a); } catch (FormatException) { return string.Format(english, a); }
        }

        /// <summary>"Every hour" to "every hour", for the middle of a sentence.</summary>
        public static string Lower(string s) { return s == "" ? s : Culture.TextInfo.ToLower(s[0]) + s.Substring(1); }

        /// <summary>All forms of a numbered text, English included.</summary>
        public static IEnumerable<string> Forms(string one, string many)
        {
            string[] t;
            var l = new List<string> { one, many };
            if (strings.TryGetValue(many, out t)) l.AddRange(t);
            return l;
        }

        /// <summary>Which plural form a number takes, in the order translators list them.</summary>
        public static int Form(string code, int n)
        {
            int d = n % 10, h = n % 100;
            bool few = d >= 2 && d <= 4 && (h < 12 || h > 14);
            switch (code.Split('-')[0])
            {
                case "ja": case "zh": case "ko": case "vi": case "th": case "id": case "ms": return 0;
                case "fr": return n <= 1 ? 0 : 1;
                case "pt": return code == "pt-PT" ? (n == 1 ? 0 : 1) : (n <= 1 ? 0 : 1);
                case "pl": return n == 1 ? 0 : few ? 1 : 2;
                case "cs": case "sk": return n == 1 ? 0 : n >= 2 && n <= 4 ? 1 : 2;
                case "ru": case "uk": case "be": case "sr": case "hr": case "bs": return d == 1 && h != 11 ? 0 : few ? 1 : 2;
                case "lt": return d == 1 && h != 11 ? 0 : d >= 2 && (h < 10 || h >= 20) ? 1 : 2;
                case "lv": return d == 1 && h != 11 ? 0 : n != 0 ? 1 : 2;
                case "ro": return n == 1 ? 0 : n == 0 || (h > 0 && h < 20) ? 1 : 2;
                case "sl": return h == 1 ? 0 : h == 2 ? 1 : h == 3 || h == 4 ? 2 : 3;
                case "ar": return n == 0 ? 0 : n == 1 ? 1 : n == 2 ? 2 : h >= 3 && h <= 10 ? 3 : h >= 11 ? 4 : 5;
                default: return n == 1 ? 0 : 1;
            }
        }

        // ---- files

        static string Folder { get { return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "lang"); } }

        /// <summary>Code to name of every language there is: built in, or a file in a "lang" folder next to Clockwork.</summary>
        public static SortedDictionary<string, string> Available()
        {
            var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "en", "English" } };
            var codes = new HashSet<string>(typeof(L).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("lang.")).Select(n => n.Substring(5, n.Length - 10)), StringComparer.OrdinalIgnoreCase);
            try { foreach (string f in Directory.GetFiles(Folder, "*.json")) if (!Path.GetFileName(f).StartsWith("_")) codes.Add(Path.GetFileNameWithoutExtension(f)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            foreach (string c in codes)
            {
                string name = null;
                try { using (Stream s = Open(c)) name = (string)Json(s).Element("language"); } catch (Exception) { continue; }     // a broken file isn't offered
                all[c] = string.IsNullOrWhiteSpace(name) ? c : name;
            }
            return all;
        }

        static Stream Open(string code)
        {
            string f = Path.Combine(Folder, code + ".json");
            if (File.Exists(f)) return File.OpenRead(f);
            string r = typeof(L).Assembly.GetManifestResourceNames().FirstOrDefault(n => n.Equals("lang." + code + ".json", StringComparison.OrdinalIgnoreCase));
            return r == null ? null : typeof(L).Assembly.GetManifestResourceStream(r);
        }

        static XElement Json(Stream s)
        {
            string text;
            using (var r = new StreamReader(s, Encoding.UTF8)) text = r.ReadToEnd();
            using (XmlDictionaryReader x = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text), XmlDictionaryReaderQuotas.Max)) return XElement.Load(x);
        }

        /// <summary>Switches the language. "en", or one that can't be read: English.</summary>
        public static void Use(string code)
        {
            strings = new Dictionary<string, string[]>();
            Code = "en";
            Culture = CultureInfo.GetCultureInfo("en-US");
            if (code == "en") return;
            try
            {
                using (Stream s = Open(code))
                {
                    if (s == null) return;
                    var d = new Dictionary<string, string[]>();
                    foreach (XElement e in Json(s).Element("strings").Elements())
                    {
                        string k = (string)e.Attribute("item") ?? e.Name.LocalName;
                        string[] v = (string)e.Attribute("type") == "array" ? e.Elements().Select(x => x.Value).ToArray() : new[] { e.Value };
                        if (v.Length > 0 && v.All(x => x != "")) d[k] = v;          // empty = not translated yet
                    }
                    strings = d;
                    Code = code;
                }
                Culture = CultureInfo.GetCultureInfo(code);
            }
            catch (Exception) { }
        }

        /// <summary>What was chosen in the menu, "" = the language of Windows.</summary>
        public static string Chosen
        {
            get { return Registry.GetValue(Key, "Language", "") as string ?? ""; }
            set { Registry.SetValue(Key, "Language", value); }
        }

        public static void Start()
        {
            string want = Chosen;
            var have = Available().Keys;
            if (want == "")
                for (CultureInfo c = CultureInfo.CurrentUICulture; c.Name != "" && want == ""; c = c.Parent) want = have.FirstOrDefault(x => x.Equals(c.Name, StringComparison.OrdinalIgnoreCase)) ?? "";
            Use(want == "" ? "en" : want);
        }

        /// <summary>Translates the texts of a layout before it is built.</summary>
        public static string Layout(string xaml)
        {
            XDocument x = XDocument.Parse(xaml);
            foreach (XAttribute a in x.Descendants().Attributes().ToList())
            {
                string n = a.Name.LocalName;
                if ((n == "Text" || n == "Content" || n == "ToolTip" || (n == "Tag" && a.Parent.Name.LocalName == "TextBox")) && a.Value != "" && a.Value[0] != '{') a.Value = T(a.Value);
            }
            return x.ToString();
        }
    }
}
