using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace BoonOverlay
{
    // Resources ship inside the exe. A language change starts a fresh instance,
    // so OCR, game titles and recommendations always share the same locale.
    internal static class L
    {
        internal const string Korean = "ko", English = "en";
        internal static string Code { get; private set; } = Korean;
        internal static string Preference { get; private set; } = "auto";
        static Dictionary<string, string> catalog;
        static string PreferenceFile => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "BoonOverlay", "language.txt");

        static string Resource(string name)
        {
            var stream = typeof(L).Assembly.GetManifestResourceStream(name);
            if (stream == null) throw new InvalidDataException("Missing embedded file: " + name);
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
        }

        internal static Dictionary<string,string> ReadCatalog(string code) =>
            new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(Resource("Locales." + code + ".json"));

        internal static void Use(string code)
        {
            catalog = ReadCatalog(code);
            Code = code;
        }

        internal static string Get(string key)
        {
            if (catalog == null) Use(Code);
            if (!catalog.TryGetValue(key, out var text)) throw new InvalidDataException("Missing translation: " + key);
            return text;
        }

        internal static string Format(string key, params object[] args) =>
            string.Format(CultureInfo.CurrentCulture, Get(key), args);

        // Only quoted references are replaced. Serialized translations escape quotes and newlines.
        internal static T ReadRules<T>(string resource)
        {
            var json = new JavaScriptSerializer();
            var source = Regex.Replace(Resource(resource), "\"@([\\w.\\-]+)\"",
                m => json.Serialize(Get(m.Groups[1].Value)));
            return json.Deserialize<T>(source);
        }

        internal static string Detect(string directory, string fallback)
        {
            if (Directory.Exists(directory))
            {
                // The game keeps its language in GlobalSettingsWin.sjson. Profiles are only a fallback.
                var folder = new DirectoryInfo(directory);
                foreach (var file in new[] { "GlobalSettings*.sjson", "Profile*.sjson" }
                    .SelectMany(p => folder.GetFiles(p).OrderByDescending(f => f.LastWriteTimeUtc)))
                {
                    var match = Regex.Match(File.ReadAllText(file.FullName),
                        @"(?im)^\s*""?Language""?\s*[:=]\s*""?(ko|en)(?:[-_][a-z]+)?(?=["",\s}]|$)");
                    if (match.Success) return match.Groups[1].Value.ToLowerInvariant();
                }
            }
            return fallback == Korean ? Korean : English;
        }

        internal static void Initialize()
        {
            string fallback = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == Korean ? Korean : English;
            string chosen = fallback;
            try
            {
                var option = File.Exists(PreferenceFile) ? File.ReadAllText(PreferenceFile).Trim() : "auto";
                if (option == Korean || option == English) Preference = option;
                chosen = Preference == "auto" ? Detect(SaveReader.DefaultFolder, fallback) : Preference;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Use(chosen);
        }

        /// <summary>Whether the game language changed after the overlay started in automatic mode.</summary>
        internal static bool Changed()
        {
            if (Preference != "auto") return false;
            try { return Detect(SaveReader.DefaultFolder, Code) != Code; }
            // The game may be writing the file. Check again on the next tick.
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void SavePreference(string option)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferenceFile));
            File.WriteAllText(PreferenceFile, option);
        }
    }

    // Internal game identifiers never depend on translated labels.
    internal static class GameIds
    {
        internal static readonly string[] Gods = {
            "Aphrodite", "Apollo", "Ares", "Demeter", "Hephaestus", "Hera", "Hestia", "Poseidon", "Zeus"
        };
        internal static readonly Dictionary<string, string> Kinds = new Dictionary<string,string> {
            ["Special"] = "Secondary", ["Weapon"] = "Melee", ["Mana"] = "Mana", ["Cast"] = "Ranged", ["Sprint"] = "Rush"
        };
        internal static readonly string[] Grades = { "Common", "Rare", "Epic", "Heroic" };
        internal static string Grade(string id) => L.Get("grade." + id);
        internal static string God(string id) => L.Get("god." + id);
        internal static string UpTo(int max) =>
            string.Join(", ", Grades.Take(Math.Max(1, Math.Min(3, max))).Select(Grade));
    }
}
