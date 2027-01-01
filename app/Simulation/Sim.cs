using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BoonOverlay
{
    internal static partial class Sim
    {
        internal const int Trials = 100, Seed = 0;

        // Compare tolerable hit fractions on shared routes without using guide scores.
        internal static Comparison Compare(GameEnvironment db, RunState run, string[] offers,
            string[] grades, int count = Trials, int seed = Seed, CancellationToken token = default)
        {
            if (count <= 0 || offers.Length != grades.Length) throw new ArgumentException("trials / offers");

            var report = new Comparison { Seed = seed };
            var candidates = PrepareCards(db, run, offers, grades, report);
            if (candidates.Count == 0) return report;

            // The baseline shares the same generated battles but never takes a card rank.
            try
            {
                var current = Build(db, run, null, null, report.Notes);
                report.Current = new Result(current);
                candidates.Add((current, report.Current));
            }
            catch (Unknown e) { report.Current = new Result { Error = e.Message }; }

            RunTrials(db, run, candidates, report, count, token);
            if (report.Count == count) Rank(report);
            return report;
        }

        static List<(Kit Kit, Result Row)> PrepareCards(GameEnvironment db, RunState run,
            string[] offers, string[] grades, Comparison report)
        {
            var candidates = new List<(Kit, Result)>();
            for (int i = 0; i < offers.Length; i++)
            {
                var id = offers[i];
                var row = new Result
                {
                    Id = id,
                    Grade = id != null && run.Rarity.TryGetValue(id, out var owned) ? owned : grades[i]
                };
                report.Rows.Add(row);
                if (id == null) { row.Error = "OCR"; continue; }
                try
                {
                    var kit = Build(db, run, id, grades[i], report.Notes);
                    row.Load(kit);
                    candidates.Add((kit, row));
                }
                catch (Unknown e) { row.Error = e.Message; }
            }
            return candidates;
        }

        static void RunTrials(GameEnvironment db, RunState run, List<(Kit Kit, Result Row)> candidates,
            Comparison report, int count, CancellationToken token)
        {
            foreach (var key in new[] { "trial.target", "trial.rotation", "trial.spawn", "trial.attack", "trial.heal", "trial.defaults" })
                report.Notes.Add(L.Get(key));

            var rng = new Random(report.Seed);
            var cache = new Dictionary<string, Enemy[]>();
            while (report.Count < count && report.Rows.Any(c => c.Error == null))
            {
                token.ThrowIfCancellationRequested();
                Trial route;
                try { route = Generate(db, run, rng, report.Notes, cache, token); }
                catch (Unknown e)
                {
                    // If any route cannot be generated, do not rank cards from a partial sample.
                    foreach (var c in candidates) if (c.Row.Error == null) c.Row.Error = e.Message;
                    return;
                }
                if (report.Count == 0)
                    report.FirstRoute = string.Join(" → ", route.Battles.Select(b => b.Room));

                foreach (var (kit, row) in candidates)
                {
                    if (row.Error != null) continue;
                    try
                    {
                        row.Total += Score(kit, route, token, out double time, out double damage);
                        row.Seconds += time;
                        row.Incoming += damage;
                    }
                    catch (Unknown e) { row.Error = e.Message; }
                }
                report.Count++;
            }
        }

        static void Rank(Comparison report)
        {
            var valid = report.Rows.Where(r => r.Error == null).ToArray();
            foreach (var row in valid.Concat(new[] { report.Current }))
            {
                if (row.Error != null) continue;
                row.Score = row.Total / report.Count;
                row.Seconds /= report.Count;
                row.Incoming /= report.Count;
            }
            foreach (var row in valid)
                row.Rank = 1 + valid.Count(other => other.Score > row.Score + 1e-9);
        }

        internal sealed class Result
        {
            internal string Id, Error, Grade;
            internal double Total, Dodge, BurningDodge, Seconds, Incoming, Armor, Heal;
            internal Result() { }
            internal Result(Kit kit) => Load(kit);
            internal void Load(Kit kit)
            {
                Dodge = Math.Min(1, kit.Dodge);
                BurningDodge = Math.Min(1, kit.Dodge + kit.BurnDodge);
                Armor = kit.Armor;
                Heal = kit.Heal;
            }
            internal double? Score;
            internal int Rank;
        }

        internal sealed class Comparison
        {
            internal readonly List<Result> Rows = new List<Result>();
            internal readonly SortedSet<string> Notes = new SortedSet<string>();
            internal Result Current;
            internal int Count, Seed;
            internal string FirstRoute;
        }
    }
}
