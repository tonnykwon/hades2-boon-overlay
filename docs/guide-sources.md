# 빌드 공략과 추천 근거

2026-12-27에 기본 무기 6개와 모모스 지팡이를 대조했고, 2026-12-28에 카론 도끼, 2026-12-29에 판·아르테미스 쌍검, 2026-12-30에 모로스·에오스 횃불, 메데이아·페르세포네 해골, 키르케 지팡이를 추가했다. 양상별 설정이 없으면 같은 무기의 기본 빌드를 사용한다. 다른 양상에도 그대로 맞는다는 보장은 없다.

## 점수와 설명 읽기

- [빌드 파일](../app/Data/Builds)의 `fit`은 해당 전략과의 궁합을 개발자가 매긴 값이다. 공략 저자가 매긴 평점이나 추천 횟수로 해석하면 안 된다. 칸의 중요도는 `weight`다.
- `why`는 조건과 활용법을 요약한 문구의 키다. [한국어](../app/Locales/ko.json)와 [영어](../app/Locales/en.json)에서 맨 앞의 `@`를 빼고 검색하면 된다. 예를 들어 쌍검의 아프로디테 마법은 `build.Dagger.slots.Ranged.picks.AphroditeCastBoon.why`다.
- [Advisor](../app/Advice/Advisor.cs)는 빌드에 없는 칸을 [공통 규칙](../app/Data/Common.json)으로 채우고, 망치에 따른 변경 사항인 `pivots`를 적용한다. [출발 전 F9 화면](../app/Advice/BuildPlanner.cs)은 각 칸 안에서 `fit`으로 묶는다. 비교 파일에 남기는 기존 순위는 빈 칸에서 `weight × 10 + fit × 5`를 사용한다. 교체·석류·보조 은혜·망치에는 별도 규칙이 있다.
- 선택 화면과 F9 창의 순위는 공략 점수로 정한다. 점수가 같은 카드는 게임 파일에서 구한 초당 피해가 큰 쪽을 앞에 둔다. 전투 전체 시뮬레이션은 실제 자료에서 늘 실패해 화면에서 뺐다(2026-12-31).
- [전투 계산](../app/Simulation/Sim.cs)에는 공략 점수나 추천 횟수를 넣지 않는다. 공략에서 제안하는 후속 조합은 이번 선택의 계산에 포함되지 않는다.

## 무기별 대조

기존 기준은 [Lee Reamsnyder의 양상별 공략](https://www.leereamsnyder.com/hades-2-build-guide) 2026-11-10 갱신본이다. 아래의 영문 이름은 그 글에서 찾을 절 제목이다. 오른쪽 링크는 2026-12-18 갱신으로 표기된 Mobalytics의 개별 빌드다. 각 행은 비교한 운용 예시다. 표에 없는 선택지와 세부 점수까지 두 곳이 동의했다는 뜻은 아니다.

| 빌드 | Lee 공략에서 참고한 방향 | 추가 공략에서 확인한 조건 |
|---|---|---|
| [지팡이](../app/Data/Builds/Staff.json) · Melinoë Staff | 돌진 공격 후 기술을 잇는다. 아프로디테 기술을 쓰려면 거리를 좁힌다. | [지팡이 시작 빌드](https://mobalytics.gg/hades-2/builds/witchs-staff-starter-build)는 제우스 공격을 먼저 얻고 기술로 번개를 터뜨린다. |
| [모모스](../app/Data/Builds/StaffMomus.json) · Momus Staff | 마법진으로 적을 붙잡고 오메가를 교대로 설치한다. 마력이 모자라면 헤스티아로 일반 공격을 섞는 선택도 있다. | [모모스 오메가 빌드](https://mobalytics.gg/hades-2/builds/op-momus-staff-build)는 아폴론·헤라 회복을 선호한다. 포세이돈과 아레스의 마법 추가 효과가 반복되는 방식도 구분한다. |
| [쌍검](../app/Data/Builds/Dagger.json) · Melinoë Blades | 기술로 저주를 건 뒤 접근해 연타한다. 헤라 마법으로 사거리와 범위를 보완한다. | [쌍검 시작 빌드](https://mobalytics.gg/hades-2/builds/sister-blades-starter-build)는 아프로디테 마법으로 모은 적에게 제우스 기술을 맞힌다. 이 조합에서는 기본 궁합 1인 마법도 쓸모가 있다. |
| [도끼](../app/Data/Builds/Axe.json) · Melinoë Axe | 공격력·범위·다수전 중 필요한 쪽을 고른다. 적을 얼리면 마지막 타격을 준비하기 쉽다. | [도끼 시작 빌드](https://mobalytics.gg/hades-2/builds/moonstone-axe-starter-build)는 아폴론 공격의 범위와 데메테르의 빙결을 조합한다. |
| [횃불](../app/Data/Builds/Torch.json) · Melinoë Flames | 오메가 기술을 두르고 공격을 유지한다. 장기전에 대비해 마력 회복을 확보한다. | [횃불 시작 빌드](https://mobalytics.gg/hades-2/builds/umbral-flames-starter-build)는 헤라 기술로 무리부터 처리하고 첫 수호자 전까지 회복 수단을 구한다. |
| [해골](../app/Data/Builds/Lob.json) · Melinoë Skull | 해골을 던지고 기술로 회수한다. 회수할 때 마력을 쓰는 망치를 얻으면 마력 관리가 중요하다. | [해골 시작 빌드](https://mobalytics.gg/hades-2/builds/argent-skull-starter-build)는 아폴론 공격과 데메테르 마법으로 범위와 적 제어를 확보한다. |
| [검은빛 외투](../app/Data/Builds/Suit.json) · Melinoë Coat | 로켓과 돌진 공격을 섞는다. 여러 번 맞는 공격에는 포세이돈과 헤스티아가 잘 맞는다. | [외투 시작 빌드](https://mobalytics.gg/hades-2/builds/black-coat-starter-build)는 포세이돈 공격에 아레스 기술을 조합하고 돌진 공격의 타격 수를 늘린다. |

## 멜리노에 횃불 다시 대조 (2026-12-30)

처음에는 Lee Reamsnyder 한 곳의 추천을 크게 반영해 아프로디테 공격을 1순위로 두었다. 아래처럼 다섯 곳을 비교해 [Torch.json](../app/Data/Builds/Torch.json)의 공격과 기술 순서를 고쳤다.

| 자료 | 공격 | 기술 |
|---|---|---|
| [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide) (2026-11-10) | 아프로디테, 데메테르, 아레스, 제우스, 헤스티아, 헤라 | 아프로디테, 포세이돈, 제우스, 헤스티아 |
| [Fextralife](https://hades2.wiki.fextralife.com/Builds) (2026-09-10) | 헤스티아 | 아폴론 |
| [RogueRanker](https://rogueranker.com/hades-2-umbral-flames-build/) (1.0 이후, 양상 공통) | 아폴론, 헤스티아 | 제우스 |
| [NoobFeed](https://noobfeed.com/articles/hades-ii-guide-the-umbral-flames-build) (2025-07-16, 출시 전) | 언급 없음 | 아프로디테 |
| [Mobalytics](https://mobalytics.gg/hades-2/builds/umbral-flames-starter-build) (2026-12-18, 이번에는 열리지 않아 이전 대조 기록 사용) | 기록 없음 | 헤라 |

- 게임 파일에서 아프로디테의 피해 증가는 거리 430 안에서만 붙는다. 공격 불꽃은 약 925까지 날아가지만(속도 1250 × 0.74초) 도는 불꽃은 260 안에서 돈다. 그래서 아프로디테 공격은 낮추고 기술은 높게 두었다.
- Lee와 Fextralife는 본문을 요약해서 읽은 내용이다. 마력 칸은 이번에 고치지 않았다.

## 카론 도끼

[AxeCharon.json](../app/Data/Builds/AxeCharon.json)은 [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide)(2026-11-10)를 기준으로 하고 [RogueRanker](https://rogueranker.com/aspect-of-charon-build-hades-2/), [Fextralife](https://hades2.wiki.fextralife.com/Builds)로 대조했다. 앞의 두 곳은 마법진을 오메가 기술로 터뜨리는 운용이고, Fextralife는 오메가 기술 자체를 주력으로 본다. 게임 데이터의 양상 효과와 맞는 앞의 운용을 따랐다. Maxroll과 Mobalytics는 열리지 않아 쓰지 않았다. 신속 대응(`HermesCastDiscountBoon`)과 궁합 1인 망치의 평가는 효과 설명을 보고 정한 자체 판단이다.

공격 칸은 중요도가 가장 낮아 "비워도 됨"으로 표시하고 장신구와 문 추천에서 뺀다. Lee Reamsnyder는 이 양상에서 공격 버튼이 없는 셈이라고 설명한다. 핵심 칸이 차면 `goals`의 지하수 분출과 햇살 방사를 노린다. 세 번째 지역부터 신의 장신구를 낮추는 것도 Lee의 일반 조언을 따랐다. 금속성 방울(`TimedBuffKeepsake`)은 오메가 준비가 빨라지면 카론에 아주 좋다는 Lee의 설명과 게임 효과를 보고 고른 자체 판단이고, 마지막 지역의 버티기 장신구는 Fextralife와 같다.

## 판·아르테미스 쌍검

- [DaggerPan.json](../app/Data/Builds/DaggerPan.json)은 [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide)(2026-11-10)를 기준으로 하고 [Fextralife](https://hades2.wiki.fextralife.com/Builds), [RogueRanker](https://rogueranker.com/aspect-of-pan-build-hades-2/)로 대조했다. 춤추는 단검(`DaggerSpecialJumpTrait`)은 Fextralife가 추천하고 Lee는 보스전에서 손해라고 해서 중간 이하로 두었다.
- [DaggerArtemis.json](../app/Data/Builds/DaggerArtemis.json)은 Lee Reamsnyder와 Fextralife만 참고했다. RogueRanker에는 이 양상의 글이 없다.
- 두 빌드의 궁합 1인 망치, `votes`가 없는 망치, 판의 `HermesSpecialBoon`, 비전 카드 순서는 효과 설명을 보고 정한 자체 판단이다.

## 모로스·에오스 횃불, 메데이아·페르세포네 해골, 키르케 지팡이

다섯 빌드 모두 [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide)(2026-11-10)를 기준으로 하고 [Fextralife](https://hades2.wiki.fextralife.com/Builds)로 대조했다. RogueRanker는 [모로스](https://rogueranker.com/aspect-of-moros-build-hades-2/), [페르세포네](https://rogueranker.com/aspect-of-persephone-build-hades-2/), [키르케](https://rogueranker.com/aspect-of-circe-build-hades-2/)만 글이 있다.

- [TorchMoros.json](../app/Data/Builds/TorchMoros.json): Fextralife가 추천하는 나뉘는 불빛(`TorchSplitAttackTrait`)은 게임 데이터에서 모로스 양상에 나오지 않아 뺐다.
- [TorchEos.json](../app/Data/Builds/TorchEos.json): 나뉘는 불빛과 감춰둔 위성(`TorchExSpecialCountTrait`)은 이 양상에 나오지 않아 뺐다.
- [LobMedea.json](../app/Data/Builds/LobMedea.json): 일제 발사(`LobSpreadShotTrait`)는 Lee가 피하라고 해서 비추천이다.
- [LobPersephone.json](../app/Data/Builds/LobPersephone.json): Fextralife는 아레스 기술, RogueRanker는 제우스 기술을 추천하지만 낮게 두었다. 조종하는 동안에는 게이지가 차지 않는다는 Lee의 설명을 게임 코드(`ChargeSkullImpulse`)에서 확인했다.
- [StaffCirce.json](../app/Data/Builds/StaffCirce.json): RogueRanker는 포세이돈 마법을 추천하지만, 겹친 마법진이 두 번 맞지 않는다는 Lee의 설명에 따라 낮게 두었다. Fextralife의 이 빌드는 양상 이름이 본문에 없어, 동물 친구가 마법진을 하나 더 만든다는 설명으로 키르케라고 판단했다.
- `votes`가 없는 항목과 비전 카드 순서는 효과 설명을 보고 정한 자체 판단이다.

## 공통 효과와 확인 범위

- [마력 회복 조건](https://hades.wiki.gg/wiki/Hades_2%3AMagick)을 기준으로 마법진 만료, 명중, 행동 중단, 샘 사용, 일시 환급, 마력 소진을 구분했다. 모모스의 마력 후보 6개는 모두 `fit = 3`이지만 발동 조건이 다르다.
- [방마다 얻는 방어구](https://hades.wiki.gg/wiki/Hades_2%3ATrusty_Shield), [교전 초반의 임시 방어구](https://hades.wiki.gg/wiki/Hades_2%3ASecurity_System), [한 번의 피해 무효화 및 회피](https://hadescompanion.com/hades2/boons)는 서로 다른 효과다. 설명이 있다고 해서 시뮬레이터가 모두 처리한다는 의미는 아니다.
- 공통 12개, 빌드별 252개, 망치로 달라지는 16개를 합쳐 핵심 은혜 규칙은 280개다. 같은 은혜가 여러 빌드에 있으면 중복 집계했다. 보조 은혜는 별도이며 공통 172개 중 136개에 `guess: true`가 있다. 이는 공략 추천 근거가 부족한 자체 판단이다. 원문에서 확인한 조합 외에 개별 점수의 근거를 추정해서 붙이지 않았다.

## 모모스의 기존 추천 기록

[StaffMomus.json](../app/Data/Builds/StaffMomus.json)의 `guides.votes`는 아래 5개 자료를 처음 정리할 때 기록한 55개 항목이다. 배열의 숫자는 출처 번호다. 추가 대조한 Mobalytics는 이 과거 집계에 포함하지 않았다. 이 기록은 전투 순위에 영향을 주지 않는다.

| 번호 | 자료 | 이번 확인 결과 |
|---|---|---|
| 0 | [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide) | 모모스 절의 마력 회복, 마법, 망치 조합 확인 |
| 1 | [Fextralife](https://hades2.wiki.fextralife.com/Builds) | 본문에 접근하지 못해 기존 기록만 보존 |
| 2 | [AppMedia](https://appmedia.jp/hades2/79202867) | 2025-08-20 출시 전 공략. 오메가 공격 중심 |
| 3 | [NoobFeed](https://www.noobfeed.com/articles/hades-ii-guide-witchs-staff-build) | 출시 전 공략. 아폴론 공격·오메가 중심 |
| 4 | [RogueRanker](https://rogueranker.com/aspect-of-momus-build-hades-2/) | 제우스 공격과 포세이돈 기술 구성 확인. 기존 항목별 집계는 재검증하지 않음 |

출시 전 자료와 최신 공략에서 아폴론 전설 은혜의 반복 횟수 설명이 다르다. 구체적인 발동 횟수는 설치된 버전에서 확인하기 전까지 점수 근거로 쓰지 않는다.

## 하데스 은혜와 셀레네의 비술

[Common.json](../app/Data/Common.json)의 `supports`에 하데스 은혜 8개와 비술 8개를 넣었다(2026-12-29 확인).

- 근거는 [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide)의 장단점 설명이다. 이 공략은 둘 다 순위를 매기지 않으므로 순서와 점수는 설명을 읽고 정한 자체 판단이다.
- 달빛줄기, 월색 담수, 해묵은 원한은 이 공략에 성능 평가가 없어 게임 설명만 보고 정했다.
- 망혼의 원은 카론 도끼에서 점수가 더 높다. 공략에서 카론이 마력을 많이 쓴다고 설명하기 때문이다.
- 천상 붕괴는 셀레네 양상 전용이라 점수를 넣지 않았다.

## 신이 아닌 인물의 선택지 (2026-12-31)

[Common.json](../app/Data/Common.json)의 `supports`에 메데이아, 키르케, 이카로스, 에코, 아라크네의 선택지를 넣었다. 점수는 아래 순서를 옮긴 자체 값이다. `guess`가 붙은 카드는 화면에 추정으로 표시한다.

- 메데이아: [GameRant](https://gamerant.com/hades-2-best-all-medea-boons-curses-corrosion-suffering-sight/)(2024-05-21, 출시 전)의 순서를 따랐다. 다만 7위인 겁쟁이의 말로(`SlowProjectileCurse`)는 [Lee Reamsnyder](https://www.leereamsnyder.com/hades-2-build-guide)(2026-11-10)가 아주 좋은 은혜로 꼽아 2위로 올렸다.
- 키르케: [GameRant](https://gamerant.com/hades-2-all-best-circe-boons-changes-fortunes-melinoe-big-small/)(2024-05-25, 출시 전)의 순서다. 이 글에 없는 단순한 꼴로 탈바꿈(`ExPolymorphBoon`)과 달에 바치는 찬사(`CirceSorceryDamageBoon`)는 추정이다.
- 이카로스: [Epic Dope](https://epicdope.com/5-best-icarus-inventions-boons-ranked-in-hades-2-which-one-is-the-best)를 검색 결과의 요약으로만 확인했다. 가연성 도료를 가장 높게 보고 물자 공급망, 위험한 폭발, 폭발의 심지를 추천한다. 나머지는 추정이다.
- 에코, 아라크네: 순위를 매긴 공략을 찾지 못했다. 모두 게임 파일의 효과를 보고 정한 추정이다.
