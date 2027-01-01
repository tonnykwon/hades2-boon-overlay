using System;

using System.Collections.Generic;
using System.Linq;

namespace BoonOverlay
{
    // No simulated player, assumed distance, control timing or hit likelihood.
    // A skill modifier is a conditional effect on a single hit, never a run-wide DPS multiplier.
    internal static class BoonEffect
    {
        internal static double? Modifier(GameTable trait, string grade, int level, out double? range)
        {
            var changes = trait?.Child("AddOutgoingDamageModifiers");
            range = changes?.Number("ProximityThreshold");
            if (changes == null || grade == null || level < 1) return null;
            var mult = changes.Child("ProximityMultiplier") ?? changes.Child("ValidWeaponMultiplier");
            if (mult == null || !(mult["SourceIsMultiplier"] is true) ||
                (changes.Child("ProximityMultiplier") != null && !range.HasValue)) return null;
            var baseValue = mult.Number("BaseValue");
            var factor = trait.Child("RarityLevels")?.Child(grade)?.Number("Multiplier");
            if (baseValue == null || factor == null) return null;
            double bonus = (baseValue.Value - 1) * factor.Value;
            if (level == 1) return bonus;
            var steps = mult.Child("AbsoluteStackValues");
            if (steps == null || steps.Fields.Count == 0) return null;
            double? last = null;
            for (int i = 1; i <= Math.Min(level - 1, steps.Fields.Count); i++)
            {
                last = steps.Number(i.ToString());
                if (last == null) return null;
                bonus += last.Value - 1;
            }
            return bonus + Math.Max(0, level - 1 - steps.Fields.Count) * (last.Value - 1);
        }

        /// <param name="gain">Change in regular attack or special DPS used to resolve guide ties.</param>
        internal static string Effect(GameEnvironment db, RunState run, string id, string grade, out double? gain)
            => Describe(db, run, id, grade, out gain, out _);

        internal static string Describe(GameEnvironment db, RunState run, string id, string grade, out double? gain, out string detail, int? pomLevel = null)
        {
            detail = null;
            gain = null;
            if (db == null || !db.Traits.TryGetValue(id, out var trait)) return null;
            string slot = trait.Text("Slot");
            bool omegaCast = CastAction(trait, true) != null;
            if (!omegaCast && slot != "Melee" && slot != "Secondary" && slot != "Ranged") return null;
            string old = omegaCast ? id : run.Slots.TryGetValue(slot, out var equipped) ? equipped : null;
            int level = 1;
            if (old != null && run.Traits.Contains(old))
            {
                if (!run.Level.TryGetValue(old, out level)) return null;
                if (id == old)
                {
                    if (!pomLevel.HasValue || pomLevel.Value <= level || !run.Rarity.TryGetValue(id, out grade)) return null;
                    level = pomLevel.Value;
                }
            }
            else old = null;

            // Compare like with like. A charged move or an active circle is never added to normal attack DPS.
            string Rate(string label, Func<GameTable, string, int, double?> evaluate, out double? delta)
            {
                delta = null;
                if (!(evaluate(trait, grade, level) is double next)) return "";
                if (old == null)
                {
                    delta = next;
                    return L.Format("sim.rate", label, next);
                }
                if (!run.Rarity.TryGetValue(old, out var rarity) || !db.Traits.TryGetValue(old, out var owned) ||
                    !(evaluate(owned, rarity, run.Level[old]) is double now))
                    return L.Format("sim.rateUnknown", label, next);
                delta = next - now;
                return L.Format("sim.rateSwap", label, now, next, delta.Value);
            }

            if (omegaCast || slot == "Ranged")
            {
                var label = L.Get(omegaCast ? "sim.omegaCast" : "sim.cast");
                var cast = Rate(label, (t, g, n) => CastRate(db, t, g, n, omegaCast), out _);
                if (cast != "") return cast;
                // A single blast has no steady hit interval.
                var action = CastAction(trait, omegaCast);
                return !omegaCast && SingleBlast(action) && CastHit(db, trait, action, grade, level) is double blast
                    ? L.Format("sim.castHit", blast) : null;
            }
            string name = L.Get(slot == "Melee" ? "slot.attack" : "slot.special");
            string normal = Rate(name, (t, g, n) => PerSecond(db, run, t, slot, g, n), out gain);
            string charged = Rate("Ω " + name, (t, g, n) => PerSecond(db, run, t, slot, g, n, true), out var omegaGain);
            detail = string.Join(" / ", new[] { normal, charged }.Where(line => line != ""));
            string rate = gain.HasValue && omegaGain.HasValue
                ? L.Format("sim.ratePair", name, gain.Value, omegaGain.Value)
                : string.Join("\n", new[] { normal, charged }.Where(line => line != ""));
            double? bonus = Modifier(trait, grade, level, out var range);
            if (!bonus.HasValue) return rate != "" ? rate : Proc(db, trait, grade, level, name);
            var changes = trait.Child("AddOutgoingDamageModifiers");
            string skip = changes.Text("ProximityThresholdExclusionBoon");
            string condition = range.HasValue && (skip == null || !run.Traits.Contains(skip)) ? L.Format("sim.range", range) : "";
            string text = L.Format("sim.bonus", condition, name, bonus * 100);
            if (rate != "") return condition == "" ? rate : text + "\n" + rate;
            if (Hit(db, run, slot) is double hit) text += "\n" + L.Format("sim.hit", hit, hit * (1 + bonus.Value));
            // Ares adds flat damage only to a foe without its curse. The amount lives in the effect, not in the boon.
            if (changes.Text("MissingEffectName") is string curse && db.Effects.TryGetValue(curse, out var status) &&
                status.Number("BonusBaseDamageOnInflict") is double extra) text += "\n" + L.Format("sim.wound", extra);
            return text;
        }

        /// <summary>
        /// Damage the boon adds per second to one nearby foe while the player keeps using that move.
        /// Other boons, critical hits, backstabs and speed bonuses are left out, so use it only to compare cards.
        /// </summary>
        internal static double? PerSecond(GameEnvironment db, RunState run, GameTable trait, string slot, string grade, int level, bool omega = false)
        {
            if (grade == null || !(Hit(db, run, slot, out var seconds, out var hits, omega) is double hit) || seconds == null) return null;
            double pace = hits / seconds.Value, dps = hit * pace;
            if (Modifier(trait, grade, level, out _) is double bonus)
            {
                double more = dps * bonus;
                // The curse returns only after it runs out, and only the hit that applies it is stronger.
                if (trait.Child("AddOutgoingDamageModifiers").Text("MissingEffectName") is string curse)
                {
                    if (!db.Effects.TryGetValue(curse, out var status) || !(status.Number("BonusBaseDamageOnInflict") is double extra) ||
                        !(status.Child("EffectData")?.Number("Duration") is double lasts)) return null;
                    more += extra / Math.Max(lasts, 1 / pace);
                }
                return more;
            }
            var action = trait.Child("OnEnemyDamagedAction");
            var args = action?.Child("Args");
            var factor = trait.Child("RarityLevels")?.Child(grade)?.Number("Multiplier");
            if (args == null || factor == null) return null;
            double? Shot(string id) => id != null && db.shots.TryGetValue(id, out var shot) ? shot.Get("Damage", db.shots) as double? : null;
            switch (action.Text("FunctionName") ?? action.Text("EffectName"))
            {
                case "ApplyBurn":
                    // Stacks burn away at a fixed speed however fast they are added.
                    return db.Effects.TryGetValue("BurnEffect", out var fire) && fire.Number("DamagePerSecond") is double most &&
                        Value(args, "NumStacks", factor.Value, level) is double burn ? Math.Min(burn * pace, most) : (double?)null;
                case "CheckPoseidonSplash":
                    return Shot(args.Text("ProjectileName")) * Value(args, "DamageMultiplier", factor.Value, level) * pace;
                case "CheckMassiveAttack":
                    return Value(args, "Cooldown", factor.Value, level) is double wait
                        ? Shot(args.Text("ProjectileName")) * Value(args, "DamageMultiplier", factor.Value, level) / Math.Max(wait, 1 / pace) : null;
                case "DamageEchoEffect":
                    if (!db.Effects.TryGetValue("DamageEchoEffect", out var echo) || !(echo.Child("EffectData")?.Number("DamageThreshold") is double need) ||
                        !(echo.Child("EffectData").Number("Duration") is double window)) return null;
                    // The curse must collect enough damage before it expires, then rests briefly.
                    return need / dps > window ? 0
                        : Shot(echo.Text("ProjectileName")) * Value(args, "Modifier", factor.Value, level) / (need / dps + (echo.Number("Cooldown") ?? 0));
                default: return null;
            }
        }

        /// <summary>Damage of a boon that adds its own hit instead of a percentage, or null if the game data does not state it.</summary>
        static string Proc(GameEnvironment db, GameTable trait, string grade, int level, string name)
        {
            var action = trait.Child("OnEnemyDamagedAction");
            var args = action?.Child("Args");
            var factor = grade == null ? null : trait.Child("RarityLevels")?.Child(grade)?.Number("Multiplier");
            if (args == null || factor == null) return null;
            double? Shot(string id) => id != null && db.shots.TryGetValue(id, out var shot) ? shot.Get("Damage", db.shots) as double? : null;
            switch (action.Text("FunctionName") ?? action.Text("EffectName"))
            {
                case "ApplyBurn":
                    return Value(args, "NumStacks", factor.Value, level) is double burn ? L.Format("sim.burn", name, burn) : null;
                case "CheckPoseidonSplash":
                    return Shot(args.Text("ProjectileName")) * Value(args, "DamageMultiplier", factor.Value, level) is double splash
                        ? L.Format("sim.splash", name, splash) : null;
                case "CheckMassiveAttack":
                    return Shot(args.Text("ProjectileName")) * Value(args, "DamageMultiplier", factor.Value, level) is double blast &&
                        Value(args, "Cooldown", factor.Value, level) is double wait ? L.Format("sim.blast", name, wait, blast) : null;
                case "DamageEchoEffect":
                    if (!db.Effects.TryGetValue("DamageEchoEffect", out var echo)) return null;
                    return Shot(echo.Text("ProjectileName")) * Value(args, "Modifier", factor.Value, level) is double bolt &&
                        echo.Child("EffectData")?.Number("DamageThreshold") is double need ? L.Format("sim.echo", name, need, bolt) : null;
                default: return null;
            }
        }

        // Follow GetProcessedValue: rarity scales the base, then each level adds its own step and the last step repeats.
        static double? Value(GameTable args, string key, double factor, int level)
        {
            if (args.Number(key) is double plain) return plain;
            var ramp = args.Child(key);
            if (!(ramp?.Number("BaseValue") is double value) || level < 1) return null;
            value *= factor;
            var steps = ramp.Child("AbsoluteStackValues");
            if (level > 1 && (steps == null || steps.Fields.Count == 0)) return null;
            for (int i = 1; i < level; i++)
            {
                if (!(steps.Number(Math.Min(i, steps.Fields.Count).ToString()) is double step)) return null;
                value += step;
            }
            value = Math.Max(value, ramp.Number("MinimumSourceValue") ?? double.MinValue);
            return ramp["AsInt"] is true ? Math.Round(value) : value;
        }

        // Only handlers with a known activation pattern can be converted to damage per second.
        static GameTable CastAction(GameTable trait, bool omega)
        {
            if (omega)
            {
                var arm = trait.Child("OnProjectileArmFunction");
                if (arm?.Text("FunctionName") == "OnAresCastArmed") return arm;
                var end = trait.Child("OnProjectileDeathFunction");
                return end?.Text("Name") == "CheckArmedApolloCast" ? end : null;
            }
            return trait.Child("OnWeaponFiredFunctions") ?? trait.Child("OnEffectApplyFunction");
        }

        static bool SingleBlast(GameTable action)
        {
            var name = action?.Text("FunctionName");
            return name == "CheckPoseidonCastSplash" || name == "ApolloDelayedBlast" ||
                name == "CheckAresCurseApply" || name == "HeraCastCountBlast";
        }

        static GameTable CastShot(GameEnvironment db, GameTable trait, GameTable args)
        {
            var fields = trait.Child("ExtractValues")?.Rows;
            string id = fields?.FirstOrDefault(x => x.Text("BaseProperty") == "Damage")?.Text("BaseName")
                ?? args?.Text("ProjectileName");
            return id != null && db.shots.TryGetValue(id, out var shot) ? shot : null;
        }

        static double? CastHit(GameEnvironment db, GameTable trait, GameTable action, string grade, int level)
        {
            var args = action?.Child("FunctionArgs") ?? action?.Child("Args");
            if (args == null || grade == null || !(trait.Child("RarityLevels")?.Child(grade)?.Number("Multiplier") is double factor))
                return null;
            var shot = CastShot(db, trait, args);
            return (shot?.Get("Damage", db.shots) as double?) * Value(args, "DamageMultiplier", factor, level);
        }

        static double? CastRate(GameEnvironment db, GameTable trait, string grade, int level, bool omega)
        {
            var action = CastAction(trait, omega);
            var args = action?.Child("FunctionArgs") ?? action?.Child("Args");
            if (args == null || grade == null) return null;
            double? period;
            switch (action.Text("FunctionName") ?? action.Text("Name"))
            {
                case "OnZeusCast": period = args.Number("StrikeInterval"); break;
                case "ContinuousDemeterCast": period = args.Number("Delay"); break;
                case "CheckProjectilePull": period = args.Number("Interval"); break;
                case "CheckArmedApolloCast":
                case "OnAresCastArmed":
                    period = CastShot(db, trait, args)?.Get("Fuse", db.shots) as double?;
                    break;
                case "CheckCastBurnApply":
                    if (args.Number("Cooldown") is double delay && delay > 0 &&
                        trait.Child("RarityLevels")?.Child(grade)?.Number("Multiplier") is double factor &&
                        Value(args, "NumStacks", factor, level) is double burn &&
                        db.Effects.TryGetValue("BurnEffect", out var fire) && fire.Number("DamagePerSecond") is double cap)
                        return Math.Min(burn / delay, cap);
                    return null;
                default: return null;
            }
            return period > 0 ? CastHit(db, trait, action, grade, level) / period : null;
        }

        /// <summary>Average base damage of one hit over the weapon's combo. Null if an owned trait changes the weapon itself.</summary>
        internal static double? Hit(GameEnvironment db, RunState run, string slot) => Hit(db, run, slot, out _, out _);

        /// <param name="seconds">Length of the combo, or null if the weapon data does not decide it.</param>
        static double? Hit(GameEnvironment db, RunState run, string slot, out double? seconds, out double hits, bool omega = false)
        {
            seconds = null; hits = 0;
            // The save lists every equipped weapon part, including the cast and the sprint, in no fixed order.
            string first = (run.Weapon ?? "").Split(' ').FirstOrDefault(Specials.ContainsKey);
            if (first == null) return null;
            if (slot == "Secondary" && !Specials.TryGetValue(first, out first)) return null;
            if (omega) return ChargedHit(db, run, first, out seconds, out hits);
            var combo = new List<string>();
            for (string id = first; id != null && id != "null" && !combo.Contains(id);)
            {
                if (!db.weaponDefs.TryGetValue(id, out var step)) return null;
                combo.Add(id);
                id = step.Get("SwapOnFire", db.weaponDefs) as string;
            }
            if (combo.Count == 0) return null;
            var projectiles = combo.Select(id => db.weaponDefs[id].Get("Projectile", db.weaponDefs) as string).ToArray();
            foreach (string owned in run.Traits.Concat(new[] { run.Aspect }))
                if (owned != null && db.Traits.TryGetValue(owned, out var trait) && Changes(trait, combo, projectiles)) return null;
            double sum = 0, count = 0;
            double? time = 0;
            for (int i = 0; i < combo.Count; i++)
            {
                if (projectiles[i] == null || !db.shots.TryGetValue(projectiles[i], out var shot) ||
                    !(shot.Get("Damage", db.shots) is double damage)) return null;
                double shots = Math.Max(1, db.weaponDefs[combo[i]].Get("NumProjectiles", db.weaponDefs) as double? ?? 1);
                sum += damage * shots; count += shots;
                // An incomplete combo still gives us hit damage, but no reliable attack rate.
                time += AttackTiming.Seconds(db, combo[i], out _);
            }
            hits = count;
            if (time > 0 && !Irregular.Contains(first)) seconds = time;
            return sum / count;
        }

        // Skulls must be picked up again, and rockets and orbiting flames hit several times on their own schedule.
        static readonly HashSet<string> Irregular = new HashSet<string> { "WeaponLob", "WeaponLobSpecial", "WeaponSuitRanged", "WeaponTorchSpecial" };

        // A full charge is either a separate linked weapon or a sequence of Lua stages.
        // Only select a distinct weapon if the game identifies one unambiguous charged move.
        static double? ChargedHit(GameEnvironment db, RunState run, string first, out double? seconds, out double hits)
        {
            seconds = null; hits = 0;
            if (Irregular.Contains(first)) return null;
            object Read(string id, string key) => AttackTiming.Field(db, id, key);
            GameTable Stages(string id) => Read(id, "ChargeWeaponStages") as GameTable;
            string move = first;
            if (Stages(first)?.Rows.Any() != true)
            {
                var linked = db.LinkedWeapons?.Names(first).Where(id =>
                    Stages(id)?.Rows.Any() == true || (Read(id, "ManaCost") as double?) > 0).ToArray();
                if (linked?.Length != 1) return null;
                move = linked[0];
            }

            if (!AttackTiming.FullCharge(db, move, out var props, out var charge)) return null;
            object Field(string key) => props[key] ?? Read(move, key);
            if (!(Field("Projectile") is string projectile) || !db.shots.TryGetValue(projectile, out var shot) ||
                !(shot.Get("Damage", db.shots) is double damage)) return null;
            var combo = new List<string> { first, move };
            foreach (string owned in run.Traits.Concat(new[] { run.Aspect }))
                if (owned != null && db.Traits.TryGetValue(owned, out var trait) && Changes(trait, combo, new[] { projectile }))
                    return null;
            seconds = AttackTiming.Seconds(db, move, out _, props, charge);
            hits = Field("NumProjectiles") as double? ?? 1;
            return hits > 0 ? damage * (Field("DamageMultiplier") as double? ?? 1) : (double?)null;
        }

        static readonly Dictionary<string, string> Specials = new Dictionary<string, string>
        {
            ["WeaponStaffSwing"] = "WeaponStaffBall", ["WeaponDagger"] = "WeaponDaggerThrow", ["WeaponAxe"] = "WeaponAxeSpecial",
            ["WeaponTorch"] = "WeaponTorchSpecial", ["WeaponLob"] = "WeaponLobSpecial", ["WeaponSuit"] = "WeaponSuitRanged",
        };

        static bool Changes(GameTable trait, List<string> combo, string[] projectiles) =>
            (trait.Child("PropertyChanges")?.Rows ?? Enumerable.Empty<GameTable>()).Any(change =>
            {
                string weapon = change.Text("WeaponProperty");
                bool damage = change.Text("ProjectileProperty") == "Damage" || change.Child("ProjectileProperties")?["Damage"] != null;
                var fields = change.Child("WeaponProperties");
                bool swap = new[] { "Projectile", "SwapOnFire", "NumProjectiles" }.Any(key => key == weapon || fields?[key] != null);
                if (!damage && !swap) return false;
                if (change.Text("ProjectileName") is string shot) return projectiles.Contains(shot);
                if (change.Text("WeaponName") is string id) return combo.Contains(id);
                // A shared weapon set is only a name here, so assume it covers this weapon.
                return change.Child("WeaponNames") == null || change.Names("WeaponNames").Any(combo.Contains);
            });
    }
}
