using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace BoonOverlay
{
    /// <summary>Match recognized text to internal boon IDs using names from the installed game.</summary>
    public sealed class GameText
    {
        sealed class Entry { public string Plain, Jamo, Id; }
        readonly Dictionary<string, string> all = new Dictionary<string, string>();
        readonly Dictionary<string, string> words = new Dictionary<string, string>();
        readonly List<Entry> entries = new List<Entry>();
        public int Count => entries.Count;
        public IEnumerable<KeyValuePair<string, string>> Names => entries.Select(e => new KeyValuePair<string, string>(e.Id, e.Plain));

        public static string FindGame()
        {
            var libraries = new List<string>();
            foreach (var key in new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath" })
            {
                var parts = key.Split('|');
                if (!(Registry.GetValue(parts[0], parts[1], null) is string steam)) continue;
                libraries.Add(steam);
                var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            return libraries.Select(l => Path.Combine(l, "steamapps", "common", "Hades II")).FirstOrDefault(IsGame);
        }

        public static bool IsGame(string root) => root != null && (File.Exists(TextFile(root,L.Korean)) || File.Exists(TextFile(root,L.English)));
        static string TextFile(string root, string code) => Path.Combine(root, "Content", "Game", "Text", code, "TraitText." + code + ".sjson");

        /// <param name="preferred">Prefer IDs covered by the guide rules when display names collide.</param>
        public GameText(string gameRoot, ICollection<string> preferred)
        {
            var text = File.ReadAllText(TextFile(gameRoot, L.Code), Encoding.UTF8);
            var found = new Dictionary<string, string>();
            foreach (Match m in Regex.Matches(text, "\\bId\\s*=\\s*\"(\\w+)\"(.*?)(?=\\bId\\s*=\\s*\"|\\z)", RegexOptions.Singleline))
            {
                var id = m.Groups[1].Value;
                var any = Regex.Match(m.Groups[2].Value, "DisplayName\\s*=\\s*\"([^\"]*)\"");
                if (any.Success && !all.ContainsKey(id)) all[id] = Regex.Replace(any.Groups[1].Value, "\\{[^}]*\\}", "").Trim();
                // Some real offers, such as Winter Harvest, have no standard trait suffix.
                if (id.Contains("Aspect") || (!preferred.Contains(id) &&
                    !Regex.IsMatch(id, "(Boon|Trait|Curse|Costume|Blessing|Talent|Upgrade)(_\\w+)?$"))) continue;
                if (!any.Success) continue;
                var plain = Clean(all[id]);
                if (plain.Length < 2 || plain.Length > (L.Code == L.English ? 48 : 20)) continue; // Long entries are usually descriptions.
                if (!found.TryGetValue(plain, out var old) || Better(id, old, preferred)) found[plain] = id;
            }
            // Region and boss names. Kept apart from the boon names used for OCR matching.
            var help = Path.Combine(gameRoot, "Content", "Game", "Text", L.Code, "HelpText." + L.Code + ".sjson");
            if (File.Exists(help))
                foreach (Match m in Regex.Matches(File.ReadAllText(help, Encoding.UTF8), "\\bId\\s*=\\s*\"(Biome[A-Z]|\\w+_Full|InfestedCerberus|Heracles)\"\\s+DisplayName\\s*=\\s*\"([^\"]*)\""))
                    words[m.Groups[1].Value] = Regex.Replace(m.Groups[2].Value, "\\{[^}]*\\}", "").Trim();
            entries.AddRange(found.Select(p => new Entry { Plain = p.Key, Jamo = Jamo(p.Key), Id = p.Value }));
            // A persistent effect and its equippable keepsake can share the same name (Fig Leaf).
            Keepsakes = all.Where(p => p.Key.EndsWith("Keepsake") && Clean(p.Value).Length > 0)
                .GroupBy(p => Clean(p.Value)).Select(g => g.OrderBy(p => p.Key.Length).First()).ToList();
        }

        static bool Better(string id, string old, ICollection<string> preferred)
        {
            bool a = preferred.Contains(id), b = preferred.Contains(old);
            return a != b ? a : id.Length < old.Length;
        }

        /// <summary>Return the closest matching boon, or null for a weak or ambiguous match.</summary>
        public string Match(string read, out double score)
        {
            score = 0;
            // Remove the level preview from a Pom title before matching.
            var plain = Clean(Regex.Replace(read ?? "", L.Code == L.English
                ? @"\b(?:level|lv\.?)\s*[\dlIoO]+.*$" : @"[\dlIoO]+\s*레\s*벨.*$", "", RegexOptions.IgnoreCase));
            if (plain.Length < 2) return null;
            var jamo = Jamo(plain);
            Entry best = null; double first = 0, second = 0;
            foreach (var e in entries)
            {
                if (e.Plain == plain) { score = 1; return e.Id; }
                double s = 1 - (double)Distance(jamo, e.Jamo) / Math.Max(jamo.Length, e.Jamo.Length);
                if (s > first) { second = first; first = s; best = e; }
                else if (s > second) second = s;
            }
            if (first < 0.72 || first - second < 0.06) return null;
            score = first;
            return best.Id;
        }

        /// <summary>Return the internal keepsake ID, or null if no name matches.</summary>
        public string Keepsake(string read)
        {
            var jamo = Jamo(Clean(read));
            var best = Keepsakes.Select(k => new { k.Key, d = 1 - (double)Distance(jamo, Jamo(Clean(k.Value))) / Math.Max(1, Math.Max(jamo.Length, Jamo(Clean(k.Value)).Length)) }).OrderByDescending(x => x.d).FirstOrDefault();
            return best != null && best.d >= 0.72 ? best.Key : null;
        }
        public IEnumerable<KeyValuePair<string, string>> Keepsakes { get; }

        /// <summary>Return the in-game display name.</summary>
        public string Title(string id) => all.TryGetValue(id, out var t) ? t : id;

        /// <summary>Return the in-game name of a region or boss, or null if the game has none.</summary>
        public string Word(string id) => words.TryGetValue(id, out var t) && t != "" ? t : null;

        static string Clean(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        // Decompose Hangul into jamo so a wrong final consonant costs less than a completely different syllable.
        static string Jamo(string s) => s.Normalize(NormalizationForm.FormD);

        static int Distance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++)
            {
                int diagonal = row[0]; row[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int up = row[j];
                    row[j] = Math.Min(Math.Min(up, row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                    diagonal = up;
                }
            }
            return row[b.Length];
        }
    }
}
