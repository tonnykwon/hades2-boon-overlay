using System;
using System.Collections.Generic;
using System.Linq;

namespace BoonOverlay
{
    internal static partial class Sim
    {
        static string Lane(string id)
        {
            if (id.Contains("Cast") || id.Contains("Ranged")) return "Ranged";
            if (id.Contains("Special") || id.Contains("Secondary")) return "Secondary";
            return "Melee";
        }

        static Move ReadMove(GameEnvironment db, string id)
        {
            object Field(string name) => WeaponField(db, id, name);
            double N(string name) => Field(name) as double? ?? 0;
            string slot = Field("Slot") as string ?? Lane(id);
            if (slot == "Weapon") slot = "Melee";
            if (slot == "Special") slot = "Secondary";
            if (slot == "Cast") slot = "Ranged";
            double duration = AttackTiming.Seconds(db, id, out var timing) ?? throw new Unknown(timing);
            double hits = Field("NumProjectiles") as double? ?? 1;
            int targets = Field("MaxTargets") is double count ? (int)count : N("ImpactRadius") > 0 ? int.MaxValue : 1;
            return new Move
            {
                Id = id,
                Slot = slot,
                Seconds = duration,
                Damage = Hit(db, id) * hits,
                Cost = N("ManaCost"),
                Cooldown = 0, // Already included in the repeat time.
                Targets = targets
            };
        }

        // Match modifiers to actions by game ID, without looking up a guide score or translated name.
        internal static Kit Build(GameEnvironment db, RunState run, string offer, string grade, SortedSet<string> notes)
        {
            // A null offer is reserved for the unchanged save, never an unread card.
            GameTable added = null;
            if (run.Health <= 0 || run.MaxHealth < run.Health) throw new Unknown("Hero.Health / MaxHealth");
            if (run.Stands < 0 || run.Stands != run.ReviveHealth.Length) throw new Unknown("Hero.LastStands");
            if (offer != null && !db.Traits.TryGetValue(offer, out added)) throw new Unknown("TraitData." + offer);
            var kit = new Kit
            {
                Life = run.Health,
                MaxLife = run.MaxHealth,
                Armor = run.Armor,
                Revives = run.ReviveHealth,
                Capacity = Math.Max(0, run.MaxMana - run.ReservedMana),
                Mana = run.Mana
            };
            foreach (var id in run.Weapon.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Distinct().OrderBy(x => x, StringComparer.Ordinal))
            {
                if (id.Contains("Dash") || id.Contains("Sprint") || id.Contains("Blink") || id.Contains("Shout"))
                { notes.Add(L.Get("trial.movement")); continue; }
                var move = ReadMove(db, id);
                kit.Moves.Add(move);
            }
            if (kit.Moves.Count == 0) throw new Unknown("Hero.Weapons");
            if (kit.Moves.Any(m => m.Cost > 0) && (kit.Mana < 0 || run.MaxMana <= 0)) throw new Unknown("Hero.Mana");
            kit.Mana = Math.Min(kit.Capacity, Math.Max(0, kit.Mana));
            var active = new HashSet<string>(run.Traits);
            foreach (var card in run.Cards.Where(k => k.Value))
            {
                if (db.Arcana.TryGetValue(card.Key, out var data))
                    active.Add(data.Text("TraitName") ?? data.Text("Trait") ?? card.Key);
                else active.Add(card.Key);
            }
            if (!string.IsNullOrEmpty(run.Aspect) && !run.Aspect.StartsWith("DummyWeapon")) active.Add(run.Aspect);
            string slot = added?.Get("Slot", db.Traits) as string;
            bool pom = run.Traits.Contains(offer);
            var counts = (Air: run.Air, Boons: run.OlympianBoons);
            void AdjustCounts(string name, int delta)
            {
                if (counts.Boons >= 0)
                    counts.Boons = db.Olympian.TryGetValue(name, out bool god) ? counts.Boons + (god ? delta : 0) : -1;
                if (counts.Air < 0) return;
                if (!db.Traits.TryGetValue(name, out var item)) { counts.Air = -1; return; }
                var elements = item.Get("Elements", db.Traits) as GameTable;
                int air = elements?.Items.Count(e => e as string == "Air") ?? 0;
                if (item.Get("AddAllElements", db.Traits) is object all)
                {
                    if (!(all is double amount)) { counts.Air = -1; return; }
                    air += (int)amount;
                }
                counts.Air += delta * air;
            }
            int level = 1;
            if (pom)
            {
                if (!run.Level.TryGetValue(offer, out var current)) throw new Unknown(offer + ".StackNum");
                level = current + 1;
                run.Rarity.TryGetValue(offer, out grade);
            }
            else if (slot != null && (GameIds.Kinds.Values.Contains(slot) || slot == "Spell") &&
                run.Slots.TryGetValue(slot, out var replaced) && run.Traits.Contains(replaced))
            {
                if (!run.Level.TryGetValue(replaced, out level)) throw new Unknown(replaced + ".StackNum");
                active.Remove(replaced);
                AdjustCounts(replaced, -1);
            }
            if (offer != null && !pom) AdjustCounts(offer, 1);
            active.Remove(offer);
            foreach (var id in active.OrderBy(x => x, StringComparer.Ordinal))
            {
                if (id.StartsWith("DummyWeapon")) continue;
                if (!db.Traits.TryGetValue(id, out var trait) && !db.Arcana.TryGetValue(id, out trait))
                    throw new Unknown("TraitData." + id);
                run.Rarity.TryGetValue(id, out var rarity);
                int n = run.Level.TryGetValue(id, out var lvl) ? lvl : 1;
                Apply(db, kit, id, trait, rarity, n, false, counts, notes);
            }
            if (offer != null) Apply(db, kit, offer, added, grade, level, true, counts, notes);
            return kit;
        }

        static double Resolve(object value, GameTable trait, string grade, int level, string id)
        {
            if (value is double constant) return constant;
            if (!(value is GameTable data) || !data.Number("BaseValue").HasValue) throw new Unknown(id + ".BaseValue");
            double neutral = data["SourceIsMultiplier"] is true ? 1 : 0;
            double scale = 1;
            if (trait.Child("RarityLevels") != null)
                scale = trait.Child("RarityLevels").Child(grade ?? "")?.Number("Multiplier") ?? throw new Unknown(id + ".RarityLevels");
            double total = neutral + (data.Number("BaseValue").Value - neutral) * scale;
            if (level > 1)
            {
                var steps = data.Child("AbsoluteStackValues") ?? throw new Unknown(id + ".AbsoluteStackValues");
                int size = Math.Max(steps.Items.Count, steps.Fields.Count);
                if (size == 0 || level > 10000) throw new Unknown(id + ".StackNum");
                for (int i = 1; i < level; i++)
                {
                    int k = Math.Min(i, size);
                    total += (steps.Number(k.ToString()) ?? steps.Items.ElementAtOrDefault(k - 1) as double?
                        ?? throw new Unknown(id + ".StackNum")) - neutral;
                }
            }
            return total;
        }

        static void Apply(GameEnvironment db, Kit kit, string id, GameTable trait, string grade, int level,
            bool newCard, (int Air, int Boons) counts, SortedSet<string> notes)
        {
            object Get(string key) => trait.Get(key, db.Traits);
            double Value(object o) => Resolve(o, trait, grade, level, id);
            if (Get("RarityLevels") != null && grade == null) throw new Unknown(id + ".Rarity");
            if (Get("RequiredTrait") != null || Get("RequiredTraits") != null || Get("RequiredFalseTraits") != null)
                throw new Unknown(id + ".requirements");
            string slot = Get("Slot") as string;
            var actions = kit.Moves.Where(m => !GameIds.Kinds.Values.Contains(slot) || m.Slot == slot).ToArray();
            bool applied = false;
            void AddDodge(double chance, bool burning = false)
            {
                if (!(chance >= 0 && chance <= 1)) throw new Unknown(id + ".DodgeChance");
                if (Get("ActivationRequirements") != null || Get("OnDodgeFunction") != null)
                    throw new Unknown(id + ".conditional DodgeChance");
                if (burning) { kit.BurnDodge += chance; notes.Add(L.Get("trial.burnModel")); }
                else kit.Dodge += chance;
                notes.Add(L.Get("trial.dodgeModel"));
                applied = true;
            }
            var setup = Get("SetupFunction") as GameTable;
            if (setup?.Text("Name") == "MultipliedSpeedDodgeSetup")
            {
                if (counts.Boons < 0) throw new Unknown(id + ".OlympianBoonCount / LootData");
                AddDodge(Value(setup.Child("Args")?["SpeedDodgePerBoon"]) * counts.Boons);
            }
            if (Get("BurnMissChance") is object bonus) AddDodge(Value(bonus), true);
            void NeedMoves(Move[] moves)
            {
                if (moves.Length == 0) throw new Unknown(id + ".Weapon");
                applied = true;
            }
            if (Get("AddOutgoingDamageModifiers") is GameTable outgoing)
            {
                var allowed = outgoing.Names("ValidWeapons").ToArray();
                var moves = allowed.Length == 0 ? actions : kit.Moves.Where(m => allowed.Contains(m.Id)).ToArray();
                foreach (var kv in outgoing.Fields)
                {
                    if (kv.Key == "ValidWeapons" || kv.Key == "ProximityThreshold" || kv.Key == "ProximityThresholdExclusionBoon") continue;
                    if (kv.Key == "TwoStatusMultiplier" || kv.Key == "MinRequiredVulnerabilityMultiplier")
                    { kit.TwoCurses += Value(kv.Value) - 1; applied = true; continue; }
                    if (kv.Key != "ValidWeaponMultiplier" && kv.Key != "ProximityMultiplier" && kv.Key != "DamageMultiplier" && kv.Key != "Multiplier")
                        throw new Unknown(id + "." + kv.Key);
                    if (kv.Key == "ProximityMultiplier")
                    {
                        if (outgoing.Number("ProximityThreshold") == null) throw new Unknown(id + ".ProximityThreshold");
                        notes.Add(L.Get("trial.near") + id + " ≤ " + GameTable.Format(outgoing.Number("ProximityThreshold")));
                    }
                    double factor = Value(kv.Value);
                    NeedMoves(moves);
                    foreach (var m in moves) m.Damage *= factor;
                }
            }
            if (Get("AddIncomingDamageModifiers") is GameTable incoming)
            {
                foreach (var kv in incoming.Fields)
                {
                    if (kv.Key != "DamageMultiplier" && kv.Key != "Multiplier") throw new Unknown(id + "." + kv.Key);
                    kit.Incoming *= Value(kv.Value);
                    applied = true;
                }
            }
            if (Get("PropertyChanges") is GameTable changes)
            {
                foreach (var change in changes.Rows)
                {
                    if (change.Text("LifeProperty") == "DodgeChance")
                    {
                        if (change.Text("ChangeType") != "Add" || change["EffectName"] != null ||
                            change["Requirements"] != null || change["GameStateRequirements"] != null ||
                            (setup != null && setup.Text("Name") != "CirceShrink"))
                            throw new Unknown(id + ".DodgeChance");
                        double chance = Value(change["ChangeValue"] ?? change);
                        if (change["MultipliedByElement"] != null)
                        {
                            if (change.Text("MultipliedByElement") != "Air" || counts.Air < 0)
                                throw new Unknown(id + ".Hero.Elements.Air");
                            chance *= counts.Air;
                        }
                        AddDodge(chance);
                        continue;
                    }
                    if (setup?.Text("Name") == "CirceShrink" && change.Text("UnitProperty") == "Speed")
                    { notes.Add(L.Get("trial.movement")); continue; }
                    var name = change.Text("WeaponName");
                    var names = change.Names("WeaponNames").ToArray();
                    var moves = name != null ? kit.Moves.Where(m => m.Id == name).ToArray() :
                        names.Length > 0 ? kit.Moves.Where(m => names.Contains(m.Id)).ToArray() : actions;
                    string field = change.Text("WeaponProperty") ?? change.Text("ProjectileProperty");
                    if (field == null || change["EffectName"] != null) throw new Unknown(id + ".PropertyChanges");
                    NeedMoves(moves);
                    var v = Value(change["ChangeValue"]);
                    double Change(double x)
                    {
                        switch (change.Text("ChangeType"))
                        {
                            case "Add": return x + v;
                            case "Multiply": return x * v;
                            case "Absolute": return v;
                            default: throw new Unknown(id + ".ChangeType");
                        }
                    }
                    foreach (var m in moves)
                        switch (field)
                        {
                            case "Damage": m.Damage = Change(m.Damage); break;
                            case "Cooldown": m.Seconds = Change(m.Seconds); break;
                            case "ManaCost": m.Cost = Change(m.Cost); break;
                            case "MaxTargets": m.Targets = (int)Change(m.Targets); break;
                            default: throw new Unknown(id + "." + field);
                        }
                }
            }
            if (Get("ManaRegenPerSecond") is object regen) { kit.Regen += Value(regen); applied = true; }
            if (Get("HealPerRoom") is object heal) { kit.Heal += Value(heal); applied = true; }
            if (Get("DamageReduction") is object reduction) { kit.Incoming *= 1 - Value(reduction); applied = true; }
            if (Get("ArmorAmount") is object armor)
            {
                if (newCard) kit.Armor += Value(armor);
                applied = true;
            }
            if (Get("Curse") is GameTable curse)
            {
                NeedMoves(actions);
                foreach (var m in actions)
                {
                    if (m.Curse != null) throw new Unknown(id + ".Curse");
                    m.Curse = curse.Text("Name") ?? throw new Unknown(id + ".Curse.Name");
                    m.Duration = Value(curse["Duration"]);
                    m.Dot = curse["DamagePerSecond"] == null ? 0 : Value(curse["DamagePerSecond"]);
                    m.Debuff = curse["DamageReduction"] == null ? 0 : Value(curse["DamageReduction"]);
                    if (m.Duration <= 0 || m.Debuff < 0 || m.Debuff > 1 || m.Dot < 0) throw new Unknown(id + ".Curse");
                }
            }
            if (!applied || trait.Fields.Keys.Any(k => k.StartsWith("On") && k.EndsWith("Function")))
                throw new Unknown(id + ".effect");
        }
    }
}
