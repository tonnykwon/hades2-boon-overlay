using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using Windows.Media.Ocr;
using System.Linq;
using System.Text.RegularExpressions;

namespace BoonOverlay
{
    internal static class LanguageChecks
    {
        static bool HasHangul(string s) => Regex.IsMatch(s ?? "", "[가-힣]");
        static string Fields(string s) => string.Join("|", Regex.Matches(s, @"\{\d+(?::[^}]*)?\}")
            .Cast<Match>().Select(m => m.Value).OrderBy(v => v));

        internal static void Run(Action<bool, string> check, Action<string> say, bool testOcr)
        {
            var ko = L.ReadCatalog(L.Korean);
            var en = L.ReadCatalog(L.English);
            check(new HashSet<string>(ko.Keys).SetEquals(en.Keys), "두 언어의 문구 키 일치");
            foreach (var pair in en)
                check(!HasHangul(pair.Value) && !string.IsNullOrWhiteSpace(pair.Value)
                    && ko.TryGetValue(pair.Key, out var original) && !string.IsNullOrWhiteSpace(original)
                    && !original.Contains("??") && !pair.Value.Contains("??")
                    && Fields(original) == Fields(pair.Value), pair.Key);

            var previous = L.Code;
            var temp = Path.Combine(Path.GetTempPath(), "BoonOverlay-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                check(L.Detect(temp, "ko") == "ko", "설정이 없으면 윈도우 언어");
                var baseline = Cases(L.Korean);
                var translated = Cases(L.English);
                check(baseline.Count > 0 && baseline.SequenceEqual(translated), "언어별 점수, 순위 및 장신구 일치");
                say($"언어 검사 완료. 문구 {ko.Count}개, 빌드 {Rules.Load().weapons.Length}개, 비교 {baseline.Count}건.");
            }
            finally
            {
                L.Use(previous);
                Directory.Delete(temp, true);
            }

            List<string> Cases(string code)
            {
                L.Use(code);
                bool english = code == L.English;
                var rules = Rules.Load();
                var dir = Path.Combine(temp, "Content", "Game", "Text", code);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(temp, "Profile1.sjson"), $"Language = \"{code}\"");
                check(L.Detect(temp, english ? "ko" : "en") == code, "프로필 언어 " + code);
                var settings = Path.Combine(temp, "GlobalSettingsWin.sjson");
                File.WriteAllText(settings, $"{{\n  X = 1920\n  Language = \"{(english ? "ko" : "en")}\"\n}}");
                check(L.Detect(temp, code) != code, "게임 설정 언어가 프로필보다 우선 " + code);
                File.Delete(settings);
                string title = english ? "Test Strike" : "시험 일격";
                string trinket = english ? "Test Pin" : "시험 핀";
                File.WriteAllText(Path.Combine(dir, $"TraitText.{code}.sjson"),
                    $"Id = \"TestBoon\" DisplayName = \"{title}\"\nId=\"TestKeepsake\" DisplayName=\"{trinket}\"");
                var atypical = new[] { "InstantRootKill", "SuperSacrificeBoonHera", "SuperSacrificeBoonZeus" };
                string[] titles = english ? new[] { "Winter Harvest", "Queen's Ransom", "King's Ransom" }
                    : new[] { "테스트 수확", "테스트 여왕", "테스트 왕" };
                var rows = atypical.Select((id, i) => $"Id = \"{id}\" DisplayName = \"{titles[i]}\"");
                File.AppendAllText(Path.Combine(dir, $"TraitText.{code}.sjson"), "\n" + string.Join("\n", rows) +
                    $"\nId=\"PersistentTestKeepsake\" DisplayName=\"{trinket}\"");
                var names = new GameText(temp, rules.Names());
                for (int i = 0; i < atypical.Length; i++)
                    check(names.Match(titles[i], out double score) == atypical[i] && score == 1, "특수 ID 화면 명칭 " + atypical[i]);
                check(names.Keepsakes.Count() == 1, "같은 장신구 표시명은 하나만 사용");
                check(names.Title("TestBoon") == title && names.Keepsake(trinket) == "TestKeepsake"
                    && names.Match(english ? "TEST STRIKE Lv. 2" : "시험 일격 2레벨", out _) == "TestBoon", "설치본 이름 " + code);
                if (testOcr && OcrEngine.AvailableRecognizerLanguages.Any(l => l.LanguageTag.Split('-')[0] == code || l.LanguageTag.Split('-')[0] == L.Korean))
                {
                    using (var family = new FontFamily("Malgun Gothic"))
                    using (var card = Check.Card(new Size(1920, 1080), family, new[] { title, "", "" }, Color.White, 5))
                    {
                        var read = new CardReader().Read(card.Size,
                            (g, from, to) => g.DrawImage(card, to, from, GraphicsUnit.Pixel), names);
                        check(read[0].Id == "TestBoon", "합성 카드 OCR " + code);
                        say($"합성 카드 OCR {code} [{read[0].Text}] → {read[0].Id}");
                    }
                }
                check(CardReader.ReadGrade(english ? "E P I C" : "특 별") == "Epic", "등급 " + code);
                foreach (var grade in GameIds.Grades)
                    check(CardReader.ReadGrade(GameIds.Grade(grade)) == grade, grade);
                var result = new List<string>();
                foreach (var w in rules.weapons)
                {
                    var run = new RunState { Aspect = w.aspects.First(), Upgrades = 1, UpgradeMax = 2, Changes = 1 };
                    foreach (var god in GameIds.Gods) run.Keepsakes.Add("Force" + god + "BoonKeepsake");
                    var items = Advisor.Keepsakes(rules, w, run, true);
                    result.Add(w.id + ":" + string.Join(",", items.Select(k => k.id)));
                    var plan = Advisor.Doors(rules, w, run);
                    check(!english || (!HasHangul(w.name) && !items.Any(k => HasHangul(k.why))
                        && !plan.Any(p => HasHangul(p.Key + p.Value))), "빌드 언어 " + w.id);
                    foreach (var pool in rules.gods.Values.Concat(new[] { w.hammers.Keys.ToArray() }))
                    {
                        for (int i = 0; i < pool.Length; i += 3)
                        {
                            var offers = pool.Skip(i).Take(3).ToArray();
                            var scores = Advisor.Judge(rules, w, run, offers);
                            var note = Advisor.Upgrade(rules, w, run, offers, scores, Enumerable.Repeat("Common", offers.Length).ToArray());
                            check(!english || (!HasHangul(note) && !scores.Any(a => HasHangul(a?.Label + a?.Reason))), w.id + " " + offers[0]);
                            result.Add(w.id + ":" + string.Join(",", scores.Select(a => $"{a?.Item}/{a?.Score}/{a?.Tone}")));
                        }
                    }
                }
                return result;
            }
        }
    }
}
