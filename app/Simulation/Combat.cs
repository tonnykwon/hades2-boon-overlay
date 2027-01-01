using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BoonOverlay
{
    // One trial is one shared, ordered route. Only the build changes between cards.
    internal static partial class Sim
    {
        internal sealed class Unknown : Exception { internal Unknown(string detail) : base(detail) { } }
        internal sealed class Move
        {
            internal string Id, Slot, Curse;
            internal double Damage, Seconds, Cost, Cooldown, Dot, Duration, Debuff;
            internal int Targets = 1;
        }
        internal sealed class Kit
        {
            internal readonly List<Move> Moves = new List<Move>();
            internal double Life, MaxLife, Armor, Mana, Capacity, Regen, Heal, Incoming = 1, TwoCurses;
            internal double Dodge, BurnDodge;
            internal double[] Revives = Array.Empty<double>();
        }
        internal sealed class Enemy
        {
            internal string Id;
            internal double HP, Dps;
        }
        internal sealed class Battle
        {
            internal string Room;
            internal double Heal;
            // Enemy arrays are in focus order. Their HP is copied for each attempt.
            internal readonly List<Enemy[]> Waves = new List<Enemy[]>();
        }
        internal sealed class Trial
        {
            internal readonly List<Battle> Battles = new List<Battle>();
        }
        // Each rotation has a preferred action and optional fallbacks during cooldown / low Magick.
        static IEnumerable<int[]> Priorities(Kit kit)
        {
            int n = kit.Moves.Count;
            bool Always(int index)
            {
                var m = kit.Moves[index];
                return m.Cooldown == 0 && m.Cost == 0 && m.Curse == null;
            }
            for (int i = 0; i < n; i++)
            {
                yield return new[] { i };
                if (Always(i)) continue;
                for (int j = 0; j < n; j++) if (i != j)
                {
                    yield return new[] { i, j };
                    if (Always(j)) continue;
                    for (int k = 0; k < n; k++) if (k != i && k != j) yield return new[] { i, j, k };
                }
            }
        }

        sealed class Target
        {
            internal double HP, Dps;
            internal readonly Dictionary<string, (double Until, double Dot, double Weak)> Curses =
                new Dictionary<string, (double, double, double)>();
        }

        struct Finish
        {
            internal double Time, Exposure, Mana;
            internal double[] Ready;
        }

        // Integrate only while each target lives. Split at curse expiry and lethal damage ticks.
        static Finish Fight(Kit kit, Enemy[] enemies, int[] order, Finish start, double cutoff, CancellationToken token, bool refresh = false)
        {
            var live = enemies.Select(e => new Target { HP = e.HP, Dps = e.Dps }).ToList();
            var f = new Finish { Mana = start.Mana, Ready = (double[])start.Ready.Clone() };
            int actions = 0;
            while (live.Count > 0)
            {
                if ((++actions & 255) == 0) token.ThrowIfCancellationRequested();
                if (actions > 100000) throw new Unknown("action limit");
                double delay = double.PositiveInfinity;
                int chosen = -1;
                foreach (var i in order)
                {
                    var a = kit.Moves[i];
                    if (a.Cost > kit.Capacity) continue;
                    double wait = a.Cost <= f.Mana ? 0 : kit.Regen > 0 ? (a.Cost - f.Mana) / kit.Regen : double.PositiveInfinity;
                    wait = Math.Max(wait, f.Ready[i] - f.Time);
                    if (refresh && a.Curse != null && i != order[order.Length - 1] &&
                        live[0].Curses.TryGetValue(a.Curse, out var curse))
                        wait = Math.Max(wait, curse.Until - f.Time);
                    if (wait < delay) { delay = wait; chosen = i; }
                    if (delay <= 0) break;
                }
                if (chosen < 0 && !live.Any(t => t.Curses.Values.Any(c => c.Until > f.Time && c.Dot > 0)))
                    return new Finish { Time = double.PositiveInfinity };
                var move = chosen < 0 ? null : kit.Moves[chosen];
                double next = f.Time + delay + (move?.Seconds ?? 0);
                double end = Math.Min(next, cutoff);
                if (double.IsNaN(end) || end <= f.Time) return new Finish { Time = double.PositiveInfinity };
                if (double.IsInfinity(end)) end = live.Max(t => t.Curses.Values.Select(c => c.Until).DefaultIfEmpty(0).Max());
                double elapsed = 0;
                for (int j = live.Count - 1; j >= 0; j--)
                {
                    var t = live[j];
                    double at = f.Time;
                    while (at < end && t.HP > 0)
                    {
                        double until = end, dot = 0, weak = 0;
                        foreach (var c in t.Curses.Values) if (c.Until > at)
                        { until = Math.Min(until, c.Until); dot += c.Dot; weak = Math.Max(weak, c.Weak); }
                        double dt = until - at;
                        bool killed = dot > 0 && t.HP <= dt * dot;
                        if (killed) dt = t.HP / dot;
                        // Average automatic dodge over damage, independently of the route's hit fraction.
                        bool burning = kit.BurnDodge > 0 && t.Curses.TryGetValue("BurnEffect", out var burn) && burn.Until > at;
                        double dodge = kit.Dodge + (burning ? kit.BurnDodge : 0);
                        f.Exposure += dt * t.Dps * (1 - weak) * kit.Incoming * Math.Max(0, 1 - dodge);
                        t.HP = killed ? 0 : t.HP - dt * dot;
                        at = killed ? at + dt : until;
                    }
                    elapsed = Math.Max(elapsed, at);
                    if (t.HP <= 0) live.RemoveAt(j);
                }
                if (move != null && elapsed >= f.Time + delay)
                {
                    f.Mana = Math.Min(kit.Capacity, f.Mana + delay * kit.Regen) - move.Cost;
                    f.Mana = Math.Min(kit.Capacity, Math.Max(0, f.Mana) + (elapsed - f.Time - delay) * kit.Regen);
                    f.Ready[chosen] = next + move.Cooldown;
                }
                else f.Mana = Math.Min(kit.Capacity, f.Mana + (elapsed - f.Time) * kit.Regen);
                f.Time = elapsed;
                if (live.Count == 0) break;
                if (end < next || move == null) return new Finish { Time = double.PositiveInfinity };
                for (int j = Math.Min(move.Targets, live.Count) - 1; j >= 0; j--)
                {
                    var t = live[j];
                    int active = 0;
                    foreach (var c in t.Curses.Values) if (c.Until > f.Time) active++;
                    t.HP -= move.Damage * (active >= 2 ? 1 + kit.TwoCurses : 1);
                    if (t.HP <= 0) live.RemoveAt(j);
                    else if (move.Curse != null) t.Curses[move.Curse] = (f.Time + move.Duration, move.Dot, move.Debuff);
                }
            }
            for (int i = 0; i < f.Ready.Length; i++) f.Ready[i] = Math.Max(0, f.Ready[i] - f.Time);
            return f;
        }

        // Ratios are tested against the entire route, including lethal prefixes before heals.
        internal static double Limit(Kit kit, IList<(double Damage, double Heal)> rooms)
        {
            bool Survives(double fraction)
            {
                double life = kit.Life, armor = kit.Armor;
                int revive = 0;
                foreach (var r in rooms)
                {
                    double damage = r.Damage * fraction;
                    double absorbed = Math.Min(damage, armor);
                    armor -= absorbed;
                    life -= damage - absorbed;
                    while (life <= 0)
                    {
                        if (revive >= kit.Revives.Length) return false;
                        life += Math.Min(kit.MaxLife, kit.Revives[revive++]);
                    }
                    life = Math.Min(kit.MaxLife, life + r.Heal);
                }
                return true;
            }
            if (Survives(1)) return 1;
            double lo = 0, hi = 1;
            for (int i = 0; i < 36; i++)
            {
                double mid = (lo + hi) / 2;
                if (Survives(mid)) lo = mid; else hi = mid;
            }
            return lo;
        }

        internal static double Score(Kit kit, Trial route, CancellationToken token) =>
            Score(kit, route, token, out _, out _);

        static double Score(Kit kit, Trial route, CancellationToken token, out double seconds, out double incoming)
        {
            seconds = incoming = 0;
            if (route.Battles.Count == 0 || kit.Moves.Count == 0 || kit.Life <= 0 || kit.MaxLife < kit.Life ||
                kit.Moves.Any(m => m.Seconds <= 0 || m.Damage < 0 || m.Cost < 0 || m.Cooldown < 0 || m.Targets < 1) ||
                kit.Incoming < 0 || kit.Regen < 0 || kit.Revives.Any(x => x <= 0)) throw new Unknown("HP / weapon / revive");
            var rooms = new List<(double, double)>();
            double mana = kit.Mana;
            var orders = Priorities(kit).ToArray();
            foreach (var battle in route.Battles)
            {
                token.ThrowIfCancellationRequested();
                var state = new Finish { Mana = mana, Ready = new double[kit.Moves.Count] };
                double exposure = 0;
                if (battle.Waves.Count == 0)
                {
                    if (battle.Heal <= 0) throw new Unknown(battle.Room);
                    rooms.Add((0, battle.Heal));
                    continue;
                }
                foreach (var wave in battle.Waves)
                {
                    if (wave.Length == 0 || wave.Any(e => e.HP <= 0 || e.Dps < 0)) throw new Unknown(battle.Room);
                    var best = new Finish { Time = double.PositiveInfinity };
                    foreach (var priority in orders)
                    {
                        bool curse = priority.Length > 1 && kit.Moves[priority[0]].Curse != null;
                        for (int i = 0; i < (curse ? 2 : 1); i++)
                        {
                            var f = Fight(kit, wave, priority, state, best.Time, token, i == 1);
                            if (f.Time < best.Time || (f.Time == best.Time && f.Exposure < best.Exposure)) best = f;
                        }
                    }
                    if (double.IsInfinity(best.Time) || double.IsNaN(best.Exposure) || double.IsInfinity(best.Exposure))
                        throw new Unknown(battle.Room + " / DPS");
                    state = best;
                    seconds += best.Time;
                    incoming += best.Exposure;
                    exposure += best.Exposure;
                }
                mana = state.Mana;
                rooms.Add((exposure, battle.Heal + kit.Heal));
            }
            return Limit(kit, rooms);
        }
    }
}
