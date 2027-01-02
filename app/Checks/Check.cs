using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media.Imaging;

namespace BoonOverlay
{
    /// <summary>
    /// Run checks without starting Hades II and write the results to a file.
    ///   --check report.txt [saveFolder]   Check rules and test OCR on boon names rendered in the game font.
    ///   --image screen.png saveFolder result.png   Draw recommendations over a screenshot.
    /// </summary>
    static class Check
    {
        static int failed; static StringBuilder report = new StringBuilder();
        static void Say(string s) => report.AppendLine(s);
        static void Is(bool ok, string name) { if (!ok) { failed++; Say("실패: " + name); } }

        public static int Run(string[] a)
        {
            try
            {
                if (a[0]=="--compare") return ComparisonWriter.Command(a);
                if (a[0] == "--environment" || a[0] == "--sim" || a[0]=="--sample")
                {
                    if (a.Length<3) return 2;
                    string root=a[0]=="--sim" ? GameText.FindGame() : a[1];
                    if (root==null || !Directory.Exists(Path.Combine(root,"Content","Scripts")))
                        throw new DirectoryNotFoundException("Content/Scripts 폴더를 찾을 수 없습니다.");
                    var db=GameEnvironment.Load(root);
                    RunState sample;
                    if (a[0]=="--sample")
                    {
                        if (a.Length!=5 || !db.Encounters.ContainsKey(a[3]) || !int.TryParse(a[4],out int depth) || depth<0) return 2;
                        sample=new RunState { EncounterId=a[3], BiomeDepth=depth };
                    }
                    else sample=a[0]=="--sim" ? SaveReader.Read(a[1]) : a.Length>3 ? SaveReader.Read(a[3]) : null;
                    File.WriteAllText(a[2],db.Report(sample,a[0]=="--sample"),Encoding.UTF8);
                    return db.Enemies.Count>0 && db.Encounters.Count>0 ? 0 : 1;
                }
                if (a[0] == "--draw") { Draw(a[1], a.Skip(2).ToArray()); return 0; }
                if (a[0] == "--image") return Image(a[1], a[2], a[3]);
                if (a[0] != "--check" && a[0] != "--check-logic") return 2;
                Logic(); EnvironmentChecks.Run(Is, Say); SimChecks.Run(Is, Say); LanguageChecks.Run(Is, Say, a[0] == "--check");
                if (a[0] == "--check") { L.Initialize(); Reading(); Panel(); }
                if (a.Length > 2) foreach (var f in Directory.GetFiles(a[2], "Profile*.sav*").Where(f => new FileInfo(f).Length > 1000))
                {
                    var run = SaveReader.Read(f);
                    Say($"{Path.GetFileName(f)}: {Rules.Load().Find(run)?.name ?? "?"} {run.Aspect}, 은혜와 능력 {run.Traits.Count}개");
                    Is(Rules.Load().Find(run) != null, "무기를 찾음 " + Path.GetFileName(f));
                }
            }
            catch (Exception e) { failed++; Say(e.ToString()); }
            Say(failed == 0 ? "모두 통과" : failed + "개 실패");
            // Keep the input screenshot intact if rendering fails.
            File.WriteAllText(a[0] == "--check" || a[0] == "--check-logic" ? a[1] : a[a.Length - 1] + ".error.txt", report.ToString(), Encoding.UTF8);
            return failed == 0 ? 0 : 1;
        }


        static void Logic()
        {
            var rules = Rules.Load();
            List<Advice> Go(string aspect, string[] offers, string[] traits = null, params string[] slots)
            {
                var run = new RunState { Aspect = aspect, Traits = new HashSet<string>(traits ?? new string[0]) };
                foreach (var s in slots) { var p = s.Split('='); run.Slots[p[0]] = p[1]; run.Traits.Add(p[1]); }
                return Advisor.Judge(rules, rules.Find(run), run, offers);
            }
            foreach (var w in rules.weapons) foreach (var asp in w.aspects) Is(rules.Find(new RunState { Aspect = asp }) == w, asp);
            Is(rules.Find(new RunState { Aspect = "AxeRallyAspect", Weapon = "WeaponAxe WeaponCast " })?.id == "Axe", "다른 양상은 무기로 찾음");
            var r = Go("DummyWeaponStaff", new[] { "AphroditeSprintBoon", "AphroditeSpecialBoon", "AphroditeWeaponBoon" });
            Is(r[1].Label == "1순위" && r[2].Label == "2순위" && r[0].Label == "3순위", "지팡이: 기술 > 공격 > 질주");
            r = Go("DummyWeaponAxe", new[] { "HeraWeaponBoon", "ZeusSpecialBoon", null });
            Is(r[0].Label == "1순위" && r[2] == null, "도끼: 공격 먼저, 못 읽은 카드는 비움");
            r = Go("DummyWeaponAxe", new[] { "AxeThirdStrikeTrait", "AxeDashAttackTrait" });
            Is(r[0].Label == "비추천" && r[1].Label == "1순위", "피할 망치");
            r = Go("DummyWeaponStaff", new[] { "HestiaWeaponBoon", "HestiaSpecialBoon" }, new[] { "StaffOneWayAttackTrait" });
            Is(r[0].Label == "1순위", "무리한 강타면 공격");
            r = Go("DummyWeaponStaff", new[] { "AresSpecialBoon", "HeraManaBoon" }, null, "Secondary=AphroditeSpecialBoon");
            Is(r[0].Label == "비추천" && r[0].Reason.StartsWith("아프로디테 기술"), "주력을 덮어쓰면 비추천");
            r = Go("DummyWeaponStaff", new[] { "AphroditeSpecialBoon", "CastNovaBoon" }, null, "Secondary=AphroditeSpecialBoon");
            Is(r[0].Reason == "이미 가진 은혜를 강화함", "석류 화면");
            r = Go("StaffSelfHitAspect", new[] { "DemeterCastBoon", "AphroditeSpecialBoon", "ApolloSprintBoon" });
            Is(r.Count==3 && r.All(a=>!a.Reason.Contains("피해 약")), "모모스에 가상 공격 비율을 넣지 않음");
            Is(rules.Find(new RunState { Aspect = "StaffRaiseDeadAspect", Weapon = "WeaponStaffSwing " })?.id == "Staff", "다른 지팡이 양상은 기본 규칙");
            var way = new RunState { Aspect = "StaffSelfHitAspect", Changes = 1, Met = new HashSet<string> { "Zeus", "Apollo", "Hera", "Demeter", "Weapon" }, Traits = new HashSet<string> { "DoorRerollMetaUpgrade" },
                Slots = new Dictionary<string, string> { ["Melee"] = "ApolloWeaponBoon", ["Mana"] = "DemeterManaBoon", ["Ranged"] = "ZeusCastBoon" } };
            var doors = Advisor.Doors(rules, rules.Find(way), way);
            Is(new[] { "제우스", "아폴론", "헤라", "데메테르" }.Any(doors[0].Value.StartsWith) && !new[] { "아프로디테", "헤파이스토스", "포세이돈", "아레스", "헤스티아" }.Any(doors[0].Value.Contains) && doors[1].Key == "변경", "문: 네 신을 만났으면 그 안에서 고름");
            way.Met.Clear(); way.Slots.Clear();
            Is(Advisor.Doors(rules, rules.Find(way), way).Count == 2, "문: 판 초반에도 나옴");
            foreach (var k in new[] { "Melee", "Secondary", "Ranged", "Rush", "Mana" }) way.Slots[k] = "Zeus" + (k == "Melee" ? "Weapon" : k == "Secondary" ? "Special" : k == "Ranged" ? "Cast" : k == "Rush" ? "Sprint" : "Mana") + "Boon";
            Is(Advisor.Doors(rules, rules.Find(way), way).Count == 1, "문: 칸이 다 차면 신을 노리지 않음");
            var gifts = new RunState { Aspect = "StaffSelfHitAspect", Room = "N_PostBoss01", Keepsakes = new HashSet<string> { "ForceZeusBoonKeepsake", "ForceApolloBoonKeepsake", "ReincarnationKeepsake", "BossPreDamageKeepsake", "DeathVengeanceKeepsake", "ManaOverTimeRefundKeepsake" } };
            var kit = Advisor.Keepsakes(rules, rules.Find(gifts), gifts, false);
            Is(kit.Count == 2 && kit.Any(k=>k.id.StartsWith("Force")), "장신구: 시작 시 공략에 따른 신");
            kit = Advisor.Keepsakes(rules, rules.Find(gifts), gifts, true);
            Is(kit[0].kind == "God" && kit[0].why.StartsWith("빈 "), "장신구: 중요한 칸이 비었으면 채울 신");
            gifts.Met = new HashSet<string> { "Zeus", "Poseidon", "Hera", "Demeter" };
            Is(Advisor.Keepsakes(rules, rules.Find(gifts), gifts, true)[0].kind == "God", "장신구: 네 신을 만났어도 빈 칸이 있으면 신");
            gifts.Stands = 0; gifts.MaxStands = 2;
            Is(Advisor.Keepsakes(rules, rules.Find(gifts), gifts, true)[0].id == "ReincarnationKeepsake", "장신구: 죽음 저항이 없으면 버티기 먼저");
            gifts.UsedKeepsakes.Add("ReincarnationKeepsake");
            foreach (var k in new[] { "Melee=ApolloWeaponBoon", "Secondary=HeraSpecialBoon", "Ranged=ZeusCastBoon", "Rush=ApolloSprintBoon", "Mana=DemeterManaBoon" }) { gifts.Slots[k.Split('=')[0]] = k.Split('=')[1]; gifts.Traits.Add(k.Split('=')[1]); }
            kit = Advisor.Keepsakes(rules, rules.Find(gifts), gifts, true);
            Is(string.Join(",", kit.Select(k => k.id)) == "BossPreDamageKeepsake,DeathVengeanceKeepsake", "장신구: 칸이 차면 신을 빼고, 이미 쓴 것과 필요 없는 것도 뺌");
            var ferry = new RunState { Aspect = "AxeArmCastAspect", Room = "N_PostBoss01", MaxStands = 2, Stands = 2, Keepsakes = new HashSet<string> { "ForceApolloBoonKeepsake", "ForcePoseidonBoonKeepsake", "ForceAresBoonKeepsake", "TimedBuffKeepsake", "ReincarnationKeepsake", "DecayingBoostKeepsake" } };
            foreach (var k in new[] { "Secondary=ApolloSpecialBoon", "Ranged=DemeterCastBoon", "Rush=ApolloSprintBoon", "Mana=ApolloManaBoon" }) { ferry.Slots[k.Split('=')[0]] = k.Split('=')[1]; ferry.Traits.Add(k.Split('=')[1]); }
            string Kit() => string.Join(",", Advisor.Keepsakes(rules, rules.Find(ferry), ferry, true).Select(k => k.id));
            Is(Kit() == "ForcePoseidonBoonKeepsake,TimedBuffKeepsake,ReincarnationKeepsake", "장신구: 카론은 공격 칸 대신 지하수 분출의 신 " + Kit());
            ferry.Room = "O_PostBoss01"; Is(Kit().StartsWith("TimedBuffKeepsake"), "장신구: 세 번째 지역부터 신보다 양상에 맞는 것 " + Kit());
            ferry.Room = "P_PostBoss01"; Is(Kit().StartsWith("ReincarnationKeepsake"), "장신구: 마지막 지역은 버티기 " + Kit());
            Is(Advisor.SlotRows(rules, rules.Find(ferry), ferry).Last() is var spare && spare.Slot == "Melee" && spare.Spare, "카론의 공격 칸은 비워도 됨");
            Is(Advisor.Doors(rules, rules.Find(ferry), ferry)[0].Value.StartsWith("포세이돈 (지하수 분출"), "문: 칸이 차면 양상의 핵심 은혜를 노림");
            Is(CardReader.Strip(new Size(1920, 1080), 0).Right < OverlayWindow.PlanLeft, "읽는 자리와 빌드 계획 창이 겹치지 않음");
            var deck = new RunState { Aspect = "DummyWeaponStaff", CardLimit = 10, Cards = new Dictionary<string, bool> { ["DoorReroll"] = false, ["ManaOverTime"] = true, ["LastStand"] = true, ["StatusVulnerability"] = false } };
            var cards = Advisor.Cards(rules, rules.Find(deck), deck);
            Is(cards.Used <= 10 && string.Join(",", cards.Add) == "DoorReroll" && string.Join(",", cards.Remove) == "ManaOverTime", "아르카나: 한도 안에서 고르고 뺄 것을 알림");
            Is(rules.arcana.order.Values.All(o => o.All(c => rules.arcana.cost.ContainsKey(c) && rules.arcana.why.ContainsKey(c))), "모든 카드에 비용과 이유가 있음");
            Is(rules.weapons.All(w => w.plan?.style != null && w.plan.start != null && w.plan.tip != null), "모든 무기에 빌드 계획이 있음");
            r = Go("DummyWeaponSuit", new[] { "SomethingBoon", "OtherBoon" });
            Is(r.Count == 0, "모르는 은혜뿐이면 표시 없음");
            foreach (var g in rules.gods) Is(Go("StaffSelfHitAspect", g.Value).All(x => x.Score != null), g.Key + " 은혜에 모두 판단이 있음");
            r = Go("StaffSelfHitAspect", new[] { "HeraSprintBoon", "BoonDecayBoon", "SpawnCastDamageBoon" });
            Is(r.All(x => x.Label.EndsWith("순위")), "실제로 참고가 떴던 화면에 순위가 나옴");
            r = Go("StaffSelfHitAspect", new[] { "StaffTripleShotTrait", "StaffFastSpecialTrait", "StaffOneWayAttackTrait" }, null, "Melee=ApolloWeaponBoon");
            Is(r[2].Label == "1순위" && r[0].Label == "2순위", "망치 동점이면 가진 은혜에 맞는 쪽");
            r = Go("StaffSelfHitAspect", new[] { "StaffExAoETrait", "StaffFastSpecialTrait" });
            Is(r[0].Score==20 && r[0].Label=="2순위" && r[1].Score==30 && r[1].Label=="1순위" &&
                r[0].Reason.Contains("5개 중 3개"), "모모스: 망치 적합도로 정렬하고 공략 횟수를 별도 표시");
            r = Go("StaffSelfHitAspect", new[] { "ApolloWeaponBoon", "WeakPotencyBoon" }, null, "Melee=ZeusWeaponBoon");
            Is(r[0].Label == "1순위" && r[0].Reason.StartsWith("교체 추천"), "더 맞는 은혜면 교체 추천");
            r = Go("StaffSelfHitAspect", new[] { "PoseidonWeaponBoon", "BoltRetaliateBoon" }, null, "Melee=ApolloWeaponBoon");
            Is(r[0].Label == "비추천", "덜 맞는 은혜면 그대로");
            foreach (var three in new[] { new[] { "HadesDashSweepBoon", "HadesDeathDefianceDamageBoon", "HadesLifestealBoon" }, new[] { "SpellPotionTrait", "SpellLaserTrait", "SpellLeapTrait" } })
            {
                r = Go("AxeArmCastAspect", three);
                Is(r.Count == 3 && r[2].Label == "1순위", "하데스 은혜와 비술 순위 " + three[0]);
            }
            var mine = new[] { "TimedCritVulnerabilityBoon", "OmegaDelayedDamageBoon" };
            Is(Watcher.ListsOwned(new[] { mine[0], mine[1], null }, new[] { "사형 선고", "확인 사살 4레벨", "" }, mine)
                && !Watcher.ListsOwned(new[] { mine[0], mine[1], null }, new[] { "사형 선고 1레벨 +4레벨", "확인 사살", "" }, mine)
                && !Watcher.ListsOwned(new[] { mine[0], "ApolloWeaponBoon", null }, new[] { "사형 선고", "광휘 일격 2레벨", "" }, mine), "가진 은혜 목록에는 순위를 띄우지 않음");
            var transient = new Watcher();
            var stamp = DateTime.UtcNow;
            var fullRead = new[] { "A", "B", "C" };
            var obscured = new[] { "A", null, null };
            transient.Steady(fullRead, stamp);
            Is(transient.Steady(obscured, stamp.AddSeconds(1)) == fullRead &&
                transient.Steady(obscured, stamp.AddSeconds(2)) == fullRead &&
                transient.Steady(obscured, stamp.AddSeconds(3)) == obscured &&
                transient.Steady(obscured, stamp.AddSeconds(4)) == obscured, "부분 인식이 3초 제한을 연장하지 않음");
            transient.Steady(fullRead, stamp);
            Is(transient.Steady(new[] { "D", null, null }, stamp.AddMilliseconds(10))[1] == null, "카드가 바뀌면 보정 중단");
            var screen = new Size(1920, 1080);
            Is(CardReader.OverCard(screen, new Point(900, 350), false) && !CardReader.OverCard(screen, new Point(1700, 350), false)
                && !CardReader.OverCard(screen, new Point(900, 1000), false), "마우스가 카드 위에 있는지 확인");
            r = Go("AxeArmCastAspect", new[] { "AphroditeWeaponBoon", "PoseidonCastBoon", "ApolloSpecialBoon" });
            Is(r[1].Label == "1순위" && r[0].Label == "3순위", "카론 도끼: 공격보다 마법 먼저");
            r = Go("AxeArmCastAspect", new[] { "AxeDashAttackTrait", "AxeChargedSpecialTrait", "AxeThirdStrikeTrait" });
            Is(r[1].Label == "1순위" && r[2].Label == "비추천", "카론 도끼: 오메가 기술 망치 먼저");
            r = Go("DaggerHomingThrowAspect", new[] { "AphroditeWeaponBoon", "HeraCastBoon", "PoseidonSpecialBoon" });
            Is(r[2].Label == "1순위" && r[0].Label == "3순위", "판 쌍검: 기술 먼저");
            r = Go("DaggerHomingThrowAspect", new[] { "DaggerBlinkAoETrait", "DaggerDashAttackTripleTrait", "DaggerSpecialFanTrait" });
            Is(r[1].Label == "1순위" && r[0].Label == "3순위", "판 쌍검: 투척 단검 망치 먼저");
            r = Go("DaggerBlockAspect", new[] { "DaggerSpecialJumpTrait", "DaggerSpecialFanTrait", "DaggerBlinkAoETrait" });
            Is(r[2].Label == "1순위" && r[0].Label == "비추천", "아르테미스 쌍검: 오메가 공격 망치 먼저");
            foreach (var t in new[]
            {
                new[] { "TorchDetonateAspect", "TorchDiscountExAttackTrait", "TorchSpecialLineTrait", "TorchSpecialSpeedTrait" },
                new[] { "TorchSprintRecallAspect", "HeraSpecialBoon", "DemeterWeaponBoon", "AresManaBoon" },
                new[] { "LobCloseAttackAspect", "LobPulseAmmoCollectTrait", "LobSpreadShotTrait", "LobOneSideTrait" },
                new[] { "LobImpulseAspect", "HeraSpecialBoon", "ZeusSpecialBoon", "ZeusWeaponBoon" },
                new[] { "StaffClearCastAspect", "ZeusCastBoon", "PoseidonCastBoon", "ApolloWeaponBoon" },
            })
            {
                r = Go(t[0], t.Skip(1).ToArray());
                Is(rules.Find(new RunState { Aspect = t[0] }).aspects.SequenceEqual(new[] { t[0] }) && r[0].Label == "1순위" && r[1].Label != "1순위", t[0] + " 전용 공략");
            }
            r = Go("TorchSpecialDurationAspect", new[] { "AphroditeWeaponBoon", "HestiaWeaponBoon", "ApolloWeaponBoon" });
            Is(r[1].Label == "1순위" && r[0].Label == "3순위", "횃불: 가까이서만 세지는 공격은 뒤로");
            r = Go("DaggerBackstabAspect", new[] { "ArmorPenaltyCurse", "SpawnDamageCurse", "MoneyOnDeathCurse" });
            Is(r.Select(a => a.Label).SequenceEqual(new[] { "1순위", "2순위", "3순위" }), "메데이아의 저주도 순위 표시");
            var torch = new RunState { Aspect = "TorchSpecialDurationAspect" };
            var even = new[] { "HeraWeaponBoon", "HestiaWeaponBoon", "ApolloWeaponBoon" };
            r = Advisor.Fallback(rules, torch, even, out var how, new double?[] { 10, 5, 30 });
            Is(r.Select(a => a.Label).SequenceEqual(new[] { "3순위", "1순위", "2순위" }) && how == L.Get("live.guideDamage"), "공략 순서가 먼저, 동점만 피해량으로 나눔");
            r = Advisor.Fallback(rules, torch, even, out how, new double?[] { null, 5, 30 });
            Is(r[0].Label == "공동 2순위" && r[2].Label == "공동 2순위" && how == L.Get("live.guideRank"), "피해량을 모르면 동점 유지");
            r = Go("StaffSelfHitAspect", new[] { "DoubleExManaBoon", "ApolloManaBoon" });
            Is(r.All(a=>a.Score!=null && !a.Reason.Contains("피해 약")), "모모스: 공략 표와 계산값 구분");
            foreach (var w in rules.weapons.Where(w => w.guides != null))
            {
                var sources = w.guides.sources;
                Is(sources.Length > 0 && sources.All(s => Uri.TryCreate(s.url, UriKind.Absolute, out var link) &&
                    link.Scheme == Uri.UriSchemeHttps) && sources.Select(s => s.url).Distinct().Count() == sources.Length,
                    w.id + " 공략 출처 링크 확인");
                Is(w.guides.votes.All(v => v.Value.All(i => i >= 0 && i < sources.Length)
                    && v.Value.Distinct().Count() == v.Value.Length), w.id + " 공략 출처 중복과 범위 확인");
            }
            r = Go("StaffSelfHitAspect", new[] { "ApolloWeaponBoon", "AthenaProjectileBoon" }, new[] { "SprintEchoBoon" }, "Melee=ZeusWeaponBoon");
            Is(r[0].Label == "비추천" && r[0].Reason.StartsWith("바꾸지 마세요"), "기대는 은혜가 있으면 교체 말림");
            r = Go("StaffSelfHitAspect", new[] { "BlindChanceBoon", "ApolloWeaponBoon", "DemeterManaBoon" }, new[] { "BlindChanceBoon", "StaffOneWayAttackTrait" }, "Melee=ApolloWeaponBoon", "Mana=DemeterManaBoon");
            Is(r[1].Label == "1순위" && r[0].Label == "3순위", "석류: 주로 쓰는 공격 먼저");
            var up = new RunState { Aspect = "StaffSelfHitAspect", Upgrades = 1, UpgradeMax = 2, UpgradeGod = "Demeter" };
            var common = new[] { "Common", "Common", "Common" };
            string Up(params string[] o) { var w = rules.Find(up); r = Advisor.Judge(rules, w, up, o); return Advisor.Upgrade(rules, w, up, o, r, common); }
            var choices = new[] { "DemeterManaBoon", "PlantHealthBoon", "BoonGrowthBoon" };
            r = Advisor.Fallback(rules, up, choices, out var header, new double?[3], common);
            Is(r[0].Label == "1순위 (격상 추천)" && !r[0].Reason.Contains("격상") &&
                header == L.Get("live.guideRank"), "격상: 순위 옆에만 표시하고 동점 안내는 유지");
            foreach (var cap in new[] { 1, 2, 3 })
            {
                up.UpgradeMax = cap;
                foreach (string grade in new[] { "Common", "Rare", "Epic", "Heroic", null })
                {
                    var labels = Advisor.Fallback(rules, up, choices, out _, null, new[] { grade, "Common", "Rare" });
                    bool expected = grade == "Common" || grade == "Rare" && cap >= 2 || grade == "Epic" && cap >= 3;
                    Is(labels[0].Label.Contains("격상") == expected, $"격상 최대 등급 {cap}, 제시 등급 {grade}");
                }
            }
            Is(Up("RootDurationBoon", "PlantHealthBoon", "BoonGrowthBoon")?.Contains("아껴도") == true, "격상: 핵심이 없으면 아낌");
            Is(Up("ZeusCastBoon", "BoltRetaliateBoon", "SpawnKillBoon") == null && !r[0].Label.Contains("격상"), "격상: 다른 신이면 표시 없음");
        }

        // Test OCR on game-font titles over a dark, mottled background like the cards in the game.
        static void Reading()
        {
            var rules = Rules.Load();
            var root = GameText.FindGame();
            if (root == null) { Say("게임이 없어 설치본 이름과 글꼴을 이용한 OCR 검사는 건너뜀"); return; }
            var names = new GameText(root, rules.Names());
            var raw = names.Names.ToList();
            var fonts = new PrivateFontCollection();
            fonts.AddFontFile(Path.Combine(root, "Content", "Fonts", "ttf", "NotoSansCJKkr-Medium.otf"));
            var reader = new CardReader();
            var ruled = rules.Names();
            foreach (var view in new[] { new Size(1920, 1080), new Size(1280, 720), new Size(2560, 1080) })
            {
                var spells = rules.supports.Keys.Where(id => id.StartsWith("Spell") && id.EndsWith("Trait")).ToArray();
                for (int i = 0; i < spells.Length; i += 3)
                {
                    var part = spells.Skip(i).Take(3).ToArray();
                    using (var b = Card(view, fonts.Families[0], part.Select(id => names.Title(id)).ToArray(), Color.White, 5, true))
                    {
                        var frame = new Watcher().Look(new Rectangle(Point.Empty, view), (g, from, to) => g.DrawImage(b, to, from, GraphicsUnit.Pixel), Path.Combine(Path.GetTempPath(), "BoonOverlay-none"), true);
                        Is(frame?.Hex == true && part.All(id => frame.Key.Contains(id)), "비술 화면 읽기 " + view + " " + string.Join(" ", part) + " → " + frame?.Key);
                    }
                }
            }
            // Choices from Medea, Circe, Icarus, Echo and Arachne use the usual card layout.
            {
                var view = new Size(1920, 1080);
                var people = ("ArmorPenaltyCurse SpawnDamageCurse MoneyOnDeathCurse SlowProjectileCurse DeathDefianceRetaliateCurse HealingOnDeathCurse ManaOverTimeCurse CirceShrinkTrait CirceEnlargeTrait HealAmplifyTrait ArcanaRarityTrait RandomArcanaTrait ExPolymorphBoon DoubleFamiliarTrait RemoveShrineTrait CirceSorceryDamageBoon BreakExplosiveArmorBoon SupplyDropBoon CastHazardBoon OmegaExplodeBoon BreakInvincibleArmorBoon FocusAttackDamageTrait FocusSpecialDamageTrait DiminishingHealthAndManaBoon EchoDoubleLevelBoon EchoLastRunBoon EchoRepeatKeepsakeBoon DiminishingDodgeBoon AgilityCostume VitalityCostume ManaCostume EscalatingCostume HighArmorCostume CastDamageCostume SpellCostume IncomeCostume").Split(' ');
                for (int i = 0; i < people.Length; i += 3)
                {
                    var part = people.Skip(i).Take(3).ToArray();
                    using (var b = Card(view, fonts.Families[0], part.Select(id => names.Title(id)).ToArray(), Color.White, 5))
                    {
                        var frame = new Watcher().Look(new Rectangle(Point.Empty, view), (g, from, to) => g.DrawImage(b, to, from, GraphicsUnit.Pixel), Path.Combine(Path.GetTempPath(), "BoonOverlay-none"), true);
                        Is(frame != null && part.All(id => frame.Key.Contains(id) && rules.supports.ContainsKey(id)),
                            "인물 선택지 읽기 " + string.Join(" / ", part.Select(id => names.Title(id))) + " → " + frame?.Key);
                    }
                }
            }
            // The first title is missed for one reading, as happened on a real Hera offer. The ranking must stay up.
            {
                var titles = new[] { "HeraCastBoon", "HeraSprintBoon", "DamageShareRetaliateBoon" }.Select(id => names.Title(id)).ToArray();
                var view = new Size(1920, 1080);
                using (var full = Card(view, fonts.Families[0], titles, Color.White, 5))
                using (var miss = Card(view, fonts.Families[0], new[] { titles[1], titles[1], titles[2] }, Color.White, 5))
                {
                    foreach (var b in new[] { full, miss }) using (var g = Graphics.FromImage(b)) using (var blue = new SolidBrush(Color.FromArgb(0, 138, 255)))
                        for (int i = 0; i < 3; i++) g.FillRectangle(blue, 1320, CardReader.CardTop + i * CardReader.CardStep - 68, 30, 16);
                    var empty = Path.Combine(Path.GetTempPath(), "BoonOverlay-none");
                    var live = new Watcher();
                    Frame See(Bitmap b, bool wait) => live.Look(new Rectangle(Point.Empty, view), (g, from, to) => g.DrawImage(b, to, from, GraphicsUnit.Pixel), empty, wait);
                    var first = See(full, true);
                    Is(first?.Key.Contains("HeraCastBoon:Rare") == true, "깜빡임 검사용 카드와 등급을 읽음");
                    Is(See(miss, false) == first && See(full, false) == first, "카드 한 장을 잠깐 잘못 읽어도 순위 유지");
                    var ids = new[] { "A", "B", "C" };
                    live.SteadyGrades(ids, new[] { "Rare", "Common", null });
                    Is(live.SteadyGrades(ids, new[] { null, "Epic", "Rare" }).SequenceEqual(new[] { "Rare", "Common", "Rare" })
                        && live.SteadyGrades(ids, new[] { "Rare", "Epic", null })[1] == "Epic", "등급은 두 번 연속 읽혀야 바뀜");
                }
            }
            foreach (var view in new[] { new Size(1920, 1080), new Size(2560, 1440), new Size(1280, 720), new Size(2560, 1080) })
            {
                int right = 0, all = 0; var missed = new List<string>();
                foreach (var k in names.Keepsakes)
                    using (var b = Card(view, fonts.Families[0], new[] { "", "", "" }, Color.White, 5))
                    {
                        using (var g = Graphics.FromImage(b)) using (var font = new Font(fonts.Families[0], 27 * CardReader.Scale(view), GraphicsUnit.Pixel))
                        {
                            g.TextRenderingHint = TextRenderingHint.AntiAlias; var at = CardReader.Map(view, 294, 725, 1, 1);
                            g.DrawString(k.Value, font, Brushes.White, at.X, at.Y);
                        }
                        var got = reader.ReadKeepsake(view, (g, from, to) => g.DrawImage(b, to, from, GraphicsUnit.Pixel), names);
                        all++; if (got == k.Key) right++; else missed.Add(k.Value + "->" + got);
                    }
                Say($"장신구 화면 {view.Width}x{view.Height}: {all}개 중 {right}개 읽음 {string.Join(", ", missed)}");
                Is(right >= all * .9, "장신구 이름 읽기");
            }
            using (var b = Card(new Size(1920, 1080), fonts.Families[0], new[] { "광휘 일격", "영롱한 마력", "비상한 재능" }, Color.White, 5))
                Is(reader.ReadKeepsake(b.Size, (g, from, to) => g.DrawImage(b, to, from, GraphicsUnit.Pixel), names) == null, "은혜 화면을 장신구 화면으로 보지 않음");
            var colors = new[] { Color.White, Color.FromArgb(0, 138, 255), Color.FromArgb(180, 90, 255), Color.FromArgb(255, 60, 50) };
            foreach (var view in new[] { new Size(1920, 1080), new Size(2560, 1440), new Size(1280, 720), new Size(2560, 1080) })
            {
                int right = 0, wrong = 0, none = 0, ruledMiss = 0; var bad = new List<string>(); var clock = new Stopwatch();
                for (int i = 0; i < raw.Count; i += 3)
                {
                    var group = raw.Skip(i).Take(3).ToList();
                    using (var shot = Card(view, fonts.Families[0], group.Select(g => names.Title(g.Key)).ToArray(), colors[i / 3 % 4], i))
                    {
                        clock.Start();
                        var cards = reader.Read(view, (g, from, to) => g.DrawImage(shot, to, from, GraphicsUnit.Pixel), names);
                        var got = cards.Select(c => c.Id).ToArray();
                        clock.Stop();
                        for (int k = 0; k < group.Count; k++)
                        {
                            if (got[k] == group[k].Key) { right++; continue; }
                            if (got[k] == null) none++; else wrong++;
                            if (ruled.Contains(group[k].Key)) ruledMiss++;
                            bad.Add((ruled.Contains(group[k].Key) ? "*" : "") + $"{names.Title(group[k].Key)} -> '{cards[k].Text}' {got[k] ?? "못 읽음"}");
                        }
                    }
                }
                Say($"{view.Width}x{view.Height}: {raw.Count}개 중 맞음 {right}, 다른 은혜로 읽음 {wrong}, 못 읽음 {none} (규칙에 있는 은혜는 {ruledMiss}개 놓침), 한 번에 {clock.ElapsedMilliseconds / (raw.Count / 3)}ms");
                Say("    " + string.Join(", ", bad.OrderBy(x => x.StartsWith("*") ? 0 : 1).Take(12)));
                Is(ruledMiss == 0 && wrong <= 3, "규칙에 있는 은혜를 모두 읽음");
            }
            using (var empty = Card(new Size(1920, 1080), fonts.Families[0], new string[0], Color.White, 7))
                Is(reader.Read(empty.Size, (g, from, to) => g.DrawImage(empty, to, from, GraphicsUnit.Pixel), names).All(c => c.Id == null), "빈 화면에서는 아무것도 못 읽어야 함");
        }

        // --draw screen.png boonIds...   Render a synthetic selection screen.
        // A panel opened with F9 stays open when the weapon changes or a run starts.
        static void Panel()
        {
            var rules = Rules.Load();
            var root = GameText.FindGame();
            if (root == null) { Say("게임이 없어 설치본이 필요한 F9 창 검사는 건너뜀"); return; }
            var names = new GameText(root, rules.Names());
            Art.Load(root, rules.icons);
            PlanView Plan(string aspect) => Advisor.BuildPlan(rules, new RunState { Aspect = aspect }, names, null, DateTime.Now, false);
            var overlay = new OverlayWindow();
            var controller = new OverlayController(new Watcher(), overlay);
            var area = new Rectangle(0, 0, 1920, 1080);
            controller.UpdatePlan(area, Plan("DaggerBackstabAspect"), true);
            Is(overlay.PlanOpen && !controller.Pinned, "무기를 바꾸면 계획이 20초만 열림");
            controller.OpenPlan(Plan("DaggerBackstabAspect"), true);
            controller.UpdatePlan(area, Plan("LobCloseAttackAspect"), true);
            Is(controller.Pinned, "F9로 연 계획은 무기를 바꿔도 닫히지 않음");
            var after = Advisor.BuildPlan(rules, new RunState { Aspect = "BaseSuitAspect", Room = "F_PostBoss01",
                Keepsakes = new HashSet<string>(names.Keepsakes.Select(k => k.Key)) }, names, null, DateTime.Now, true);
            overlay.ClearNotice();
            controller.ShowExit(area, after);
            Is(after.Swap && after.Keepsakes.Count > 0 && !overlay.NoticeOpen, "F9 창이 열려 있으면 장신구 추천이 기다림");
            overlay.ClosePlan();
            controller.ShowExit(area, after);
            Is(overlay.NoticeOpen, "F9 창을 닫으면 장신구 추천이 나옴");
            controller.ShowExit(area, Plan("BaseSuitAspect"));
            Is(!overlay.NoticeOpen, "방을 나가면 장신구 추천이 사라짐");
            controller.ShowExit(area, after);
            controller.UpdateKeepsake(area, after, true);
            Is(overlay.NoticeOpen, "장신구 고르는 화면에서 추천 유지");
            controller.UpdateKeepsake(area, after, false);
            controller.ShowExit(area, after);
            Is(!overlay.NoticeOpen, "장신구 화면을 닫으면 추천이 사라지고 다시 뜨지 않음");
        }

        static void Draw(string file, string[] ids)
        {
            var root = GameText.FindGame(); var names = new GameText(root, Rules.Load().Names());
            var fonts = new PrivateFontCollection();
            fonts.AddFontFile(Path.Combine(root, "Content", "Fonts", "ttf", "NotoSansCJKkr-Medium.otf"));
            using (var b = Card(new Size(1920, 1080), fonts.Families[0], ids.Select(names.Title).ToArray(), Color.White, 3)) b.Save(file);
        }

        public static Bitmap Card(Size view, FontFamily family, string[] titles, Color color, int seed, bool hex = false)
        {
            var b = new Bitmap(view.Width, view.Height);
            var rnd = new Random(seed);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.FromArgb(28, 30, 38));
                for (int i = 0; i < 400; i++)
                    using (var br = new SolidBrush(Color.FromArgb(60, rnd.Next(110), rnd.Next(110), rnd.Next(110))))
                        g.FillEllipse(br, rnd.Next(view.Width), rnd.Next(view.Height), rnd.Next(20, 200), rnd.Next(10, 90));
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                float k = CardReader.Scale(view);
                using (var font = new Font(family, 27 * k, GraphicsUnit.Pixel))
                using (var ink = new SolidBrush(color))
                using (var small = new Font(family, 20 * k, GraphicsUnit.Pixel))
                {
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    for (int i = 0; i < titles.Length; i++)
                    {
                        var p = CardReader.Map(view, 535, (hex ? CardReader.HexTop : CardReader.CardTop) - 60 + i * (hex ? CardReader.HexStep : CardReader.CardStep), 0, 0);
                        g.DrawString(titles[i], font, ink, p.X, p.Y - font.GetHeight(g) / 2);
                        g.DrawString(L.Code == L.English ? "Your Attack is stronger." : "공격이 더 강해집니다.", small, Brushes.LightGray, p.X, p.Y + 28 * k);
                    }
                }
            }
            return b;
        }

        static int Image(string shot, string saves, string output)
        {
            using (var b = new Bitmap(shot))
            {
                var watcher = new Watcher();
                var frame = watcher.Look(new Rectangle(Point.Empty, b.Size), (g, from, to) => g.DrawImage(b, to, from, GraphicsUnit.Pixel), saves, wait: true);
                Art.Load(GameText.FindGame(), Rules.Load().icons);
                var window = new OverlayWindow();
                // Show the build plan when the screenshot has no offer cards.
                if (frame != null) window.Draw(frame.Advice, frame.Note, frame.Hex); else
                {
                    var plan = watcher.Plan(saves);
                    window.ShowPlan(plan, "");
                }
                var content = (System.Windows.FrameworkElement)window.Content;
                window.Content = null;
                content.Measure(new System.Windows.Size(b.Width, b.Height));
                content.Arrange(new System.Windows.Rect(0, 0, b.Width, b.Height));
                content.UpdateLayout();
                var target = new RenderTargetBitmap(b.Width, b.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                target.Render(content);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
                using (var m = new MemoryStream())
                {
                    png.Save(m);
                    using (var layer = new Bitmap(m)) using (var g = Graphics.FromImage(b)) g.DrawImage(layer, 0, 0, b.Width, b.Height);
                    b.Save(output, System.Drawing.Imaging.ImageFormat.Png);
                }
                return 0;
            }
        }
    }
}
