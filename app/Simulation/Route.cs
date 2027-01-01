using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BoonOverlay
{
    internal static partial class Sim
    {
        static int Draw(Random rng, double? lo, double? hi, string id)
        {
            if (!lo.HasValue || !hi.HasValue || lo < 0 || hi < lo || hi > 1000 || lo != Math.Floor(lo.Value) || hi != Math.Floor(hi.Value))
                throw new Unknown(id);
            return rng.Next((int)lo, (int)hi + 1);
        }
        static double Number(object value, string label)
        {
            if (value is double v && !double.IsInfinity(v) && !double.IsNaN(v)) return v;
            if (value is GameTable range && range.Number("Low") is double low && range.Number("High") is double high)
                return (low + high) / 2;
            throw new Unknown(label);
        }
        static object WeaponField(GameEnvironment db, string id, string field) => AttackTiming.Field(db, id, field);
        static double Hit(GameEnvironment db, string id, GameTable ai = null)
        {
            var projectile = ai?.Text("ProjectileName") ?? WeaponField(db, id, "Projectile") as string
                ?? WeaponField(db, id, "ProjectileName") as string;
            GameTable shot = null;
            if (projectile != null) db.shots.TryGetValue(projectile, out shot);
            return Number(shot?.Get("Damage", db.shots) ?? WeaponField(db, id, "Damage"), id + ".Damage");
        }

        static double Threat(GameEnvironment db, string id, GameTable enemy)
        {
            var options = enemy.Get("WeaponOptions", db.Enemies) as GameTable;
            if (options == null || options.Items.Count == 0) throw new Unknown(id + ".WeaponOptions");
            double damage = 0, seconds = 0;
            foreach (var option in options.Items)
            {
                var name = option as string ?? (option as GameTable)?.Text("Name");
                if (name == null) throw new Unknown(id + ".WeaponOptions");
                var ai = WeaponField(db, name, "AIData") as GameTable;
                double Field(string key) => ai?.Number(key) ?? WeaponField(db, name, key) as double? ?? 0;
                double step = Field("FireInterval");
                if (ai?.Number("FireIntervalMin") is double low)
                    step = (low + (ai.Number("FireIntervalMax") ?? low)) / 2;
                double shots = ai?.Number("FireCount") ?? ai?.Number("NumProjectiles") ?? 1;
                double repeats = ai?.Number("AttackCount") ?? 1;
                double cycle = Field("PreAttackDuration") + Field("PostAttackDuration") +
                    Math.Max(1, repeats - 1) * step + Field("Cooldown");
                if (cycle <= 0 || shots <= 0 || repeats <= 0) throw new Unknown(name + ".cycle");
                seconds += cycle;
                damage += Hit(db, name, ai) * repeats * shots;
            }
            return damage / seconds;
        }
        static Enemy[] Phases(GameEnvironment db, string id)
        {
            if (!db.Enemies.TryGetValue(id, out var e)) throw new Unknown(id);
            var hp = db.EnemyHP(id) ?? throw new Unknown(id + ".MaxHealth");
            var stages = e.Get("AIStages", db.Enemies) as GameTable;
            int count = (int?)(e.Get("Phases", db.Enemies) as double?) ?? 1;
            var health = new List<double> { hp };
            if (stages != null && count > 1)
                health.AddRange(stages.Rows.Where(s => s.Number("NewMaxHealth") != null)
                    .Select(s => s.Number("NewMaxHealth").Value).Take(count - 1));
            if (health.Count != count) throw new Unknown(id + ".Phases");
            var dps = Threat(db, id, e);
            return health.Select(x => new Enemy { Id = id, HP = x, Dps = dps }).ToArray();
        }

        static IEnumerable<GameTable> Tables(GameTable root)
        {
            yield return root;
            foreach (var node in root.Rows.Concat(root.Fields.Values.OfType<GameTable>()))
                foreach (var item in Tables(node)) yield return item;
        }

        // Special biomes may use objectives instead of a room-depth gate.
        static int Gate(GameEnvironment db, char biome, Random rng, SortedSet<string> notes)
        {
            string id = biome + "_PreBoss01";
            if (!db.Rooms.TryGetValue(id, out var gate)) throw new Unknown(id);
            double? lo = gate.Number("ForceAtBiomeDepth") ?? gate.Number("ForceAtBiomeDepthMin");
            double? hi = gate.Number("ForceAtBiomeDepth") ?? gate.Number("ForceAtBiomeDepthMax");
            if (lo.HasValue) return Draw(rng, lo, hi, id);
            foreach (var t in Tables(gate))
            {
                var path = string.Join(".", t.Names("Path"));
                if (!path.Contains("RoomCount") && !path.Contains("RoomsEntered") &&
                    !path.Contains("BiomeDepth") && t["SumPrevRooms"] == null) continue;
                var value = t.Number("Value") ?? t.Number("Count");
                if (value > 0 && (t.Text("Comparison") == ">=" || t.Text("Comparison") == "=="))
                {
                    notes.Add(L.Get("trial.goal"));
                    return Draw(rng, value, value, id) + 1;
                }
            }
            // Do not invent encounter counts for objective gates that cannot be resolved.
            var sizes = db.Rooms.Where(p => p.Key.StartsWith(biome + "_")).Select(p =>
                p.Value.Number("TimeChallengeCount") ?? p.Value.Number("RequiredPylonCount") ??
                p.Value.Number("ClockworkGoal") ?? p.Value.Number("RequiredRoomCount"))
                .Where(x => x > 0).Distinct().ToArray();
            if (sizes.Length != 1) throw new Unknown(id + ".depth / objective");
            notes.Add(L.Get("trial.goal"));
            return Draw(rng, sizes[0], sizes[0], id) + 1;
        }

        static IEnumerable<string> Legal(GameEnvironment db, GameTable room)
        {
            var set = room.Get("LegalEncounters", db.Rooms);
            var values = set as GameTable;
            if (set is string path && path.StartsWith("EncounterSets.")) values = db.EncounterSets?.Child(path.Substring(14));
            if (values == null) yield break;
            foreach (var id in values.Items.OfType<string>())
            {
                if (id.StartsWith("EncounterSets.") && db.EncounterSets?.Child(id.Substring(14)) is GameTable group)
                { foreach (var n in group.Items.OfType<string>()) yield return n; }
                else yield return id;
            }
        }

        internal static Trial Generate(GameEnvironment db, RunState run, Random rng, SortedSet<string> notes,
            Dictionary<string, Enemy[]> cache, CancellationToken token)
        {
            if (run.Room.Length < 2 || run.Room[1] != '_' || run.BiomeDepth < 0) throw new Unknown("CurrentRoom / BiomeDepthCache");
            char here = run.Room[0];
            string path = "FGHI".Contains(here) ? "FGHI" : "NOPQ";
            if (!path.Contains(here)) throw new Unknown(run.Room);
            var trial = new Trial();
            var model = new EncounterModel(db);
            int depth = run.RunDepth;
            Enemy[] EnemyData(string id)
            {
                if (!cache.TryGetValue(id, out var phases)) cache[id] = phases = Phases(db, id);
                return phases;
            }
            foreach (char region in path.Substring(path.IndexOf(here)))
            {
                token.ThrowIfCancellationRequested();
                bool current = region == here;
                if (current && (run.Room.Contains("_PostBoss") || (run.Room.Contains("_Boss") && run.EncounterCompleted))) continue;
                int start = current ? run.BiomeDepth : 0;
                int gate = current && (run.Room.Contains("_PreBoss") || run.Room.Contains("_Boss")) ? start : Gate(db, region, rng, notes);
                var rooms = db.Rooms.Where(p => p.Key.StartsWith(region + "_Combat"))
                    .OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new
                    {
                        Id = p.Key,
                        Room = p.Value,
                        Encounters = Legal(db, p.Value).Where(id => db.Encounters.TryGetValue(id, out var e) && e.Get("EnemySet", db.Encounters) != null).ToArray()
                    })
                    .Where(p => p.Encounters.Length > 0).ToArray();
                int encounter = current ? run.EncounterDepth : 0;
                for (int i = start + 1; i < gate; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var options = rooms.Where(p => (p.Room.Number("MinBiomeDepth") ?? 0) <= i &&
                        (p.Room.Number("MaxBiomeDepth") ?? double.PositiveInfinity) >= i).ToArray();
                    if (options.Length == 0) throw new Unknown(region + "_Combat / LegalEncounters");
                    var room = options[rng.Next(options.Length)];
                    var id = room.Encounters[rng.Next(room.Encounters.Length)];
                    var e = db.Encounters[id];
                    if (depth >= 0) depth++;
                    if (encounter >= 0) encounter++;
                    var state = new RunState { BiomeDepth = i, EncounterDepth = encounter, RunDepth = depth };
                    double? N(string key) => e.Get(key, db.Encounters) as double?;
                    double basis = model.BaseBudget(e, state) ?? throw new Unknown(id + ".BaseDifficulty");
                    double budget = Math.Max(N("MinimumDifficulty") ?? db.Minimum ?? 0, basis);
                    if (N("DepthDifficultyRamp") == null) notes.Add(L.Get("trial.ramp"));
                    int n = Draw(rng, N("MinWaves") ?? 1, N("MaxWaves") ?? 1, id + ".Waves");
                    var waves = model.Sample(e, budget, e.Get("UseEncounterDepthForTypes", db.Encounters) is true ? encounter : i,
                        n, rng.Next(), out var issue);
                    if (waves == null) throw new Unknown(id + " / " + issue);
                    var battle = new Battle { Room = room.Id, Heal = room.Room.Number("HealAmount") ?? 0 };
                    foreach (var wave in waves)
                    {
                        var foes = new List<Enemy>();
                        foreach (var spawn in wave.Spawns)
                        {
                            var enemy = EnemyData(spawn.Id);
                            if (enemy.Length != 1 || spawn.Count > 1000) throw new Unknown(spawn.Id + ".spawn");
                            foes.AddRange(Enumerable.Repeat(enemy[0], spawn.Count));
                        }
                        battle.Waves.Add(foes.OrderByDescending(t => t.Dps).ToArray());
                    }
                    trial.Battles.Add(battle);
                }
                var bosses = db.Bosses(region).ToArray();
                if (bosses.Length == 0) throw new Unknown(region + "_Boss / WipeEnemiesOnKill");
                var boss = bosses[rng.Next(bosses.Length)];
                var fight = new Battle { Room = region + "_Boss/" + boss };
                if (db.Rooms.TryGetValue(region + "_PreBoss01", out var pre) && !(current && run.Room.Contains("_PreBoss")))
                {
                    var recovery = pre.Number("HealAmount") ?? pre.Number("HealFraction") * run.MaxHealth;
                    if (recovery > 0) trial.Battles.Add(new Battle { Room = region + "_PreBoss01", Heal = recovery.Value });
                }
                foreach (var phase in EnemyData(boss)) fight.Waves.Add(new[] { phase });
                trial.Battles.Add(fight);
                if (depth >= 0) depth += 2;
            }
            if (trial.Battles.Count == 0) throw new Unknown("route complete");
            return trial;
        }
    }
}
