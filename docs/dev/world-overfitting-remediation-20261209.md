# DungeonStory World 과적합 수정 기준서 (2026-12-09)

> **2026-12-10 현재 상태:** O01~O32 표는 조사 당시 문제와 합의 범위이며, 타당성·구현 근거는§9 이후에 있다. 원정 제외 일반화 구현·기능 검증과 실제 Demo118 저장/이동, 통제된100명·침입자200명 Release/별도GC 검증을 마쳤다. 전체 프레임 성능 목표와 독가스 복합 스트레스는 미달이다. §33에 통과 범위·측정 조건·미달 항목을 구분했다.

## 0. 조사 범위 및 판정 기준

- **대상 범위**: `Assets/Scripts/old`를 제외한 전체 활성 C# 코드 **1,184개 파일** (`Platform`, `World/*`, `World/Editor` 포함).
- **제외 기준** (`AGENTS.md` 기준):
  - 순수 읽기 전용 QA 텔레메트리·프로파일링 카운터(`GridRenderedBenchmark.CpuScope` 등 시뮬레이션 동작을 바꾸지 않는 계측).
  - 구버전 세이브 파일 역호환 마이그레이션 전용 분기(`ResidentPersistence.cs:256`, `ActorPopulation.cs:538`).
  - `World/Verification` 하네스 자체의 테스트 픽스처(프로덕션 코드의 역참조 0건 확인).
  - *참고:* 주민 100/200/300명 또는 3·4배속 전용 런타임 시뮬레이션 분기는 발견되지 않음.
- **총 수정 대상**: 프로덕션 통합 항목 **32건(`O01~O32`)** + 에디터 저작 스크립트 정리 **1건(`E01`, 55개 파일)**.

---

## 1. 확정된 사용자 규칙 (Decision Gates — 2026-12-09 확정)

모든 수정 배치는 아래 확정 규칙을 단일 기준으로 삼습니다.

| Gate | 항목 | 확정 규칙 | 영향 항목 |
|---|---|---|---|
| **D1** | **저장 파일(`*.grid.gz`) 호환** | **스키마 버전 업 후 구버전 세이브 명시적 거절** (브레이킹 허용, 구버전 호환 패치 없이 깔끔한 새 스키마로 통일) | `O08`, `O13`, `O16`, `O19`, `O20`, `O22`, `O26`, `O27` |
| **D2** | **기존 데모 에셋 및 `World/Editor` 도구** | **프로덕션 코드 + 기존 `SandboxContent`/`Demo` `.asset` 동시 갱신**, `World/Editor` 55개 도구(`E01`)도 A4 에디터 배치에서 범용화·정리 | `O06`, `O07`, `O08`, `O09`, `O11`, `O14`, `O17`, `O18`, `E01` |
| **D3** | **액체 · 가스 · 환경 일반화** | **산소미포함식 다중 액체**(셀당 지배 액체 1종 `liquidId + depth`, 구덩이·맵 안에 물·기름·마나·독액 등 여러 액체 공존·흐름) + **서로 다른 액체가 만나면 밀도가 높은 액체가 아래로 가라앉아 층이 나뉨**(물 위에 기름이 뜸, 액체 SO가 밀도 소유) + **가스 완전 SO 등록제**(화재·탄약이 배출 가스를 직접 지정) | `O08`, `O16`, `O18`, `B1` |
| **D4** | **캐릭터 아트 규격 및 성별** | **단성/무성 종족 허용** + **`data.g == 4`(머리/액체/붕대) 겹침 분리**. 단, **128×128 텍스처 해상도와 4색 염색(천·금속·가죽·머리) 규격은 아트 파이프라인 표준으로 유지** | `O21` |
| **D5** | **캠페인 · 원정 · 상단 · 전장** | ① **주 목표 요새 0개(무한) 및 2개+(다중 수도) 허용** + 요새/정착지/상단 출발지 속성 자유 조합 ② **동시 원정 확장은 최신 사용자 지시로 제외, 기존 원정 코드 동결** ③ **동시 상단 2팀+ 허용** ④ **전장은 2진영 교전 규칙 유지**(3파전 비대상) | `O19`, `O22`, `O25` |
| **D6-1** | **건축 그리드 규격** | **SO 데이터로 일반화** (1칸 사다리, 대형 몬스터용 3칸 대문, 경계별 열/광 투과율 등 가변 규격 허용) | `O32` |
| **D6-2** | **다중 무기 운용** | **휴대 무게 한도 내 다중 무기 소지 허용** + **교전 사거리에 따른 자율 무기 전환** + **무기별 교체 시간(swap time)** 규칙 도입 | `O24` |
| **D6-3** | **던전석 개방 및 침입자 돌파** | **방식 A 확정:** ① 외부 입구↔던전석 사이 벽 밀폐 시 즉시 처벌 없이 ‘외부 통로 단절 경고 + 방문객 유입/던전석 기능 일시 정지’(출입문은 정상 통로로 허용) ② 막힌 문·벽에 내구도 및 돌파 규칙 도입, 일반 침입자는 **`열린 통로 ≪ 닫힌 문 파괴 ≪ 벽 파괴`** 가중치로 방어선 유도 후 완전 봉쇄 시에만 벽 파괴(공병·선택적 문 해제 침입자는 SO로 지정, `CanOpenDoors` 코어 원천 금지 해제·기본값 `false`) ③ 부서진 문·벽은 주민이 자재로 자동 수리/재건 | `O31`, `O32` |
| **D6-4** | **주방 · 식탁 방 분리** | **‘중문(연결 문/파티션)’ 경계 타입 도입** — 방은 분리하되 서비스/구역 연결은 유지되는 경계로 뒷주방+앞 홀 등 분리되면서도 연결된 방 구조 지원 | `O23`, `O32` |
| **D6-5** | **날씨 확장** | **SO 데이터로 일반화** (맑음·비·눈 외 독안개, 잿비, 신의 시선, 산성비 등 특수 날씨 추가 가능) | `O31` |

---

## 2. QA · 시나리오 전용 런타임 분기 (`O01~O05`)

| ID | 심각도 | 위치 | 현재 과적합 내용 | 목표 일반화 방향 |
|---|---|---|---|---|
| **O01** | **Medium** (릴리스 제외, QA 측정 신뢰도) | [DefenseHitAudit.cs](../../Assets/Scripts/World/Defense/DefenseHitAudit.cs#L105-L135)<br>[DefenseEmplacementController.cs](../../Assets/Scripts/World/Defense/DefenseEmplacementController.cs#L261) | `#if DUNGEONSTORY_GRID_RENDERED_QA`의 `TraceAim(tower, ref index)`가 `retainTarget` 시 라이브 포탑의 조준 대상(`ref index`)을 직접 변경함. | 관찰 훅은 읽기 전용(`int index`)으로 축소하고, 타겟 유지(sticky)가 실제 게임 규칙이면 `DefenseTarget` 정책으로 정식 편입, 아니면 제거. |
| **O02** | **Medium** (`QA \|\| UNITY_EDITOR` 전용, 릴리스 제외) | [ResidentDecisionTrace.cs](../../Assets/Scripts/World/Residents/ResidentDecisionTrace.cs#L31-L66) | 프로덕션 `ResidentSystem` QA 훅이 리터럴 `"need:sleep"`, `"activity:sleep"`과 테스트 전용 타임스탬프(`180초`, `230초`)를 하드코딩함. | 관찰할 욕구/행동 ID와 종료 시각·마일스톤을 호출자(QA 하네스)가 파라미터로 주입하고, 미지정 시 일반 이벤트만 기록. |
| **O03** | **Low** | [GridWorld.Equipment.cs](../../Assets/Scripts/World/Composition/GridWorld.Equipment.cs#L52-L59)<br>[DesktopFramePacing.cs](../../Assets/Scripts/Platform/DesktopFramePacing.cs#L31-L37) | `#if DUNGEONSTORY_GRID_RENDERED_QA`로 공개 `GridWorld`에 셋업 전용 뮤테이터(`TryGrantStartingEquipmentForSetup`, `TryCreateIndividualItemForSetup`)와 프레임 제한 해제(`Suspend`)가 결합됨. | 셋업 전용 API는 `World.Verification`/부트스트랩 전용 포트나 시나리오 SO 초기 장비 정의로 이동. *`Presentation` 안 QA 하네스 35곳이 호출하므로 하네스 어셈블리 분리(A4)와 함께 처리한다.* |
| **O04** | **별도 성능 튜닝** | [ConstructionWorkforce.cs](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L1180)<br>[ShopSystem.cs](../../Assets/Scripts/World/Shops/ShopSystem.cs#L158) | `256`은 새 경로 탐색 착수를 다음 틱으로 미루는 모듈별 CPU 예산이다. 경로 길이나 인원을 제한하지 않으며 실행 중 작업·이동은 계속된다. | 과적합 결함 판정에서 제외한다. 실제 부하에서 다른 예산이 필요하다는 근거가 생기면 해당 소유 모듈의 설정 주입을 검토한다. |
| **O05** | **Low** | [DemoGameEntry.cs](../../Assets/Scripts/World/Presentation/DemoGameEntry.cs#L20)<br>[DemoStartFlow.cs](../../Assets/Scripts/World/Presentation/DemoStartFlow.cs#L23)<br>[GridSandboxTools.cs](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs#L93-L133) | 타이틀 씬명 `"DemoTitle"`, 단일 저장 경로 `"Demo/world.grid.gz"` / `"GridSandbox/world.grid.gz"`, 6개 샌드박스 프리셋이 하드코딩됨. | `DemoScenarioSO`에 타이틀 씬명·저장 슬롯 키를 포함하고, 샌드박스 프리셋은 카탈로그/설정 SO에서 조회. |

---

## 3. 콘텐츠 ID · 태그 · 리소스명 하드코딩 (`O06~O15`)

| ID | 심각도 | 위치 | 현재 과적합 내용 | 목표 일반화 방향 |
|---|---|---|---|---|
| **O06** | **High** | [WorldWeaponCombat.cs](../../Assets/Scripts/World/Composition/WorldWeaponCombat.cs#L27-L29) | 전투 스탯 5개 공식 키(`"performance:combat:movement"`, `"melee-power"`, `"melee-hit"`, `"ranged-hit"`, `"arcane-power"`) 문자열 하드코딩, 월드 생성 시 미검증. | `WorldContentCatalogSO`에 전투 공식 SO 참조 필드를 두고 생성 시점에 컴파일·검증해 `WorldWeaponCombat`에 주입. |
| **O07** | **High** | [FacilityDefinition.cs](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L446-L485)<br>`FacilityItems.cs` (A2에서 제거)<br>[FacilityCatalog.cs](../../Assets/Scripts/World/Industry/FacilityCatalog.cs#L20-L64)<br>[FacilityTransportStrategy.cs](../../Assets/Scripts/World/Industry/FacilityTransportStrategy.cs#L9-L112)<br>[GroundResourceField.cs](../../Assets/Scripts/World/Construction/GroundResourceField.cs#L177-L265) | `BuiltinFacilities`(16시설), `FacilityItems`(5품목 `"wood"`, `"stone"`, `"meal"`, `"ore"`, `"crate"`), 분류기 기본 필터(`"ore"`, `"water"`), 바닥 채집원(`"wood"`, `"stone"`)을 런타임 카탈로그에 무조건 자동 주입. | 프로덕션 카탈로그는 100% SO/외부 등록 데이터로 구성(내장 기본셋은 테스트 픽스처 전용 팩토리로 격리). 분류기 초기 필터는 SO 필드로 정의. |
| **O08** | **High** | [EnvironmentModels.cs](../../Assets/Scripts/World/Environment/EnvironmentModels.cs#L13)<br>[WorldGridSimulation.cs](../../Assets/Scripts/World/Spatial/WorldGridSimulation.cs#L27-L48)<br>[EnvironmentChannelDefinition.cs](../../Assets/Scripts/World/Environment/EnvironmentChannelDefinition.cs#L55-L58)<br>[WorldCheckpoint.cs](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs#L291)<br>[FireSimulation.cs](../../Assets/Scripts/World/Fire/FireSimulation.cs#L28-L30)<br>[WorldWeaponCombat.cs](../../Assets/Scripts/World/Composition/WorldWeaponCombat.cs#L43) | `"gas.smoke"`, `"gas.toxic"` ID·확산 계수·색상·세이브 필수 검증이 코어에 고정되고, 화재·무기 기체 효과가 모두 `Smoke`만 배출. | 가스 정의(ID·확산율·이동 페널티·표시 색상)를 SO 목록에서 등록하고, `CombustionProfileSO`와 탄약/무기 SO가 배출할 가스 채널 참조를 직접 지정. |
| **O09** | **High** | [FacilityFurnishings.cs](../../Assets/Scripts/World/Industry/FacilityFurnishings.cs#L80-L248)<br>[FacilitySeating.cs](../../Assets/Scripts/World/Industry/FacilitySeating.cs#L222)<br>[GridFacilityView.cs](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L1836-L1845)<br>[GridFurnishingPanel.cs](../../Assets/Scripts/World/Presentation/GridFurnishingPanel.cs#L59-L61)<br>[GridResidentSleepPanel.cs](../../Assets/Scripts/World/Presentation/GridResidentSleepPanel.cs#L119-L121)<br>[WorldPropArtSO.cs](../../Assets/Scripts/World/Presentation/WorldPropArtSO.cs#L6-L11) | 개인 소품 판정과 뷰 렌더링이 `"#bedside-keepsake"`, `"#tablecloth"`, `"#vase"` 리터럴 태그와 `WorldPropKind`에 묶이고, `TryEat`가 `"#food"`를 하드코딩. | `FacilityAttachmentSlotDefinition`에 `OwnershipScope(Facility/AssignedResident)`·시각 슬롯 오프셋/레이어를 명시하고, 부착 품목 SO가 자체 스프라이트를 제공. `TryEat` 허용 태그는 시설/좌석 정의에서 주입. |
| **O10** | **High** | [ExpeditionMap.cs](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs#L91-L92) | `DefaultTravel`에 `"expedition"`, `"원정대"`, `"player"`, `"walking"` 하드코딩 + 미설정 시 조용한 폴백. | `Configure`에서 `TravelPartyDefinition`을 필수 인자로 요구(null이면 명시 실패)하고, 기본값 문자열은 테스트 헬퍼로 이동. |
| **O11** | **High** | [WorldSiteArtSO.cs](../../Assets/Scripts/World/Content/Shared/WorldSiteArtSO.cs#L179-L209)<br>[FortressSiteSO.Appearance.cs](../../Assets/Scripts/World/CampaignAuthoring/FortressSiteSO.Appearance.cs#L8)<br>[GridDefinitionSO.cs](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L35) | 미지정 시 `Resources.Load("DungeonSiteArt")` 암묵 폴백 및 모든 거점에 공성 설비(`gate`, `winch`, `commandChair`, `barricade`)·비/눈 에셋 필수 강제. | `Resources.Load` 폴백 제거(명시적 카탈로그/거점 SO 참조 필수), 거점 유형별 필요한 비주얼 요소만 검증. |
| **O12** | **High** | [GridFacilityView.cs](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L465-L470)<br>[GridFacilityPanel.cs](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs#L267-L269)<br>[GridInspectionTabs.cs](../../Assets/Scripts/World/Presentation/GridInspectionTabs.cs#L85-L102) | 보관 인디케이터·바닥 도구가 `"wood"`/`"stone"`만 처리하고, 인스펙터 탭이 12개 영어 `resident.Action` 문자열을 `switch`로 하드코딩 번역. | 보관 인디케이터는 보관 품목의 아이템 아트/색상 메타데이터로 일반화, 바닥 도구는 등록된 채집원 정의 목록을 동적 생성, 주민 행동 표시명은 행동 SO/상태 메타데이터에서 직접 제공. |
| **O13** | **High** | [MedicalTissueDelivery.cs](../../Assets/Scripts/World/MedicalCare/MedicalTissueDelivery.cs#L159)<br>[GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs#L589)<br>[GridFacilityView.cs](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L751)<br>[WorldCheckpoint.cs](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs#L545) | 본거지 사이트 키 `"home"`이 Composition(6곳), MedicalCare, Presentation(2곳), Persistence에 문자열 리터럴로 산재. | 로컬 거점 ID를 `GridWorld.LocalSiteId`(또는 `WorldSiteKey`) 단일 권위 속성으로 주입받아 모든 하위 모듈이 공유. |
| **O14** | **Medium** | [ResidentRoutineSO.cs](../../Assets/Scripts/World/Residents/Content/ResidentRoutineSO.cs#L171)<br>[WorldTrapEffects.cs](../../Assets/Scripts/World/Composition/WorldTrapEffects.cs#L26)<br>[FacilityCatalog.cs](../../Assets/Scripts/World/Industry/FacilityCatalog.cs#L26)<br>[Patronage.cs](../../Assets/Scripts/World/Shops/Patronage.cs#L10-L11) | 미설정 시 `"need:hunger"`, `EnvironmentChannels.Temperature`, 미등록 아이템 질량 `1000g`, `"dungeon:distant"`로 조용히 폴백. | 필수 참조 누락은 컴파일/초기화 시점에 명시적 예외로 거절하고, 선택 기능은 null/비활성으로 명확히 구분. |
| **O15** | **Low** | [ResidentRoutine.cs](../../Assets/Scripts/World/Residents/ResidentRoutine.cs#L362-L363)<br>[FortRecruitment.cs](../../Assets/Scripts/World/Expeditions/FortRecruitment.cs#L51)<br>[GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs#L576-L577)<br>[WorldExploration.cs](../../Assets/Scripts/World/Composition/WorldExploration.cs#L31-L32) | 표시 문자열 `"Waiting for meal"`로 긴급 돌봄 인계 판정, `"default"` 모집 ID 특수 분기, 재배/탐험 라벨의 이분 삼항 폴백(`"수확"`, `"수역 발견"`). | 상태 판정은 불리언/명시 상태로 전환, 모집 ID 필수화, 재배/탐험 라벨은 정의 테이블/명시 `switch`로 교체. |

---

## 4. 첫 사례 제약의 일반 규칙 고정 (`O16~O25`)

| ID | 심각도 | 위치 | 현재 과적합 내용 | 목표 일반화 방향 |
|---|---|---|---|---|
| **O16** | **High** | [LiquidSimulation.cs](../../Assets/Scripts/World/Liquids/LiquidSimulation.cs#L14-L37)<br>[WorldGridSimulation.cs](../../Assets/Scripts/World/Spatial/WorldGridSimulation.cs#L16-L25)<br>[FacilityNaturalResources.cs](../../Assets/Scripts/World/Industry/FacilityNaturalResources.cs#L185-L190)<br>[ResourceSiteSystem.cs](../../Assets/Scripts/World/ResourceSites/ResourceSiteSystem.cs#L169-L171)<br>[ExplorationKnowledge.cs](../../Assets/Scripts/World/Exploration/ExplorationKnowledge.cs#L300-L358)<br>[SavedNaturalEnvironment.cs](../../Assets/Scripts/World/Persistence/SavedNaturalEnvironment.cs#L7-L48) | ‘물 1종’ 고정 아키텍처(`"water.depth"`, 단일 `ITraversalMedium`, 단일 `fluidKind` 세이브, `DiscoveryKind.Water`). 특히 `ProcessLiquidTransfer`가 `ResourceSite` 펌프에도 지형 수질 일치를 검사해 비-물 액체 자원지 출력이 `0`으로 막힘. | `ResourceSite` 펌프는 지형 액체 종류 검사를 우회하고, **D3 결정**에 따라 액체 카탈로그·다중 액체 시뮬레이션/저장/탐험 발견 모델로 일반화. |
| **O17** | **High** | [WorldContentCatalogSO.cs](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs#L90-L92)<br>[GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs#L399-L403) | 모든 적대 침입자·요새 수비대·월드맵 적 부대에 단일 `hostileSpecies` 강제. | 침입자 정의·요새/세력·모집 프로필 SO가 각각 스폰할 종족(`CharacterSpeciesSO`)을 지정하고, 카탈로그 단일 `hostileSpecies` 제거. |
| **O18** | **High** | [LocalTerrainGenerator.cs](../../Assets/Scripts/World/TerrainGeneration/LocalTerrainGenerator.cs#L7-L53)<br>[LocalTerrainProfileSO.cs](../../Assets/Scripts/World/Composition/LocalTerrainProfileSO.cs#L28-L47)<br>[LocalWorldFactory.cs](../../Assets/Scripts/World/Composition/LocalWorldFactory.cs#L122-L123) | 지형 자원지 생성이 `GeneratedSiteKind { Spring, Ore }` 2종 및 단수 SO 필드 2개로 고정됨. | `LocalTerrainProfileSO`가 `ResourceSiteSpawnRule[]` 리스트를 보유하도록 변경해 광석 다종·마나 균열·유전 등 임의 자원지 생성을 SO로 제어. |
| **O19** | **High** | [HexWorldDefinition.cs](../../Assets/Scripts/World/WorldMap/HexWorldDefinition.cs#L113-L122)<br>[WorldMapGenerationSO.cs](../../Assets/Scripts/World/CampaignAuthoring/WorldMapGenerationSO.cs#L37-L115)<br>[IncomingRouteSO.cs](../../Assets/Scripts/World/CampaignAuthoring/IncomingRouteSO.cs#L10)<br>[PatronTravel.cs](../../Assets/Scripts/World/PatronJourneys/PatronTravel.cs#L143-L147) | 주 목표 요새 정확히 1개 강제, `FortressSiteSO`는 `countryId=null/attackTarget=true` 고정, `WorldSettlementSO`는 비공격 고정, 상단 출발지는 `FortressSiteSO`만 허용. | **D5 결정**에 따라 주 목표 `0..N`개 허용, 거점 공통 베이스/플래그(`attackTarget`, `country`, `allowsCaravanOrigin`, `allowsPatronHome`)를 SO 속성으로 분리. |
| **O20** | **High** | [CustomsContracts.cs](../../Assets/Scripts/World/Customs/CustomsContracts.cs#L8-L80)<br>[CustomsSimulation.cs](../../Assets/Scripts/World/Customs/CustomsSimulation.cs#L8-L159)<br>[HumanObservationSO.cs](../../Assets/Scripts/World/Customs/HumanObservationSO.cs#L8-L28) | `World/Customs` 전체 계약(`ICustomsWorld`)이 식사 예절·포로 식사 관찰(`MealCount`, `ObservedMeal`)에만 묶임. | 관습 실천과 관찰 대상을 일반 활동 이벤트(`ObservedActivity` + `ActivityKey`/조건 SO) 기반으로 추상화해 식사 외 관습·의식 추가 가능하게 전환. |
| **O21** | **High** | [CharacterAppearance.cs](../../Assets/Scripts/World/Actors/CharacterAppearance.cs#L36-L95)<br>[ActorPopulation.cs](../../Assets/Scripts/World/Actors/ActorPopulation.cs#L491)<br>[CharacterVisualStyleSO.cs](../../Assets/Scripts/World/Presentation/CharacterVisualStyleSO.cs#L109-L360)<br>[GridCharacterDyePanel.cs](../../Assets/Scripts/World/Presentation/GridCharacterDyePanel.cs#L54-L74) | 남/여 형태 둘 다 필수(`!female \|\| !male`), 128×128 텍스처·스테이지 번호(`1/3/6`)·4염색 채널 고정 및 `data.g == 4`(Hair)에 액체 픽셀/붕대 생략 오버로드. | **D4 확정:** 단성(`FemaleShare` 0/1)·무성(명시적 성별·생성 정책) 및 단일 `Form` 허용 및 액체/붕대 마스크를 `data.g == 4` 염색 채널에서 분리. 128×128 캔버스와 4색 염색 규격은 아트 표준으로 유지. |
| **O22** | **Medium** | [ExpeditionMap.cs](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs#L23-L172)<br>[ExpeditionSupplyAccess.cs](../../Assets/Scripts/World/Expeditions/ExpeditionSupplyAccess.cs#L49-L55)<br>[CaravanMarket.cs](../../Assets/Scripts/World/Trade/CaravanMarket.cs#L42-L78)<br>[CaravanJourney.cs](../../Assets/Scripts/World/Trade/CaravanJourney.cs#L22-L57) | 원정대 1개·상단 1개 전역 단일 슬롯 및 단일 플레이어 부대만 보급 봉쇄 가능. | **D5 확정:** 다중 원정대(2팀+ 동시 파견) 및 다중 상단(2팀+ 동시 이동·방문) 컬렉션화, 진영 관계 기반 보급 봉쇄 판정. |
| **O23** | **Medium** | [FortBattlefield.cs](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L72-L105)<br>[FortDefinition.cs](../../Assets/Scripts/World/Expeditions/FortDefinition.cs#L58-L64)<br>[FacilityNode.cs](../../Assets/Scripts/World/Industry/FacilityNode.cs#L286-L416)<br>[FacilityDefinition.cs](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L132-L134)<br>[RestaurantService.cs](../../Assets/Scripts/World/Shops/RestaurantService.cs#L476-L484) | 모든 요새에 성문·레버·식당·식량 필수 및 `Gates[0]` 단일화; 진열대 품목 1종(`shopStations[0]`), 주방-식탁 동일 방 강제, 소거법 `IsDiningTable`. | 성문·식당 없는 개방형 요새/유적 허용 및 다중 성문 집계; `IsDiningTable` 명시 플래그화; 진열대 품목 다중화; **D6-4 확정:** 방을 나누되 서비스 구역은 연결하는 ‘중문’ 경계 타입으로 주방-홀 분리 연결 지원. |
| **O24** | **Medium** | [FacilityOperation.cs](../../Assets/Scripts/World/Industry/FacilityOperation.cs#L50-L117)<br>[StockExchange.cs](../../Assets/Scripts/World/Inventory/StockExchange.cs#L25-L75)<br>[EquipmentRuntime.cs](../../Assets/Scripts/World/Equipment/EquipmentRuntime.cs#L374-L381)<br>[FacilityTransportStrategy.cs](../../Assets/Scripts/World/Industry/FacilityTransportStrategy.cs#L116)<br>[MaterialTransport.cs](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L167)<br>[FirefightingWork.cs](../../Assets/Scripts/World/FireWork/FirefightingWork.cs#L10-L21)<br>[InformationMethod.cs](../../Assets/Scripts/World/IntelligenceWork/InformationMethod.cs#L25)<br>[ResearchProjectSO.cs](../../Assets/Scripts/World/Content/Research/ResearchProjectSO.cs#L22-L23) | 레시피 유체 입력 1종·출력 0종·주 산출물 `Outputs[0]`, 활성 무기 1정, 이젝터 입출력면 `2`/`0` 고정, 소화 품목 1종, 첩보 비용/작업 배타 및 첫 정찰만 사용, 연구 표본 재료 1종. | 레시피 유체 입출력 리스트화, 이젝터 포트 마스크/방향 데이터화, 소화 품목 태그/리스트화, 첩보 수단 ID 기반 선택, 연구 재료 리스트화. **D6-2 확정:** 무게 한도 내 다중 무기 휴대 + 교전 사거리 기반 자율 전환 + 무기 교체 시간 적용. |
| **O25** | **Medium** | [GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs#L692-L699)<br>[GridWorld.Equipment.cs](../../Assets/Scripts/World/Composition/GridWorld.Equipment.cs#L37)<br>[WorldAdmissions.cs](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs#L175-L215)<br>[FortSupplyTransport.cs](../../Assets/Scripts/World/Composition/FortSupplyTransport.cs#L44-L92)<br>[BattlefieldFigures.cs](../../Assets/Scripts/World/Presentation/BattlefieldFigures.cs#L163-L165)<br>[BattlefieldSession.cs](../../Assets/Scripts/World/Battlefields/BattlefieldSession.cs#L101)<br>[CampaignMapProjection.cs](../../Assets/Scripts/World/Presentation/CampaignMapProjection.cs#L8)<br>[DungeonResourceSiteView.cs](../../Assets/Scripts/World/Presentation/DungeonResourceSiteView.cs#L50)<br>[TableMealView.cs](../../Assets/Scripts/World/Presentation/TableMealView.cs#L93-L95) | `defaultActorTraversal` 폴백, 개인 소지품 `8`·영입 운반량 `4`·보급대 `1`명 고정, 포로 전향 `"인간 시절..."` 고정 문구, 전장 2진영(`Side==0`), 폴백 지도 `"인간 주성"`, 자원지 2스프라이트/식사 4접시 축소. | 개인 소지품·영입 가방 기본 용량을 SO 조립값으로 전달하고 일반 변이 기록의 인간 고정 문구를 정리한다. 식사 그림 4개는 진행 단계이며 좌석 수 제한이 아니고, 운반 상징 3개도 실제 재고 제한이 아니므로 이 부분은 제외한다. 원정 전용 보급·표시는 동결한다. |

---

## 5. 콘텐츠 확장 경계와 고정 분기 (`O26~O32`)

| ID | 심각도 | 위치 | 현재 과적합 내용 | 목표 일반화 방향 |
|---|---|---|---|---|
| **O26** | **High** | [ResidentBreakdownDefinition.cs](../../Assets/Scripts/World/Residents/ResidentBreakdownDefinition.cs#L6-L44)<br>[ResidentBreakdowns.cs](../../Assets/Scripts/World/Residents/ResidentBreakdowns.cs#L33-L343)<br>[ResidentBreakdownEpisode.cs](../../Assets/Scripts/World/Residents/ResidentBreakdownEpisode.cs#L19-L51) | 18종 `ResidentBreakdownKind`와 실행 switch에 새 행동 추가 지점이 모여 있음. 목격 기분 정의는 공통에 있지만 실제 적용은 배변 사고 실행에만 있으므로, 다른 붕괴에서 잘못 적용되는 결함은 확인되지 않음. | 후속을 명시적 정의 참조로 연결하고 등록 여부를 검사한다. 전체 전략 프레임워크와 목격 기분 오적용 주장은 §9의 재검토 범위로 축소한다. |
| **O27** | **High** | [ResidentWorkPolicy.cs](../../Assets/Scripts/World/Residents/ResidentWorkPolicy.cs#L6-L53)<br>[ResidentSystem.cs](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L360) | 10종 정적 작업 ID(`ResidentWorkKinds.Supported`)와 `FieldWork` 3종 비트플래그 고정. | 작업 종류(ID, 카테고리, 기본 우선순위, 현장/거점 여부)를 카탈로그 SO에서 등록하고 정책이 동적 테이블로 동작하게 전환. |
| **O28** | **High** | [QuestCampaign.cs](../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs#L8-L81)<br>[QuestTargetSlotSO.cs](../../Assets/Scripts/World/QuestsIntegration/QuestTargetSlotSO.cs#L5) | `World/Quests` 코어는 범용이나, `QuestCampaign`이 6개 고정 이벤트 메서드·4종 `QuestTargetKind`·3개 보상 메서드로 닫혀 있음. | 현재 지원 동작의 새 콘텐츠는 기존 다형 SO/Bind 계약으로 추가된다. 전면 등록형 전환은 필수 수정에서 제외하고 §9의 실제 생산자·소비자 검토를 따른다. |
| **O29** | **High** | [WeaponDefinition.cs](../../Assets/Scripts/World/Combat/WeaponDefinition.cs#L12-L111)<br>[WeaponArsenal.cs](../../Assets/Scripts/World/Equipment/WeaponArsenal.cs#L133-L176)<br>[TrapEffects.cs](../../Assets/Scripts/World/Defense/TrapEffects.cs#L100)<br>[WorldTrapEffects.cs](../../Assets/Scripts/World/Composition/WorldTrapEffects.cs#L33-L38) | `WeaponTraits`(`~31`)·`AmmunitionEffects`(`~255`) 고정 비트마스크, 3점사/산탄 배율/전력 소모(`5`/발) 인라인 수식, 함정 상태 3종 제한 및 위치 인자 언패킹. | 점사 수·배율·전력 등 실제 수치 규칙은 정의로 옮긴다(§22). 함정은 기존 SO 효과 목록·강도·지속시간·비용 조합을 유지한다. 비트마스크 자체를 이유로 범용 효과 레지스트리까지 전면 교체하지 않는다. 새로운 행동이 필요할 때 담당 모듈의 재사용 가능한 구현을 추가한다. |
| **O30** | **Medium** | [CharacterRoleTree.cs](../../Assets/Scripts/World/Actors/CharacterRoleTree.cs#L6-L86)<br>[ResidentRoutineSO.cs](../../Assets/Scripts/World/Residents/Content/ResidentRoutineSO.cs#L51-L57)<br>[WorldAdmissions.cs](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs#L15-L385) | 4종 `CharacterRoleKind` 고정 배열과 `Stay` 이분 삼항 연산(`Patron` vs `Invader`). | 기존 지원 역할의 새 콘텐츠는 행동 SO로 조립된다. 전면 역할 카탈로그 전환은 필수 수정에서 제외하고 새 신분·입장 규칙 확정 시 재검토한다. |
| **O31** | **Medium** | [ResidentPlayExecutor.cs](../../Assets/Scripts/World/Residents/ResidentPlayExecutor.cs#L6-L9)<br>[ResidentPrimitiveCare.cs](../../Assets/Scripts/World/Residents/ResidentPrimitiveCare.cs#L66-L75)<br>[WeatherPattern.cs](../../Assets/Scripts/World/Environment/WeatherPattern.cs#L5)<br>[CampaignDefinition.cs](../../Assets/Scripts/World/Campaign/CampaignDefinition.cs#L35-L47)<br>[RaidObjectiveDefinition.cs](../../Assets/Scripts/World/Defense/RaidObjectiveDefinition.cs#L51-L60)<br>[WorldParticleView.cs](../../Assets/Scripts/World/Presentation/WorldParticleView.cs#L58-L97) | 6종 놀이 역할 enum, 3종 간이 돌봄의 표시 분기(현재 GroundRest 선행 처리로 오분류 없음), 3종 날씨, 침공 준비도 전용 캠페인 효과, 2종 침공 목표 + 문 열기 금지/봉쇄 시 정지, 7슬롯 매직 파티클 인덱스. | D6-5 날씨 SO 조립과 D6-3 문·벽 내구/단계별 돌파/단절 경고/신규 방문 일시정지/자동 재건을 구현한다. 개문 capability는 SO로 지정하고 기본 false로 둔다. 놀이 실행 역할·간이 돌봄·기존 준비 기여/침공 목표의 전면 재작성은 구체적인 확장 차단 근거가 없어 제외한다. 파티클 인덱스는 실제 소비 경계를 추가 대조한다. |
| **O32** | **Low** | [TraversalModels.cs](../../Assets/Scripts/World/Navigation/TraversalModels.cs#L22)<br>[CellBoundary.cs](../../Assets/Scripts/World/Spatial/CellBoundary.cs#L44-L64)<br>[BattlefieldFigures.cs](../../Assets/Scripts/World/Presentation/BattlefieldFigures.cs#L69)<br>[CharacterPractice.cs](../../Assets/Scripts/World/Actors/CharacterPractice.cs#L21)<br>[ResidentJournalRules.cs](../../Assets/Scripts/World/Residents/ResidentJournalRules.cs#L66-L115)<br>[LocalWorldFactory.cs](../../Assets/Scripts/World/Composition/LocalWorldFactory.cs#L135-L159) | 계단 폭 `3`·문 높이 `2`·경계 물성 고정, Windows `"Malgun Gothic"` 폰트, 전역 숙련 곡선 상수, 저널 이벤트 15슬롯 고정, 초기 기후 `20°C/70`·레거시 식탁 부트스트랩. | D6-1·D6-4의 계단 폭·문 높이·경계 물성·중문 연결과 초기 기후 입력을 SO 정의에 연결한다. 전역 숙련 성장식은 현재 공통 게임 규칙으로 유지한다. 저널은 이미 등록 이벤트 사전이 있어 15개 상한 주장을 제외한다. 플랫폼 글꼴은 별도 표시 품질 항목으로 분리한다. |

---

## 6. 에디터 도구 과적합 (`E01`, 플레이어 빌드 미포함)

| ID | 심각도 | 위치 | 현재 과적합 내용 | 목표 일반화 방향 |
|---|---|---|---|---|
| **E01** | **Medium** | `World/Editor` 90개 중 55개 `[MenuItem]` 스크립트<br>(대표: [WorldHudContentAuthoring.cs](../../Assets/Scripts/World/Editor/Legacy/WorldHudContentAuthoring.cs#L9-L109), [WorldPropsAuthoring.cs](../../Assets/Scripts/World/Editor/Legacy/WorldPropsAuthoring.cs#L14-L111), [WorldHealthSilhouetteAuthoring.cs](../../Assets/Scripts/World/Editor/Legacy/WorldHealthSilhouetteAuthoring.cs#L13-L109), [WorldPerformanceImport.cs](../../Assets/Scripts/World/Editor/Legacy/WorldPerformanceImport.cs#L14-L126), [FacilityGridAuthoring.cs](../../Assets/Scripts/World/Editor/Legacy/FacilityGridAuthoring.cs#L32-L51)) | `Assets/Settings/World/SandboxContent` / `Demo/DemoCatalog.asset` 경로, 41개 시설 ID 매핑표, `"Human"`/`"Insect"`, 20개 프롭 슬라이스 순서, `"Core siege"` 등에 고정됨. | **D2 결정**에 따라 카탈로그 SO 선택 인자로 받도록 범용화하거나, 일회성 레거시 임포터를 별도 폴더/도구로 분리. |

---

## 7. 검토 반영 사항 (2026-12-09 설계 검토)

1. **A부(과적합 해소)와 B부(새 기능)를 분리한다.** A부는 기존 동작을 유지한 채 계약만 일반화한다(현재 콘텐츠의 실제 플레이 결과가 같아야 한다). B부는 D3·D5·D6에서 확정한 새 게임 시스템이며, 기능마다 실제 플레이 경로·저장·활동 기록·성능을 따로 검증한다. 사용자 결정으로 이번 Goal에서 A부와 B부를 모두 진행한다.
2. **고치는 방식도 과적합이면 안 된다.** 던전석(`dungeon-stone`, `HasCore`) 개방 규칙은 시설 ID 검사가 아니라 시설 SO 능력(외부 접근 필요)으로 표현한다. `"home"`은 값의 출처를 하나로 모으는 것까지만 하고 다중 거점은 범위 밖이다.
3. **O07의 영향 범위:** `WorldContracts` 테스트 156줄이 공개 API로 내장 시설 ID(`"warehouse"`, `"generator"` 등)를 쓴다. 테스트에는 internal 접근 권한이 없으므로, 공개 경로로 콘텐츠를 등록하는 테스트 지원 경로를 먼저 만든 뒤 내장 정의를 제거한다. `FacilitySystem.DefineTable`의 레거시 식탁 경로(`BuiltinFacilities.DiningTable`)도 같은 배치에서 정리한다.
4. **O16의 `ResourceSite` 펌프 버그는 분리(`O16a`)해 A1에서 먼저 고친다.** 다중 액체 결정과 무관한 결함이다.
5. **D1 영향:** 구버전 세이브 거절로 기존 QA 재현용 저장(FirstHospitality의 `play-26`, `play-33` 등)도 무효가 된다. 스키마 버전은 DTO가 바뀌는 배치마다 올리고, 각 배치 기록에 바뀐 DTO 목록을 남긴다.

## 8. 수정 배치 (의존성 순)

| 배치 | 항목 | 선행 조건 | 완료 조건 |
|---|---|---|---|
| **A1** QA 분기·폴백·ID 단일 권위 | `O01`, `O02`, `O06`, `O10`, `O11`, `O13`, `O14`(질량 폴백 제외), `O15`, `O16a` | `O11`: 모든 `GridDefinitionSO`·`FortressSiteSO`의 `appearance` 지정 확인 | 현재 소스 컴파일, 공개 계약 테스트(대표 성공·거절), 기존 데모 Play 회귀 |
| **A2** 내장 카탈로그·부착 소품·뷰 ID | `O07`, `O14`(질량 폴백), `O09`, `O12`, `O05`, `O32`(레거시 식탁) | 공개 테스트 콘텐츠 등록 경로 | 156줄 테스트 이관 후 계약 테스트 통과, 데모 시설·소품 표시 PNG |
| **A3** 환경·종족·주민·캠페인 계약 일반화 | `O08`, `O16`(식별 계약), `O17`, `O18`, `O19`, `O20`, `O21`, `O22`(팀 식별 계약), `O23`, `O24`(유체/포트/소화/첩보/연구), `O25`, `O26`, `O27`, `O29`, `O31`(날씨 SO 포함), `O32`(건축 규격 SO) | A2 | 항목별 두 번째 대표 사례(예: 두 번째 적대 종족, 두 번째 가스)를 같은 공개 계약으로 검증, 저장 버전 업과 구버전 거절 검사, 데모 Play 회귀 |
| **A4** 에디터·QA 하네스 정리 | `E01`, `O03`, `Presentation` QA 하네스 어셈블리 분리 | A3 | 에디터 도구 컴파일과 대표 메뉴 실행, 릴리스 빌드에 하네스 미포함 확인 |
| **B1** 다중 액체(밀도 층 분리) | D3 | A3(`O16`) | 물+기름 층 분리·펌프·수영/음용·저장 복원 실제 Play, Release QHD 3·4배속 성능·GC |
| **B2** 동시 상단 | D5 ③, 원정 확장 제외 | A3(`O22`의 상단 경계) | 상단 2팀 동시 이동·방문·거래와 저장 복원 |
| **B3** 다중 무기·사거리 자동 교체·교체 시간 | D6-2 | A3(`O24`, `O29`) | 근접↔원거리 교체 실제 전투, 활동 기록, 성능 |
| **B4** 문·벽 내구도·돌파·자동 재건·외부 접근 시설 | D6-3 | A3(`O31`) | 열린 통로 우선·완전 봉쇄 시 파괴 돌파·재건 실제 Play, 경로 성능 |
| **B5** 중문 경계 | D6-4 | A3(`O23`, `O32`) | 뒷주방+앞 홀 서빙 실제 Play, 방·열·가스 경계 확인 |

- 각 배치는 `SOURCE_EDIT` → 정적 점검(`dotnet` 빌드) → Unity 격리 컴파일·공개 계약·Play(`UNITY_VERIFY`) 순서로 진행한다.
- 실행 비용이 바뀌는 배치(B1, B3, B4, A3의 `O29`)는 Release QHD 3·4배속 성능과 별도 GC 진단을 측정한다.
- 새 기능(B부)은 결과를 확정하는 모듈에서 활동 기록 대상을 정한다.


## 9. 현재 코드 대조 재검토 및 실행 순서 보완

2026-12-09 재검토. 원조사의 1,184개 파일·55개 도구 수치는 당시 보고 범위로 보존한다. 이번 검토는 각 지적의 원본과 직접 소비자를 대조했으며, 현재 모든 C#의 의미 분석을 다시 수행한 전수 감사는 아니다.

### 판정 보완

- enum·switch·고정 배열 자체를 OCP 위반으로 판정하지 않는다. 같은 동작의 새 콘텐츠를 추가할 때 공용 코어를 고쳐야 하는 경우와 새 실행 규칙이 필요한 경우를 구분한다. 2진영 전장, 128×128 캔버스·4염색 채널은 확정 표준으로 유지한다.
- O26의 목격 기분 오적용과 O31의 간이 돌봄 삼항 오분류는 현재 호출 경로에서 확인되지 않았다. 해당 결함 주장은 제외하고, 콘텐츠 확장·책임 배치 문제만 남긴다. 놀이 역할도 현재 6종이다.
- O23은 다중 성문 구조가 이미 있다. 첫 성문만 읽는 요약과 무성문 전장의 강제 가정을 정리한다. O24의 첫 산출물 조회는 전체 산출물 유실을 뜻하지 않는다. 일반 제작은 전체 산출물을 교환하므로 대표 품목·배치 단위 계약을 별도로 정한다.
- O13은 단일 로컬 월드의 안정 키를 WorldSites.Local 한 곳에 두는 것으로 충분하다. 현재 범위에서 다중 거점 상태나 별도 가변 ID 속성을 추가하지 않는다.
- O28은 임의 문자열 발행 API만 여는 방식으로 처리하지 않는다. 등록된 스트림·대상 타입·확정 결과의 생산자와 기존 사건을 보존한다. O25의 주체 없는 배치·입구 판정에는 명시된 기본 이동 정책이 필요하며 모든 조회를 특정 액터 정책으로 치환하지 않는다.
- O04의 두 `256`은 새 탐색 착수의 CPU 분할 기준이다. Workforce는 첫 보류 작업자를 다음 틱의 시작점으로 돌리고 기존 작업을 진행한다. Shops는 대피 중 새 경로만 보류하며 기존 경로와 캐시를 사용하고 다음 틱에 재시도한다. 고정 콘텐츠 사례의 제약이나 도달 불가 판정을 만드는 상한으로 볼 근거가 없어 필수 일반화에서 제외한다.
- O28의 전면 등록형 핸들러 전환은 필수 수정에서 제외한다. 현재 목표·조건·보상은 `Bind` 계약과 다형 SO 배열로 조립하며, 생산 품목/수량·대상 시설·여러 대상 슬롯·보상 품목은 공통 API 변경 없이 바꿀 수 있다. 실제 `FacilityProduction` 완료→`WorldQuests`→`QuestCampaign` 필터/목표 누적 경로도 존재한다. 새로운 결과 종류·소유자 종류·보상 명령의 추가는 새 게임 규칙 구현 비용으로 구분한다. 기존 지원 동작의 콘텐츠 추가를 막는 사례는 현재 조사에서 확인되지 않았으며 enum/공개 메서드 수만으로 재작성하지 않는다.
- O26은 같은 행동의 수치·회복 활동·욕구 변형을 SO로 작성할 수 있으므로 enum만으로 붕괴 전체 전략화를 필수화하지 않는다. 다만 후속을 종류 enum으로 저장하고 같은 종류의 첫 정의를 고르는 경로는 확인됐다. 같은 종류의 서로 다른 후속 SO를 명시할 수 있도록 정의 참조와 등록 검증으로 고친다. 목격 기분 오적용 주장은 앞선 판정대로 제외한다.
- O27은 공급자 `Duties`가 임의 업무 ID를 등록해도 `ResidentWorkPolicy`의 고정 목록 밖이면 우선순위0/설정 거절로 자동 배정이 막히는 경계를 확인했다. 업무 등록과 정책의 목록을 일치시키는 수정은 남긴다. 기존 생산 레시피·시설 추가는 공통 Production 업무를 쓰므로 매번 이 목록을 늘려야 한다고 설명하지 않는다. 현장 작업3종의 전면 일반화는 새 절차의 확정 요구와 구분한다.
- O30의 역할 전면 등록형 전환은 필수 수정에서 제외한다. 기존4역할의 행동은 행동 SO 목록으로 조립되고 새 종족·수치·대상 때문에 역할 종류가 늘어야 하는 사례는 확인되지 않았다. 입장 분기의 실제 하위 타입은 Patron/Raider이며 Prisoner 오분류는 확인되지 않았다. 새로운 신분·입장 규칙이 확정되면 그 역할 계약을 확장한다.

### A1 누락 보완

A1 코드는 존재하지만 실행 검증 완료와 구분한다. 전투 공식 입력이 복원 후보의 CopyDefinitionsTo에서 빠진 문제와, 무기 콘텐츠의 공식 전체 누락을 생성 시 거절하지 않던 문제를 수정 대상으로 확인했다. 외형의 암묵 Resources 폴백 제거 후에도 사용하지 않는 공성 소품을 일괄 필수로 검사하던 부분은 사용 기능별 명시 검증으로 마감한다. 비물 자원지 펌프는 지형 종류 불일치·출력 거절 후 재개를 공개 계약으로 확인한다.

### 안전한 배치 순서

기존 A3 한 묶음은 여러 도메인의 상태·저장 변경을 함께 담아 실패 원인을 좁히기 어렵다. 다음 순서로 나누며, 실제 DTO가 바뀌는 묶음에서만 저장 버전을 올린다. 기존 저장 파일은 삭제하지 않고 구버전 거절을 검사한다.

1. A1 마감: 공식·복원·외형·자원지 펌프. 독립된 O05 시나리오 실행 설정은 함께 컴파일하되 확인 결과를 분리한다.
2. A2: 공개 SO 등록을 사용하는 테스트 콘텐츠 준비, 내장 시설/품목/채집원 제거, 부착 소품·표시 소비자 연결. 저장 식탁 부트스트랩도 실제 에셋 사용 여부를 확인해 같은 등록 경로로 정리한다.
3. A3 환경·생성: O08/O17/O18과 O16의 액체 식별 계약. B1에서 실제 다중 액체 흐름을 완성한다. 다중 유체 레시피는 단일 시설 탱크에서 여러 종류를 동시에 예약할 수 없으므로 탱크/포트별 원자적 예약 계약을 먼저 갖춘다.
4. A3 월드·여행: O19/O22/O23의 지도·전장 가정과 팀 식별 계약. B2의 동시 여행은 명령·조회·저장·선택 UI에 팀 ID를 전달한다. 목표 0개는 생성/Advance/Restore 모두에서 미완료인 무한 캠페인으로 처리한다.
5. A3 주민·외형: O20/O21/O26(후속 정의 연결)/O27(업무 등록과 정책 일치)과 관련 O31/O32. 무성은 Unknown과 구분한 명시적 값·생성 정책을 갖춘다. FemaleShare 0/1은 단성만 표현한다. 임신·연애 적용 여부와 연령별 외형을 함께 검증한다.
6. A3 제작·효과: O24/O29. 효과 매개변수와 실행기를 구분하며 B3 전에 무기 인스턴스별 탄창·선택·교체 상태의 소유권을 확정한다. 교전 거리 변화로 교체가 반복되지 않도록 선택 유지 조건을 정의한다.
7. A3 경계·날씨: O31/O32. 방 분리·서비스 연결·이동·열·기체·액체·빛을 독립 속성으로 표현하고 기존 BoundaryImpact를 유지한다. 날씨 ID 등록과 산성비 등의 실제 효과 구현을 구분한다. B4/B5에서 돌파·재건과 중문 서비스를 실제로 연결한다. O04는 별도 성능 튜닝으로 분류한다.
8. A4: E01/O03과 Player QA 하네스의 명확한 조립·빌드 경계. 앞선 배치에서 필요한 작성기 호출은 입력 대상만 명시하고, 마지막에 중복 임포터를 정리한다.

B1의 밀도 층 분리에는 같은 밀도의 안정 순서·부분 셀 교환·오염 질량 보존을 명시한다. B4는 원래 경계 정의·출입 권한·재료를 파괴와 재건 사이에 보존한다. B5는 방을 합치지 않고 별도 서비스 연결 조회를 사용한다. B부 완료 조건과 실제 플레이·저장·활동 기록·Release/GC 검증은 원래 기준을 유지한다.

## 10. A1/A2 통합에서 확인된 저장 수정

A1/A2 최종 a1-play-14에서 정식 Unity NUnit 81건과 실제 무기 운반·전투·장전 복원, 소품 접점, 새 데모 JSON 복원·이동·재저장 복원을 통과했다. 내장 품목 제거 후에는 복원 후보에 품목/시설 정의를 먼저 연결하고, 그 정의를 참조하는 채집·의료·작업 정의를 복사해야 한다. 원래 호출 순서가 내장 기본 품목에 의존하고 있어 이를 바로잡았다.

추가로 진행 중인 시설 공사의 JSON 왕복에서 `SavedBuildSite.boundary == null`이 빈 직렬화 객체로 돌아와 경계 공사로 오인되는 결함을 확인했다. 이를 예외 ID나 기본값으로 덮지 않고 `SavedBuildSite.isBoundary`로 종류를 명시한다. 이 DTO 변경으로 저장 버전은 **103**으로 올리며 D1에 따라 102 이하와 이후 미지원 버전은 후보 생성 전에 거절한다. 기존 저장과 QA 원본은 삭제하지 않는다. 새 버전의 시설·경계 공사 동시 JSON 저장, 실제 자재 운반 후 완공, 잘못된 종류 거절과 원본 상태 보존을 표적으로 확인한다.

O08의 실제 강제 확산 종은 연기·유독 가스 2종이다. 환기 입력과 대기질 파생 채널을 가스 종으로 세지 않는다. 가스 확산·건강 노출의 기존 등록 경로는 재사용하며 고정 종 자동 주입은 제거했으며, 화재 재료와 무기·탄약의 SO 가스 참조가 실제 배출/노출 채널까지 전달된다.

## 11. A3 환경·생성 중간 결과

O08은 a3-gas-05에서 현재 소스 컴파일, 정식 NUnit77건(실패/스킵0), 실제 무기 운반·전투·장전 예약 복원, 새 데모 JSON 복원과 정상 이동·재저장 복원을 통과했다. 가스0종과 새 가스2종만 등록하는 공개 SO 사례, 확산·공기질·복원 후 추가 배출, 연소 재료별 가스, 무기 가스/탄약 가스 분리와 잘못된 참조 거절을 검사했다. 실제 Demo/Sandbox의 기존 계수는 레거시 작성기가 명시 SO로 옮겼다. 저장 DTO는 바뀌지 않아103을 유지했다. 새 주민 사건이나 가스별 건강 규칙은 추가하지 않았고 기존 무기/훈련 기록 경로를 유지한다. 전체 Release/GC 성능은 이번 검사로 판정하지 않는다.

O17은 각 인물 생산자에 종족을 연결한 뒤 실제 혼합 편성·훈련/호송·취소·복원을 검증 중이다. O18과 나머지 A3, A4, B1~B5는 아직 완료되지 않았다.

## 12. A3 O17~O23 중간 확인

O17은 생산자별 종족·혼합 주둔·징집 취소/재개·실제 호송과 몸/물품 복원을 검증했다. species-02/03의50건과 실패 경계3건의 최종 표적 species-04를 구분해 기록했으며, 마지막 실행 하나에서51건을 돌렸다고 세지 않는다. FirstRaid 선택 정책의 존재 표식으로 JSON 복원 문제를 고쳐104를 적용했다.

O18은 a3-generation-01에서40건과 실제2시드의 빈도 설정·타이틀 동적 행·새 게임·복원/이동을 확인했다. 자원 생성은 임의 종류/규칙 목록과 독립 호수 액체 참조로 조립하며, 저장 지형을 다시 생성하지 않는다.

O19의 목표 수와 O23은 a3-gates-05에서 각각34건/25건, 실제 새 데모와 복원 이동을 통과했다. 목표가 없으면 캠페인 완료 없이 계획을 계속 발급하며 모든 실제 목표가 완료돼야 승리한다. 빈 성문 목록은 성문0개이고, 성문을 사용하는 입구는 정확한 SO를 참조한다. UI는 실제 전체/개방 개수를 읽는다. 기존3요새의 main 성문은 범위를 한정한 Editor 이관으로 원래 좌표를 보존했다. 성문 상태 표현 이관으로 저장 버전105를 적용하며 이전 파일은 삭제하지 않고 진입 단계에서 거절한다.

전체 본대 함락 회귀는 현재 편성에서 전멸하여 미통과였다. 그 과정에서 전원 쓰러진 원정이 Siege에 남는 기존 P0를 확인해 거점 억류/구조와 소유 진영 연결을 먼저 진행한다. 실제 잠입·개문·철수·신체 복원과 제어 전장의 점령은 이 전체 함락 실패와 구분한다. O19 공통 거점·국가·상단/방문 출발지 속성, 나머지 A3/A4/B1~B5는 진행 중이다.

## 13. O19 공통 거점·출발지 결과

WorldSiteSO가 ID·이름·선택적 국가·등록 소유 진영과 공격 대상/상단 출발/방문객 출신지 허용을 소유한다. 국가와 등록 소유 진영을 합치지 않고, 점령 이후 상태는 기존 Campaign에 남긴다. 모든 배치는 placements에 타입 참조로 작성하며 숨긴 settlementPlacements는 실행 중 비어 있어야 한다. 요새는 자신의 전장을 사용하고, 다른 거점도 선택한 요새 템플릿의 전장·주둔·경제 정의를 공유할 수 있다. 컴파일 결과의 ID·이름·소유 진영은 실제 거점에서 가져온다. 가변 상태는 기존 거점 인스턴스가 소유한다.

기존5거점과2지도는 Editor 이관으로 원래 참조·배치 순서·거리와 명시된 설정을 보존했다. 신규 수도/보급 요새와 이웃 정착지 작성기는 새 에셋을 만들 때만 기본 capability를 기록한다. 기존 에셋의 사용자 설정을 다시 덮지 않는다. 상단/방문객 출발 허용은 SO 조립과 실제 여행 진입에서 각각 확인하며 공격 여부로 방문객 출신지를 배제하지 않는다. 상단이 출발지 국가와 같은 진영이어야 한다는 새 제약은 추가하지 않았다.

world-sites-02의 정식 NUnit32건과03의4건을 구분해 확인했다. 공유 템플릿의 거점별 ID/소유, 국가와 점유 진영의 분리, 중립 상단의 실제 여행 부대/신체 생성, 공격 가능한 출신 거점의 실제 고객 출발·접대·귀향과 단계별 JSON 복원, 누락 capability/전장/국가 참조 거절을 포함한다. 실제 새 데모107 JSON 복원·정상 이동84장·재저장 복원도 종료0으로 확인했다. 이전01의22PASS/12FAIL은 선택적 소유 진영의 JSON null→빈문자열 표현과 낡은 지도/시나리오 fixture 참조로 나눠 원본을 보존했다. nullable ID는 저장 어댑터에서 정규화하며 런타임의 진영을 추론하지 않는다.

Hex 체크포인트는4, 월드 저장은107로 올렸고 구버전은 D1에 따라 명시 거절한다. 이 변경은 새 주민 사건을 만들지 않으며 기존 접대·여행·억류/구조의 결과 경로를 재사용한다. 관련 부대·몸·호감도·물품과 중복 방문 방지를 확인했다. 전체 Release/GC는 아직 측정하지 않았다. O20/O21과 나머지 A3, A4, B1~B5는 진행 중이다.

## 14. O21의 성별과 외형 입력 경계

종족의 성별 생성 정책은 신체 정의가 소유한다. 기존 FemaleShare0/1의 단성 표현은 유지하고 무성은 Unknown과 구분한 Asexual 값으로 작성한다. 종족 외형은 실제 생성 가능한 성별의 폼만 요구하며 연령별 폼과 JSON 복원을 함께 확인했다. 무성 인물의 연애 선호는 기존 관계 규칙을 따르고, 현재2부모 임신·피임 명령은 생식 가능한 성별에만 적용한다. species-sex-03의 신규 공개 계약13건, 실제 Demo v108 JSON 복원·이동84프레임·재저장 복원이 통과했다. 이전 실행의 기존 외형·임신19건 통과는 별도 결과다.

이 과정에서 서로 다른 신체 정의가 같은 불변 부위 SO를 공유하지 못하게 하던 전역 소유권 검사를 제거했다. 부상·장기·이식 상태는 인물별이며, 수술·리그·외형은 이미 각 신체 정의를 문맥으로 사용한다. 각 신체 내부의 중복 슬롯·부모 소속·ID 검증은 유지한다. 공유 해부의 부상 독립과 잘못된 부모 참조 거절도 공개 계약으로 확인했다.

남은 외형 작업은 액체·치료 표시 제외·털 젖음을 별도 effects 마스크로 분리하고, 몸의 가림 그룹 SO와 옷의 그룹별 마스크 목록을 연결하는 것이다. 128×128·4염색 규격은 유지하며 stage는 비음수 정렬 값으로 처리한다. 실제8스타일과 직접 작성기는 원본 그림·팔레트·참조를 보존하는 Editor 이관 대상이다. 이 문단 작성 시점에는 구현 및 정적 컴파일 단계이며 Unity 검증 전이다. O20은 식사 외 관습·관찰 활동 일반화로, 성별 작업과 별개다.

### O20/O21 실행 결과 보완

custom-visual-03은 현재 Unity 컴파일, 신규 실제 시설 관습·관찰 계약3건, 실제 Demo v109 JSON 복원·이동83프레임·재저장 복원을 통과했다. 기존 관습29건은02 실행에서 통과했다. 새 검사 입력의 관찰자 도착 위치와 실제 밀폐방 누락은 기대값·게임 규칙을 바꾸지 않고 공개 명령으로 고쳤다.

O21의8스타일 이관과 반복 무변경,8스타일의 실루엣·atlas 재사용, 실제 합성기의 염색 독립 효과·임의 stage·그룹 가림·잘못된 입력 거절을 확인했다. 실제 슬라임의 액체915픽셀과 옷 제외도 통과했다. 128×128·4염색·원본 그림·팔레트는 유지한다. O20의 시설 관습은 실제 실행·JSON을 확인했으며, 실제 고객의 새 시설 관찰에서 퀘스트까지 도달하는 어댑터 경로는 추가 검사 중이다. 전체 A3/A4/B1~B5 및 Release/GC 마감은 남아 있다.

## 15. B1의 액체 소유권과 격자 근사

물리 액체는 `WorldLiquidSO`의 등록 품목·밀도로 정의한다. 채집한 원수 품목과 호수의 물리 액체는 별도 참조이며, 강수·자원지 배출·물놀이 조건도 실제 등록 액체를 지정한다. 각 셀의 종류·물량·오염은 Liquids가 소유하고 펌프·배출·취수는 기대 종류를 검사한 원자적 이송을 사용한다. 지형 채널의 기존 공개 키 `water.depth`는 보존하되 값은 모든 등록 액체의 총수심이다.

셀에는 한 종류만 둔다. 같은 액체의 부분 물량은 기존 압력 흐름으로 이동하고, 서로 다른 액체의 수직 접촉은 더 무거운 쪽의 전체 물량·오염 parcel을 교환한다. 한 셀은 계산 단계당 한 번만 밀도 교환에 참여하며 같은 밀도는 순서를 유지한다. 부분 셀 두 종류의 혼합을 저장하지 않으므로 계면은 격자 해상도로 근사한다. 넓은 부분층에서 보이는 거친 계면을 숨기기 위해 물량이나 표시 높이를 조작하지 않는다.

표시는 종류별 SO 색상을 단일 메시의 색상 LUT로 읽는다. 새 종류마다 메시·드로우콜을 추가하지 않는다. 물놀이 허용 목록과 통과 수영은 별도 판정이며, 허용하지 않은 액체로 바뀌면 진행 중 놀이를 중단한다. 세이브는 등록 밀도와 셀 종류를 검증하며 월드110·액체 체크포인트3 이전 입력은 D1에 따라 거절한다. 이 문단은 구현 계약이며 최종 Unity·Release/GC 완료를 뜻하지 않는다.

## 16. B2의 동시 상단과 방문 상태

2026-12-09 최신 사용자 지시로 원정은 삭제 예정이며 현재 코드를 그대로 동결한다. 동시 원정·원정 UI·원정 저장 확장과 원정 전용 잔여 일반화는 이번 작업에서 제외한다. 기존 수정의 되돌리기나 실제 삭제도 수행하지 않는다. 공유 API를 바꾸는 작업은 동결된 원정 코드의 기존 컴파일 계약을 유지한다.

던전 운영·방어와 고객·상단이 사용하는 기존 Travel은 유지한다. 상단 방문과 거래는 각 방문 ID로 구분하고 실제 여행이 있으면 그 Travel party ID를 연결한다. 지역 지도 없는 명시적 직접 방문에는 자체 방문 ID를 사용하며 가짜 여행 부대를 생성하지 않는다.

CaravanMarket은 공개 파사드이며 공통 현금·전역 주문/방문 번호는 내부 CaravanTradeLedger가 소유한다. 방문별 거래 조건·화물·입구·납품 주문·여행 점유는 내부 CaravanVisit에 둔다. UI의 선택은 표시 대상 ID만 바꾸며 거래·철수 명령에는 그 ID를 전달한다. 같은 정의에서도 여러 방문이 가능하고 수량 상한은 두지 않는다. 단일 방문용 기존 명령은 대상이 모호하면 거절한다. 기존 현장 거래 어댑터의 단일 컨텍스트는 동결된 호출 계약으로 보존한다.

World112는 공통 계정과 visits[]를 저장한다. 물품·식품 lot·예약·주문·Travel 소유권을 방문별로 복원하고 기존 정산이나 완료 기록은 재실행하지 않는다. 종료된 임무와 포획 화물의 잔여 소유권을 구분해 화물만 남은 방문이 정상 방문 선택을 방해하지 않게 한다. 구버전은 D1대로 거절한다. 기존 단일 방문 DTO 접근 property는 JSON에 중복 직렬화하지 않는다.

multi-caravans-02/03/06의 타입별 최신 결과로 6타입30건이 통과했다. 두 실제 Travel 그룹의 접근·동시 주차·개별 귀환·인물 ID 유지, 같은 재고에 대한6+4 예약·부족 거절·부분 운반 취소·JSON·중복 소유권 거절을 확인했다. multi-caravans-06은 실제 UI 명령과 운반 중 JSON, 철괴10개의 인계·공유 잔액70·완료 기록3회를 확인한 통제 지역 방문 사례다. 실제 Demo112의 JSON·연속 이동83장·재저장도 통과했다. 최종 화면의 교역 창 위치를 확인했으며 실제 연속360장을 실측20.01fps로 촬영해20fps·18초 GIF로 인코딩했다. 입력 게임 시간은36초로2배속이다. 이 증거를 대규모 정상 운영이나 Release/GC 결과로 취급하지 않는다. 원정 기능 확장은 수행하지 않았다.

## 17. O24 연구 표본의 일괄 제출

연구 SO의 표본 목록을 등록 품목·수량의 불변 요구 목록으로 컴파일한다. 표본이 없는 연구도 같은 계약으로 표현한다. 연구 저작은 건설 저작 타입에 의존하지 않으며, 연구 모듈은 재고 구현을 참조하지 않는다. 조립부가 기존 공급원·PickupReservation으로 모든 품목을 확보한 뒤 소비한다. 같은 창고의 여러 재료를 각각 예약할 수 있도록 품목별 예약 소유자를 구분한다. 재료 부족이나 기존 운반예약 때문에 확보할 수 없으면 어떤 표본도 소비하지 않는다.

기존 MaterialSubmitted는 전체 표본 목록의 최초 제출 여부를 뜻한다. 취소·재등록·저장 복원에서도 유지하고 복원은 재고를 다시 차감하지 않는다. 정의의 표본 관계는 SO에서 한 번 작성하며 진행·소비 여부는 ResearchLedger에만 둔다. 저장 표현이 바뀌지 않아 월드110을 유지한다. 기존 단일 표본 생성자는 명시적인 단일 입력 adapter로 남긴다.

두 재료·여러 공급원·부족 후 재시도·공사의 실제 운반예약과 경쟁·취소/JSON 후 중복 소비 방지·잘못된 SO와 빈 목록을 새 공개 계약6건으로 확인했다. 기존 연구·전력·재배를 포함한6타입55건은 research-materials-01~03의 각 최신 타입 실행에서 통과했다. 옛 검사의 격자 높이·작업자 X범위·실내 조명 입력은 실제 시설/이동/조명 공개 계약에 맞췄고 게임 규칙·기대 작업량·시간 한도는 유지했다.

research-materials-06에서는 실제 연구 Inspector에 두 재료와 수량이 보이고, 정상 클릭 경로의 제출 버튼으로 두 재료가 소비된 뒤 JSON 복원에서도 제출 상태가 유지되는 것을 확인했다. 실제 Demo110의 저장·복원·연속 이동·재저장도 통과했다. 입력 검증은 검증 프로세스 안의 가상 마우스를 사용했으며 원래 InputSettings 객체와 플래그를 복구하고 장치를 제거했다. Release/GC 마감은 아직 남아 있다.

## 18. O24 소화 자재 선택과 업무 중단

FireResponseWorkSO의 허용 품목 목록은 등록된 WorldItemSO 참조로 작성한다. FirefightingWork는 실제 재고·운반 여유·경로 비용으로 한 품목을 고르고, 같은 비용이면 작성 순서를 따른다. Trip.Item은 출고 예약·수거·가방 조회·분사 소비·저장 복원까지 고정된다. 물 외의 자재를 추가할 때에는 SO 목록만 바꾸며 실제 소화량은 기존 FireResponse가 결정한다. 품목별 소화 계수나 반응 차이는 이번 변경의 범위가 아니다.

SavedFireDuty에는 선택한 item을 저장하며 누락·불허 품목을 거절한다. 월드 저장 버전은111이다. 기존 공유 소화 SO는 원래 물 참조·운반량·분사 간격을 보존하는 Editor 이관으로 목록화하고, 재실행은 변경 없이 끝난다.

fire-items-02에서 신규 공개 계약6건, 기존 FireWorld4건·FireExposure5건·Research7건은 통과했다. 대체 자재를 든 중간 JSON, 소화 후 수량·기록1회, 수거 전후 취소·재시도와 잘못된 저장의 원본 불변을 확인했다. 업무0 금지는 ResidentSystem의 기존 EndActivity/Stop 경로로 현재 station 선점을 즉시 해제한다. 재개 가능한 작업과 빈 가방만 보던 재평가 경로에서 소화 작업이 빠지는 결함을 이 명령 경계에서 수정했다. 가방 실물은 남고 취소한 일의 완료 기록은 발행하지 않는다.

고객 수면·시설 화재 검사의 입력도 현재 시설 크기·맵 밖 입장·원본 SO 참조 계약에 맞춰 정리했다. fire-items-02/04의 각 최신 타입 결과에서6타입39건이 통과했다. 한 실행에서39건을 모두 다시 돌린 수치는 아니다. fire-items-04에서는 실제 Demo111의 JSON·연속 이동·재저장과, 통제 화재 상황에서 물12→8·운반 중 JSON 복원·완료 기록1회를 확인했다. 운반 화면279장을 실측20.00fps로 촬영했다. 원정 코드는 사용자 최신 지시에 따라 동결하며 전체 A3/A4/B2~B5와 Release/GC는 미완료다.

## 19. A4 QA·표시·bootstrap 경계

Presentation에서 QA Player 시나리오·촬영·프레임/GC 보고32파일을 Verification.Player로 옮겼다. Editor 전용 시각 검사3파일은 Verification.Editor로 옮기고 기존 namespace와 스크립트 GUID를 보존했다. 원정 전용 GridSiegeBenchmark와 원정 구현·전용 UI는 사용자 지시에 따라 기존 위치와 구현으로 동결한다.

표시 코드는 Presentation 소유의 선택적 GridFrameTelemetry만 참조한다. 시나리오·OS 추적·보고서 작성은 QA가 소유한다. 계측 카운터는 private이며 readonly Span으로 읽는다. 일반 Player에는 계측 코드와 Verification.Player를 컴파일하지 않는다. 검증에서 필요한 내부 표시 접근은 두 검증 어셈블리에만 열었다.

초기 장비 지급·개별 물품 생성은 QA의 공개 bootstrap 확장 메서드가 기존 소유자의 실제 내부 명령에 연결한다. GridWorld의 검증 전용 public 메서드는 제거했다. 기존 원정 호출의 소스와 동작은 바꾸지 않고 호출 형태를 유지한다. 공개 계약 테스트에는 friend를 부여하지 않았다. 신규2검사에서 불허/중복 지급·실물 소유자·잘못된 창고 거절·개별 ID와 JSON 보존을 확인했다. 옛 테스트 helper의 첫 저장소가 목재 전용 발전기를 고르던 입력은 신규 검사에서 범용 warehouse를 명시했고, 기존 helper 기본 경로는 유지했다.

a4-03에서 현재 Editor 소스 컴파일·실제 로드 어셈블리 참조 방향·public 노출을 확인했다. Unity PlayerBuildInterface로 Windows64 일반 Release와 QA 정의의 Player 스크립트를 각각 컴파일하여 QA 어셈블리의 제외/포함을 확인했다. 실행 파일 빌드나 Player 성능 측정과는 구분한다. 실제 Demo111의 JSON·연속 이동82장·재저장도 통과했다. 어셈블리 이동은 새 주민 활동을 만들지 않으며 기존 사건 생산자를 재사용한다. E01의 에셋 가져오기 중복 정리와 나머지 A3/B2~B5·실제 Release/GC는 남아 있다.

## 20. E01 가져오기 공통화와 전용 작성기 분류

같은 PNG 가져오기·슬라이스 ID 처리만 NativePixelAtlasImporter로 모았다. Import의 전체 교체와 기존 조각을 보존하는 병합을 구분하고, Ground crop은 ReadSlices/UpsertSlices로 기존 importer 설정을 유지한다. 실제 콘텐츠 이름·manifest 순서·Y반전·alpha 경계와2px crop·프로필 연결·운반량별 그림 선택은 각 작성기 소유로 남겼다. 소품/운반품 작성기를 추가할 때 공통에 품목 ID 분기를 넣지 않는다.

atlas-importers-01과 legacy-authoring-01에서 실제 TextureImporter/provider의 기존 GUID/fileID·extra slice·pivot/border·PPU/wrap/max 유지, 명시 전체 교체, 범위/중복/NaN 거절을 확인했다. 실제 두 atlas의 작성기를 반복 적용해도 기존 모든 sprite 관계/영역과 원본 PNG bytes가 유지됐다. 소품 crop은 importer.spritesheet 대신 공통 provider 조회를 사용한다.

현재 고정 Demo/Sandbox/원본 콘텐츠 작성기와 전용 보조65파일을 Editor/Legacy로 구분했다. 이 수치는 원보고의 MenuItem55개와 다른 현재 파일 이동 범위다. 선택 SO 편집기·manifest 기반 importer·공통 atlas importer는 루트에 남겼다. 전용 도구의 고정 표는 그 명령의 입력 범위로 취급하며 게임의 공통 규칙으로 올리지 않는다. namespace/메뉴/스크립트 GUID와 같은 World.Editor 어셈블리를 유지했고 legacy-authoring-01에서 실제 경로와 메뉴·데모 저장/이동을 검증했다. 원정 관련 Campaign/CapitalSupply/FirstRaid/Travel 및 혼합 DemoScene 작성기는 최신 사용자 지시로 동결했다. A4/E01은 이 원정 제외 범위에서 마감하며 전체 A3/B2~B5와 실제 Release/GC는 남아 있다.

## 21. O24 입출력 포트 실행

기존 `FacilityInventorySO`의 `beltIn`/`beltOut`는 네 방향 비트 마스크이며 여러 면을 작성할 수 있다. 문제는 데이터 부재가 아니라 이젝터가 입력2·출력0만 읽는 실행 경로였다. 별도 단일 방향 필드를 추가하지 않고 기존 마스크와 회전·포트 위치 계약을 그대로 실행한다.

`FacilityTransportStrategy.Ejection`은 `MaterialTransport.OfferEjection`에 출고 품목을 전달한다. 운송기는 연결된 허용 입력의 주기 시작 가용 재고를 읽고, 이젝터와 제작기의 연결된 허용 출력 전체를 기존 수신자 중재에 등록한다. 하류의 기존 짐을 먼저 옮긴 뒤 새 짐을 받으며 새로 들어온 짐이 같은 주기에 다음 칸까지 가는 것을 막는다. 성공한 발신자는 해당 주기에 다시 출고하지 않고, 실제 성공한 입출력면 다음부터 후보를 고른다. 단일 창고→이젝터→벨트와 여러 창고→다중 포트 이젝터→여러 벨트, 가공기 자체 산출물→옆면 벨트를 같은 계약으로 표현한다.

물품은 기존 재고 이송으로만 이동하고 픽업 예약·벨트 입고 제한·목적지 비축 수요를 그대로 검사한다. 후보 목록과 선택 순서는 파생 계산 상태이므로 저장하지 않는다. 기존 마스크가 저장된 실제 콘텐츠를 그대로 사용하며 SO 필드·에셋·공개 API·DTO·World111 저장 버전 변경이 없다. 운송 과정은 새 주민 활동 완료 사건을 만들지 않는다. 제작·운반의 기존 완료 기록 생산자를 유지한다.

dispatch-ports-01에서 기존 물류4건·배관 분류1건을 통과했고, dispatch-ports-02에서 신규 공개 계약9건을 모두 통과했다. 신규 검사는 네 방향 회전, 막힌 출력 우회, 여러 입력·출력의 공정한 사용, 공유 수신자의 처리 순서 독립, 실제 가공기의 생산 후 옆면 출고, 운반 중 JSON 복원의 물량 보존을 다룬다. 기존 픽업 예약과 합류 벨트·필터 변경·주기당 한 칸 이동도 확인했다. 처음 JSON 검사에서 실패한 누적 계측값 단언은 기존 비저장 계약에 맞춰 복원 후 증가분 검사로 고쳤고 물품·시간·게임 규칙은 바꾸지 않았다.

dispatch-ports-02의 현재 소스 컴파일·실제 Demo111 JSON·연속 이동82장·재저장을 통과했다. 새 컬렉션은 운송기 인스턴스에서 재사용하고 방향 수4 이내로만 재시도한다. Release 프레임 시간과 GC는 전체 실행 변경 묶음의 별도 마감에 남아 있으며 성능 개선 수치로 보고하지 않는다. 다중 유체 레시피·첩보 조합과 B3 무기 운용은 이 배치와 구분해 남긴다.

## 22. O29 기존 무기 특성의 수치 작성

기존 특성 실행에서 고정했던 점사 탄수·추가 탄 피해, 전력 소모와 가동/고갈 배율, 장갑 마모·제압, 산탄 거리와 탄약의 산개/구조물 배율을 불변 정의로 옮겼다. `WeaponTraitTuning`은 특성 수치를, `WeaponRangeScaling`은 거리별 배율을 소유한다. 거리 입력은 복사하며 빠진 거리는 중립 배율1이다. 매 공격은 컴파일된 조회만 읽으며 별도 목록을 만들지 않는다. 점사는 실제 잔탄까지만 소모한다. 부분 전력이 남으면 해당 공격에 가동 배율을 쓰는 기존 규칙을 유지한다. 배율0은 실제 피해·관통0으로 적용한다.

`WeaponSpecSO`와 `AmmunitionSpecSO`는 값을 직접 작성한다. `LegacyWeaponParameterAuthoring`으로 실제 무기31개·탄약23개의 이전 수치를 명시 직렬화했고, 전체 선검사·사용자 미저장 수정 거절·관계/값 보존·재적용 무변경을 확인했다. 기존 직접 C# 생성자의 기본값은 동결된 소비자와 기존 호출을 위한 수치 호환 계약으로 보존한다. 특성/탄약의 기존 flags는 활성화 계약으로 남아 있다. 이 배치는 새 상태 효과 등록이나 B3 다중 무기 구현의 완료를 뜻하지 않는다.

weapon-parameters-01에서4타입72건, 추가0배율 수정 뒤02에서 해당 WeaponUse 타입20건을 통과했다. 타입별 최신 결과는 총74건이며 한 실행74건이 아니다. 2발·5발 점사, 가동/고갈 전력 소모·피해/관통, 거리별 산탄·탄약·구조물·마모·제압, 미활성 특성, 재장전 중 JSON·단일 완료·탄약 보존과 잘못된 수치 거절을 확인했다. 복제 SO의 별도 값도 실제 Compile 경로에서 적용됐다. 실제 Demo112의 JSON·연속 이동82장·재저장이 통과했고 DTO/저장 버전은 바뀌지 않았다. 원정 구현·전용 UI·전용 원정 검사는 추가 변경하지 않았다. 실제 Release/GC는 남아 있다.

```mermaid
flowchart LR
  SO[무기·탄약 SO] --> D[Combat 불변 정의·수치]
  D --> A[Equipment WeaponArsenal]
  A --> R[기존 탄약 예약·실물 소비]
  A --> C[기존 신체 피해·가스·전투 결과]
  A --> S[기존 탄창·전력·진행 저장]
```

## 23. B5 중문과 별도 서비스 연결

`CellBoundary.ConnectsServices`와 경계 건설 SO의 같은 속성으로 중문을 작성한다. 종류 enum을 추가하지 않고 기존 문 원화·개폐·권한을 사용한다. 건설은 선택한 불변 정의 ID를 검증한 뒤 기존 현장의 자재 운반·노동·취소 경로로 진행한다. 현재 Demo/Sandbox에는 원래 문의 단계·자재·기술 참조를 공유하는 중문을 명시 등록했고 건설 UI에서 종류를 선택한다.

`RoomMap.AreServiceConnected`는 중문으로 이어진 방의 연결만 조회한다. 물리 방 ID와 열·가스·빛 경계를 합치지 않는다. 반복 조회는 재사용 DSU 배열로 처리하고 서비스 속성 revision 또는 실제 방 분류가 바뀔 때만 재구성한다. 문 개폐·권한 변경만으로 전체 연결을 다시 계산하지 않는다. 주방과 식탁의 선택·진행·직원 배정 유지 판정에 이 조회를 사용하며, 손님과 자기 좌석의 관계는 원래 물리 방 판정을 유지한다.

배정된 조리사의 배달·귀환 경로는 기존 Workforce의 실제 이동 정책을 읽는다. 손님이 통과하지 않는 직원 전용 중문을 손님 정책으로 거절하지 않는다. 조리사에게도 금지된 문이면 주문이 거절되고 재고는 유지된다. 미배정 주방은 기존 직원 스케줄러가 배정·접근할 때 실제 경로를 검사한다. 독립 C# 조립의 기존 공용 이동 정책 경로는 선택적 조회 인자를 생략한 명시 호환 계약으로 유지한다.

World113은 완공 문의 메타데이터와 공사 Before/After에 서비스 속성을 보존하고 파생 연결 그래프는 저장하지 않는다. 정의와 공사의 속성 불일치, 벽을 가리키는 문 메타데이터와 구버전은 거절한다. 개폐와 권한 변경에서도 서비스 속성을 보존한다. 기존 식당 검사의 높이1·출입구 없는 외벽·불완전한 분할벽 입력은 현재 시설/몸 높이와 외부 입장 계약에 맞춰 해당 helper에서만 수정했다. 외부 닫힌 문은 현재 입장 불가 계약이므로 두 번째 손님의 식사 검사 전에 명시적으로 재개방했다. B4의 외부 개문/돌파 기능은 아직 남아 있다.

service-doors-01/03/04의 타입별 최신4타입20건이 통과했다. 공간 연결7건, 기존 경계 건설3건, 식당7건, 실제 중문 건설·취소/JSON·서빙3건이다. 앞선 진행 중 안내의 공간8건은 실제 실행 결과7건으로 정정한다. 별도 방 유지·전이 연결·해제·개폐·권한·반복 조회 할당0·열/가스/빛 동등성, 실제 주민 시공·자재 보존·잘못된 복원 거절을 확인했다. 실제 조리·직원 전용 문 통과·서빙 중 JSON·매출7/판매1회도 통과했다. 실제 Demo113의 JSON·연속 이동83장·재저장과 메뉴 화면을 확인했다.

최종 연속 촬영은 원화가 있는 실제3×2 공용 식탁을 사용한 통제 식당이다. 욕구를 고정하고 실내 조명 입력2개를 제공한 조건이며 장기 생존 운영을 증명하지 않는다. service-doors-04의255장·실측20.02fps를20fps·12.75초 GIF로 인코딩하고 시작/중간/끝을 확인했다. 실제 Release/GC, B3/B4와 남은 A3는 미완료다. 원정 구현·전용 UI·전용 작성기는 동결 상태를 유지한다.

```mermaid
flowchart LR
  SO[경계 건설 SO] --> B[원래 건설 현장·자재·노동]
  B --> G[Grid 경계·서비스 속성]
  G --> R[물리 방·열·가스·빛]
  G --> C[별도 서비스 연결 조회]
  C --> S[주방·홀 주문과 서빙]
  W[원래 주민 이동 정책] --> S
```

## 24. O26 붕괴 후속 정의의 명시 연결

후속을 Kind로 저장해 같은 종류의 첫 정의를 고르던 규칙을 없앴다. `ResidentBreakdownSO.followupDefinition`은 같은 원인 목록에 등록된 SO를 직접 참조하고, 런타임은 안정 ID로 정확한 정의를 선택한다. 실제 후속 실행을 가진 ReliefPanic의 선택적 연결만 다루며 후속이 비어 있으면 정상 종료한다. 등록되지 않은 참조와 남은 legacy enum은 원본 ID가 포함된 오류로 거절한다. 종류별 실행기 전체를 재작성하는 작업은 포함하지 않는다.

Editor 이관은 전체 입력을 먼저 검사해 Sandbox의 기존 후속1개를 같은 대상으로 연결했다. 두 번째 적용부터 변경0이다. 기존 작성기도 명시 참조를 작성한다. 진행 중 에피소드는 기존 definition ID로 저장하므로 World113/DTO는 바뀌지 않는다. SO 정의를 실행 중 변경하거나 후속 상태를 별도로 중복 저장하지 않는다.

breakdown-followups-05의 신규5건과 기존 에피소드33건이 통과했다. 같은 Kind의 두 번째 정의로 실제 이동, 사고 직후와 후속 이동 중 JSON, 오염8·음식 수량·사고/후속 기록 각1회, 잘못된 참조와 저장 ID 거절을 확인했다. 오래된 검사 맵의 가구 높이·지지 바닥·세면대와 수역 겹침을 실제 현재 SO 크기에 맞춰 수정했다. 높이 변경 뒤 남았던 우회로 조건도 본래 오염회피 사례에만 적용했다. 게임 규칙이나 시간 기준을 완화하지 않았다. 실제 Demo113 JSON/연속 이동81장/재저장도 통과했다.

별도 breakdown-followups-01에서는 B5의 미배정 주방 주문을 주민이 자동 선점해 직원 전용 중문으로 배달하고, JSON 후 판매1회·매출7·조리/판매 기록 각1회가 유지되는 추가 검사도 통과했다. B5의 최신 공개 검사는 기존20건에 자동 조리1건을 더한21건이다. 이번 묶음의 타입별 최신은 신규 후속5+기존 에피소드33+중문 세계4의42건이다. 실제 Release/GC와 나머지 목표는 미완료이며 원정 코드는 계속 동결한다.

```mermaid
flowchart LR
  SO[후속 SO 참조] --> C[같은 원인 등록 검증]
  C --> E[기존 에피소드 실행]
  E --> P[기존 오염·이동·서비스 명령]
  E --> D[기존 정의 ID 저장]
  E --> J[실제 사고·후속 시작 기록]
```

## 25. O27 업무 등록·정책·업무표의 같은 목록 사용

ResidentSystem은 기존 기본 업무와 실제 station 공급자의 Duties에서 시뮬레이션별 불변 ResidentWorkCatalog를 만든다. StationDutyOptions의 표시명·기본 순위가 추가 업무 ID의 메타데이터이며, 기존3인자 생성자와 기본10업무의 표시명·순위는 호환 계약으로 유지한다. 새 ID의 표시명 누락·중복과 현장 업무 ID 충돌은 조립 시 거절한다. 임의의 전역 등록 목록은 만들지 않는다.

주민 정책은 같은 ID 인덱스를 사용하고 기본 정책을 공유하며, 설정 변경 때 해당 주민의 불변 순위 배열만 복사한다. 기존 세 종류의 현장 실행과 station 실행의 역할은 유지한다. 저장은 기존 kind/priority 항목이며 현재 목록에 없는 저장 ID는 거절한다. World113과 DTO는 유지된다.

GridWorkBoard는 WorkDefinitions에서 헤더·행·일괄 적용 목록을 만든다. dropdown은 실제 ID를 선택 값으로 쓰고 표시명으로 렌더하므로 같은 표시명의 업무도 혼동하지 않는다. 월드 교체 시 새 주민 목록과 열을 적용한 뒤 가상화 행을 다시 만든다. UI가 기본 순위나 허용 목록을 별도로 소유하지 않는다.

registered-work-01에서 현재 Unity 컴파일과 공개8건이 통과했다. 신규4건은 기존 실행기를 통한 사용자 ID 업무 선점·금지 즉시 해제·재허용, 정의 목록 불변·월드 간 격리, JSON 순위 보존·잘못된 ID 거절을 검사한다. 실행기 계약은 통제 작업/이동 포트를 사용한 모듈 검사이며 새 게임 콘텐츠의 완성 증거로 확대하지 않는다. 기존 실제 중문4건은 자동 조리·배달·운반 중 JSON·단일 매출을 다시 확인했다. 실제 Demo113 JSON/연속 이동83장/재저장과 업무표 헤더·dropdown·버튼 클릭·JSON 월드 교체 뒤 행과 순위 유지, QHD PNG를 확인했다. 실제 Release/GC와 남은 B3/B4/A3는 미완료이며 원정은 동결한다.

```mermaid
flowchart LR
  P[공급자 Duties·표시명·기본 순위] --> C[시뮬레이션별 불변 업무 목록]
  B[기존 기본 업무] --> C
  C --> W[주민별 우선순위 정책]
  C --> UI[업무표 조회·명령]
  W --> E[기존 현장·station 실행]
  W --> D[기존 kind·priority 저장]
```


## 26. B3 다중 무기와 실제 사거리 전환

휴대 무기의 개수는 기존 개인 가방의 무게 한도로 결정한다. Inventory가 실물 ID·위치·예약·상태를, EquipmentLoadout이 현재 선택과 최소 유지 시간을, 기존 EquipmentWorkOrder가 교체 대상·진척·부위 예약을 맡는다. 탄창·탄약 선택·전력·남은 공격 대기시간은 기존 실물별 WeaponArsenal 상태에 둔다. 교체가 끝나기 전에는 이전 무기를 유지하며, 끝난 뒤 예비 무기는 같은 가방에 보관한다. 일반 장비 작업과 반납 작업이 전투 교체를 중복 진행하지 않는다.

후보는 실제 사용 가능한 신체 부위와 소지품, 미예약 탄약을 확인한다. 선택 점수는 기존 사거리 판정과 같은 명중 배율×피해 배율이다. 현재 무기가 유효하면 SO의 최소 유지 시간과 상대 우위 문턱을 적용하고, 탄약이나 부위가 사용할 수 없으면 유효한 대안을 찾는다. 교전 계획 조회는 후보 사거리를 알려주며, 현재 착용 표시와 교체 명령은 따로 유지한다. UI는 기존 장비 작업 조회로 교체 진척을 읽는다.

`WeaponSpecSO`의 최소 유지 시간과 교체 우위, 기존 장비의 WearSeconds로 조립한다. 실제 무기31개의 handling 입력을 명시 직렬화했고, 재적용 무변경과 복제 SO의 다른 입력을 확인했다. World114는 선택한 실물 ID·유지 시간·교체 작업·최초 공격 준비 여부를 보존한다. 보관하거나 시야를 잃어도 남은 공격 대기시간을 새 전체 간격으로 덮어쓰지 않는다. 잘못된 선택·부위·예약과 구버전은 기존 복원 실패 경계에서 거절한다.

multi-weapons-01~05의 타입별 최신 결과는 8타입87건 모두 PASS다. 한 번에87건을 실행한 결과는 아니며 `multi-weapons-05/multi-weapon-contract-summary.csv`가 각 타입의 원본 실행을 가리킨다. 이전 fixture에서 발견한 ration-only 던전석의 잘못된 창고 선택, 현재 가구의 점유 겹침, 최상위 JSON 배열 입력, 도착 전 공격 지시, 같은 높이의 잘못된 계단 링크는 테스트 입력으로 구분해 수정했다. 게임의 허용량·피해·물품 보존·실제 도착 기준은 완화하지 않았다.

현재 Unity 소스 컴파일과 실제 Demo114 JSON·연속 이동82장·재저장, 실제 본거지의 장검→석궁→장검 전환을 확인했다. 탄약32개를 바닥에서 직접 운반한 뒤 징집하며, 교체 도중 JSON 뒤 진척과 두 실물의 예약을 이어간다. 실제 석궁 발사 뒤 근접 이동·재전환·장검 공격을 수행하고, 예비 석궁의 탄창4발·전력과 교체 기록 각1회가 보존된다. 이 장면은 욕구를 고정하고 조명 입력3개를 준 통제 전투이며 장기 운영 성능의 증거는 아니다.

최종 GIF는 실제 연속110장·실측20.03fps를 20fps로 인코딩했다. 동일 화면 병합 후102프레임이며 처음350ms/마지막650ms 정지 표시를 포함해6.4초다. 카메라는 실제 인물을 따라 구도만 바꾼다. 원정 구현·전용 UI·전용 작성기는 계속 동결한다. B3의 최종 실행 비용은 남은 runtime 묶음의 Release QHD3·4배속과 별도 GC 검사에서 판정하며, 현재 성능 개선 수치를 주장하지 않는다.

```mermaid
flowchart LR
  T[전술·공통 전장] -->|사거리 후보 조회·실제 교전| E[Equipment]
  E -->|실물·무게·물품 예약| I[Inventory]
  E --> L[Loadout: 현재 무기·유지 시간]
  E --> W[EquipmentWorkOrder: 교체 진척·부위]
  E --> A[WeaponArsenal: 탄창·전력·대기시간]
  U[장비 UI] -->|조회| E
```

## 27. O32 경계 프로필과 개구부 권위

경계 건설 정의가 안정 ID와 `BoundaryProfile`을 소유하고, 경계 인스턴스는 같은 불변 프로필과 현재 개폐·출입 권한을 보존한다. 개폐 상태별 방 분리·열·기체·액체·빛 투과와 문 높이를 SO에서 조립한다. 이동과 관찰은 같은 높이를 사용한다. 중문은 물리 방 분리와 서비스 연결을 별도로 유지한다.

실제 경계 정의 10개와 공용 물성 SO 4개를 이관했고 재적용 변경은 0개였다. `boundary-profiles-01`과 `03`의 관련 6타입 최신 결과는 65건 PASS다. `03`은 빈 무기 선택 저장을 포함한 11건과 실제 Demo115 JSON 복원·82 이동 캡처·재저장을 통과했다. 계단 폭과 가변 문 높이의 완성 아트 검증은 별도 남은 범위다.

## 28. B4 경계 손상·수리·재건·실제 돌파

`BoundaryIntegrity`는 손상과 변경된 자동 복구 설정만 희소 원장에 둔다. 파괴 전 문·벽 정의, 출입 권한과 서비스 연결 의도도 이 소유자가 보존한다. 수리·재건은 기존 `ConstructionSite`, 자재 예약·운반·노동·취소를 재사용한다. 정상 공간 변경이 거절되면 HP와 경계를 부분 변경하지 않는다. 수리 완료 기록에는 실제 표시명을 사용한다.

`boundary-maintenance-02`에서 관련 신규 9건과 실제 Demo116 JSON 복원·82 이동 캡처·재저장을 통과했다. `03`은 개구부·적 AI·기존 건설·중문·탐험을 포함한 62건을 통과했고, 실제 Demo 복원 후 83 이동 캡처와 재저장도 통과했다. 경계 HP 이관은 정의 10개, 침입자 돌파 이관은 실제 정의 2개와 공용 SO 1개였으며 재적용은 모두 0개였다.

적은 모든 접근면에서 정상 통로를 먼저 찾고, 없으면 문 경로, 마지막으로 벽 경로를 찾는다. 비용은 같은 단계 안에서 비교한다. 계획은 읽기 전용이며 실제 이동 가능한 첫 장애물 앞 경로만 실행한다. 실제 피해는 제한 포트를 통해 Construction이 적용한다. 문을 부수면 일반 Open 개구부가 원래 높이를 유지하며, 문 개폐나 권한·서비스는 남기지 않는다. 재건하면 원래 정의와 권한·서비스를 돌려준다. 명시 재건 후 자동 복구 Off 설정도 유지한다.

실제 문 경로 선택→공격→파괴→통과→던전석 피해 장면은 378프레임, 실측 20.03fps로 촬영했다. `boundary-maintenance-03/boundary-breach.gif`는 명목 20fps, 19.8초다. 이 장면은 통제 검증이며 전체 데모 장기 운영 증거와 구분한다.

후속 `04`에서 현재 소스 컴파일과 관련 9타입 78건, 실제 Demo116 JSON 복원·82 이동 캡처·재저장을 통과했다. 외곽 벽 앞 실제 공격·진입, 권한 있는 침입자의 실제 개문, 이동 중 몸에 걸친 벽/문 닫기 거절과 이후 재시도, 신규 방문 차단 중 기존 거래·귀향 유지, 파괴 의도가 빠진 저장 거절을 포함한다. `04`의 프로세스 종료 1은 QA가 선택 조회만 호출해 실제 클릭 사건을 보내지 않은 UI 검사 실패다. 게임 상태·시간·기준은 변경하지 않고 QA 입력을 실제 Input System 클릭으로 수정했다.

`05`는 런타임 소스를 유지한 UI·화면 재검증이며 NUnit은 다시 실행하지 않았다. 현재 Unity 컴파일·실제 Demo116 JSON 복원·83 이동 캡처·재저장, 실제 클릭을 통한 파괴 문 재선택·내구 표시·자동 복구 토글·재건 명령과 취소를 통과했다. 실제 데모를 복제해 외곽을 막으면 우측 경고와 신규 방문 차단이 발생하고, 저장 복원 후에도 유지되며 원래 통로를 열면 해제되는 것을 확인했다. `broken-door-controls.png`, `dungeon-access-blocked.png`, `dungeon-access-reopened.png`를 직접 확인했다. 저장 버전은 116이다. 최종 QHD Release·별도 GC는 아직 실행하지 않았다.

## 29. 추가 대조에서 제외한 일괄 재작성

- O25의 식사 그림 4개는 Full/Half/Low/Empty 단계다. 실제 모든 좌석을 순회한다. 첫 운반 품목 3개 표시도 실물 개수·무게 제한이 아니다. 용량 입력과 일반 변이 문구만 실제 수정 대상으로 남겼다.
- O29의 함정 효과는 강도·기간·비용과 효과 목록을 이미 SO로 조합한다. 현재 지원하는 효과를 다른 값으로 작성하는 데 공용 코드 수정이 필요하다는 근거가 없다.
- O31의 놀이 enum은 실행 절차의 역할이며 게임 목록·나이·보상·욕구는 정의에 있다. GroundRest는 간이 돌봄 분기보다 먼저 처리한다. 기존 준비 기여와 침공 목표도 대상·기여·품목을 데이터로 작성할 수 있어 새 행동 요구 없이 계층을 다시 만들지 않는다.
- O32의 숙련 곡선은 현재 공통 규칙이다. 저널의 이름 붙은 기본 이벤트 15개와 실제 등록 사전은 구분한다. 등록 수의 상한은 확인되지 않았다.
- 현재 던전석의 실제 고유 동작은 침공 목표·내구도다. 고유 생산·버프 소비자는 확인되지 않아 가짜 활성 상태를 추가하지 않는다. 단절 대응은 실제 신규 방문 유입에 연결한다. 던전석이 여러 개면 하나 이상 연결될 때 영업을 유지하고, 없는 월드에서는 이 조건을 적용하지 않는 규칙을 명시했다. 진행 중 방문·판매·귀향과 기존 재고는 유지한다.


## 30. O23·O31·O32 설정 조립 검증

상호작용은 종류와 별개인 안정 키로 식별한다. 한 시설의 여러 진열면은 각 서비스 주소와 판매 정의를 가지며, 같은 품목의 현물·비축 목표는 물리 시설 재고를 공유한다. 식당 여부는 명시한 FacilityDiningSO가 결정한다. 실제 Inspector에서 진열면을 바꾸고 비축 목표 명령을 적용한 화면도 확인했다.

WeatherEventSO는 표시명·기온·빛·외기 기체·안개·풍속을 정의하고 WeatherProfileSO의 따뜻한/추운 날 선택에 연결한다. Clear인 사건도 안개나 기체를 낼 수 있으며 물리 강수량은 별도로 계산한다. StairwaySO는 폭·비용·방향을 정의하고 같은 OpeningWidth를 이동 구멍·표시·몸 가림·저장에 쓴다. 기본 기후 입력도 GridDefinitionSO에서 Factory로 전달한다. 기존 저장의 방 온도를 새 기본값으로 덮어쓰지 않는다.

`definition-assembly-03/04/06`의 최신 관련 결과는 37건 PASS다. `07`은 표시 수정만 검증했으며 NUnit을 다시 실행하지 않았다. 실제 Demo117 JSON 복원·83 이동 캡처·재저장과 실제 설정 UI를 확인했다. 가변 높이 문과 특수 안개의 추가 화면 확인 및 전체 Release/GC 마감은 별도 남아 있다.

O31의 입자 풀 7개는 흙·바닥·눈·물보라·김·불티·연기의 서로 다른 표시 실행 역할이다. 색·수량·크기·속도·수명은 WorldParticleStyleSO에 있고 날씨 콘텐츠 수를 제한하지 않는다. 기존 역할의 값을 바꾸는 데 공용 실행 코드를 고칠 필요가 없으므로 입자 인덱스만을 근거로 전면 등록형 재작성을 추가하지 않는다.

## 31. O24 작업형 정보 구매

Purchase는 작업 시간과 가격을 함께 가진다. Office는 실제 보고서 수신 가능성을 확인한 뒤 정보원의 TryComplete 한 명령으로 거래 정산 또는 기존 포로 탐문을 확정하고 보고서를 수령한다. 상단 제안과 세션은 정의 ID 대신 실제 방문 ID를 사용한다. 정의 ID 별칭은 체류 중 방문이 유일할 때만 해석한다.

주민 이동에는 선택한 방문의 실제 입구를 읽는 IInformationContactLocation을 연결했다. 아직 배정되지 않은 세션도 위치를 조회할 수 있고 실제 도착 보고 전에는 진행하지 않는다. 틱 중 결제 실행 권한은 Office 완료 단계에만 연결하며, 일반 교역 명령의 편집 차단과 방문·습격·잔액 검사는 유지한다. 별도 paid 플래그나 방문 원장은 만들지 않는다.

`paid-information-01`에서 현재 Unity 컴파일과 4타입 23건을 통과했다. 같은 상단 정의의 두 방문 중 선택한 입구로 실제 주민이 이동·작업했고, 중간 JSON 복원 후 한 번만 40을 지불해 70에서 30이 됐다. 취소·철수·잔액 부족에서는 대금·보고서·완료 기록을 만들지 않았다. 완료 기록은 실제 작업자에게 한 번 남았고 복원 후에도 중복되지 않았다. 실제 Demo117 JSON·84 이동 캡처·재저장도 통과했다.

## 32. O24 다중 액체 제작과 탱크

FacilityReservoirSO는 같은 시설에 포함한 안정 키·용량·입고 조건·배관 면을 정의한다. Runtime의 FacilityReservoirs가 독립된 FluidStock과 면 연결을 소유한다. 기존 단일 탱크는 main으로 유지한다. RecipeSO의 액체 항목은 같은 시설의 탱크 SO와 등록 품목을 참조하며, 누락된 SO나 겹친 포트 소유를 컴파일에서 거절한다. 액체만 생산할 때는 대표 산출물을 명시해 주문·보충 수량을 정한다.

StockExchange의 기존 티켓에 고체·식품, 탱크별 액체 입력과 순증가 출력 공간을 함께 예약한다. 소비와 모든 출력은 기존 재고 완료 알림 전에 확정한다. 취소·식재료 부패는 같은 티켓에서 전부 해제한다. 액체 산출물이 있으면 소비한 오염 질량을 산출량에 비례해 넘긴다. 외부 유입의 산지·품질 제한과 이미 제조한 현물의 복원은 구분한다. 저장118은 탱크 키와 실제 lot를 보존하고 진행 중 배치는 기존 ProductionOrder가 재예약한다.

`fluid-recipes-01`은 현재 컴파일과 42건 중 27건을 통과했다. 실패한 15건은 신규 fixture의 건설 자재 누락과 현행 시설 크기에 맞지 않는 옛 배치였다. 정의·배관·전력 배치 입력을 고친 `02`는 34건을 통과했다. `01`에서 통과한 관련 10건을 합친 최신 결과는 44건이다. 실제 주민의 복수 액체·고체 소비와 모든 산출, 중간 취소/JSON 복원, 액체 전용 자동 보충, 배관 네 방향 회전, 부패 해제와 오염 질량 보존을 포함한다. 실제 Demo118 JSON·84 이동 캡처·재저장도 통과했다. 이후 검토한 실연결 출구별 이송 예산 분배 수정과 정량 검사 1건은 다음 검증에서 확인한다. 최종 Release/GC는 아직 측정하지 않았다.

## 33. 2026-12-10 최종 기능·운영·GC 판정

원정 동결 범위를 제외한 이 기준서의 합당한 일반화 수정은 구현과 기능 검증을 마쳤다. 아래 성능은 현재 소스의 통제 부하 측정이며 전체 게임의 성능 목표 달성을 뜻하지 않는다.

- 유료 정보 작업: 관련23건. 실제 방문 ID·접촉 위치·작업 시간·완료 시 단일 결제·출발/취소·저장 복원을 확인했다.
- 다중 액체 제작: 타입별 최신45건. 독립 탱크·다중 입력/출력·동일 재고 교환 티켓의 입력/출력 공간 예약·취소/부패·회전 포트·자동 보충·실물 lot 복원을 확인했다. `fluid-recipes-03`의19건과 이전 관련26건을 합친 최신 결과이며45건을 한 번에 실행한 기록은 아니다.
- 실제 Demo118: JSON 복원 후 실제 경로 이동·재저장, 가변 높이2/3 문 개폐·타일 변환, 무강수 안개와 지붕 차단을 확인했다. 문은 기존 원화의 높이 변환 검사이며 새 원화 제작 결과가 아니다. 안개 opacity .6은 비교용 임시 입력이다.
- 발행된 기존 콘텐츠 레코드4950개는 유지하고 새 SO11개·해당 정체성5필드만 기존 추가 도구로 등록했다. 마지막으로 `FacilityReservoirSO.reservoirKey`를 발행 후 변경 방지 대상으로 표시했다. 직렬화 이름·게임 계산·DTO118은 그대로이며, 이 메타데이터 보완 후 현재 Unity 컴파일과 발행 목록 검사는 통과했다. 동작에 영향이 없는 표시이므로 Player/기능 검사를 다시 반복하지 않았다.

### 측정 조건과 정상 운영

`resident-defense-baseline-release-01`: 실제2번 모니터·QHD2560×1440·HUD100카드와 주민 상세창·D3D12 분할 렌더링 스레드·Ultra·렌더 스케일1. Release 전체 빌드 후 QA 수정은 동일 씬/콘텐츠의 scripts-only 빌드로 반영했다. Frame Timing Stats는 실제 기능 조회false, 할당 추적과 Profiler 진단 실행은 분리했다. 기본 전원 설정은 균형 조정이며 변경하지 않았다. 확인 시 Endfield/DJMAX/ComfyUI 프로세스는 없었다.

통제맵은224×144, 초기 배치640개·환경 입력243개·실제 경계 변경5Hz다. 주민100명·단순 침입자200명, 건설162건과 실제 운반·급식·휴식·배설·세면·놀이를 실행한다. 초기 장착품은0인 QA 구성이다. 이 배치를 실제 Demo의 완성된 마을이나 모든 장비/고객/기상 콘텐츠의 부하 증거로 확대하지 않는다. 실제 Demo의 저장·이동 검증은 별도다.

두 배속 모두 기능/측정 오류0, 건설162/162와 물품 보존을 확인했다. 주민100명 전원이 식사와 작업을 했고 놀이97/99명, 변기145/146회·세면226/220회였다. 침입자200명이 실제 진입·표시되고 명중 후 신체 상태 저하102명을 관측했다. 쓰러짐1·퇴장199의 통과 전투이며 방어 승리를 증명하는 시나리오는 아니다. 기본선은 자연 욕구의 완료 시점을 전체600게임초에서 검사하고, 독가스 강제 주입 프로필은 별도로 보존했다. 실제 배속은3.00003/3.99970이었다.

| 조건 | Release 평균ms | Release p99ms | 진단 총 B/frame | QA Update B/frame | 진단 자동 수집 횟수 |
|---|---:|---:|---:|---:|---:|
| 3배속 | 1.890 | 9.009 | 4983.5 | 485.1 | 17 |
| 4배속 | 2.629 | 11.393 | 6674.5 | 544.0 | 10 |

진단 할당은 같은 부하의 별도 Development Player 결과다. 총 할당은 모든 스레드의 프레임 카운터이며 QA Update와 그 밖의 값을 따로 기록했다. QA Update 바깥에도 게임·렌더·Profiler 자체 비용이 들어가므로 순수 게임 할당으로 단정하지 않는다. 운영 중 자동 GC를 유지했고 시작 전 양성 대조와 측정 후 수동 정리는 구간 밖에서 수행했다. 양성 대조의8192B 배열은8224B로 관측됐다.

3배속 자동 GC.Collect 마커 합131.747ms/최대6.762ms, incremental 마커 합250.530ms/최대8.951ms였다. 4배속은 각각79.529ms/6.459ms,189.527ms/8.069ms였다. 두 마커는 중첩될 수 있어 합산하지 않는다. 자동 수집 카운터17/10회와 마커 호출35/21회도 같은 의미로 취급하지 않는다.

관리 힙은3배속148.76→168.68MiB, 구간 밖 수동 정리 후154.17MiB였다. 4배속은221.63→222.01MiB, 정리 후198.77MiB였다. 두 월드와 QA 관찰 기록을 유지한 짧은 실행으로 장기 누수 여부를 판정하지 않았다. 수동 정리30.953/46.006ms는 Release 프레임 수치에 포함하지 않았다.

### 미달 항목과 해석 한계

- Release p99는144fps 기준6.94ms를 넘는다. 전체 프레임 최적화 완료나 개선율을 주장하지 않는다. 보존된 과거 운영 저장은버전100, 현재는118이어서 같은 조건의 이전 빌드 비교가 없다.
- 시뮬레이션·경계 명령·그리드/가스/시설 표시의 Stopwatch 구간 합 p99는3.527/4.327ms다. 운영체제 CPU 실행 시간·GPU 시간·Present 대기를 분리한 값이 아니므로 전체 프레임과의 차이를 모두 화면 출력 대기로 분류하지 않는다.
- 원래 독가스 강제 주입 프로필(`final-release-run-04`)은 미통과로 보존했다. 빈 QA 세계에 빠진 실제 오수 소유자를 연결해 변기 완료·오수 잔류는 복구했다. 하지만 폭30 지구의 피난처까지 이동 중인4명은18초 방출이 끝날 때 마지막1칸을 남겼고, 독가스 질병과 욕구 압박이 겹친600초 운영에서는 건설59/162와 연쇄 붕괴가 남았다. 이 결과를 정상 운영 통과나 기본선 개선율로 대체하지 않는다.
- 기존 통과 fixture의 필수 downed>0은 현재 신체 손상 규칙과 짧은 사거리 체류 시간으로 보장되지 않는다. 기본선은 실제 명중과 신체 상태 변화를 검사하고 사망/퇴장은 관측값으로 보고한다. 원래 혼합 스트레스의 강한 요구와 실패는 별도 유지했다.

근거: [기본선 Release 원본](../../Artifacts/QA/Runs/2026-12/OverfittingRemediation/resident-defense-baseline-release-01/grid-rendered-profile.json), [GC3배속](../../Artifacts/QA/Runs/2026-12/OverfittingRemediation/resident-defense-baseline-gc-01/gc-profile-3x.json), [GC4배속](../../Artifacts/QA/Runs/2026-12/OverfittingRemediation/resident-defense-baseline-gc-01/gc-profile-4x.json), [독가스 복합 원본](../../Artifacts/QA/Runs/2026-12/OverfittingRemediation/final-release-run-04/grid-rendered-profile.json), [현재 프레임 그래프](../../Artifacts/QA/Runs/2026-12/OverfittingRemediation/release-frame-summary.png).

## 34. 마지막 구현의 소유권·비용 검토

정보 구매는 InformationOffice가 진행과 중복 완료를, 실제 상단 방문이 연락 가능 여부와 결제를, Archive가 수신 기록을 소유한다. 틱 중 정산은 현재 서비스 완료 범위에서만 허용하고 일반 UI 명령의 편집 가드는 유지한다. 활성 방문 ID를 저장하며 구체 상단 정의 ID의 별칭은 방문이 유일할 때만 해석한다. 반복 위치 조회의 문자열 재생성은 Span 비교로 제거했다.

다중 액체는 Inventory의 불변 FluidExchange와 기존 StockExchange 티켓을 사용한다. FacilityReservoirSO는 정의, 시설별 FacilityReservoirs/FluidStock은 실제 물량·공간, DTO는 명명된 lot만 보존한다. 입력과 모든 출력 공간을 한 번에 예약하고 취소·부패·완료도 같은 티켓으로 정리한다. UI에는 값 스냅샷만 내보낸다. 탱크마다 하나의 액체를 저장하며 종류를 바꾸는 출력은 다른 탱크를 사용한다. 유량은 실제 연결된 출구 수로 나누고 주기 시작의 물량 버퍼를 재사용한다. 예약·저장 보존을 희생하는 근사나 콘텐츠 ID 전용 런타임 분기는 추가하지 않았다.

```mermaid
flowchart LR
  SO[레시피·탱크 SO] --> D[불변 시설 정의]
  D --> R[시설별 탱크 런타임]
  R --> E[기존 StockExchange 티켓]
  E --> C[입력 소비·출력 확정]
  E --> X[취소·부패 해제]
  R --> S[DTO118: 키·lot]
  S --> R
```

## 35. 전체 프레임과 독가스 복구 후속 — 2026-12-10 진행 중

### 실제 병목과 출력 대기

Release 기본선의 p99 9.0095/11.3934ms를 원인별로 분리하기 위해 별도 Development CPU 타임라인을 수집했다. 기본선 진단의 3배속 전 구간 NativeFrameTiming CPU p99는9.307ms, Present 대기 p99는0.333ms였다. GPU 카운터에 비물리적인 값이 있어 전체 GPU 평균은 판정에서 제외했다. RenderThread의 Semaphore 대기 합계를 그대로 화면 출력 지연으로 해석하지 않았다.

독가스 이후 200게임초 구간의 실제 급증 프레임(native1742)은138.7244ms였다. 주민 실행132.2348ms, 그 안의 붕괴 처리131.3849ms, 23명의 새 에피소드 후보 선택73.2056ms가 관측됐다. 같은 프레임의 Unity 렌더 마감은2.2127ms, Present 대기는0.0137ms였다. 이 값은 중첩되며 합산하지 않는다. 후보 가능 여부의 물가·오염·청소 검색은 private nearest 검색으로 들어가므로 MapRoutes 계측값으로 전부 설명할 수 없다. 이 한 진단 프레임을 전체 Release 원인 비율로 확대하지 않는다.

근거: [문제 프레임 원본](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/gas-cause-03/threads-3x-export/native-samples.csv), [비용 그림](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/frame-cause-138ms.png).

### 반영한 게임 코드 수정

- 시설 접근은 비용 하한 순서와 현재 최선 비용 상한을 사용한다. 원래 입력 순서의 동률, 실제 통행 정책과 접근 가능 여부는 유지한다.
- 식량 확보 강박은 기존 작업 화물을 실제 납품·반납한 뒤 자기 식량을 수거한다. 식당에만 남은 재고도 시설의 기존 PickupReservation으로 예약하고 Workforce가 실제로 수집한다. 식당을 일반 운반 창고로 바꾸지 않는다.
- 새 붕괴 에피소드의 후보 검색·선택은 기존 주민 순환 판단과 검색 노드 예산을 사용한다. 진행 중 이동·욕구·소비·긴급 반응·에피소드 타이머는 월드 작업 틱에 유지한다. 후보 가능 여부는 같은 선택 중 한 번만 계산한다. 새로운 저장 상태와 별도 작업 스케줄러는 추가하지 않았다.
- Lighting이 공유 태양광 투영의 생산자가 되도록 Atmosphere의 중복 Refresh를 제거했다. 물품 메시의 GPU 버퍼는 증가할 때만 용량을 늘리고, 현재 활성 범위와 bounds만 갱신한다. HUD의 반복 Dropdown 조회도 바인딩 참조로 바꿨다.

### 독가스 시험 입력의 오류

기존 시험은 누출을 멈춘 뒤 걷는 셀 한 줄에만 환기를4초 가동하고 끈다. GasField의 환기는 각 입력 셀에만 작용한다. 위쪽에 확산된 가스가 남아 다시 내려오면서 전원이 두 번째 대피를 했다. 30초 전원 첫 대피 완료·식사 재개, 60초 전원 재대피·현재 최대 독가스19.97, 90/120초 전원 대기, 180초90명 대기, 230초 전원 두 번째 대피 완료가 실제 상태 관측에 남았다. 이 지연을 질병 회복 시간으로 설명하지 않는다.

생산 가스 확산·질병 규칙은 바꾸지 않았다. 후속 시험에서는 최소18초 노출과 전원 실제 도착 뒤 누출을 끄고, 기존 점 환기를 운영 종료까지 계속 가동한다. 전체600게임초 제한과 건설162건·물량·욕구·방어 판정은 유지한다. 환기를 끈 뒤 공간 전체가 청정하다는 검증은 이번 범위에 포함하지 않는다. 원래 실패 실행은 보존한다.

근거: [30~230초 실제 상태](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/gas-cause-03/gas-operation-timeline.json), [수정 전후 첫 복구 시도](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/gas-diagnostic-02/run-3x.json).

### 검증 상태와 남은 작업

`contracts-08`에서 화물 복구2건·분산 선택/대기중 JSON2건·식당 단독 식량 수거/대피 취소2건·기존 붕괴 행동33건, 총39건이 통과했다. 실제 식량 소비와 주민 식사·에피소드 시작/회복 기록의 중복 방지를 포함한다. 분할 태양광과 물품 GPU 버퍼의 색·클립·빈짐·범위 검사도 통과했다.

같은 저장소에서 사용자 편집이 병행되어 Residents/Actors와 특성 테스트가 변경됐다. `final-player-build-04`는 `ResidentTraitTests.cs:539` 이후의 작성 중 문법 오류로 중단됐다. 사용자에게 동시 편집 중임을 확인했으며 변경분을 보존하고 최종 Unity 재실행·Player 재빌드를 대기한다. 앞선39건 통과를 현재 작업 트리 전체의 컴파일 성공으로 대체하지 않는다.

미완료: 편집 완료 후 현재 소스 컴파일, 최종 Release QHD/HUD3·4배속 정상 운영 비교, 계속 환기하는 독가스 복합 운영, 같은 정상 부하의 별도 GC 전후 비교, 최종 인덱스 갱신. 현재 성능 목표 달성과 전체 작업 완료는 선언하지 않는다. 원정 코드는 동결한다.

## 36. 전체 프레임·독가스 복구 후속 결과 — 2026-12-10

35절의 편집 대기는 해제됐다. 현재 소스의 컴파일·전체 Player 빌드, 정상 운영, 독가스 후 운영 복귀와 별도 GC 검증을 마쳤다. **기능 복구는 통과했지만 전체 프레임 성능 목표는 미달이다.** 원정은 동결했고, 사용자가 작성한 특성 코드는 보존했다. 아래 결과는 이번 수정 묶음의 판정이며 가능한 모든 최적화를 끝냈다는 결론은 아니다.

### 실제 콘텐츠로 연결한 특성 모듈

사용자가 실제 콘텐츠라고 확인한22개 모듈을14개 ResidentTraitSO에 조합했다. 성향·기분·작업 배율과 낮/밤·실내/실외·온도·조도 조건을 기존 효과/조건 계약으로 연결하고, 두 GridDefinition이 사용하는 실제 일과의 등록 특성 목록에 추가했다. 기존 초기 추첨 그룹과 사용자 모듈 값·참조는 유지했다. 새 특성은 실제 획득 명령으로 적용할 수 있으며, 새 게임의 초기 추첨에 자동으로 모두 포함한 구성은 아니다.

`TraitModuleStarterAssetSetup`은 Editor에서 누락된 콘텐츠만 작성·연결한다. Runtime에 특성 ID 분기를 추가하지 않았다. 기존 발행 검사를 유지한 채 새 SO36개와 해당 정체성19필드를 기존 등록 도구로 추가했다. 기존 발행 레코드를 덮어쓰거나 미참조 콘텐츠 거절을 우회하지 않았다. `final-player-build-08/modular-traits-contracts.txt`의11개 확인은 실제 카탈로그 컴파일·성능/기분/성향 적용·획득/제거·JSON 복원·활동 기록 단일 발생을 포함한다.

### 이번 묶음의 구현과 설계 검토

- **주민·이동:** 새 붕괴의 후보 가능 여부는 같은 선택에서 한 번만 평가하고, 기존 순환 판단과 경로 검색 예산을 사용한다. 진행 중 에피소드·긴급 대응·이동·소비는 기존 월드 틱을 유지한다. 시설 접근은 비용 하한 순서와 현재 최선 비용 상한으로 검색하며 원래 동률 순서·통행 정책·몸 크기 판정을 보존한다.
- **식량 확보:** 기존 화물은 Hauling이 실제 납품·반납하고, 식당 재고도 시설 소유자의 PickupReservation으로 예약해 Workforce가 수거한다. 식당을 일반 운반 창고로 등록하지 않는다. 허기가 재고갈되면 기존 식사를 재개한다. 자기 식량·화물·예약·식사 완료 기록의 권위는 각 기존 모듈에 유지한다.
- **태양광 표시:** Lighting이 공유 투영을 갱신하고 Atmosphere는 게시된 결과를 읽는다. 선분 인덱스는 실제 변경마다 갱신한다. 같은 각도에서 다른 고정 가림 뒤에 완전히 숨은 변경은 현재 필드의 재투영을 생략하고, 노출된 변경은 투영 범위만 다시 계산한다. 새 각도·셀 지형·문↔벽 변경에는 필요한 전체 계산과 원자적 게시를 유지한다. 문 즉시 반영과 진행 중 계산 취소도 보존한다.
- **GPU 업로드:** 기존8비트 조명 결과와 지형 높이가 같으면 업로드를 생략한다. 켜진 불꽃이 없으면 비활성 필드를 다시 업로드하지 않는다. 물품 메시의 GPU 버퍼는 용량이 늘 때만 확장하고 활성 범위·bounds를 갱신한다. 원화·팔레트·UV·가림·깊이와 HUD 표시는 유지한다.

이 변경은 기존 Residents·Navigation·Industry·Composition·Presentation 경계 안에 있다. 새 런타임 스케줄러·저장 DTO·asmdef나 QA 인구/배속별 게임 분기는 추가하지 않았다. 조명 버퍼와 검색 한도는 원본에서 재구성하는 파생 상태다. 새 특성의 다른 조건 조합도 같은 SO 계약으로 작성하며, 같은 정의의 여러 시설/주민은 각자의 재고·예약·진행 상태를 사용한다.

`contracts-09`에서 관련39건이 통과했다. 화물 포화 후 복구, 식당 단독 재고 수거와 대피 취소, 분산 선택 대기 중 JSON 복원, 기존 붕괴 행동을 포함한다. 이후 표시만 수정한 `contracts-12`에서는 관련 선택2건, 분할 태양광·즉시 문 반영·가림/노출 추가삭제·떨어진 두 변경 범위, 물품 버퍼 회귀가 통과했다. 독립 전체 기하 참조와634923개 샘플을 비교한 최대 차이는 원화 기준0.0001221픽셀이다. 여러 실행의 결과를 합친 것이며 한 번에 모든 검사를 실행한 기록으로 세지 않는다. 최종 `final-player-build-13`은 Release/Development 전체 빌드 모두 통과했다.

### 독가스 복합 운영

`gas-native-04`의3·4배속 각각600게임초에서100명 전원이 노출을 감지하고 실제 피난처로 이동했다. 전원 도착은 누출 후 약19.05/19.04게임초였다. 최소18초 방출과 전원 도착을 확인한25.05게임초에 누출을 끄고, 기존 점 환기를 운영 종료까지 유지했다. 최종 독가스 농도0, 대피 상태 잔류0,100명 식사·작업 복귀, 건설162/162와 물품 보존을 확인했다. 침입자200명 진입과 사격 중 운반·건설도 함께 관측됐다.

앞선 시험은 환기4초 뒤 중단으로 위쪽 잔류 가스가 다시 내려왔다. 생산 GasField 규칙은 바꾸지 않고 시험 입력을 수정했다. 전원 복귀는 대피 상태 해제와 실제 운영 재개를 의미하며 질병 완치 검증은 아니다. 환기를 끈 뒤에도 공간 전체가 청정하게 유지되는 조건은 검사하지 않았다. 이 실행은 Development CPU 진단으로, 그 ms를 Release 성능 판정에 사용하지 않았다. 이후 변경은 표시 전용이며 최종 표시 빌드에서 독가스 전체 실행을 반복한 것은 아니다.

근거: [독가스 운영 원본](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/gas-native-04/grid-rendered-profile.json).

### 계측을 끈 Release 반복 측정

실제2번 모니터의2560×1440 창, HUD100카드·주민 상세창, Ultra·renderScale1, 기본 D3D12·SplitJobs로 측정했다. 두 최종 실행은 같은 전체 빌드와 초기 입력을 재사용했다. developmentBuild, FrameTimingManager.IsFeatureEnabled, Profiler 시작/종료가 모두 실제 false다. 할당 추적·CPU/Memory Profiler·Deep/AutoConnect·Frame Timing Stats를 끄고 일반 GC는 유지했다. VSync0·targetFrameRate=-1이며 모니터 보고 주사율은120.008Hz다. 아래 수치는 엔진 프레임 간격으로 판정한 처리 성능이며 실제144Hz 화면 표시를 검증한 결과는 아니다.

| 실행 | 배속 | 평균ms | p99ms | p99.9ms | 최대ms | 16.67ms 초과 | 실제 배속 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 수정 전 기본선01 | 3 | 1.890 | 9.010 | 17.218 | 51.002 | 121 | 3.000 |
| 수정 전 기본선01 | 4 | 2.629 | 11.393 | 22.233 | 111.708 | 131 | 4.000 |
| 최종05 | 3 | 1.585 | 6.418 | 11.522 | 24.400 | 10 | 3.000 |
| 최종06: 같은 빌드 반복 | 3 | 1.965 | 8.102 | 14.888 | 76.642 | 55 | 3.000 |
| 최종05 | 4 | 2.288 | 9.453 | 17.137 | 39.279 | 71 | 4.000 |
| 최종06: 같은 빌드 반복 | 4 | 2.465 | 10.417 | 25.074 | 68.766 | 142 | 4.000 |

최종 네 조건 모두 기능·측정 검사 오류0이다. 주민100명 전원 식사·놀이·작업, 건설162건과 물품 보존, 실제200명 진입·명중153회, 사격 중 운반·건설을 확인했다. 게임 진행을 늦추거나 작업자를 멈춰서 수치를 맞추지 않았다. 단순 침공 통과 시험이며 방어 승리의 증거는 아니다. 맵은224×144·초기 배치640·환경 입력243·경계 명령5Hz·초기 장착품0의 통제 구성이다. 실제 Demo 완성 마을·고객100명·전체 장비/날씨 부하로 확대하지 않는다.

기존 기본선과의 차이도 남긴다. 정상 방어 시험은 운반이 끝난 뒤 첫 명중이 발생해 동시 부하 판정이 실패했다. 최종 입력은 초기 시공 자재의50%를 실제 반입하고 운반·건설 중일 때 맵 끝에서 출발한다. 원래 사격/물량 판정은 유지했지만 습격 시점이 달라졌으므로 전후 차이 전체를 코드 개선율로 계산하지 않는다. 독가스 시험은 기존 포탑 완공 기준을 유지했다.

같은 최종 빌드의 두 실행에서도3배속 p99는6.42~8.10ms,4배속은9.45~10.42ms로 달랐다. 이 범위는 두 관측값이며 신뢰구간이 아니다.3배속의 경로 검색6667회와 작업1800스텝, 식사 소모량은 같았고 총 이동은28018→27586으로 달랐다.4배속은 경로6741→6663회, 작업1800스텝 동일, 남은 식사789→807이었다. 작은 판단 순서 차이가 있지만 부하가 사라지거나 진행이 느려진 실행은 아니다. 최종06 중1초 관측에서 무거운 게임·ComfyUI 부하는 확인되지 않았고 여유 RAM은 약14.9GiB였다. 이 한 관측으로 전체 실행의 외부 영향이나 CPU 스케줄링·클럭 원인을 확정하지 않는다.

**144fps p99≤6.94ms, p99.9≤13.89ms와 게임 처리16.67ms 초과0의 수용 기준은 미달이다.** 최종05의3배속 p99 한 항목이 통과했어도 전체 성능 통과로 보고하지 않는다. 과거1.5~2ms 요구도 충족하지 못했다.

근거: [최종05 원본](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-release-05/grid-rendered-profile.json), [동일 빌드06 원본](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-release-06/grid-rendered-profile.json), [반복 측정·GC 그림](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/final-frame-gc-summary.png), [실제 HUD 화면](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-release-06/play-hud-4x.png).

### 느린 프레임의 게임 처리와 출력 대기

전체 기간의 Update 앵커와 네이티브 QPC를 맞춘 `baseline-native-05`에서20ms 초과3배속34/34개,4배속23/23개가 연결됐다. 시작 프레임 Present 대기는3배속 전부1ms 미만,4배속은23개 중1개만1ms 초과였다. 그 한 프레임은31.770ms 중 Present 대기24.730ms가 관측됐다. 출력 대기인 표본도 실제로 있지만 대부분의 큰 프레임을 같은 원인으로 설명할 수 없다.

4배속36.300ms 프레임은 Update12.703ms, LateUpdate8.177ms, Unity 렌더 마감14.511ms였다. 경계 명령8.648ms는 Update에 포함되고 Present 대기는0.0194ms였다.3배속34.789ms도 Update11.177ms·LateUpdate7.871ms·렌더 마감14.642ms·Present0.0179ms였다. 구간은 중첩 관계를 확인해 해석한다. Unity 렌더 마감에는 엔진 렌더 준비와 그래픽 동기화가 함께 있을 수 있어 이를 전부 순수 C# 실행 시간으로 부르지 않는다.

이후 같은 각도의 태양광을 변경 투영 범위로 제한하는 최종 수정을 추가했다. 하지만8초 CPU 세부 캡처의 최대는16.86/17.68ms여서 위36ms 프레임 자체의 하위 함수 체인은 잡히지 않았다. 마지막 Release 반복의 최대76.64/68.77ms에 대한 세부 함수·OS 원인도 아직 확정하지 못했다. 구간 밖 잔여 시간을 자동으로 화면 출력 대기나 OS 문제로 분류하지 않는다.

남은 최적화 범위는 경계 변경의 공간/환경 무효화 경로와 GridView·시설/물 표시의 재작성·업로드, 렌더 마감이 겹치는 프레임이다. 해당 경로 전체를 이미 모두 최적화했다고 주장하지 않는다. RoomMap의 압축 스트립과 캐시된 이동 정책 등 이미 최적화된 부분을 추측으로 다시 작성하지 않았다.20ms 초과 프레임의 실제 하위 체인을 더 확보한 뒤 소유 모듈의 반복 계산/재작성부터 줄여야 한다.

근거: [느린 프레임 연결 원본](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-native-05/slow-frame-attribution.json), [프레임 구간 그림](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/native-slow-frame-phases.png), [8초 CPU 세부 캡처 내보내기](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-native-05/threads-4x-export/native-markers.csv).

### GC 할당·수집과 힙

최종 `baseline-gc-03`은 같은 기능 부하의 별도 Mono Development Player다. 두 배속 모두 기능·측정 검사를 통과했고 all-thread 할당 카운터는 양성 대조로 확인했다. QA Update와 바깥 할당을 구분한다. 바깥에는 게임·Unity·렌더·Profiler와 동시 백그라운드 할당도 들어가므로 순수 게임 할당으로 부르지 않는다. GC 진단 중 짧은 정적 KB 조회도 병행됐으므로 그 ms는 Release 판정에 사용하지 않는다.

| 조건 | 총 B/frame 전→후 | QA Update B/frame 전→후 | QA 바깥 B/frame 전→후 | 총 B/게임초 전→후 | 자동 수집 횟수 전→후 |
|---|---:|---:|---:|---:|---:|
| 3배속 | 4983.5→3756.4 | 485.1→455.4 | 4498.4→3301.0 | 593074.7→483189.3 | 17→15 |
| 4배속 | 6674.5→4794.7 | 544.0→496.9 | 6130.6→4297.8 | 528707.8→423818.3 | 10→8 |

프레임 수 차이를 고려해 게임초당 할당도 함께 기록했다. 이 값 역시 습격 시점이 다른 전후의 관측 비교이며 수정별 순수 효과는 아니다. 정상 GC를 끄거나 측정 중 강제 수집하지 않았다.

3배속 자동 GC.Collect 마커 합/최대는131.747/6.762→117.114/9.144ms, incremental은250.530/8.951→245.386/10.524ms다.4배속은 GC.Collect79.529/6.459→60.740/6.248ms, incremental189.527/8.069→183.673/8.912ms다. **할당과 총 수집 비용이 줄어도 최악 수집 시간은 모든 항목에서 줄지 않았다.** 두 마커는 중첩될 수 있어 합산하지 않는다. 자동 수집 횟수와 마커 호출 수도 같은 지표가 아니다.

최종 관리 힙은3배속152.88→159.70MiB, 구간 밖 수동 정리 후154.76MiB였다.4배속은221.96→224.32MiB, 정리 후199.02MiB였다. 수동 정리39.278/41.430ms는 측정 종료 후 별도 진단이며 Release 프레임에 넣지 않았다. 이 짧은 두 월드 실행으로 장기 누수 없음까지 증명하지 않는다. Player 종료 로그에 ComputeBuffer 미해제 경고와4096B D3D12 리소스 경고가 남아 있으며, 이번 프레임 급증의 원인으로 입증된 것은 아니다.

근거: [최종 GC3배속](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-gc-03/gc-profile-3x.json), [최종 GC4배속](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/baseline-gc-03/gc-profile-4x.json), [재현 가능한 집계](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/summarize_final.py), [작은 결과 요약](../../Artifacts/QA/Runs/2026-12/FrameGasRecovery/final-comparison.json).
