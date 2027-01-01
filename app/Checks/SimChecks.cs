using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BoonOverlay
{
    // All combat values below are synthetic fixtures. Never used to complete a missing game value.
    static class SimChecks
    {
        static GameEnvironment Fixture()
        {
            var db = new GameEnvironment();
            db.Import("EnemyData_Test.lua", @"UnitSetData.Test={
                Light={MaxHealth=100,WeaponOptions={'Bolt'},GeneratorData={DifficultyRating=60}},
                Heavy={MaxHealth=160,WeaponOptions={'Bolt'},GeneratorData={DifficultyRating=90}},
                Boss={MaxHealth=400, Phases=2,AIStages={{NewMaxHealth=200}},WeaponOptions={'Bolt'}} }");
            db.Import("EnemySets.lua", "EnemySets={Test={'Light','Heavy'}}");
            db.Import("WeaponData_Test.lua", @"WeaponSetData={Bolt={AIData={ProjectileName='Ball',
                PreAttackDuration=0.4,PostAttackDuration=0.4,FireIntervalMin=0.2,FireIntervalMax=0.2}}}");
            db.Import("Combat.sjson", @"Projectiles=[ {Name='Ball' Damage=10} ]
                Weapons=[{Name='WeaponStaffSwing' Damage=40 Cooldown=1 Slot='Melee'}
                {Name='WeaponStaffSpecial' Damage=30 Cooldown=1 Slot='Secondary'}
                {Name='WeaponCast' Damage=100 Cooldown=1 Slot='Ranged' ManaCost=10 MaxTargets=10}]");
            db.Import("TraitData_Test.lua", @"TraitData={
                StaffSelfHitAspect={AddOutgoingDamageModifiers={DamageMultiplier=1.1}},
                StaffFastSpecialTrait={PropertyChanges={{WeaponName='WeaponStaffSpecial',
                    WeaponProperty='Cooldown',ChangeType='Multiply',ChangeValue=0.8}}},
                TestMetaUpgrade={ManaRegenPerSecond=1},
                AphroditeSpecialBoon={Slot='Secondary',RarityLevels={Common={Multiplier=1},Rare={Multiplier=1.25}},
                    AddOutgoingDamageModifiers={ProximityThreshold=430,ProximityMultiplier={
                    SourceIsMultiplier=true,BaseValue=1.8,AbsoluteStackValues={[1]=1.25,[2]=1.15}}}},
                ApolloWeaponBoon={Slot='Melee',AddOutgoingDamageModifiers={ValidWeaponMultiplier=1.5}},
                ArmorBoon={ArmorAmount=45},
                TestReplacedBoon={Slot='Melee',AddOutgoingDamageModifiers={ValidWeaponMultiplier=2}},
                TestDot={Slot='Ranged',Curse={Name='Fire',Duration=3,DamagePerSecond=20}},
                TestDefense={AddIncomingDamageModifiers={DamageMultiplier=0.5}},
                TestUnknown={OnAttackFunction='Custom'} }");
            db.Import("EncounterData_Test.lua", @"WaveDifficultyPatterns={{1},{0.5,0.5}}
                EncounterData={GeneratedTest={BaseDifficulty=120,DepthDifficultyRamp=10,MinWaves=1,MaxWaves=2,
                MinTypes=1,MaxTypes=2,MaxTypesCap=2,EnemySet=EnemySets.Test},
                BossTest={WipeEnemiesOnKill='Boss'}}");
            foreach (char b in "FGHINOPQ")
                db.Import("RoomData.lua", "RoomSetData." + b + "={" + b + "_Combat01={LegalEncounters={'GeneratedTest'}}," +
                    b + "_PreBoss01={ForceAtBiomeDepth=3,HealAmount=5}," + b + "_Boss01={LegalEncounters={'BossTest'}}}");
            return db;
        }

        static RunState Snapshot() => new RunState
        {
            Room = "P_Combat01",
            BiomeDepth = 1,
            RunDepth = 10,
            EncounterDepth = 1,
            Health = 90,
            MaxHealth = 100,
            Stands = 0,
            MaxMana = 20,
            Mana = 20,
            Aspect = "StaffSelfHitAspect",
            Weapon = "WeaponStaffSwing WeaponStaffSpecial WeaponCast",
            Traits = { "StaffFastSpecialTrait" },
            Cards = { ["TestMetaUpgrade"] = true }
        };

        static readonly string[] Cards = { "AphroditeSpecialBoon", "ApolloWeaponBoon", "ArmorBoon" };
        static readonly string[] Grades = { "Rare", "Common", "Common" };
        static void CheckDodge(Action<bool, string> check)
        {
            bool Close(double a, double b) => Math.Abs(a - b) < 1e-7;
            var db = Fixture();
            db.Import("LootData_Test.lua", @"LootSetData.Test={
                Hermes={GodLoot=false,TreatAsGodLootByShops=true,Traits={'DodgeChanceBoon'}},
                Other={GodLoot=true,Traits={'BurnArmorBoon','ElementalDodgeBoon'},
                    WeaponUpgrades={'ApolloWeaponBoon','TestReplacedBoon'}}}");
            db.Import("TraitData_Test.lua", @"OverwriteTableKeys(TraitData,{
                AirBoon={Elements={'Air'}},
                DodgeChanceBoon={InheritFrom={'AirBoon'},RarityLevels={Rare={Multiplier=1.5}},
                    SetupFunction={Name='MultipliedSpeedDodgeSetup',Args={SpeedDodgePerBoon={BaseValue=0.01}}}},
                BurnArmorBoon={RarityLevels={Rare={Multiplier=1.25}},
                    PropertyChanges={{LifeProperty='DodgeChance',ChangeType='Add',BaseValue=0.04,AbsoluteStackValues={[1]=0.01}}},
                    BurnMissChance={BaseValue=0.04,AbsoluteStackValues={[1]=0.01}}},
                ElementalDodgeBoon={PropertyChanges={{LifeProperty='DodgeChance',ChangeType='Add',BaseValue=0.02,MultipliedByElement='Air'}}},
                FixedDodge={PropertyChanges={{LifeProperty='DodgeChance',ChangeType='Add',ChangeValue=0.2}}},
                Conditional={ActivationRequirements={},PropertyChanges={{LifeProperty='DodgeChance',ChangeType='Add',ChangeValue=0.2}}},
                Decaying={OnDodgeFunction={FunctionName='DiminishingDodge'}} })");
            var run = Snapshot();
            run.Health = 100;
            Sim.Kit Build(string name) => Sim.Build(db, run, name, "Rare", new SortedSet<string>());
            var trial = new Sim.Trial();
            var room = new Sim.Battle { Room = "Test" };
            trial.Battles.Add(room);
            room.Waves.Add(new[] { new Sim.Enemy { HP = 40, Dps = 400 } });
            double Score(Sim.Kit k) => Sim.Score(k, trial, CancellationToken.None);
            check(Close(Score(Build("ApolloWeaponBoon")), .25) && Close(Score(Build("FixedDodge")), .3125),
                "총피해 400, 체력 100에서 자동 회피 20% 적용");
            var fixedKit = Build("FixedDodge");
            fixedKit.Incoming = .5;
            check(Close(Score(fixedKit), .625), "자동 회피와 피해 감소를 각각 한 번만 적용");
            var unknown = Sim.Compare(db, run, new[] { "DodgeChanceBoon", "ElementalDodgeBoon", "Conditional", "Decaying" },
                new[] { "Rare", "Rare", "Rare", "Rare" }, 1);
            check(unknown.Rows.All(r => r.Score == null && r.Error != null), "은혜 수·공기 누락 및 미지원 발동 조건 제외");
            run.Air = 2;
            run.OlympianBoons = 3;
            run.Traits.Add("ElementalDodgeBoon");
            check(Close(Build("DodgeChanceBoon").Dodge, .12), "새 은혜 자신과 추가 공기까지 반영");
            run.Traits.Clear();
            run.Traits.Add("DodgeChanceBoon");
            run.Rarity["DodgeChanceBoon"] = "Rare";
            run.Slots["Melee"] = "TestReplacedBoon";
            run.Traits.Add("TestReplacedBoon");
            run.Level["TestReplacedBoon"] = 1;
            check(Close(Build("ApolloWeaponBoon").Dodge, .045), "교체 시 보유 은혜 수 유지");
            run.Traits.Add("BurnArmorBoon");
            run.Level["BurnArmorBoon"] = 1;
            run.Rarity["BurnArmorBoon"] = "Rare";
            var burn = Build("BurnArmorBoon");
            check(Close(burn.Dodge, .105) && Close(burn.BurnDodge, .06), "석류 강화는 은혜 수 유지, 희귀도와 레벨 적용");
            burn.Moves.Clear();
            burn.Moves.Add(new Sim.Move { Damage = 10, Seconds = 1, Curse = "BurnEffect", Duration = .5 });
            room.Waves[0] = new[] { new Sim.Enemy { HP = 20, Dps = 100 }, new Sim.Enemy { HP = 10, Dps = 100 } };
            check(Close(Score(burn), 100 / (500 * .895 - 50 * .06)), "불타는 적 한 마리의 0.5초 동안만 추가 회피");
            var report = Sim.Compare(db, run, new[] { "BurnArmorBoon" }, new[] { "Rare" }, 2);
            check(report.Rows[0].Score.HasValue && Close(report.Rows[0].BurningDodge, .165) &&
                ComparisonWriter.Format(report, x => x, Array.Empty<string>()).Contains(L.Format("trial.dodge", 10.5)),
                "비교 보고서에 자동 회피와 조건부 회피 구분");
        }

        static void CheckOverlay(Action<bool, string> check)
        {
            var db = Fixture();
            var run = Snapshot();
            var before = L.Code;
            try
            {
                foreach (var language in new[] { L.Korean, L.English })
                {
                    L.Use(language);
                    var rules = Rules.Load();
                    var guides = Advisor.Judge(rules, rules.Find(run), run, Cards);
                    var job = new ComparisonWriter().Queue(db, run, Cards, Grades, ComparisonWriter.Labels(guides), x => x, false);
                    var report = job.GetAwaiter().GetResult();
                    var live = Advisor.Live(rules, run, report);
                    var baseline = Sim.Build(db, run, null, null, new SortedSet<string>());
                    check(report.Current.Score > 0 && report.Current.Rank == 0 && baseline.Armor == 0 &&
                        report.Current.Seconds > report.Rows[0].Seconds && report.Current.Incoming > report.Rows[0].Incoming,
                        "현재 세팅과 같은 경로에서 시간·피해를 비교하고 기준값은 순위에서 제외");
                    check(guides[2].Label == L.Format("rank.position", 3) && live[2].Label.StartsWith(L.Format("rank.position", 2)) &&
                        live[2].Reason.Contains(L.Format("live.armor", 45)) && live[0].Tip != null &&
                        live[0].Reason.Contains(L.Format("live.delta", 100 * (report.Rows[0].Score.Value - report.Current.Score.Value))) &&
                        !live[0].Reason.Contains(live[0].Tip), "공략과 순위가 달라도 전투 순위, 변화량, 운용 팁을 구분");
                    var partial = Sim.Compare(db, run, new[] { null, "TestUnknown", "TestDefense" }, Grades, 2);
                    live = Advisor.Live(rules, run, partial);
                    check(live[0].Label == L.Get("rank.unread") && live[1].Label == L.Get("trial.unknown") &&
                        live[2].Label.StartsWith(L.Get("live.single")) && live.All(a => a.Tone != Tone.Top),
                        "못 읽은 카드와 미지원 카드를 빼고 한 장만 계산되면 1위로 단정하지 않음");
                    var tied = Sim.Compare(db, run, new[] { "TestDefense", "TestDefense" }, new string[2], 2);
                    check(Advisor.Live(rules, run, tied).All(a => a.Label.StartsWith(L.Format("rank.tie", 1))), "전투 점수 동점");
                    var preview = Advisor.PreviewCore(db, rules, run, CancellationToken.None);
                    check(preview.Count == 100 && Advisor.Targets(preview, "Melee").First().Score == report.Rows[1].Score &&
                        preview.Current.Score == report.Current.Score && preview.Rows.All(r => r.Grade == "Common"),
                        "F9과 같은 등급의 실제 선택지는 동일한 기준과 결과 사용");
                }
            }
            finally { L.Use(before); }

            var dagger = new RunState { Aspect = "DaggerBackstabAspect", Weapon = "WeaponDagger " };
            var hera = new[] { "HeraWeaponBoon", null, "HeraManaBoon" };
            var failed = Sim.Compare(db, dagger, hera, new string[3], 2);
            var fallback = Advisor.Fallback(Rules.Load(), dagger, hera, out var reason);
            check(failed.Rows.All(r => r.Score == null) && fallback[0].Label == L.Format("rank.position", 1) &&
                fallback[0].Reason != "" && fallback[1].Label == L.Get("rank.unread") && reason == L.Get("live.guideRank"),
                "전투 계산이 모두 실패하면 공략 순위 표시");

            var swap = Snapshot();
            swap.Slots["Melee"] = "TestUnknown";
            swap.Traits.Add("TestUnknown");
            swap.Level["TestUnknown"] = 1;
            var missing = Sim.Compare(db, swap, Cards, Grades, 2);
            check(missing.Rows[1].Score.HasValue && missing.Current.Score == null &&
                Advisor.Live(Rules.Load(), swap, missing)[1].Reason == L.Get("live.noBase"),
                "교체 후에만 계산 가능한 카드의 변화량을 꾸며내지 않음");
            swap.Rarity["TestUnknown"] = "Heroic";
            check(!Advisor.PreviewCore(db, Rules.Load(), swap, CancellationToken.None).Rows.Any(r => r.Id == "ApolloWeaponBoon"),
                "F9에서 영웅 등급 교체 후보 제외");
        }

        internal static void Run(Action<bool, string> check, Action<string> say)
        {
            CheckDodge(check);
            CheckOverlay(check);
            bool Close(double a, double b) => Math.Abs(a - b) < 1e-7;
            var kit = new Sim.Kit { Life = 100, MaxLife = 100 };
            double Limit(params (double, double)[] rooms) => Sim.Limit(kit, rooms);
            check(Close(Limit((200, 0), (200, 0)), .25), "체력을 방 사이에 이월");
            check(Close(Limit((300, 100), (100, 0)), 1.0 / 3), "죽은 방 뒤의 회복을 미리 쓰지 않음");
            check(Close(Limit((100, 200), (200, 0)), .5), "회복 상한");
            kit.Armor = 20; kit.Revives = new[] { 40.0 };
            check(Close(Limit((200, 0), (200, 0)), .4), "방어막과 부활 체력은 한 번만 사용");
            check(Limit((10, 0)) == 1, "피격률 상한");
            kit.Armor = 0; kit.Revives = Array.Empty<double>(); kit.Life = 10;
            var battle = new Sim.Battle { Room = "Test" };
            var trial = new Sim.Trial(); trial.Battles.Add(battle);
            battle.Waves.Add(new[] { new Sim.Enemy { HP = 100, Dps = 30 }, new Sim.Enemy { HP = 100, Dps = 5 } });
            kit.Moves.Add(new Sim.Move { Damage = 100, Seconds = 1 });
            double Score() => Sim.Score(kit, trial, CancellationToken.None);
            check(Close(Score(), 10.0 / 40), "죽은 적은 바로 제외");
            kit.Moves[0].Targets = 2;
            check(Close(Score(), 10.0 / 35), "범위 공격");
            kit.Incoming = .5;
            check(Close(Score(), 20.0 / 35), "피해 감소");
            kit.Incoming = 1;
            kit.Moves.Add(new Sim.Move { Damage = 200, Seconds = .5, Cost = 10, Targets = 2 });
            kit.Capacity = 10; kit.Mana = 0;
            check(Close(Score(), 10.0 / 35), "마력이 없으면 대체 공격");
            kit.Mana = 10;
            check(Close(Score(), 10.0 / 17.5), "마력이 있으면 더 빠른 공격");
            kit.Moves.Clear();
            kit.Moves.Add(new Sim.Move { Damage = 50, Seconds = 1, Targets = 2, Curse = "Fire", Dot = 100, Duration = 2 });
            check(Close(Score(), 10.0 / 52.5), "지속 피해 도중 사망 시점");
            kit.Moves.Clear();
            kit.Moves.Add(new Sim.Move { Damage = 10, Seconds = 1, Targets = 2, Curse = "A", Duration = 10 });
            kit.Moves.Add(new Sim.Move { Damage = 10, Seconds = 1, Targets = 2, Curse = "B", Duration = 10 });
            kit.Moves.Add(new Sim.Move { Damage = 40, Seconds = 1, Targets = 2 });
            kit.TwoCurses = 2;
            battle.Waves[0][0].HP = battle.Waves[0][1].HP = 140;
            check(Close(Score(), 10.0 / 105), "저주 2개를 건 뒤 주력 공격으로 전환");
            var rules = Rules.Load(); var db = Fixture(); var run = Snapshot();
            var notes = new SortedSet<string>();
            var built = Sim.Build(db, run, Cards[0], "Rare", notes);
            check(built.Regen == 1 && Close(built.Moves.Single(m => m.Slot == "Secondary").Damage, 66) && Close(built.Moves.Single(m => m.Slot == "Secondary").Seconds, .8), "양상·망치·등급·아르카나 동시 적용");
            var locked = Fixture();
            locked.Import("Locked.sjson", "Weapons=[{Name='WeaponStaffSwing' Slot='Melee' Damage=40 ChargeTime=0.2 Effects=[{DisableAttack=true DurationFrames=18}]}]");
            var timed = Sim.Build(locked, run, Cards[0], "Rare", notes);
            check(Close(timed.Moves.Single(m => m.Id == "WeaponStaffSwing").Seconds, 0.5), "시뮬레이션에서도 공격 준비와 공격 제한 프레임 적용");
            db.Import("MetaUpgradeData.lua", "MetaUpgradeData={CardName={TraitName='TestMetaUpgrade'}}");
            var arcana = Snapshot(); arcana.Cards.Clear(); arcana.Cards.Add("CardName", true);
            check(Sim.Build(db, arcana, Cards[0], "Rare", notes).Regen == 1, "장착 아르카나를 특성 ID로 변환");
            var swap = Snapshot();
            swap.Slots["Melee"] = "TestReplacedBoon"; swap.Traits.Add("TestReplacedBoon"); swap.Level["TestReplacedBoon"] = 1;
            check(Close(Sim.Build(db, swap, Cards[1], "Common", notes).Moves.Single(m => m.Slot == "Melee").Damage, 66) &&
                swap.Traits.Contains("TestReplacedBoon"), "교체 시 기존 은혜 중복 방지 및 원본 보존");
            var pom = Snapshot();
            pom.Traits.Add(Cards[0]); pom.Level[Cards[0]] = 1; pom.Rarity[Cards[0]] = "Rare";
            check(Close(Sim.Build(db, pom, Cards[0], null, notes).Moves.Single(m => m.Slot == "Secondary").Damage, 74.25), "석류가 보유 등급과 다음 레벨 반영");
            var report = Sim.Compare(db, run, Cards, Grades);
            var reverse = Sim.Compare(db, run, Cards.Reverse().ToArray(), Grades.Reverse().ToArray());
            check(report.Count == 100 && report.Rows.All(r => r.Score > 0 && r.Score < 1) &&
                report.Rows.Select(r => r.Score).SequenceEqual(reverse.Rows.Select(r => r.Score).Reverse()), "100판 공통 경로와 카드 순서 독립");
            check(report.FirstRoute?.EndsWith("Q_Boss/Boss") == true, "올림푸스에서 지상 최종 보스까지");
            say("합성 모모스 예시 · 전투 수치는 테스트용이며 실제 게임 수치가 아님");
            var advice = Advisor.Judge(rules, rules.Find(run), run, Cards);
            var labels = ComparisonWriter.Labels(advice);
            var before = labels[0];
            advice[0].Label = "screen";
            check(labels[0] == before, "비교 보고서가 화면 문구 변경과 독립");
            foreach (var line in ComparisonWriter.Format(report, id => id, labels).Split('\n').Take(5)) say(line.Trim());
            var missing = Sim.Compare(db, run, new[] { Cards[0], "TestUnknown", "TestDefense" }, new[] { null, "Rare", "Rare" }, 3);
            check(missing.Rows[0].Score == null && missing.Rows[1].Rank == 0 && missing.Rows[2].Rank == 1, "누락 등급과 미지원 효과 순위 제외");
            // Unknown aspects with declarative effects still work without a build guide.
            db.Import("TraitData_Test.lua", "TraitData={UnlistedAspect={DamageReduction=0.1}}");
            foreach (var weapon in rules.weapons.Where(w => w.weapon != "-"))
            {
                var other = Snapshot(); other.Aspect = "UnlistedAspect";
                other.Traits.Clear(); other.Cards.Clear(); other.Weapon = weapon.weapon;
                db.Import("weapon.sjson", "Weapons=[{Name='" + other.Weapon + "' Slot='Melee' Damage=40 Cooldown=1}]");
                check(Sim.Compare(db, other, new[] { Cards[1] }, new[] { "Common" }, 1).Rows[0].Score > 0,
                    "공략 없는 양상 공통 계산 " + weapon.weapon);
            }
            run.Room = "F_Combat01";
            check(Sim.Compare(db, run, Cards, Grades, 2).FirstRoute?.EndsWith("I_Boss/Boss") == true, "지하 최종 보스까지");
            db.Rooms.Remove("H_PreBoss01");
            check(Sim.Compare(db, run, Cards, Grades, 2).Rows.All(r => r.Score == null && r.Error.Contains("H_PreBoss01")),
                "미확인 지역은 생략하지 않음");
        }
    }
}
