using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using static BoonOverlay.GameTable;

namespace BoonOverlay
{
    // Only installed game data is consulted. There is no embedded substitute for missing enemy stats.
    internal sealed class GameEnvironment
    {
        internal readonly Dictionary<string,GameTable> Enemies = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> Encounters = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> Rooms = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> Arcana = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> Traits = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,bool> Olympian = new Dictionary<string,bool>();
        internal readonly Dictionary<string,GameTable> weapons = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> shots = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> Effects = new Dictionary<string,GameTable>();
        internal readonly Dictionary<string,GameTable> weaponDefs = new Dictionary<string,GameTable>();
        internal GameTable Sets, Patterns, EncounterSets, LinkedWeapons;
        internal double? Minimum;
        internal readonly List<string> Warnings = new List<string>();

        internal static GameEnvironment Load(string root)
        {
            var db = new GameEnvironment();
            string scripts = Path.Combine(root,"Content","Scripts");
            if (!Directory.Exists(scripts)) { db.Warnings.Add(L.Get("env.scripts")); return db; }
            foreach (string file in Directory.EnumerateFiles(scripts,"*.lua").OrderBy(s=>s,StringComparer.Ordinal))
            {
                string n = Path.GetFileNameWithoutExtension(file);
                if (n=="EnemySets" || n=="EffectData" || n=="EncounterSets" || n.StartsWith("EncounterData") || n.StartsWith("RoomData") ||
                    n.StartsWith("EnemyData") || n=="WeaponSets" || n.StartsWith("WeaponData") || n.StartsWith("TraitData") ||
                    n.StartsWith("MetaUpgradeData") || n.StartsWith("WeaponUpgradeData") ||
                    n.StartsWith("LootData") || n.StartsWith("FieldLootData"))
                    db.ReadFile(file);
            }
            foreach (string sub in new[] { "Projectiles", "Weapons" })
            {
                string dir = Path.Combine(root,"Content","Game",sub);
                if (!Directory.Exists(dir)) { db.Warnings.Add(sub + L.Get("env.folder")); continue; }
                foreach (string file in Directory.EnumerateFiles(dir,"*.sjson",SearchOption.AllDirectories).OrderBy(s=>s,StringComparer.Ordinal))
                    db.ReadFile(file);
            }
            return db;
        }

        void ReadFile(string file)
        {
            try { Import(Path.GetFileName(file),File.ReadAllText(file,Encoding.UTF8)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            { Warnings.Add(Path.GetFileName(file) + " " + e.Message); }
        }

        internal void Import(string file, string content)
        {
            bool json=file.EndsWith(".sjson",StringComparison.OrdinalIgnoreCase);
            var source=Parse(content,json);
            if (json)
            {
                foreach (var label in new[] {"Projectiles","Weapons"})
                {
                    var table = source.Child(label);
                    if (table==null) continue;
                    var dest=label=="Projectiles" ? shots : weaponDefs;
                    foreach (var item in table.Rows)
                        if (item.Text("Name") is string id) dest[id]=item;
                }
                return;
            }
            foreach (var pair in source.Fields)
            {
                string key=pair.Key;
                if (key=="ConstantsData.MinimumDifficulty") Minimum=pair.Value as double?;
                if (!(pair.Value is GameTable t)) continue;
                if (key.StartsWith("LootSetData.") || key == "LootData" || key == "FieldLootData" || key.StartsWith("FieldLootSetData."))
                {
                    // Match IsGodTrait(..., ForShop = true). Unlisted traits remain unknown.
                    foreach (var loot in t.Fields.Values.OfType<GameTable>())
                    {
                        if (loot["DebugOnly"] is true) continue;
                        bool god = loot["GodLoot"] is true || loot["TreatAsGodLootByShops"] is true;
                        if (!god && !(loot["GodLoot"] is false)) continue;
                        foreach (var id in loot.Names("Traits").Concat(loot.Names("WeaponUpgrades")))
                            Olympian[id] = god || (Olympian.TryGetValue(id, out var known) && known);
                    }
                    continue;
                }
                if (key == "WeaponSets") LinkedWeapons = t.Child("LinkedWeaponUpgrades");
                if (key=="WaveDifficultyPatterns") Patterns=t;
                if (key=="EnemySets") Sets=t;
                if (key=="EncounterSets") EncounterSets=t;
                int dot=key.IndexOf('.');
                if (dot>0)
                {
                    string name=key.Substring(dot+1);
                    switch (key.Substring(0,dot))
                    {
                        case "TraitData": Traits[name]=t; continue;
                        case "WeaponData": weapons[name]=t; continue;
                        case "EnemyData": Enemies[name]=t; continue;
                        case "RoomData": Rooms[name]=t; continue;
                        case "EncounterData": Encounters[name]=t; continue;
                        case "MetaUpgradeData": Arcana[name]=t; continue;
                    }
                }
                Dictionary<string,GameTable> target =
                    key=="EncounterData" ? Encounters :
                    key.StartsWith("UnitSetData.") || key=="EnemyData" ? Enemies :
                    key.StartsWith("RoomSetData.") || key=="RoomData" ? Rooms :
                    key.StartsWith("WeaponSetData.") || key=="WeaponSetData" || key=="WeaponData" || key=="WeaponDataEnemies" ? weapons :
                    key=="MetaUpgradeData" ? Arcana :
                    key=="EffectData" ? Effects :
                    key=="TraitData" || key.StartsWith("TraitSetData.") || key=="WeaponUpgradeData" ? Traits : null;
                if (target!=null)
                    foreach (var p in t.Fields) if (p.Value is GameTable item) target[p.Key]=item;
            }
        }

        internal double? EnemyHP(string name) => Enemies.TryGetValue(name,out var enemy) ? enemy.Get("MaxHealth",Enemies) as double? : null;
        internal string Phases(string name)
        {
            if (!Enemies.TryGetValue(name,out var enemy)) return "?";
            var stages = enemy.Get("AIStages",Enemies) as GameTable;
            int? phases = (int?)(enemy.Get("Phases",Enemies) as double?);
            var health = new List<string>{ Format(EnemyHP(name)) };
            if (stages!=null && phases.HasValue)
                health.AddRange(stages.Rows.Where(s=>s.Number("NewMaxHealth")!=null).Take(phases.Value-1)
                    .Select(s=>Format(s.Number("NewMaxHealth"))));
            return string.Join(" → ",health);
        }

        internal string Attack(string id)
        {
            weapons.TryGetValue(id, out var w);
            var ai = w?.Get("AIData",weapons) as GameTable;
            weaponDefs.TryGetValue(id, out var def);
            string projectile = ai?.Text("ProjectileName") ?? def?.Get("Projectile",weaponDefs) as string ??
                def?.Get("ProjectileName",weaponDefs) as string;
            GameTable shot=null;
            if (projectile!=null) shots.TryGetValue(projectile,out shot);
            object damage = shot?.Get("Damage",shots) ?? def?.Get("Damage",weaponDefs);
            string amount = damage is GameTable bounds ? Format(bounds.Number("Low"))+"~"+Format(bounds.Number("High")) : Format(damage as double?);
            string time = ai == null ? "" : L.Format("env.delay", Format(ai.Number("PreAttackDuration")), Format(ai.Number("PostAttackDuration")));
            if (ai?.Number("FireIntervalMin") != null)
                time += L.Format("env.interval", Format(ai.Number("FireIntervalMin")), Format(ai.Number("FireIntervalMax")));
            return L.Format("env.shot", id, projectile ?? "?", amount, time);
        }

        internal IEnumerable<string> Bosses(char biome)
        {
            var ids = new HashSet<string>();
            foreach (var room in Rooms.Where(p=>p.Key.StartsWith(biome+"_Boss")))
            {
                var choices = room.Value.Get("LegalEncounters",Rooms) as GameTable;
                if (choices==null) continue;
                foreach (string enc in choices.Items.OfType<string>())
                    if (Encounters.TryGetValue(enc,out var boss) && boss.Get("WipeEnemiesOnKill",Encounters) is string id)
                        ids.Add(id);
            }
            return ids.OrderBy(s=>s);
        }

        internal string Gate(char biome)
        {
            if (!Rooms.TryGetValue(biome+"_PreBoss01",out var gate)) return L.Get("env.unknown");
            var lo = gate.Number("ForceAtBiomeDepth") ?? gate.Number("ForceAtBiomeDepthMin");
            var hi = gate.Number("ForceAtBiomeDepth") ?? gate.Number("ForceAtBiomeDepthMax");
            if (lo!=null && hi!=null) return L.Get("env.depth") + Format(lo) + (hi==lo ? "" : "~"+Format(hi));
            return L.Get("env.condition");
        }

        /// <summary>Region, rooms left, and boss in the player's language. The boss stays unnamed until the player has met it.</summary>
        internal string Preview(RunState run, Func<string,string> word=null)
        {
            if (run.Room.Length<2 || run.Room[1]!='_') return null;
            char region=run.Room[0];
            if (!Rooms.ContainsKey(region+"_PreBoss01")) return null;
            var top = new List<string>();
            var name = word?.Invoke("Biome"+region);
            if (name!=null) top.Add(name);
            bool beaten = run.Room.Contains("_PostBoss");
            if (beaten) top.Add(L.Get("env.beaten"));
            else if (run.Room.Contains("_PreBoss")) top.Add(L.Get("env.next"));
            else if (!run.Room.Contains("_Boss"))
            {
                // BiomeDepthCache counts the current room. The pre-boss room follows the room at the forced depth.
                var gate = Rooms[region+"_PreBoss01"];
                var at = gate.Number("ForceAtBiomeDepth") ?? gate.Number("ForceAtBiomeDepthMin");
                var last = gate.Number("ForceAtBiomeDepth") ?? gate.Number("ForceAtBiomeDepthMax");
                if (at!=null && at==last && run.BiomeDepth>0 && run.BiomeDepth<=at) top.Add(L.Format("env.left", at-run.BiomeDepth+1));
            }
            var lines = new List<string>();
            if (top.Count>0) lines.Add(string.Join(" · ",top));
            if (!beaten) foreach (var id in Bosses(region))
            {
                string title = run.MetBosses.Contains(region) && Enemies.TryGetValue(id,out var boss) && boss.Get("HealthBarTextId",Enemies) is string text
                    ? word?.Invoke(text)?.Split(',')[0] : null;
                string health = System.Text.RegularExpressions.Regex.Replace(Phases(id), @"\d{4,}", m=>long.Parse(m.Value).ToString("N0",System.Globalization.CultureInfo.InvariantCulture));
                lines.Add((title ?? L.Get("env.someone")) + L.Get("env.base") + health);
            }
            return string.Join("\n",lines);
        }

        internal string Report(RunState run, bool example=false)
        {
            var sb=new StringBuilder();
            sb.AppendLine(L.Format("env.counts", Rooms.Count, Encounters.Count, Enemies.Count, shots.Count));
            sb.AppendLine(L.Get("env.note"));
            if (run!=null)
            {
                sb.AppendLine((example ? L.Get("env.sample") : L.Get("env.room")+run.Room)+L.Format("env.biome", run.EncounterId, run.BiomeDepth));
                foreach (var wave in run.Waves) sb.AppendLine("  "+wave.Describe(this));
                var encounter = new EncounterModel(this);
                foreach (var line in encounter.Describe(run)) sb.AppendLine(line);
            }
            foreach (var biome in Rooms.Keys.Where(k=>k.Length>2 && k[1]=='_').Select(k=>k[0]).Distinct().OrderBy(c=>c))
            {
                sb.AppendLine($"[{biome}] {Gate(biome)}");
                foreach (var pair in Rooms.Where(p=>p.Key.StartsWith(biome+"_")).OrderBy(p=>p.Key))
                {
                    var e=pair.Value.Get("LegalEncounters",Rooms);
                    GameTable table=e as GameTable;
                    if (e is string key && key.StartsWith("EncounterSets.")) table=EncounterSets?.Child(key.Substring(14));
                    if (table!=null) sb.AppendLine(pair.Key+L.Get("env.options")+string.Join(", ",table.Items.OfType<string>().Distinct()));
                }
                foreach (var boss in Bosses(biome)) sb.AppendLine(L.Get("env.boss")+boss+L.Get("env.phase")+Phases(boss));
            }
            foreach (var p in Encounters.OrderBy(e=>e.Key))
            {
                if (!(p.Value.Get("EnemySet",Encounters) is string set) || !set.StartsWith("EnemySets.")) continue;
                var pool=Sets?.Child(set.Substring(10));
                string Field(string key)=>Format(p.Value.Get(key,Encounters) as double?);
                sb.AppendLine(L.Format("env.difficulty", p.Key, Field("BaseDifficulty"), Field("DepthDifficultyRamp"), Field("MinWaves"), Field("MaxWaves"), set) +
                    (pool==null ? "?" : string.Join(", ",pool.Items.OfType<string>())));
            }
            foreach (var p in Enemies.OrderBy(e=>e.Key))
            {
                var gen=p.Value.Get("GeneratorData",Enemies) as GameTable;
                sb.AppendLine(L.Format("env.enemy", p.Key, Phases(p.Key), Format(gen?.Number("DifficultyRating"))));
                var options=p.Value.Get("WeaponOptions",Enemies) as GameTable;
                if (options!=null) foreach (string id in options.Items.OfType<string>()) sb.AppendLine("  "+Attack(id));
            }
            foreach (var id in weapons.Keys.OrderBy(x=>x)) sb.AppendLine(Attack(id));
            foreach (var issue in Warnings) sb.AppendLine(L.Get("env.read")+issue);
            return sb.ToString();
        }
    }
}
