using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BoonOverlay
{
    /// <summary>Current weapon, aspect, and owned traits from the latest save.</summary>
    public sealed class RunState
    {
        public string Aspect = "";
        public string Weapon = "";
        /// <summary>Region letters whose boss room the player has entered in any run.</summary>
        public readonly HashSet<char> MetBosses = new HashSet<char>();
        public Dictionary<string, string> Slots = new Dictionary<string, string>();
        public HashSet<string> Traits = new HashSet<string>();
        /// <summary>Rarity and level of each owned boon.</summary>
        public Dictionary<string, string> Rarity = new Dictionary<string, string>();
        public Dictionary<string, int> Level = new Dictionary<string, int>();
        /// <summary>Remaining rarifications. An empty god allows any god. The maximum eligible tier is 1 for Common, 2 for Rare, or 3 for Epic.</summary>
        public int Upgrades, UpgradeMax; public string UpgradeGod = "";
        /// <summary>Remaining rerolls, exit state, and gods encountered in this run.</summary>
        public int Changes; public bool DoorsOpen; public HashSet<string> Met = new HashSet<string>();
        /// <summary>Unlocked keepsakes, those already used this run, and the current room ID.</summary>
        public HashSet<string> Keepsakes = new HashSet<string>(), UsedKeepsakes = new HashSet<string>(); public string Room = "";
        /// <summary>Unlocked Arcana and whether each card is equipped.</summary>
        public Dictionary<string, bool> Cards = new Dictionary<string, bool>();
        public int CardLimit;
        /// <summary>Maximum Magick, or zero if unknown.</summary>
        public double MaxMana;
        // -1 means missing. Zero mana and zero remaining revives are valid.
        public double Health = -1, MaxHealth = -1, Mana = -1, ReservedMana, Armor;
        public int Air = -1, OlympianBoons = -1, BiomeDepth = -1, RunDepth = -1, EncounterDepth = -1;
        internal string EncounterId = "";
        internal double? EncounterBudget;
        internal int? WaveCount;
        internal readonly List<Wave> Waves = new List<Wave>();
        public bool EncounterCompleted;
        public double[] ReviveHealth = Array.Empty<double>();
        /// <summary>Remaining uses of Death Defiance, or -1 if unknown.</summary>
        public int Stands = -1, MaxStands;
    }

    /// <summary>Read an SGB1 header, block length, and LZ4-compressed Lua table without writing to the save.</summary>
    public static class SaveReader
    {
        public static string DefaultFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "Hades II");

        /// <summary>Select the newest save. During a run, the game updates _Temp.sav between rooms.</summary>
        public static FileInfo Newest(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            return new DirectoryInfo(folder).GetFiles("Profile*.sav")
                .Where(f => f.Length > 1000).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        }

        public static RunState Read(string path)
        {
            byte[] file;
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var m = new MemoryStream()) { s.CopyTo(m); file = m.ToArray(); }
            if (file.Length < 16 || Encoding.ASCII.GetString(file, 0, 4) != "SGB1")
                throw new InvalidDataException(L.Get("save.invalid"));
            // Header length varies. Look for a block length whose end matches the end of the file.
            for (int o = 12; o < Math.Min(file.Length - 4, 65536); o++)
            {
                long n = BitConverter.ToUInt32(file, o);
                if (n < 1000 || o + 4 + n != file.Length) continue;
                var root = new Lua(Unpack(file, o + 4, (int)n)).ReadFirst() as Dictionary<object, object>;
                if (root != null) return Extract(root);
            }
            throw new InvalidDataException(L.Get("save.empty"));
        }

        internal static RunState Extract(Dictionary<object, object> root)
        {
            var hero = Table(Table(root, "CurrentRun"), "Hero");
            var state = new RunState();
            foreach (var p in Table(hero, "SlottedTraits"))
                if (p.Key is string slot && p.Value is string name) state.Slots[slot] = name;
            foreach (var t in Table(hero, "Traits").Values)
                if (t is Dictionary<object, object> trait && trait.TryGetValue("Name", out var n) && n is string s)
                {
                    state.Traits.Add(s);
                    if (trait.TryGetValue("Rarity", out var r) && r is string rarity) state.Rarity[s] = rarity;
                    state.Level[s] = trait.TryGetValue("StackNum", out var k) && k is double level ? (int)level : 1;
                    var up = Table(trait, "RarityUpgradeData");
                    if (up.TryGetValue("Uses", out var uses) && uses is double left && left > 0 && (state.Upgrades == 0 || up.ContainsKey("LootName")))
                    {
                        state.Upgrades = (int)left;
                        state.UpgradeMax = up.TryGetValue("MaxRarity", out var most) && most is double m ? (int)m : 1;
                        state.UpgradeGod = up.TryGetValue("LootName", out var loot) && loot is string from ? from.Replace("Upgrade", "") : "";
                    }
                }
            foreach (var w in Table(hero, "Weapons").Keys.OfType<string>())
                if (w.StartsWith("Weapon")) state.Weapon += w + " ";
            if (hero.TryGetValue("MaxLastStands", out var most1) && most1 is double stands) { state.MaxStands = (int)stands; state.Stands = Table(hero, "LastStands").Count; }
            if (hero.TryGetValue("MaxMana", out var mana) && mana is double full) state.MaxMana = full;
            double Number(Dictionary<object, object> t, string key, double missing = -1) =>
                t.TryGetValue(key, out var v) && v is double value && !double.IsInfinity(value) && !double.IsNaN(value) ? value : missing;
            state.Health = Number(hero, "Health");
            state.MaxHealth = Number(hero, "MaxHealth");
            state.Mana = Number(hero, "Mana");
            state.Armor = Number(hero, "HealthBuffer", 0);
            state.ReservedMana = Table(hero, "ReserveManaSources").Values.OfType<double>().Sum();
            state.Air = (int)Number(Table(hero, "Elements"), "Air");
            state.OlympianBoons = (int)Number(hero, "OlympianBoonCount");
            var standsLeft = Table(hero, "LastStands");
            if (hero.ContainsKey("LastStands")) state.Stands = standsLeft.Count;
            state.ReviveHealth = standsLeft.OrderByDescending(p => p.Key is double index ? index : 0)
                .Select(p => p.Value as Dictionary<object, object> ?? new Dictionary<object, object>())
                .Select(t => Number(t, "HealAmount", 0) + Number(t, "HealFraction", 0) * state.MaxHealth).ToArray();
            state.Slots.TryGetValue("Aspect", out state.Aspect);
            state.Aspect = state.Aspect ?? "";
            var current = Table(root, "CurrentRun");
            var encounter = Table(Table(current, "CurrentRoom"), "Encounter");
            state.EncounterCompleted = encounter.TryGetValue("Completed", out var done) && done is true;
            state.BiomeDepth = (int)Number(current, "BiomeDepthCache");
            state.EncounterDepth = (int)Number(current, "BiomeEncounterDepth");
            state.RunDepth = (int)Number(current, "RunDepthCache");
            if (encounter.TryGetValue("Name", out var enc) && enc is string id) state.EncounterId = id;
            if (Number(encounter, "DifficultyRating") >= 0) state.EncounterBudget = Number(encounter, "DifficultyRating");
            if (Number(encounter, "WaveCount") > 0) state.WaveCount = (int)Number(encounter, "WaveCount");
            foreach (var row in Table(encounter, "SpawnWaves").OrderBy(p => p.Key as double?))
            {
                if (!(row.Value is Dictionary<object,object> entry)) continue;
                var wave = new Wave();
                if (Number(entry,"DifficultyRating") >= 0) wave.Budget = Number(entry,"DifficultyRating");
                foreach (var obj in Table(entry,"Spawns").Values)
                {
                    if (!(obj is Dictionary<object,object> spawn) || !spawn.TryGetValue("Name",out var value) || !(value is string enemy))
                    { wave.Incomplete=true; continue; }
                    double count = Number(spawn,"TotalCount");
                    if (count<0 && Number(spawn,"CountMin")==Number(spawn,"CountMax")) count=Number(spawn,"CountMin");
                    if (count<0) wave.Incomplete=true;
                    else wave.Spawns.Add((enemy,(int)count));
                }
                state.Waves.Add(wave);
            }
            if (current.TryGetValue("NumRerolls", out var dice) && dice is double d) state.Changes = (int)d;
            state.DoorsOpen = Table(current, "CurrentRoom").TryGetValue("ExitsUnlocked", out var open) && open is true;
            foreach (var g in Table(current, "LootTypeHistory").Keys.OfType<string>())
                if (g.EndsWith("Upgrade")) state.Met.Add(g.Substring(0, g.Length - 7));
            if (Table(current, "CurrentRoom").TryGetValue("Name", out var room) && room is string at) state.Room = at;
            foreach (var k in Table(current, "BlockedKeepsakes").Values.OfType<string>()) state.UsedKeepsakes.Add(k);
            var game = Table(root, "GameState");
            foreach (var r in Table(game, "RoomCountCache").Keys.OfType<string>())
                if (r.Length > 2 && r.Substring(1).StartsWith("_Boss")) state.MetBosses.Add(r[0]);
            foreach (var k in Table(game, "GiftPresentation")) if (k.Key is string gift && gift.EndsWith("Keepsake") && k.Value is true) state.Keepsakes.Add(gift);
            foreach (var c in Table(game, "MetaUpgradeState"))
                if (c.Key is string card && c.Value is Dictionary<object, object> v && v.TryGetValue("Unlocked", out var u) && u is true)
                    state.Cards[card] = v.TryGetValue("Equipped", out var e) && e is true;
            // If the save omits the aspect, use the last one selected for the equipped weapon.
            if (state.Aspect == "" && game.TryGetValue("PrimaryWeaponName", out var weapon) && weapon is string held)
            {
                if (state.Weapon == "") state.Weapon = held;
                if (state.Weapon.Split(' ').Contains(held) && Table(game, "LastWeaponUpgradeName").TryGetValue(held, out var last) && last is string aspect)
                    state.Aspect = aspect;
            }
            if (game.TryGetValue("MaxMetaUpgradeCostCache", out var max) && max is double limit) state.CardLimit = (int)limit;
            return state;
        }

        static Dictionary<object, object> Table(Dictionary<object, object> t, string key) =>
            t.TryGetValue(key, out var v) && v is Dictionary<object, object> d ? d : new Dictionary<object, object>();

        internal static byte[] Unpack(byte[] src, int pos, int length)
        {
            int end = pos + length, size = 0;
            var dst = new byte[length * 5];
            void Room(int more) { if (size + more > dst.Length) Array.Resize(ref dst, Math.Max(dst.Length * 2, size + more)); }
            int Extend(int n) { if (n != 15) return n; int b; do { b = src[pos++]; n += b; } while (b == 255); return n; }
            while (pos < end)
            {
                int token = src[pos++];
                int literals = Extend(token >> 4);
                if (pos + literals > end) throw new InvalidDataException(L.Get("save.corrupt"));
                Room(literals); Buffer.BlockCopy(src, pos, dst, size, literals); pos += literals; size += literals;
                if (pos >= end) break;
                int offset = src[pos] | src[pos + 1] << 8; pos += 2;
                int match = Extend(token & 15) + 4;
                if (offset == 0 || offset > size) throw new InvalidDataException(L.Get("save.corrupt"));
                Room(match);
                for (int i = 0; i < match; i++, size++) dst[size] = dst[size - offset];
            }
            Array.Resize(ref dst, size);
            return dst;
        }

        sealed class Lua
        {
            readonly byte[] d; int p;
            public Lua(byte[] data) { d = data; }
            public object ReadFirst() { p = 1; return d[0] == 0 ? null : Value(); }
            object Value()
            {
                switch ((char)d[p++])
                {
                    case '-': return null;
                    case '0': return false;
                    case '1': return true;
                    case 'N': p += 8; return BitConverter.ToDouble(d, p - 8);
                    case 'S': int n = BitConverter.ToInt32(d, p); p += 4 + n; return Encoding.UTF8.GetString(d, p - n, n);
                    case 'T':
                        long count = (long)BitConverter.ToUInt32(d, p) + BitConverter.ToUInt32(d, p + 4); p += 8;
                        var t = new Dictionary<object, object>();
                        for (long i = 0; i < count; i++) { var k = Value(); var v = Value(); if (k != null) t[k] = v; }
                        return t;
                    default: throw new InvalidDataException(L.Get("save.format"));
                }
            }
        }
    }
}
