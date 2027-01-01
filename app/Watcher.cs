using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace BoonOverlay
{
    public sealed class Frame
    {
        public Rectangle Window;
        public string Key, Note;
        public bool Hex;
        public List<Advice> Advice;
    }

    // Use the same cards and saved run for the on-screen advice and the comparison report.
    public sealed class Watcher
    {
        readonly Rules rules = Rules.Load();
        readonly CardReader reader = new CardReader();
        GameText names;
        GameEnvironment environment;
        RunState run; string runFile; DateTime runTime;
        Frame previous;
        PlanView cachedPlan;
        bool hexOpen;
        DateTime hexTried, noted, seen, kitSeen, kitTried;
        string[] held, gradedCards, grades, lastGrades;
        string logged;
        public static readonly string TestProcess = Environment.GetEnvironmentVariable("BOONOVERLAY_TEST") ?? "";

        internal (Frame Frame, PlanView Plan, bool Choosing) ReadScreen(Rectangle window)
        {
            // Skip OCR below one third of the reference resolution. The save still provides the build plan.
            if (window.Width < 640 || window.Height < 360)
                return (null, Plan(SaveReader.DefaultFolder), false);

            var copy = Screen(window);
            var frame = Look(window, copy, SaveReader.DefaultFolder);
            var choosing = frame == null && ChoosingKeepsake(window.Size, copy);
            return (frame, CurrentPlan(), choosing);
        }

        public Frame Look(Rectangle window, Action<Graphics, Rectangle, Rectangle> copy, string saves, bool wait = false)
        {
            // Combine installed game data, the visible offers, and the latest saved run.
            LoadNames();
            var cards = ReadCards(window.Size, copy, wait);
            LoadRun(saves);
            // Path of Stars talents and Oath vows are recognized but never offered on cards. Stay out of those screens.
            // Circe's card that removes a vow is a real choice, and the guide rules list it.
            var offers = cards.Select(c => c.Id != null && !rules.supports.ContainsKey(c.Id) && (c.Id.Contains("Talent") || c.Id.Contains("Shrine")) ? null : c.Id).ToArray();
            if (offers.All(o => o == null) || ListsOwned(offers, cards.Select(c => c.Text), run.Traits))
            {
                ResetOffers();
                LogEmptyScreen(cards);
                return null;
            }

            offers = Steady(offers, DateTime.UtcNow);
            var observed = cards.Select((c, i) => c.Id == offers[i] ? c.Rarity : null).ToArray();
            var grades = SteadyGrades(offers, observed);
            // Rarification hints require a fresh reading. Other cards can reuse the stable grade.
            string UpgradeGrade(string id, int i)
            {
                if (run.Upgrades <= 0 || id == null || observed[i] != grades[i]) return null;
                if (environment != null && environment.Traits.TryGetValue(id, out var trait) &&
                    trait.Get("BlockMenuRarify", environment.Traits) is true) return null;
                return grades[i];
            }
            var eligible = offers.Select(UpgradeGrade).ToArray();
            var levels = offers.Select((id, i) => id != null && cards[i].Id == id && run.Level.TryGetValue(id, out int current)
                ? CardReader.PomLevel(cards[i].Text, current) : null).ToArray();
            string key = string.Join("|", offers.Select((id, i) => (id ?? "?") + ":" + grades[i] + ":" + eligible[i] + ":" + levels[i]))
                + "|" + runFile + "|" + runTime.Ticks;
            if (previous?.Key == key && previous.Window == window) return previous;

            // Guide order first. Damage read from the game files separates cards the guide scores equally.
            var gains = new double?[offers.Length];
            var details = new string[offers.Length];
            var damage = offers.Select((id, i) => id == null ? null :
                BoonEffect.Describe(environment, run, id, grades[i], out gains[i], out details[i], levels[i])).ToArray();
            var advice = Advisor.Fallback(rules, run, offers, out var note, gains, eligible) ?? offers.Select(id =>
                new Advice { Item = id, Label = L.Get(id == null ? "rank.unread" : "rank.none"), Tone = Tone.Dim }).ToList();
            for (int i = 0; i < advice.Count; i++)
                if (offers[i] != null) advice[i].Damage = damage[i];
                else if (cards[i].Text.Count(char.IsLetter) < 2) advice[i] = null;
            Log(L.Format("log.offers", string.Join(" / ", cards.Select(c => c.Text)),
                string.Join(", ", offers.Select(o => o ?? "?")), rules.Find(run)?.name ?? "?", run.Aspect)
                + note.Replace("\n", " ") + ": " + string.Join(" / ", advice.Select((a, i) =>
                {
                    if (a == null) return "-";
                    var info = string.IsNullOrEmpty(details[i]) ? a.Damage : details[i];
                    return a.Label + (info == null ? "" : " (" + info.Replace("\n", ", ") + ")");
                })));
            return previous = new Frame { Window = window, Key = key, Hex = hexOpen, Advice = advice, Note = note };
        }

        // The list of owned boons can put a name where a card title goes. Offers include new boons,
        // except level-ups, whose titles show two levels such as "1레벨 +4레벨".
        internal static bool ListsOwned(string[] offers, IEnumerable<string> texts, ICollection<string> owned) =>
            offers.All(id => id == null || owned.Contains(id)) && !texts.Any(t => Regex.IsMatch(t ?? "", @"\d\D+\d"));

        // Try the hex layout only when the usual one shows no boon, and at most every 0.7 seconds during combat.
        CardReader.Card[] ReadCards(Size size, Action<Graphics, Rectangle, Rectangle> copy, bool wait)
        {
            CardReader.Card[] Hexes()
            {
                var read = reader.Read(size, copy, names, true);
                hexOpen = read.Any(c => c.Id != null) && read.All(c => c.Id == null || c.Id.StartsWith("Spell"));
                return hexOpen ? read : null;
            }
            var cards = hexOpen ? Hexes() : null;
            if (cards != null) return cards;
            cards = reader.Read(size, copy, names);
            if (cards.Any(c => c.Id != null) || !wait && DateTime.Now - hexTried < TimeSpan.FromSeconds(.7)) return cards;
            hexTried = DateTime.Now;
            return Hexes() ?? cards;
        }

        public PlanView Plan(string saves)
        {
            LoadNames();
            LoadRun(saves);
            return CurrentPlan();
        }

        PlanView CurrentPlan() => cachedPlan ?? (cachedPlan = Advisor.BuildPlan(
            rules, run, names, environment, runTime.ToLocalTime(), runFile?.EndsWith("_Temp.sav") == true));

        void LogEmptyScreen(CardReader.Card[] cards)
        {
            if (DateTime.Now - noted <= TimeSpan.FromSeconds(30)) return;
            noted = DateTime.Now;
            Log(L.Format("log.noCards", reader.Brightness, string.Join(" / ", cards.Select(c => c.Text))));
        }

        void ResetOffers()
        {
            held = gradedCards = grades = lastGrades = null;
            previous = null;
        }

        // The grace period starts with the last complete reading. Partial reads cannot renew it.
        internal string[] Steady(string[] now, DateTime at)
        {
            if (now.All(id => id != null))
            {
                seen = at;
                held = now;
            }
            else if (held != null && at >= seen && at - seen < TimeSpan.FromSeconds(3) &&
                     now.Any(id => id != null) && now.Zip(held, (id, old) => id == null || id == old).All(matches => matches))
                return held;
            else held = null;
            return now;
        }
        // A misread title also loses its rarity. Keep the last one, and accept a different rarity only when read twice in a row.
        internal string[] SteadyGrades(string[] offers, string[] now)
        {
            if (gradedCards == null || !gradedCards.SequenceEqual(offers))
            {
                gradedCards = offers;
                grades = (string[])now.Clone();
            }
            else for (int i = 0; i < now.Length; i++)
                if (now[i] != null && (grades[i] == null || now[i] == lastGrades[i])) grades[i] = now[i];
            lastGrades = now;
            return (string[])grades.Clone();
        }

        /// <summary>Keep the keepsake screen active for four seconds while the cursor moves between items.</summary>
        bool ChoosingKeepsake(Size size, Action<Graphics, Rectangle, Rectangle> copy)
        {
            if (DateTime.Now - kitTried > TimeSpan.FromSeconds(.5))
            {
                kitTried = DateTime.Now;
                var id = reader.ReadKeepsake(size, copy, names);
                if (id != null)
                {
                    if (DateTime.Now - kitSeen > TimeSpan.FromSeconds(4)) Log(L.Get("log.keepsake") + names.Title(id));
                    kitSeen = DateTime.Now;
                }
            }
            return DateTime.Now - kitSeen < TimeSpan.FromSeconds(4);
        }

        public static IntPtr GameWindow()
        {
            var all = Process.GetProcessesByName(TestProcess != "" ? TestProcess : "Hades2");
            try { return all.Select(p => p.MainWindowHandle).FirstOrDefault(h => h != IntPtr.Zero); }
            finally { foreach (var p in all) p.Dispose(); }
        }

        static Action<Graphics, Rectangle, Rectangle> Screen(Rectangle window) => (g, from, to) =>
        {
            using (var part = new Bitmap(from.Width, from.Height))
            {
                using (var pg = Graphics.FromImage(part))
                    pg.CopyFromScreen(window.X + from.X, window.Y + from.Y, 0, 0, from.Size);
                g.DrawImage(part, to);
            }
        };

        void LoadNames()
        {
            if (names != null) return;
            var root = GameText.FindGame() ?? throw new InvalidOperationException(L.Get("app.noGame"));
            names = new GameText(root, rules.Names());
            try { environment = GameEnvironment.Load(root); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            { Log(L.Get("log.environment") + e.Message); }
            System.Threading.Tasks.Task.Run(() => { try { Art.Load(root, rules.icons); } catch (Exception e) { Log(L.Get("log.noImages") + e.Message); } });
        }

        void LoadRun(string folder)
        {
            var file = SaveReader.Newest(folder);
            if (file == null) { run = run ?? new RunState(); return; }
            if (run != null && file.FullName == runFile && file.LastWriteTimeUtc == runTime) return;
            try
            {
                var previousWeapon = run?.Weapon;
                run = SaveReader.Read(file.FullName);
                ResetOffers();
                if (environment != null && run.Weapon != previousWeapon)
                    foreach (var line in AttackTiming.Describe(environment, run.Weapon)) Log(line);
                runFile = file.FullName;
                runTime = file.LastWriteTimeUtc;
                cachedPlan = null;
                if (environment != null && run.EncounterId != "")
                {
                    foreach (var wave in run.Waves) Log(L.Get("log.encounter") + run.EncounterId + " " + wave.Describe(environment));
                    foreach (var line in new EncounterModel(environment).Describe(run)) Log(L.Get("log.combat") + line);
                }
            }
            // Keep the previous snapshot if the game is writing the save. Retry on the next poll.
            catch (Exception e) when (run != null) { Log(L.Get("log.retry") + e.Message); }
        }

        public static string LogFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoonOverlay", "log.txt");
        public void Log(string line)
        {
            if (line == logged) return;
            logged = line;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile));
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 1_000_000) File.Delete(LogFile);
                File.AppendAllText(LogFile, $"{DateTime.Now:MM-dd HH:mm:ss} {line}\r\n");
            }
            catch (IOException) { }
        }
    }
}
