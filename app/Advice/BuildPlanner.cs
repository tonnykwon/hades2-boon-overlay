using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static BoonOverlay.GameIds;

namespace BoonOverlay
{
    public sealed class PlanView
    {
        public string Title, Aspect, Note, EnvironmentSummary, Held;
        public bool InRun, DoorsOpen, Swap;
        public DateTime SavedAt;
        public BuildPlan Plan;
        public CardPlan Cards;
        public List<SlotRow> Slots;
        public List<Keepsake> Keepsakes;
        public List<KeyValuePair<string, string>> Doors;
        public List<string> Hammers, Avoid;
        public HashSet<string> Owned;
        public Dictionary<string, string> Why, HammerWhy;
        public Func<string, string> Name;
    }

    // Prepare the build and next choices for the F9 panel.
    public static partial class Advisor
    {
        internal static PlanView BuildPlan(Rules rules, RunState run, GameText names,
            GameEnvironment environment, DateTime savedAt, bool inRun)
        {
            var w = rules.Find(run);
            if (w == null) return null;

            return new PlanView
            {
                Title = w.name,
                Aspect = w.id + run.Aspect,
                Plan = w.plan,
                InRun = inRun,
                DoorsOpen = inRun && run.DoorsOpen,
                SavedAt = savedAt,
                Owned = run.Traits,
                Name = names.Title,
                Why = rules.arcana.why.ToDictionary(c => c.Key, c => c.Value +
                    (w.guides != null && w.guides.split.TryGetValue(c.Key, out var split) ? $" ({split})" : "")),
                EnvironmentSummary = inRun ? environment?.Preview(run, names.Word) : null,
                Keepsakes = Keepsakes(rules, w, run, inRun),
                Held = run.Slots.TryGetValue("Keepsake", out var worn) ? worn : "",
                Swap = inRun && run.Room.Contains("PostBoss"),
                Doors = inRun ? Doors(rules, w, run) : null,
                Slots = SlotRows(rules, w, run),
                Hammers = Hammers(w, run),
                HammerWhy = w.hammers.ToDictionary(h => h.Key, h => h.Value.why),
                Avoid = w.hammers.Where(h => h.Value.avoid).Select(h => h.Key).ToList(),
                Cards = inRun ? null : Cards(rules, w, run),
                Note = w.aspects.Contains(run.Aspect) || run.Aspect == "" ? "" : L.Get("app.default"),
            };
        }

        /// <summary>List owned hammers first, then sort by score.</summary>
        public static List<string> Hammers(WeaponRule weapon, RunState run)
        {
            return weapon.hammers.Where(h => !h.Value.avoid).OrderByDescending(h => run.Traits.Contains(h.Key))
                .ThenByDescending(h => h.Value.fit).Take(3).Select(h => h.Key).ToList();
        }

        /// <summary>
        /// Favor gods that can fill open slots. ForceBoonName in RewardLogic.lua can bring in a god beyond the usual four.
        /// Prioritize survival without Death Defiance, then key slots, remaining needs, and other options.
        /// </summary>
        public static List<Keepsake> Keepsakes(Rules rules, WeaponRule weapon, RunState run, bool inRun)
        {
            bool Can(string id) => run.Keepsakes.Contains(id) && !(inRun && (run.UsedKeepsakes.Contains(id) || run.Slots.TryGetValue("Keepsake", out var worn) && worn == id));
            var from = inRun ? run : new RunState { Aspect = run.Aspect, Weapon = run.Weapon, MaxMana = run.MaxMana };
            // Score each god mainly by the best open slot they can fill. Give less weight to other slots.
            var gods = Gods.Where(g => Can($"Force{g}BoonKeepsake")).Select(g =>
            {
                var fits = Kinds.Values.Where(s => !Holds(from, s, out _)).Select(s => Plan(rules, weapon, s, from)).Where(p => p.weight > 1)
                    .Select(p => new { p, pick = p.picks.Where(x => x.Key.StartsWith(g)).OrderByDescending(x => x.Value.fit).FirstOrDefault() })
                    .Where(x => x.pick.Value != null && x.pick.Value.fit >= 2).OrderByDescending(x => x.p.weight * 10 + x.pick.Value.fit * 5).ToList();
                return new { g, primary = fits.FirstOrDefault()?.p.id, main = fits.Count > 0 && fits[0].p.weight >= 3, score = fits.Select((f, i) => (f.p.weight * 10 + f.pick.Value.fit * 5) / (i == 0 ? 1.0 : 5)).Sum(), slots = fits.Select(f => f.p.name).ToList() };
            }).Where(x => x.score > 0).OrderByDescending(x => x.score)
              .Select(x => new { x.primary, x.main, x.slots, k = new Keepsake { kind = "God", id = $"Force{x.g}BoonKeepsake", why = inRun ? L.Format("keepsake.open", string.Join(", ", x.slots.Take(2)), GameIds.God(x.g)) : L.Format("keepsake.first", GameIds.God(x.g), x.slots[0]) } }).ToList();
            if (!inRun) return gods.Take(3).Select(x => x.k).ToList();

            bool first = run.Room.StartsWith("F_") || run.Room.StartsWith("N_");
            // Ignore current health here because the keepsake room has a healing fountain.
            bool last = run.MaxStands > 0 && run.Stands == 0, hurt = run.Stands >= 0 && run.Stands < run.MaxStands;
            string state = last ? L.Get("keepsake.none") : hurt ? L.Format("keepsake.left", run.Stands, run.MaxStands) : null;
            // Leaving the first region still counts as early. From the third region on, god keepsakes rarely pay off.
            bool late = run.Room.StartsWith("G_PostBoss") || run.Room.StartsWith("O_PostBoss") || run.Room != "" && "HIPQ".Contains(run.Room[0]);
            bool final = run.Room.StartsWith("H_PostBoss") || run.Room.StartsWith("P_PostBoss");
            var list = new List<KeyValuePair<int, Keepsake>>();
            // Suggest a second god only if they cover a different primary slot.
            var one = gods.FirstOrDefault();
            if (one != null) list.Add(new KeyValuePair<int, Keepsake>(one.main ? 80 : late ? 15 : 35, one.k));
            var two = gods.Skip(1).FirstOrDefault(x => x.main && x.primary != one.primary);
            if (two != null) list.Add(new KeyValuePair<int, Keepsake>(55, two.k));
            var goal = late ? null : weapon.goals?.FirstOrDefault(g => !run.Traits.Contains(g.id) && Can($"Force{g.god}BoonKeepsake"));
            if (goal != null && list.All(x => x.Value.id != $"Force{goal.god}BoonKeepsake"))
                list.Add(new KeyValuePair<int, Keepsake>(70, new Keepsake { kind = "God", id = $"Force{goal.god}BoonKeepsake", why = goal.why }));
            var suited = weapon.keepsakes?.FirstOrDefault(k => Can(k.id));
            if (suited != null) list.Add(new KeyValuePair<int, Keepsake>(late ? 65 : 45, suited));
            foreach (var kind in rules.keepsakes.GroupBy(k => k.kind))
            {
                var best = kind.FirstOrDefault(k => Can(k.id));
                if (best == null || best.id == suited?.id) continue;
                int need = 20; string why = null;
                if (kind.Key == "Survival") { need = last ? 100 : final ? 75 : hurt ? 60 : 40; why = state; }
                else if (kind.Key == "Mana") { if (Holds(run, "Mana", out _)) continue; need = 50; why = L.Get("keepsake.mana"); }
                else if (kind.Key == "Hex") { if (!run.Slots.ContainsKey("Spell")) continue; need = 30; why = L.Get("keepsake.hex"); }
                else if (kind.Key == "Skip") { if (!first) continue; need = 10; }
                else if (kind.Key == "Damage") need = 30;
                list.Add(new KeyValuePair<int, Keepsake>(need, why == null ? best : new Keepsake { kind = best.kind, id = best.id, why = why + ". " + best.why }));
            }
            return list.OrderByDescending(x => x.Key).Take(3).Select(x => x.Value).ToList();
        }

        /// <summary>Suggest gods to seek at exits and when to reroll a door.</summary>
        public static List<KeyValuePair<string, string>> Doors(Rules rules, WeaponRule weapon, RunState run)
        {
            var list = new List<KeyValuePair<string, string>>();
            var met = run.Met.Where(g => Gods.Contains(g)).ToList();
            // Use the four-god pool limit from MaxGodsPerRun in HeroData.lua.
            var gods = (met.Count >= 4 ? met : Gods.ToList()).Select(g =>
            {
                var fits = Kinds.Values.Select(s => new { s, plan = Plan(rules, weapon, s, run) })
                    .Select(x => new { x.plan, open = !Holds(run, x.s, out _), pick = x.plan.picks.Where(p => p.Key.StartsWith(g)).Select(p => p.Value).FirstOrDefault() })
                    .Where(x => x.open && x.plan.weight > 1 && x.pick != null && x.pick.fit >= 2).OrderByDescending(x => x.plan.weight * 10 + x.pick.fit * 5).ToList();
                return new { g, score = fits.Select((f, i) => (f.plan.weight * 10 + f.pick.fit * 5) / (i + 1)).Sum(), slots = fits.Select(f => f.plan.name).ToList() };
            }).OrderByDescending(x => x.score).ToList();
            var want = gods.Where(x => x.score > 0).ToList();
            // Once the core slots are filled, seek the gods whose later boons carry the build.
            var goals = (weapon.goals ?? new Goal[0]).Where(g => !run.Traits.Contains(g.id) && (met.Count < 4 || met.Contains(g.god))).ToList();
            if (want.Count == 0 && goals.Count > 0)
            {
                list.Add(new KeyValuePair<string, string>(L.Get("plan.door"), string.Join("\n", goals.Select(g => $"{GameIds.God(g.god)} ({g.why})"))));
                return list;
            }
            if (want.Count == 0) { list.Add(new KeyValuePair<string, string>(L.Get("plan.door"), L.Get("door.full"))); return list; }
            list.Add(new KeyValuePair<string, string>(L.Get("plan.door"), string.Join("\n", want.Take(3).Select(x => $"{GameIds.God(x.g)} ({string.Join(", ", x.slots.Take(2))})"))));
            if (run.Changes > 0 && run.Traits.Contains("DoorRerollMetaUpgrade"))
            {
                var no = gods.Where(x => x.score == 0).Select(x => GameIds.God(x.g)).ToList();
                list.Add(new KeyValuePair<string, string>(L.Get("plan.reroll"), no.Count == 0 ? L.Format("reroll.save", run.Changes)
                    : L.Format("reroll.use", run.Changes, string.Join(", ", no.Take(4)))));
            }
            return list;
        }

        // A Common-grade what-if for each core boon, not a prediction of the next reward.
        internal static Sim.Comparison PreviewCore(GameEnvironment db, Rules rules, RunState run, CancellationToken token)
        {
            if (db == null) return new Sim.Comparison();
            var ids = rules.gods.Values.SelectMany(g => g).Distinct().Where(id =>
            {
                if (!IsCore(id, out var slot, out _) || run.Traits.Contains(id)) return false;
                if (!run.Slots.TryGetValue(slot, out var old)) return true;
                return run.Traits.Contains(old) && run.Rarity.TryGetValue(old, out var grade) && grade != "Heroic";
            }).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            return Sim.Compare(db, run, ids, ids.Select(_ => "Common").ToArray(), token: token);
        }

        internal static IEnumerable<Sim.Result> Targets(Sim.Comparison preview, string slot) =>
            preview.Rows.Where(r => r.Score.HasValue && IsCore(r.Id, out var key, out _) && key == slot)
                .OrderByDescending(r => r.Score);

        public static string God(string id) => IsCore(id, out _, out var god) ? god : id;

        public static List<SlotRow> SlotRows(Rules rules, WeaponRule weapon, RunState run)
        {
            return Kinds.Values.Select(slot => new { slot, plan = Plan(rules, weapon, slot, run) }).OrderByDescending(x => x.plan.weight).Select(x =>
            {
                run.Slots.TryGetValue(x.slot, out var have);
                var groups = x.plan.picks.GroupBy(p => p.Value.fit).OrderByDescending(g => g.Key).Select(g => g.Select(p => p.Key).ToArray()).ToList();
                bool owned = IsCore(have, out _, out _);
                int now = owned && x.plan.picks.TryGetValue(have, out var p0) ? p0.fit : 0;
                return new SlotRow
                {
                    Slot = x.slot, Name = x.plan.name, Spare = !owned && x.plan.weight <= 1,
                    Owned = owned ? have : null,
                    Rarity = owned && run.Rarity.TryGetValue(have, out var rare) ? rare : "",
                    Level = owned && run.Level.TryGetValue(have, out var lv) ? lv : 1,
                    // GetReplacementTraits excludes Heroic boons. Keep boons that other effects depend on.
                    Better = !owned || run.Rarity.TryGetValue(have, out rare) && rare == "Heroic" || Needs(rules, weapon, run, have) != null ? new string[0]
                        : x.plan.picks.Where(p => p.Value.fit > now).OrderByDescending(p => p.Value.fit).Select(p => p.Key).ToArray(),
                    Top = groups.FirstOrDefault() ?? new string[0],
                    Next = groups.Skip(1).FirstOrDefault() ?? new string[0]
                };
            }).ToList();

        }

        /// <summary>Pick unlocked Arcana in priority order within the Grasp limit.</summary>
        public static CardPlan Cards(Rules rules, WeaponRule weapon, RunState run)
        {
            if (run.CardLimit <= 0) return null;
            if (!rules.arcana.order.TryGetValue(weapon.id, out var order)) order = rules.arcana.order[""];
            var plan = new CardPlan { Limit = run.CardLimit };
            foreach (var c in order.Where(run.Cards.ContainsKey))
                if (plan.Used + rules.arcana.cost[c] <= plan.Limit) { plan.Pick.Add(c); plan.Used += rules.arcana.cost[c]; }
            plan.Add = plan.Pick.Where(c => !run.Cards[c]).ToList();
            // Zero-cost cards activate automatically when their conditions are met.
            plan.Remove = run.Cards.Where(c => c.Value && rules.arcana.cost.ContainsKey(c.Key) && !plan.Pick.Contains(c.Key)).Select(c => c.Key).ToList();
            return plan;
        }

    }
}
