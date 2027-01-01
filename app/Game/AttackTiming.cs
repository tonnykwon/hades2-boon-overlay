using System;
using System.Collections.Generic;
using System.Linq;

namespace BoonOverlay
{
    // Time from starting one move to being able to repeat it. Shared by the overlay and --compare.
    internal static class AttackTiming
    {
        internal static object Field(GameEnvironment db, string id, string key)
        {
            db.weapons.TryGetValue(id, out var script);
            db.weaponDefs.TryGetValue(id, out var def);
            return script?.Get(key, db.weapons) ?? def?.Get(key, db.weaponDefs);
        }

        internal static bool FullCharge(GameEnvironment db, string id, out GameTable props, out double? charge)
        {
            props = new GameTable();
            charge = null;
            if (!(Field(db, id, "ChargeWeaponStages") is GameTable stages)) return true;
            foreach (var stage in stages.Rows)
            {
                if (!(stage.Number("Wait") is double wait) || wait < 0) return false;
                charge = (charge ?? 0) + wait;
                if (stage.Child("WeaponProperties") is GameTable changes)
                    foreach (var item in changes.Fields) props.Fields[item.Key] = item.Value;
            }
            return true;
        }

        internal static IEnumerable<string> Describe(GameEnvironment db, string weapons)
        {
            var queue = new Queue<string>(weapons.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            var seen = new HashSet<string>();
            while (queue.Count != 0)
            {
                string id = queue.Dequeue();
                if (!seen.Add(id)) continue;
                Seconds(db, id, out string details);
                yield return "[timing] " + details;
                if (!FullCharge(db, id, out var props, out var charge))
                    yield return "[timing] " + id + " ChargeWeaponStages.Wait=? seconds=?";
                else if (charge.HasValue)
                {
                    Seconds(db, id, out details, props, charge);
                    yield return "[timing] Ω " + details;
                }
                if (Field(db, id, "SwapOnFire") is string next && next != "null") queue.Enqueue(next);
                if (db.LinkedWeapons != null)
                    foreach (var link in db.LinkedWeapons.Names(id)) queue.Enqueue(link);
            }
        }

        internal static double? Seconds(GameEnvironment db, string id, out string details,
            GameTable overrides = null, double? charge = null)
        {
            object Read(string key) => overrides?[key] ?? Field(db, id, key);
            double? N(string key) => Read(key) as double?;
            double? duration = N("AttackDuration"), pre = N("PreAttackDuration"),
                post = N("PostAttackDuration"), interval = N("FireInterval"),
                windup = charge ?? N("ChargeTime"), cooldown = N("Cooldown"),
                spacing = N("ProjectileInterval"), count = N("NumProjectiles");
            double? block = null;
            var effects = Read("Effects") as GameTable;
            if (effects != null)
            {
                foreach (var e in effects.Rows.Where(e => e["DisableAttack"] is true && !(e["Active"] is false)))
                {
                    var seconds = e.Number("Duration") ?? e.Number("DurationFrames") / 60;
                    if (seconds > (block ?? 0)) block = seconds;
                }
            }

            // A volley, attack lock and cooldown run concurrently. Never charge cooldown twice.
            double volley = (spacing ?? 0) * Math.Max(0, (count ?? 1) - 1);
            double recovery = Math.Max(volley, Math.Max(cooldown ?? 0, block ?? 0));
            double legacy = (pre ?? 0) + (post ?? 0) + (interval ?? 0);
            double cycle = duration > 0 && charge == null ? duration.Value :
                legacy > 0 && charge == null ? legacy : (windup ?? 0) + recovery;
            double? result = cycle > 0 ? cycle : (double?)null;
            string F(double? value) => GameTable.Format(value);
            details = $"{id} lua={db.weapons.ContainsKey(id)} sjson={db.weaponDefs.ContainsKey(id)} " +
                $"AttackDuration={F(duration)} pre={F(pre)} post={F(post)} FireInterval={F(interval)} " +
                $"ChargeTime={F(windup)} Cooldown={F(cooldown)} NumProjectiles={F(count)} " +
                $"ProjectileInterval={F(spacing)} DisableAttack={F(block)} seconds={F(result)}";
            return result;
        }
    }
}
