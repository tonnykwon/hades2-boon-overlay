using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace BoonOverlay
{
    internal static class EnvironmentChecks
    {
        internal static void Run(Action<bool,string> check, Action<string> say)
        {
            var db = new GameEnvironment();
            db.Import("EnemySets.lua", "EnemySets = { BiomeG = { 'A', 'B', -- removed entry\n 'A' } }");
            db.Import("EnemyData_Test.lua", @"UnitSetData.Test = {
                A={MaxHealth=615, GeneratorData={DifficultyRating=45}},
                B={InheritFrom={'A'}, GeneratorData={DifficultyRating=90,MaxCount=2}},
                Boss={MaxHealth=1000,Phases=2,AIStages={{NewMaxHealth=500},{NewMaxHealth=9999}}},
                Dynamic={MaxHealth=300 + GetBonus()} }");
            db.Import("EncounterData.lua", @"ConstantsData.MinimumDifficulty = 10
                WaveDifficultyPatterns={{1},{0.5,0.5},{0.30,0.15,0.55}}
                EncounterData={Generated={MinTypes=1,MaxTypes=2,MaxTypesCap=3,MinWaves=1,MaxWaves=3}}");
            db.Import("EncounterData_Generated.lua", @"OverwriteTableKeys( EncounterData, {
                GeneratedG={InheritFrom={'Generated'}, BaseDifficulty=140,DepthDifficultyRamp=40,EnemySet=EnemySets.BiomeG},
                BossTest={WipeEnemiesOnKill='Boss'} })");
            db.Import("RoomDataG.lua", @"RoomSetData.G={G_PreBoss01={ForceAtBiomeDepthMin=8, ForceAtBiomeDepthMax=8},
                G_Boss01={LegalEncounters={'BossTest'}},G_Combat01={LegalEncounters={'GeneratedG'}}}");
            db.Import("WeaponData_Test.lua", @"WeaponSetData={ Attack={AIData={ ProjectileName='Ball', PreAttackDuration=0.6, FireIntervalMin=1.15, FireIntervalMax=1.35 }}}");
            db.Import("test.sjson", "Projectiles = [ { Name = \"Ball\" Damage = 17 } ]");
            var model = new EncounterModel(db);
            var run = new RunState {Room="G_Combat01",BiomeDepth=2,EncounterId="GeneratedG"};
            var e=db.Encounters[run.EncounterId];
            check(model.BaseBudget(e,run)==220 && db.Minimum==10, "깊이와 지역별 기본 난이도");
            check(model.Split(220,3)[0]==66 &&
                Math.Abs(model.Split(220,3).Sum()-220)<1e-6, "웨이브 난이도 보존");
            check(model.Split(220,4)==null && db.EnemyHP("Dynamic")==null, "알 수 없는 값은 추정하지 않음");
            var single=model.Allocate(220,new[]{"A"},new Random(0));
            check(single.Spawns[0].Count==5 && single.Health(db)==3075, "단일 종류 비용으로 마릿수 결정");
            var capped=model.Allocate(400,new[]{"B"},new Random(0));
            check(capped.Health(db)==1230 && capped.Spawns[0].Count==2, "상속 및 마릿수 제한");
            var waves=model.Sample(e,220,2,3,20,out var status);
            check(waves.Count==3 && waves.Select(w=>w.Spawns[0].Id).Distinct().Count()==1, "여러 웨이브의 공통 적");
            db.Import("EnemyData_Name.lua", "UnitSetData.Name = { Boss={MaxHealth=1000,HealthBarTextId='Boss_Full',Phases=2,AIStages={{NewMaxHealth=500},{NewMaxHealth=9999}}} }");
            string Word(string id) => id=="BiomeG" ? "지역" : id=="Boss_Full" ? "두목, 긴 별명" : null;
            check(db.Gate('G').Contains("깊이 8") && db.Preview(run,Word)=="지역 · 보스까지 방 7개\n보스 · 기본 체력 1,000 → 500", "지역과 남은 방, 만난 적 없는 보스는 이름 숨김");
            run.MetBosses.Add('G');
            check(db.Preview(run,Word).EndsWith("\n두목 · 기본 체력 1,000 → 500"), "만난 보스는 게임 언어 이름");
            check(db.Preview(new RunState {Room="G_PreBoss01",BiomeDepth=9},Word).StartsWith("지역 · 다음이 보스\n") &&
                db.Preview(new RunState {Room="G_PostBoss01",BiomeDepth=11},Word)=="지역 · 보스 처치함", "보스 직전과 처치 후 표시");
            check(db.Attack("Attack").Contains("피해 17") && db.Attack("Attack").Contains("1.15~1.35") &&
                db.Attack("Missing").Contains("피해 ?"), "투사체 피해와 연사 간격");
            var wave = new Dictionary<object,object> {["Spawns"]=new Dictionary<object,object>
                { [1d]=new Dictionary<object,object> {["Name"]="A",["TotalCount"]=3d} } };
            var current = new Dictionary<object,object> {["Name"]="G_Combat01",["Encounter"]=new Dictionary<object,object>
                { ["Name"]="GeneratedG", ["SpawnWaves"]=new Dictionary<object,object> { [1d]=wave } }};
            var save = SaveReader.Extract(new Dictionary<object,object> {["CurrentRun"]=new Dictionary<object,object>{["CurrentRoom"]=current}});
            check(save.Waves.Single().Health(db)==1845 && !model.Describe(save).Any(l=>l.Contains("표본")), "저장된 편성이 표본보다 우선");
            db.Import("TraitData_Test.lua", @"OverwriteTableKeys(TraitData,{ TestBoon={Slot='Melee',
                RarityLevels={Common={Multiplier=1},Rare={Multiplier=1.25}},
                AddOutgoingDamageModifiers={ProximityThreshold=430,ProximityMultiplier={
                    SourceIsMultiplier=true,BaseValue=1.8,AbsoluteStackValues={[1]=1.25,[2]=1.15} }} }})");
            check(BoonEffect.Effect(db,run,"TestBoon","Rare",out _).Contains("100%") && BoonEffect.Effect(db,run,"TestBoon",null,out _)==null, "등급 누락 시 일반으로 고정하지 않음");
            var bonus=BoonEffect.Modifier(db.Traits["TestBoon"],"Common",3,out var range);
            check(range==430 && Math.Abs(bonus.Value-1.2)<1e-8, "거리 조건과 레벨 증가");
            db.Import("Shots_Test.sjson", @"{ Projectiles = [ { Name=""Swing1"" Damage=20 } { Name=""Swing2"" Damage=60 }
                { Name=""Bolt"" Damage=100 } { Name=""Wave"" Damage=20 } { Name=""Slam"" Damage=200 } ] }");
            db.Import("Weapons_Test.sjson", @"{ Weapons = [ { Name=""WeaponAxe"" Projectile=""Swing1"" SwapOnFire=""WeaponAxe2"" NumProjectiles=3 }
                { Name=""WeaponAxe2"" Projectile=""Swing2"" SwapOnFire=""null"" } ] }");
            db.Import("EffectData.lua", "EffectData = { DamageEchoEffect={ProjectileName='Bolt',EffectData={DamageThreshold=120}}, AresStatus={BonusBaseDamageOnInflict=50} }");
            db.Import("TraitData_Proc.lua", @"OverwriteTableKeys(TraitData,{
                Flat={Slot='Melee',RarityLevels={Rare={Multiplier=1.5}},AddOutgoingDamageModifiers={MissingEffectName='AresStatus',
                    ValidWeaponMultiplier={SourceIsMultiplier=true,BaseValue=1.2,AbsoluteStackValues={[1]=1.1}}}},
                Burn={Slot='Melee',RarityLevels={Rare={Multiplier=1.5}},OnEnemyDamagedAction={FunctionName='ApplyBurn',
                    Args={NumStacks={BaseValue=30,AbsoluteStackValues={[1]=15,[2]=10},AsInt=true}}}},
                Echo={Slot='Melee',RarityLevels={Rare={Multiplier=1.2}},OnEnemyDamagedAction={EffectName='DamageEchoEffect',Args={Modifier={BaseValue=1}}}},
                Splash={Slot='Melee',RarityLevels={Rare={Multiplier=1.25}},OnEnemyDamagedAction={FunctionName='CheckPoseidonSplash',
                    Args={ProjectileName='Wave',DamageMultiplier={BaseValue=1}}}},
                Blast={Slot='Melee',RarityLevels={Rare={Multiplier=10/12}},OnEnemyDamagedAction={FunctionName='CheckMassiveAttack',
                    Args={ProjectileName='Slam',DamageMultiplier=2.0,Cooldown={BaseValue=12,MinimumSourceValue=2,AbsoluteStackValues={[1]=-2,[2]=-1}}}}},
                Swap={PropertyChanges={{WeaponName='WeaponAxe',WeaponProperties={Projectile='Other'}}}} })");
            var hitter = new RunState { Weapon = "WeaponBlink WeaponAxeSpecial WeaponAxe WeaponCast " };
            string Say(string id) => BoonEffect.Effect(db, hitter, id, "Rare", out _);
            string blow = L.Get("slot.attack");
            check(Say("Flat") == L.Format("sim.bonus", "", blow, 30d) + "\n" + L.Format("sim.hit", 30d, 39d) + "\n" + L.Format("sim.wound", 50d),
                "연속 공격의 평균 피해와 비율 증가");
            check(Say("Burn") == L.Format("sim.burn", blow, 45d) && Say("Echo") == L.Format("sim.echo", blow, 120d, 120d) &&
                Say("Splash") == L.Format("sim.splash", blow, 25d) && Say("Blast") == L.Format("sim.blast", blow, 10d, 400d), "비율이 아닌 피해 은혜");
            hitter.Slots["Melee"] = "Burn"; hitter.Traits.Add("Burn"); hitter.Rarity["Burn"] = "Rare"; hitter.Level["Burn"] = 3;
            check(BoonEffect.Describe(db, hitter, "Burn", "Rare", out _, out _, 4) == L.Format("sim.burn", blow, 80d)
                && Say("Blast") == L.Format("sim.blast", blow, 7d, 400d), "레벨마다 다른 증가값, 마지막 값 반복");
            hitter.Traits.Add("Swap");
            check(!Say("Flat").Contains(L.Format("sim.hit", 30d, 39d)) && BoonEffect.Hit(db, hitter, "Melee") == null, "무기를 바꾸는 특성이 있으면 기본 피해를 지어내지 않음");
            // One blow of 40 damage every 0.5 seconds: 0.2 to wind up and 18 frames before the next one.
            db.Import("Weapons_Pace.sjson", @"{ Weapons = [ { Name=""WeaponSuit"" Projectile=""Jab"" ChargeTime=0.2 Effects=[ { Name=""Lock"" DurationFrames=18 DisableAttack=true }
                { Name=""Off"" DurationFrames=90 DisableAttack=true Active=false } ] } ] }");
            db.Import("Shots_Pace.sjson", @"{ Projectiles = [ { Name=""Jab"" Damage=40 } ] }");
            db.Import("EffectData.lua", "EffectData = { BurnEffect={DamagePerSecond=100}, AresStatus={BonusBaseDamageOnInflict=60,EffectData={Duration=3}}, DamageEchoEffect={ProjectileName='Bolt',Cooldown=0.5,EffectData={DamageThreshold=120,Duration=4}} }");
            var boxer = new RunState { Weapon = "WeaponSuit" };
            double? Pace(string id) { BoonEffect.Effect(db, boxer, id, "Rare", out var more); return more; }
            bool Near(double? a, double b) => a.HasValue && Math.Abs(a.Value - b) < 1e-6;
            check(Near(Pace("Flat"), 44) && Near(Pace("Burn"), 90) && Near(Pace("Splash"), 50) && Near(Pace("Blast"), 40) && Near(Pace("Echo"), 60),
                "공격 시간으로 구한 초당 피해");
            var pom = new RunState { Weapon = "WeaponSuit", Slots = { ["Melee"] = "TestBoon" },
                Traits = { "TestBoon" }, Level = { ["TestBoon"] = 1 }, Rarity = { ["TestBoon"] = "Common" } };
            double? Gain(string title)
            {
                BoonEffect.Describe(db, pom, "TestBoon", null, out var change, out _, CardReader.PomLevel(title, 1));
                return change;
            }
            check(Near(Gain("Nova Strike Lv. 1 → Lv. 2"), 20) && Near(Gain("Nova Strike Level 1 -> Level 3"), 32) &&
                Near(Gain("Nova Strike Lv. 1 —+ Lv. 4"), 44) && Near(Gain("Nova Strike Lv. 1 —Y Lv. 4"), 44) &&
                Near(Gain("광휘 일격 1레벨 +4레벨"), 56) && Near(Gain("광휘 일격 1레벨 → 3레벨"), 32),
                "석류 강화량과 목표 레벨에 따른 초당 피해 차이");
            check(Gain("Nova Strike Lv. 1") == null && Gain("Nova Strike Lv. 2 → Lv. 4") == null &&
                Gain("광휘 일격 1레벨 +0레벨") == null, "석류 단계 미인식 또는 세이브 불일치 시 수치 생략");
            boxer.Slots["Melee"] = "Splash"; boxer.Traits.Add("Splash"); boxer.Rarity["Splash"] = "Rare"; boxer.Level["Splash"] = 1;
            check(Near(Pace("Echo"), 10), "교체는 지금 은혜와의 차이로 비교");
            // Synthetic inputs exercise the same loader and card text used by Watcher.
            db.Import("WeaponSets.lua", "WeaponSets={LinkedWeaponUpgrades={WeaponSuit={'WeaponSuitCharged'}}}");
            db.Import("WeaponData_test.lua", @"OverwriteTableKeys(WeaponData,{
                WeaponSuitCharged={ChargeWeaponStages={{Wait=0.2,WeaponProperties={DamageMultiplier=1.5}},
                    {Wait=0.3,WeaponProperties={DamageMultiplier=2}}}},
                WeaponStaffBall={ChargeWeaponStages={{Wait=0.4,WeaponProperties={Projectile='Heavy',Cooldown=0.6}}}} })");
            db.Import("Weapons_moves.sjson", @"Weapons=[
                {Name='WeaponSuitCharged' Projectile='Jab' Cooldown=0.5}
                {Name='WeaponStaffBall' Projectile='Jab' Cooldown=0.5}
                {Name='WeaponStaffSwing' Projectile='Jab' Cooldown=0.4 SwapOnFire='Step2'}
                {Name='Step2' Projectile='Jab'}
                {Name='Volley' ChargeTime=0.2 NumProjectiles=4 ProjectileInterval=0.1 Cooldown=0.1}
            ]");
            db.Import("Shots_more.sjson", "Projectiles=[{Name='Heavy' Damage=120} {Name='Pulse' Damage=12 Fuse=0.2}]");
            db.Import("TraitData_more.lua", @"TraitData={
                Special={Slot='Secondary',RarityLevels={Rare={Multiplier=1}},AddOutgoingDamageModifiers={
                    ValidWeaponMultiplier={SourceIsMultiplier=true,BaseValue=1.5}}},
                Cast={Slot='Ranged',RarityLevels={Rare={Multiplier=1.5}},OnWeaponFiredFunctions={
                    FunctionName='OnZeusCast',FunctionArgs={ProjectileName='Pulse',StrikeInterval=0.5,DamageMultiplier={BaseValue=1}}}},
                Circle={Slot='Ranged',RarityLevels={Rare={Multiplier=1}},OnWeaponFiredFunctions={
                    FunctionName='ContinuousDemeterCast',FunctionArgs={ProjectileName='Pulse',Delay=1,DamageMultiplier={BaseValue=1}}}},
                BlastCast={Slot='Ranged',RarityLevels={Rare={Multiplier=1}},OnWeaponFiredFunctions={
                    FunctionName='ApolloDelayedBlast',FunctionArgs={ProjectileName='Pulse',Delay=1,DamageMultiplier={BaseValue=1}}}},
                OmegaCast={RarityLevels={Rare={Multiplier=1}},OnProjectileArmFunction={
                    FunctionName='OnAresCastArmed',FunctionArgs={ProjectileName='Pulse',DamageMultiplier={BaseValue=1}}}}
            }");
            var staff = new RunState { Weapon = "WeaponStaffSwing WeaponStaffBall WeaponCast" };
            string Offer(string id) => BoonEffect.Effect(db, staff, id, "Rare", out _);
            var attack = BoonEffect.Describe(db, boxer, "Echo", "Rare", out var delta, out var details);
            check(Near(delta, 10) && details.Contains(L.Format("sim.rateSwap", blow, 50d, 60d, 10d)) &&
                details.Contains("Ω " + blow) && attack.Contains("Ω") && !attack.Contains("\n"), "기본 공격과 오메가 증감은 한 줄, 비교 수치는 로그");
            check(AttackTiming.Describe(db, staff.Weapon).Any(x => x.Contains("Ω WeaponStaffBall ") && x.EndsWith("seconds=1")),
                "완충한 기술의 실제 계산 시간이 로그에 남음");
            string special = L.Get("slot.special");
            check(Offer("Special") == L.Format("sim.ratePair", special, 40d, 60d), "기술과 완충한 오메가 기술");
            check(BoonEffect.PerSecond(db, staff, db.Traits["Flat"], "Melee", "Rare", 1) == null &&
                AttackTiming.Seconds(db, "Step2", out var missingTime) == null && missingTime.Contains("Step2") &&
                missingTime.Contains("seconds=?"), "콤보 일부의 시간 누락을 기록하고 초당 피해 생략");
            check(Near(AttackTiming.Seconds(db, "Volley", out _), 0.5), "발사 간격과 재사용 시간 중 긴 시간 적용");
            staff.Slots["Ranged"] = "Circle"; staff.Traits.Add("Circle"); staff.Level["Circle"] = 1; staff.Rarity["Circle"] = "Rare";
            check(Offer("Cast") == L.Format("sim.rateSwap", L.Get("sim.cast"), 12d, 36d, 24d) &&
                Offer("OmegaCast") == L.Format("sim.rate", L.Get("sim.omegaCast"), 60d) &&
                Offer("BlastCast") == L.Format("sim.castHit", 12d), "마법진 지속 피해와 오메가 마법진, 단발 피해 구분");
            staff.Rarity.Clear();
            check(Offer("Cast") == L.Format("sim.rateUnknown", L.Get("sim.cast"), 36d), "현재 등급 미상은 0으로 비교하지 않음");
            check(CardReader.ReadGrade("특 별")=="Epic" && CardReader.ReadGrade("?")==null,"등급 OCR");
            using (var image=new Bitmap(525,48))
            using (var g=Graphics.FromImage(image))
            using (var ink=new SolidBrush(Color.FromArgb(157,18,255)))
            {
                check(CardReader.FromInk(image)==null,"빈 등급");
                g.FillRectangle(ink,140,12,4,12);
                check(CardReader.FromInk(image)=="Epic","등급 색상");
            }
            db.Import("EnemySets.lua","EnemySets={BiomeP={'C','D','E','F'}}");
            db.Import("EnemyData_Test.lua",@"UnitSetData.P={
                C={Groups={'Automatons'},InheritFrom={'A'}}, D={Groups={'Automatons'},InheritFrom={'A'}},
                E={Groups={'Automatons'},InheritFrom={'A'}}, F={Groups={'ChronosForces'},InheritFrom={'A'}}}");
            db.Import("EncounterData_Generated.lua",@"EncounterData={GeneratedP={EnemySet=EnemySets.BiomeP,
                MinTypes=3,MaxTypes=3,MaxTypesCap=3,BaseDifficulty=430,DepthDifficultyRamp=90,
                MaxTypesPerGroup={Automatons=2,ChronosForces=2}}}");
            var p=db.Encounters["GeneratedP"];
            check(model.BaseBudget(p,run)==610 && Enumerable.Range(0,30).All(seed=>{
                var spawns=model.Sample(p,610,2,1,seed,out _).Single().Spawns;
                return spawns.Count==3 && spawns.Any(x=>x.Id=="F");
            }), "올림푸스 진영별 적 종류 상한");
            say("환경 자료 검사 완료. 저장된 편성 우선순위 및 올림푸스 진영 제한 포함.");
        }
    }
}
