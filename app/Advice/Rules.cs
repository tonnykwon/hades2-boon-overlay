using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BoonOverlay
{
    public sealed class Pick { public int fit; public string why, slot; public bool avoid; }
    public sealed class SlotRule { public string id, name; public int weight; public Dictionary<string, Pick> picks; }
    public sealed class Pivot { public string hammer, slot; public int weight; public Dictionary<string, Pick> picks; }
    public sealed class Support { public int score; public bool guess; public string why, loses; public string[] anyBoon, anyHammer; }
    public sealed class BuildPlan { public string style, start, tip; }
    public sealed class Guide { public string name, url, date; public double weight; }
    /// <summary>Votes index the guide sources. Split records disagreements between guides.</summary>
    public sealed class Guides { public Guide[] sources; public Dictionary<string, int[]> votes; public Dictionary<string, string> split; }
    public sealed class WeaponRule
    {
        public string id, name, weapon;
        public string[] aspects;
        public BuildPlan plan;
        public Dictionary<string, SlotRule> slots;
        public Pivot[] pivots;
        public Dictionary<string, Support> supports;
        public Dictionary<string, Pick> hammers;
        /// <summary>Boons from one god that this build wants once its core slots are filled, best first.</summary>
        public Goal[] goals;
        /// <summary>Keepsakes that suit this build better than the shared order, best first.</summary>
        public Keepsake[] keepsakes;
        /// <summary>Sources and recommendations for the Aspect of Momus.</summary>
        public Guides guides;
    }
    public sealed class Arcana { public Dictionary<string, int> cost; public Dictionary<string, string> why; public Dictionary<string, string[]> order; }
    public sealed class Goal { public string god, id, why; }
    public sealed class Keepsake { public string kind, id, why; }
    public sealed class SlotRow { public string Slot, Name, Owned, Rarity; public int Level; public bool Spare; public string[] Top, Next, Better; }
    public sealed class CardPlan { public List<string> Pick = new List<string>(), Add, Remove; public int Used, Limit; }
    public sealed class Rules
    {
        public string source;
        public Dictionary<string, SlotRule> slots;
        public Dictionary<string, Support> supports;
        public WeaponRule[] weapons;
        public Arcana arcana;
        /// <summary>Recommended keepsakes in priority order within each category.</summary>
        public Keepsake[] keepsakes;
        /// <summary>Boons offered by each god.</summary>
        public Dictionary<string, string[]> gods;
        /// <summary>Game asset names for boons, hammers, and Arcana.</summary>
        public Dictionary<string, string> icons;

        public string[] builds;
        public static Rules Load()
        {
            var rules = L.ReadRules<Rules>("Data.Common.json");
            rules.weapons = rules.builds.Select(id =>
            {
                var build = L.ReadRules<WeaponRule>("Data.Builds." + id + ".json");
                if (build.id != id) throw new InvalidDataException("Unexpected build ID: " + id);
                return build;
            }).ToArray();
            return rules;
        }

        public HashSet<string> Names() => new HashSet<string>(
            supports.Keys.Concat(slots.Values.SelectMany(s => s.picks.Keys)).Concat(weapons.SelectMany(w =>
                w.hammers.Keys.Concat(w.supports.Keys).Concat(w.slots.Values.SelectMany(s => s.picks.Keys))
                 .Concat(w.pivots.SelectMany(p => p.picks.Keys)))));

        public WeaponRule Find(RunState run) =>
            weapons.FirstOrDefault(w => w.aspects.Contains(run.Aspect)) ??
            weapons.FirstOrDefault(w => run.Weapon.Split(' ').Contains(w.weapon));
    }
}
