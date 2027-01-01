using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using static BoonOverlay.GameIds;

namespace BoonOverlay
{
    public enum Tone { Top, Normal, Bad, Dim }
    public sealed class Advice { public string Item, Label, Tip, Damage, Reason = ""; public Tone Tone; public int? Score; }

    /// <summary>Return a score and a reason for each offer without changing the game or its UI.</summary>
    public static partial class Advisor
    {
        static readonly Regex Core = new Regex("^(" + string.Join("|", Gods) + ")(" + string.Join("|", Kinds.Keys) + ")Boon$");

        static bool IsCore(string id, out string slot, out string god)
        {
            var m = Core.Match(id ?? "");
            slot = m.Success ? Kinds[m.Groups[2].Value] : null;
            god = m.Success ? GameIds.God(m.Groups[1].Value) : null;
            return m.Success;
        }

        /// <param name="offers">Boon IDs in screen order, with null for unreadable cards.</param>
        /// <returns>Advice in screen order, or an empty list when no card can be scored.</returns>
        /// <param name="gains">Estimated damage per card. It only separates cards the guide scores equally.</param>
        public static List<Advice> Judge(Rules rules, WeaponRule weapon, RunState run, IList<string> offers, IList<double?> gains = null)
        {
            if (weapon == null) return new List<Advice>();
            var read = offers.Where(o => o != null).ToList();
            // Treat the screen as a Pom of Power if every recognized boon is already owned.
            bool pom = read.Count > 0 && read.All(run.Traits.Contains);
            var list = offers.Select(o => o == null ? null : pom ? Pom(rules, weapon, run, o) : One(rules, weapon, run, o)).ToList();
            var judged = list.Where(a => a?.Score != null).ToList();
            if (judged.Count == 0) return new List<Advice>();
            double? Gain(Advice a) => gains?[list.IndexOf(a)];
            int Rank(Advice a) => 1 + judged.Count(b => b.Score > a.Score || b.Score == a.Score && Gain(b) - Gain(a) >= 1);
            foreach (var a in list.Where(a => a != null))
            {
                int rank = Rank(a);
                if (a.Score == null) { a.Label = L.Get("rank.none"); a.Tone = Tone.Dim; }
                else if (a.Score < 0) { a.Label = L.Get("rank.avoid"); a.Tone = Tone.Bad; }
                else if (judged.Count == 1) { a.Label = offers.Contains(null) ? L.Get("rank.reading") : a.Score >= 25 ? L.Get("rank.top") : L.Get("rank.normal"); a.Tone = Tone.Normal; }
                else { a.Label = L.Format(judged.Count(b => Rank(b) == rank) > 1 ? "rank.tie" : "rank.position", rank); a.Tone = rank == 1 ? Tone.Top : Tone.Normal; }
            }
            return list;
        }

        /// <summary>Guide ranks for the screen, or null if the guide covers none of the cards.</summary>
        internal static List<Advice> Fallback(Rules rules, RunState run, IList<string> offers, out string note, IList<double?> gains = null, IList<string> grades = null)
        {
            note = L.Get("live.unrated");
            var weapon = rules.Find(run);
            var list = Judge(rules, weapon, run, offers, gains);
            if (list.Count == 0) return null;
            var plain = gains == null ? list : Judge(rules, weapon, run, offers);
            bool split = list.Zip(plain, (a, b) => a?.Label != b?.Label).Any(x => x);
            // Compare ranks before adding the rarification hint to the winning label.
            var upgrade = Upgrade(rules, weapon, run, offers, list, grades);
            note = L.Get(split ? "live.guideDamage" : "live.guideRank") + (upgrade == null ? "" : "\n" + upgrade);
            return list.Select(a => a ?? new Advice { Label = L.Get("rank.unread"), Tone = Tone.Dim }).ToList();
        }

        // Build text for the overlay from the combat result, independently of guide scores.
        internal static List<Advice> Live(Rules rules, RunState run, Sim.Comparison report)
        {
            var weapon = rules.Find(run);
            int valid = report.Rows.Count(r => r.Score.HasValue);
            return report.Rows.Select(row =>
            {
                if (row.Id == null) return new Advice { Label = L.Get("rank.unread"), Tone = Tone.Dim };
                var card = new Advice { Item = row.Id, Tip = Tip(rules, weapon, run, row.Id) };
                if (!row.Score.HasValue)
                {
                    card.Label = L.Get("trial.unknown");
                    card.Tone = Tone.Dim;
                    return card;
                }
                bool tied = report.Rows.Count(r => r.Rank == row.Rank) > 1;
                string rank = valid == 1 ? L.Get("live.single") :
                    L.Format(tied ? "rank.tie" : "rank.position", row.Rank);
                card.Label = rank + " · " + L.Format("live.value", row.Score.Value * 100);
                card.Tone = valid > 1 && row.Rank == 1 ? Tone.Top : Tone.Normal;
                card.Reason = Change(report.Current, row);
                return card;
            }).ToList();
        }

        internal static string Change(Sim.Result current, Sim.Result card)
        {
            if (current?.Score == null) return L.Get("live.noBase");
            var lines = new List<string> { L.Format("live.delta", (card.Score.Value - current.Score.Value) * 100) };
            void Difference(string key, double from, double to)
            {
                if (from <= 0) return;
                double pct = (to - from) * 100 / from;
                if (Math.Abs(pct) >= .05) lines.Add(L.Format(key, pct));
            }
            Difference("live.time", current.Seconds, card.Seconds);
            Difference("live.damage", current.Incoming, card.Incoming);
            if (card.Armor != current.Armor) lines.Add(L.Format("live.armor", card.Armor - current.Armor));
            if (card.Heal != current.Heal) lines.Add(L.Format("live.heal", card.Heal - current.Heal));
            return string.Join("\n", lines.Take(3));
        }

        // Use only the authored play tip. Replacement advice and rarity targets depend on the old rank.
        static string Tip(Rules rules, WeaponRule weapon, RunState run, string id)
        {
            if (weapon != null)
            {
                if (weapon.hammers.TryGetValue(id, out var hammer)) return hammer.why;
                if (IsCore(id, out var slot, out _) &&
                    Plan(rules, weapon, slot, run).picks.TryGetValue(id, out var pick)) return pick.why;
            }
            Support support;
            if ((weapon == null || !weapon.supports.TryGetValue(id, out support)) &&
                !rules.supports.TryGetValue(id, out support)) return null;
            if (!Has(run, support.anyBoon) || !Has(run, support.anyHammer)) return null;
            return support.why + (support.guess ? L.Get("rank.guess") : "");
        }

        static Advice One(Rules rules, WeaponRule weapon, RunState run, string id)
        {
            var a = new Advice { Item = id };
            if (weapon.hammers.TryGetValue(id, out var hammer))
            {
                a.Score = hammer.avoid ? -10 : hammer.fit * 10; a.Reason = hammer.why;
                // Favor a hammer that improves a slot where the player already has a boon.
                if (!hammer.avoid && Holds(run, hammer.slot, out var god)) { a.Score += 3; a.Reason += L.Format("hammer.match", god); }
                int votes = weapon.guides == null ? 0 : Votes(weapon, id).Length;
                if (votes > 0) a.Reason += L.Format("guide.votes", weapon.guides.sources.Length, votes);
                return a;
            }
            if (IsCore(id, out var slot, out _)) { JudgeCore(rules, weapon, a, Plan(rules, weapon, slot, run), run, slot); return a; }
            if (!weapon.supports.TryGetValue(id, out var s) && !rules.supports.TryGetValue(id, out s)) return a;
            if (s.loses != null && rules.gods[s.loses].Any(run.Traits.Contains)) { a.Score = -5; a.Reason = L.Format("trade.loss", GameIds.God(s.loses)); }
            else if (Has(run, s.anyBoon) && Has(run, s.anyHammer)) { a.Score = s.score; a.Reason = s.why + (s.guess ? L.Get("rank.guess") : ""); }
            else { a.Score = 14; a.Reason = L.Get("rank.weak"); }
            return a;
        }

        static int[] Votes(WeaponRule weapon, string id) => weapon.guides.votes.TryGetValue(id, out var v) ? v : new int[0];
        static bool Holds(RunState run, string slot, out string god)
        {
            god = null;
            return slot != null && run.Slots.TryGetValue(slot, out var id) && IsCore(id, out _, out god);
        }

        // Prioritize the main damage source and reduce the benefit of further Pom levels.
        static Advice Pom(Rules rules, WeaponRule weapon, RunState run, string id)
        {
            var a = new Advice { Item = id };
            int level = run.Level.TryGetValue(id, out var l) ? l : 1;
            if (IsCore(id, out var slot, out _))
            {
                var plan = Plan(rules, weapon, slot, run);
                bool damage = slot == "Melee" || slot == "Secondary";
                a.Score = plan.weight * 10 + (plan.picks.TryGetValue(id, out var p) ? p.fit * 5 : 0) + (damage ? 15 : 0);
                a.Reason = damage ? L.Format("pom.main", plan.name) : L.Format("pom.boost", plan.name);
            }
            else
            {
                a.Score = weapon.supports.TryGetValue(id, out var s) || rules.supports.TryGetValue(id, out s) ? s.score / 2 : 5;
                a.Reason = L.Get("pom.later");
            }
            if (level >= 3) { a.Score = a.Score / 2; a.Reason = L.Format("pom.high", level); }
            return a;
        }


        /// <summary>Mark a good rarification target on the rank line.</summary>
        public static string Upgrade(Rules rules, WeaponRule weapon, RunState run, IList<string> offers, IList<Advice> advice, IList<string> grades)
        {
            var read = offers.Where(o => o != null).ToList();
            if (run.Upgrades == 0 || read.Count == 0 || read.All(run.Traits.Contains)) return null;
            bool ours = run.UpgradeGod != "" ? rules.gods.TryGetValue(run.UpgradeGod, out var list) && read.All(o => Of(run.UpgradeGod, list, o))
                : rules.gods.Any(g => g.Key != "Hermes" && read.All(o => Of(g.Key, g.Value, o)));
            if (!ours) return null;
            bool Eligible(int i)
            {
                if (grades == null || i >= grades.Count) return false;
                int tier = Array.IndexOf(Grades, grades[i]);
                return tier >= 0 && tier < run.UpgradeMax && tier < Grades.Length - 1;
            }
            var best = advice.Where((a, i) => a?.Tone == Tone.Top && Eligible(i)).FirstOrDefault();
            if (best == null) return null;
            if (!IsCore(best.Item, out var slot, out _) || !Plan(rules, weapon, slot, run).picks.TryGetValue(best.Item, out var pick) || pick.fit < 2)
                return L.Format("upgrade.save", run.Upgrades);
            best.Label += " " + L.Get("upgrade.target");
            return null;
        }
        static bool Of(string god, string[] list, string id) => id.StartsWith(god) || list.Contains(id);
        static bool Has(RunState run, string[] any) => any == null || any.Any(run.Traits.Contains);

        static SlotRule Plan(Rules rules, WeaponRule weapon, string slot, RunState run)
        {
            if (!weapon.slots.TryGetValue(slot, out var from)) from = rules.slots[slot];
            var plan = new SlotRule { id = slot, name = from.name, weight = from.weight, picks = new Dictionary<string, Pick>(from.picks) };
            foreach (var p in weapon.pivots.Where(p => p.slot == slot && run.Traits.Contains(p.hammer)))
            {
                plan.weight = p.weight;
                foreach (var pick in p.picks) plan.picks[pick.Key] = pick.Value;
            }
            // Raise the priority of the slot improved by the hammer.
            if (!weapon.pivots.Any(p => p.slot == slot && run.Traits.Contains(p.hammer)) && weapon.hammers.Any(h => h.Value.slot == slot && run.Traits.Contains(h.Key)))
                plan.weight = System.Math.Min(5, plan.weight + 1);
            return plan;
        }

        // Find a support boon that would lose its last prerequisite if this boon were replaced.
        static string Needs(Rules rules, WeaponRule weapon, RunState run, string id) =>
            weapon.supports.Concat(rules.supports).Where(s => run.Traits.Contains(s.Key) && s.Value.anyBoon != null
                && s.Value.anyBoon.Contains(id) && !s.Value.anyBoon.Any(b => b != id && run.Traits.Contains(b))).Select(s => s.Key).FirstOrDefault();

        static void JudgeCore(Rules rules, WeaponRule weapon, Advice a, SlotRule plan, RunState run, string slot)
        {
            plan.picks.TryGetValue(a.Item, out var pick);
            int fit = pick?.fit ?? 0;
            run.Slots.TryGetValue(slot, out var current);
            if (current == a.Item) { a.Score = plan.weight * 5; a.Reason = L.Get("pom.owned"); return; }
            if (IsCore(current, out _, out var god))
            {
                int have = plan.picks.TryGetValue(current, out var c) ? c.fit : 0;
                // GetReplacementTraits raises rarity by one tier and preserves the level.
                if (Needs(rules, weapon, run, current) != null) { a.Score = -10; a.Reason = L.Format("swap.needs", god, plan.name); }
                else if (fit == have && fit > 0) { a.Score = 16; a.Reason = L.Format("swap.same", god, plan.name); }
                else if (fit > have) { a.Score = 20 + (fit - have) * 5; a.Reason = L.Format("swap.better", god, pick.why); }
                else { a.Score = -10 + fit - have; a.Reason = L.Format("swap.keep", god, plan.name); }
                return;
            }
            if (pick != null) { a.Score = plan.weight * 10 + fit * 5; a.Reason = pick.why; return; }
            else { a.Score = plan.weight * 5; a.Reason = L.Format("slot.low", plan.name); }
        }
    }
}
