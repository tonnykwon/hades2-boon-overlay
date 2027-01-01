using System;
using System.Collections.Generic;
using System.Linq;
using static BoonOverlay.GameTable;

namespace BoonOverlay
{
    internal sealed class Wave
    {
        internal readonly List<(string Id, int Count)> Spawns = new List<(string, int)>();
        internal double? Budget;
        internal bool Incomplete;
        internal double? Health(GameEnvironment data)
        {
            if (Incomplete || Spawns.Count == 0) return null;
            double total = 0;
            foreach (var spawn in Spawns)
            {
                var hp = data.EnemyHP(spawn.Id);
                if (!hp.HasValue) return null;
                total += spawn.Count * hp.Value;
            }
            return total;
        }
        internal string Describe(GameEnvironment data) =>
            L.Format("enc.budget", Format(Budget)) + string.Join(", ", Spawns.Select(s => s.Id + " × " + s.Count)) +
            (Incomplete ? L.Get("enc.partial") : "") + L.Get("enc.sum") + Format(Health(data));
    }

    // Mirrors the base budget, wave split and spawn allocation in RunLogic.lua.
    // A generated sample is conditional on this encounter, not a prediction of the next room.
    internal sealed class EncounterModel
    {
        readonly GameEnvironment data;
        internal EncounterModel(GameEnvironment data) { this.data = data; }
        object Field(GameTable definition, string key) => definition.Get(key, data.Encounters);
        double? N(GameTable t, string key) => Field(t, key) as double?;
        bool Flag(GameTable t, string key) => Field(t, key) is true;

        internal double? BaseBudget(GameTable encounter, RunState run)
        {
            int depth = Flag(encounter, "UseRunDepth") ? run.RunDepth :
                Flag(encounter, "UseEncounterDepth") ? run.EncounterDepth : run.BiomeDepth;
            if (depth < 0 || N(encounter, "BaseDifficultyMin") != null || N(encounter, "BaseDifficultyMax") != null) return null;
            var basis = N(encounter, "BaseDifficulty");
            if (!basis.HasValue && data.Encounters.TryGetValue("Generated", out var baseEncounter)) basis = N(baseEncounter, "BaseDifficulty");
            var ramp = N(encounter, "DepthDifficultyRamp") ?? 10; // defaults in GenerateEncounter
            return (basis + depth * ramp * (N(encounter, "DepthDifficultyMultiplier") ?? 1) +
                (N(encounter, "DifficultyModifier") ?? 0)) * (N(encounter, "DifficultyMultiplier") ?? 1);
        }

        internal double[] Split(double total, int count)
        {
            var patterns = data.Patterns;
            if (patterns == null || count < 1) return null;
            var row = patterns.Child(count.ToString()) ?? patterns.Items.ElementAtOrDefault(count - 1) as GameTable;
            if (row == null || row.Items.Count != count || row.Items.Any(p => !(p is double f) || f < 0)) return null;
            var parts = row.Items.Cast<double>().ToArray();
            return Math.Abs(parts.Sum() - 1) < .000001 ? parts.Select(f => f * total).ToArray() : null;
        }

        GameTable Generator(string name) => data.Enemies.TryGetValue(name, out var enemy)
            ? enemy.Get("GeneratorData", data.Enemies) as GameTable : null;

        internal Wave Allocate(double budget, IList<string> types, Random rng)
        {
            var wave = new Wave { Budget = budget };
            if (types.Count == 0) { wave.Incomplete = true; return wave; }
            double spent = 0;
            int spare = -1;
            for (int i = 0; i < types.Count; i++)
            {
                var g = Generator(types[i]);
                if (!(g?.Number("DifficultyRating") is double cost) || cost <= 0) { wave.Incomplete = true; break; }
                double portion = budget - spent;
                if (i + 1 < types.Count)
                {
                    // RandomNormal(mean, mean/3). Match the distribution, not the engine RNG sequence.
                    double normal = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
                    portion = Math.Min(portion, budget / types.Count * (1 + normal / 3));
                }
                portion = Math.Max(cost, portion);
                int count = (int)Math.Ceiling(portion / cost);
                if (g.Number("MaxCount") is double cap)
                {
                    count = Math.Min(count, (int)cap);
                    if (spare >= 0)
                    {
                        var earlier = wave.Spawns[spare];
                        double unit = Generator(earlier.Id).Number("DifficultyRating").Value;
                        double extra = portion - count * cost;
                        if (extra > unit) wave.Spawns[spare] = (earlier.Id, earlier.Count + (int)Math.Ceiling(extra / unit));
                    }
                }
                else spare = i;
                count = Math.Max(1, count);
                wave.Spawns.Add((types[i], count));
                spent += count * cost;
            }
            return wave;
        }

        // Keep duplicate pool entries (game data weights). Refuse unresolved custom spawns.
        internal List<Wave> Sample(GameTable e, double budget, int depth, int waveCount, int seed, out string status)
        {
            status = L.Get("enc.sample");
            var parts = Split(budget, waveCount);
            var set = Field(e, "EnemySet") as string;
            var pool = set?.StartsWith("EnemySets.") == true ? data.Sets?.Child(set.Substring(10)) : Field(e, "EnemySet") as GameTable;
            int? min = (int?)N(e, "MinTypes"), max = (int?)N(e, "MaxTypes"), cap = (int?)N(e, "MaxTypesCap");
            if (depth < 0 || parts == null || pool == null || min == null || max == null || cap == null ||
                Field(e, "BuildCustomEnemySet") != null || Flag(e, "InfiniteSpawns") ||
                (Field(e, "SpawnWaves") as GameTable)?.Items.Count > 0 || Flag(e, "UseRoomEncounterEnemySet"))
            { status = L.Get("enc.special"); return null; }
            var names = pool.Items.OfType<string>().ToList();
            if (names.Count == 0 || names.Any(n => Generator(n)?.Number("DifficultyRating") == null))
            { status = L.Get("enc.missing"); return null; }
            bool Elite(string id) => data.Enemies[id].Get("IsElite", data.Enemies) is true ||
                data.Enemies[id].Names("InheritFrom").Contains("Elite");
            var rng = new Random(seed);
            var limits = Field(e, "MaxTypesPerGroup") as GameTable;
            bool InGroup(string id, string group) =>
                (data.Enemies[id].Get("Groups", data.Enemies) as GameTable)?.Items.Contains(group) == true;
            if (limits != null && (limits.Fields.Values.Any(v => !(v is double d) || d < 1) ||
                names.Any(n => !(data.Enemies[n].Get("Groups", data.Enemies) is GameTable))))
            { status = L.Get("enc.team"); return null; }
            var result = new List<Wave>();
            var blocked = new HashSet<string>();
            bool highlight = waveCount > 1 && !Flag(e, "BlockHighlightEncounter");
            string focus = null;
            int limit = (int)Math.Floor(max.Value + (N(e, "TypeCountDepthRamp") ?? 0) * depth);
            var templates = Field(e, "ManualWaveTemplates") as GameTable;
            for (int i = 0; i < parts.Length; i++)
            {
                var template = templates?.Child((i + 1).ToString()) ?? templates?.Child((i + 1 - parts.Length).ToString()) ??
                    Field(e, "WaveTemplate") as GameTable;
                if (template?.Child("Spawns")?.Items.Count > 0)
                { status = L.Get("enc.waves"); return null; }
                int lo = (int?)template?.Number("MinTypes") ?? min.Value, hi = (int?)template?.Number("MaxTypes") ?? limit;
                if (lo < 1 || hi < lo || hi == int.MaxValue || cap < 1) { status = L.Get("enc.range"); return null; }
                int wanted = Flag(e, "EscalateTypeCount") ? limit : highlight ? Math.Min(i + 1, limit) : rng.Next(lo, hi + 1);
                wanted = Math.Min(wanted, cap.Value);
                var chosen = new List<string>();
                if (focus != null) chosen.Add(focus);
                bool noElite = template?["BlockEliteTypes"] is true || (i == 0 && highlight && Flag(e, "BlockHighlightEliteTypes"));
                var denied = new HashSet<string>(blocked);
                if (focus != null) denied.UnionWith(Generator(focus).Names("BlockEnemyTypes"));
                while (chosen.Count < wanted)
                {
                    bool full = noElite || chosen.Count(Elite) >= (N(e, "MaxEliteTypes") ?? double.PositiveInfinity);
                    if (limits != null)
                        foreach (var group in limits.Fields)
                            if (chosen.Count(id => InGroup(id, group.Key)) >= (double)group.Value)
                                denied.UnionWith(names.Where(id => InGroup(id, group.Key)));
                    var candidates = names.Where(n => !denied.Contains(n) && !chosen.Contains(n) && !(full && Elite(n))
                        && !(wanted == 1 && Generator(n)["BlockSolo"] is true)).ToList();
                    if (candidates.Count == 0) break;
                    var id = candidates[rng.Next(candidates.Count)];
                    chosen.Add(id);
                    if (highlight && focus == null) { focus = id; blocked.Add(id); }
                    var exclude = Generator(id).Names("BlockEnemyTypes");
                    denied.UnionWith(exclude);
                    if (Flag(e, "BlockTypesAcrossWaves")) blocked.UnionWith(exclude);
                }
                var wave = Allocate(parts[i], chosen, rng);
                if (wave.Incomplete) { status = L.Get("enc.placement"); return null; }
                result.Add(wave);
            }
            return result;
        }

        internal IEnumerable<string> Describe(RunState run)
        {
            if (!data.Encounters.TryGetValue(run.EncounterId, out var e)) yield break;
            double? basis = BaseBudget(e, run);
            yield return L.Get("enc.base") + Format(basis) + L.Get("enc.actual") + Format(run.EncounterBudget);
            if (run.Waves.Count > 0) yield break;
            double? min = N(e, "MinimumDifficulty") ?? data.Minimum;
            double? budget = run.EncounterBudget ?? (basis.HasValue && min.HasValue ? (double?)Math.Max(min.Value, basis.Value) : null);
            if (budget == null) yield break;
            int depth = Flag(e, "UseEncounterDepthForTypes") ? run.EncounterDepth : run.BiomeDepth;
            int lo = run.WaveCount ?? (int?)N(e, "MinWaves") ?? 1;
            int hi = run.WaveCount ?? (int?)N(e, "MaxWaves") ?? 1;
            if (lo < 1 || hi > 128) yield break;
            for (int waves = lo; waves <= hi; waves++)
            {
                var model = Sample(e, budget.Value, depth, waves, 0, out string status);
                yield return L.Format("enc.status", waves, status);
                if (model != null) foreach (var wave in model) yield return "  " + wave.Describe(data);
            }
        }
    }
}
