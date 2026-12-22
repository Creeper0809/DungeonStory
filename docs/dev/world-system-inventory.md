# DungeonStory 새 월드 시스템 목록

2026년 12월 21일 · 20개 분야 · 161개 세부 항목 · 확인할 점 5건

현재 데모는 주민 3명과 던전석으로 야외에서 시작한다. 던전석을 Lv.3까지 올리면 승리하고, 내구도가 0이 되면 패배한다. 주성 점령은 별도의 캠페인 목표다.

[시작 씬](../../Assets/Scenes/DemoTitle.unity) · [플레이 씬](../../Assets/Scenes/Demo.unity) · [시작 시나리오](../../Assets/Settings/World/Demo/DemoScenario.asset) · [데모 격자](../../Assets/Settings/World/Demo/DemoGrid.asset) · [데모 카탈로그](../../Assets/Settings/World/Demo/DemoCatalog.asset) · [승리 단계](../../Assets/Settings/World/Demo/CoreResearch/Medieval%20stage.asset) · [캠페인](../../Assets/Settings/World/Demo/CombatComposition/Campaign.asset)

## 읽는 법

- 현재 작업 폴더의 미커밋 파일을 포함했다. 새 월드가 쓰는 씬·콘텐츠·런타임을 대상으로 삼았다. 구버전 `Assets/Scripts/old`, 에디터 도구, 검증 전용 동작, 기획 문서에만 있는 기능은 제외했다.
- 플레이 목적이 같은 동작을 한 행에 묶었다. 161은 이 문서의 분류에 따른 항목 수다. 개발 완료 건수나 테스트 통과 건수와는 기준이 다르다.
- [GridWorldBehaviour](../../Assets/Scripts/World/Presentation/GridWorldBehaviour.cs)의 프레임 진행과 [GridWorld](../../Assets/Scripts/World/Composition/GridWorld.cs)의 작업 순서, [WorldContentCatalogSO](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs)의 조립, [GridSandboxTools](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs)의 화면 연결을 원본에서 확인했다. 각 행의 링크는 대표 구현 파일이다.
- **연결 미확인**은 구현 코드가 있지만 일반 플레이에서 시작되는 경로를 확인하지 못한 경우다. **재료 미등록**은 필요한 품목 ID가 데모에 없다는 뜻이다. **검사 실패**는 기존 기록에서 실패가 확인된 경우다. 이번 조사에서는 Unity를 실행하지 않았다.

## 분야별 목차

| 분야 | 항목 | 분야 | 항목 |
|---|---:|---|---:|
| [01 새 게임과 승패](#group-01) | 7 | [11 관계와 세대](#group-11) | 6 |
| [02 지형과 이동](#group-02) | 8 | [12 신체와 의료](#group-12) | 9 |
| [03 탐험과 자원 발견](#group-03) | 6 | [13 방문객과 상업](#group-13) | 9 |
| [04 기후와 환경](#group-04) | 10 | [14 연구·의뢰·관습](#group-14) | 5 |
| [05 건축과 실내 배치](#group-05) | 8 | [15 장비와 전투](#group-15) | 8 |
| [06 채집·사냥·재배](#group-06) | 7 | [16 침공과 방어](#group-16) | 10 |
| [07 재고와 운반](#group-07) | 8 | [17 기질 공방과 룬 회로](#group-17) | 6 |
| [08 전력·물류·생산](#group-08) | 9 | [18 포로·정보·세력](#group-18) | 8 |
| [09 주민 AI와 노동](#group-09) | 8 | [19 세계지도와 원정](#group-19) | 11 |
| [10 생활과 감정](#group-10) | 8 | [20 화면·소리·저장](#group-20) | 10 |

[콘텐츠 등록 수](#counts) · [확인할 점 5건](#check)

<a id="counts"></a>

## 데모에 등록된 콘텐츠

참조된 정의를 목록별로 집계했다. 등록 수에는 시작 시 잠긴 콘텐츠도 포함된다. 같은 품목이 장비 등 다른 목록에도 있으므로 수치를 합산하지 않는다.

| 분야 | 등록 규모 | 범위 | 원본 |
|---|---|---|---|
| 건축과 품목 | 시설 설계도 181개 · 경계 공사 7종 · 품목 141개 · 채집원 29개 | 장식 시설과 같은 종류의 변형도 설계도별로 센다. 채집원에는 성장 단계와 동물도 들어간다. | [데모 카탈로그](../../Assets/Settings/World/Demo/DemoCatalog.asset) |
| 인물과 의료 | 종족 5종 · 신체 구조 3종 · 의료 처치 19개 | 종족은 인간·수인·슬라임·악마·고블린이다. 신체 구조는 인간형·곤충형·슬라임형으로 나뉜다. | [데모 카탈로그](../../Assets/Settings/World/Demo/DemoCatalog.asset) |
| 생활 | 욕구 6종 · 활동 10개 · 특성 정의 26개 | 식사·갈증·수면·재미·배변·위생을 센다. 음식 소비율과 피로 누적률은 능력치다. | [주민 일과](../../Assets/Settings/World/WaterCycle/Water%20cycle%20routine.asset) |
| 농사 | 작물 정의 9개 · 재배대 유형 3종 | 동굴 버섯·햇빛 곡물·퇴비 재배 곡물·감자·숲 딸기·목화·약초·홉·발광 포자. | [재배](../../Assets/Settings/World/SandboxContent/Cultivation/Cultivation%20catalog.asset) |
| 환경과 침공 | 환경 채널 10개 · 침공자 설계도 13개 · 습격 목표 3종 | 습격 목표는 던전석 공격, 창고 약탈, 정찰이다. 실제 편성과 출발지는 상황에 따라 달라진다. | [데모 카탈로그](../../Assets/Settings/World/Demo/DemoCatalog.asset) |
| 장비 | 장비 정의 54개 · 탄약 규격 23개 · 재질 12개 | 의복·갑옷·무기·부적·방패가 포함된다. 일부는 품목에도 등록되어 있다. | [장비](../../Assets/Settings/World/Demo/CombatComposition/Equipment%20catalog.asset) |
| 전투 | 상태 정의 12개 · 반응 규칙 23개 | 상태 자체와 그 상태가 피격·이동·주변 환경에 반응하는 규칙을 구분했다. | [전투 반응](../../Assets/Settings/World/Demo/CombatComposition/Combat%20reactions.asset) |
| 연구 | 연구 프로젝트 14개 | 던전석 Lv.2와 Lv.3의 사전 연구 및 실제 업그레이드 정의를 포함한다. | [연구](../../Assets/Settings/World/Demo/CoreResearch/Demo%20research.asset) |
| 의뢰 | 등록 의뢰 3건 | ‘우리 식당을 꾸며 주세요’, ‘꽃병 여섯 개가 필요해요’, ‘인간의 식사를 구경하고 싶어요’. | [의뢰](../../Assets/Settings/World/SandboxContent/Quests/Quest%20catalog.asset) |
| 세계지도 | 지형 4종 · 거점 배치 5개 · 주변 마을 방문길 2개 | 요새와 마을을 포함한 데모용 생성 설정이다. 플레이어가 정한 본거지는 별도다. | [세계지도](../../Assets/Settings/World/Demo/DemoWorldMap.asset) |
| 기질 공방 | 기질 30종 · 문양 7종 · 재료 설명 10개 | 기본 정의에서 새 게임 지급분은 기질 6종과 문양 4종이다. 재료 ID 10개 중 현재 품목 ID와 같은 것은 water, stone, wood다. | [RuneDefaultCatalogFactory](../../Assets/Scripts/World/Content/Runes/RuneDefaultCatalogFactory.cs) |

<a id="check"></a>

## 확인할 점 5건

1. **방 배치 검사**　기존 2026년 12월 검사에서 선택한 방의 식탁에 소품 부착을 요청한 직후 충족 판정이 실패했다. 현재 플레이에서도 재현되는지는 확인하지 않았다. [방 배치 검사](../../Assets/Tests/WorldContracts/RoomArrangementAttachmentContractTests.cs) · [RoomArrangementQuery](../../Assets/Scripts/World/Industry/RoomArrangementQuery.cs)
2. **후천 특성 자동 각성**　일지의 RecordObservedActor는 경험을 쌓는다. 자동 각성을 시도하는 TryRecordLifeExperience를 일반 플레이에서 호출하는 곳은 찾지 못했다. [ResidentAcquiredTraitsSystem](../../Assets/Scripts/World/Residents/ResidentAcquiredTraitsSystem.cs) · [AcquiredTraitDualEncoder](../../Assets/Scripts/World/Residents/AcquiredTraitDualEncoder.cs)
3. **훈련 표적과 함정 시험**　공방의 OnTestFire는 예상값을 표시한다. 실제 시설에 쓰는 TryRegisterTrainingDummy와 TryTriggerTrapManually의 데모 UI 호출은 확인하지 못했다. [GridRuneWorkshopPanel](../../Assets/Scripts/World/Presentation/GridRuneWorkshopPanel.cs) · [WorldDefenseOccupants](../../Assets/Scripts/World/Composition/WorldDefenseOccupants.cs) · [GridWorld.Runes](../../Assets/Scripts/World/Composition/GridWorld.Runes.cs)
4. **각인 재료**　데모는 기본 룬 목록을 사용한다. 기본 비용 품목 deep-mineral은 데모 품목 141개의 ID에 없다. 유료 각인과 미등록 재료 조합을 데모에서 쓸 수 있다고 보기는 어렵다. [RuneDefaultCatalogFactory](../../Assets/Scripts/World/Content/Runes/RuneDefaultCatalogFactory.cs) · [WorldRuneHostPort](../../Assets/Scripts/World/Composition/WorldRuneHostPort.cs) · [데모 카탈로그](../../Assets/Settings/World/Demo/DemoCatalog.asset)
5. **룬 추가 획득**　유적·원정지 보상은 BindRuin과 BindFarmingSite로 지정할 수 있다. 현재 데모에서 해당 지정을 하는 호출과 룬 보상이 달린 의뢰는 찾지 못했다. [LocalExploration](../../Assets/Scripts/World/Exploration/LocalExploration.cs) · [ExpeditionMap.RuneDrops](../../Assets/Scripts/World/Expeditions/ExpeditionMap.RuneDrops.cs) · [의뢰](../../Assets/Settings/World/SandboxContent/Quests/Quest%20catalog.asset)

기존 검사 기록은 로컬의 `Artifacts/QA/Runs/2026-12/rune-circuit-quest-trap-final/quest-trap-contracts.txt`에 있다. [공방 검사](../../Assets/Tests/WorldContracts/RuneCircuitContractTests.cs) 등 별도 묶음의 이전 통과 결과를 데모 전반의 동작 검증에 적용하지 않았다.

<a id="group-01"></a>

## 01 새 게임과 승패

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 001 | 시작 메뉴 | 새 게임과 이어 하기를 나누고 저장 파일을 선택한다. 시작 확정 후 데모 월드를 연다. | [DemoStartFlow](../../Assets/Scripts/World/Presentation/DemoStartFlow.cs) · [DemoGameEntry](../../Assets/Scripts/World/Presentation/DemoGameEntry.cs) |
| 002 | 정착지 선택 | 시드로 만든 육각 지도에서 지형 이동비와 거점까지의 거리를 보고, 점유 여부와 접근 조건에 맞는 본거지를 고른다. | [NewGameDraft](../../Assets/Scripts/World/GameStart/NewGameDraft.cs) · [HexWorld](../../Assets/Scripts/World/WorldMap/HexWorld.cs) |
| 003 | 지역 생성 설정 | 맵 너비와 지하 깊이, 기복, 호수 빈도와 크기, 동굴·광맥·지하수·나무·지상 자원 빈도를 정한다. | [DemoStartFlow](../../Assets/Scripts/World/Presentation/DemoStartFlow.cs) · [LocalGenerationSettings](../../Assets/Scripts/World/TerrainGeneration/LocalGenerationSettings.cs) |
| 004 | 시작 주민 편성 | 후보별 종족·성별·특성·숙련을 확인한다. 마음에 드는 후보를 고정하고 나머지를 다시 뽑는다. | [NewGameDraft](../../Assets/Scripts/World/GameStart/NewGameDraft.cs) · [DemoStartFlow](../../Assets/Scripts/World/Presentation/DemoStartFlow.cs) |
| 005 | 초기 정착 | 주민과 시설이 들어갈 땅을 확보하고 시작 물자와 장비를 지급한다. 현 시나리오는 주민 3명과 던전석으로 야외에서 시작한다. | [DemoScenarioSO](../../Assets/Scripts/World/Presentation/DemoScenarioSO.cs) · [StartingSettlement](../../Assets/Scripts/World/Composition/StartingSettlement.cs) |
| 006 | 게임 시간 제어 | 일시정지와 1·3·4배속을 지원한다. 게임 시간이 흐르면 환경과 작업, 인물, 거점 밖 부대가 각 주기에 맞춰 진행한다. | [GridWorldBehaviour](../../Assets/Scripts/World/Presentation/GridWorldBehaviour.cs) · [GridWorld](../../Assets/Scripts/World/Composition/GridWorld.cs) |
| 007 | 데모 승패와 재시작 | 던전석 내구도가 0이 되면 패배한다. 던전석 Lv.3 단계에 도달하면 승리한다. 결과 연출과 시작 기록을 이용한 재시작이 있다. | [GridWorld](../../Assets/Scripts/World/Composition/GridWorld.cs) · [DemoEndingSequence](../../Assets/Scripts/World/Presentation/DemoEndingSequence.cs) |

<a id="group-02"></a>

## 02 지형과 이동

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 008 | 지역 지형 생성 | 높낮이가 있는 지표, 건조한 시작 부지, 호수와 자연 동굴, 지하 채굴 자원과 수원 위치를 만든다. | [LocalTerrainGenerator](../../Assets/Scripts/World/TerrainGeneration/LocalTerrainGenerator.cs) · [NaturalCaveCarver](../../Assets/Scripts/World/TerrainGeneration/NaturalCaveCarver.cs) |
| 009 | 격자와 점유 | 실내·실외와 자연 암반·자연 공동·굴착한 칸을 구별한다. 한 시설이 차지하는 여러 칸과 필요한 지지면을 검사한다. | [CellData](../../Assets/Scripts/World/Spatial/CellData.cs) · [PlacementRules](../../Assets/Scripts/World/Spatial/PlacementRules.cs) |
| 010 | 방과 서비스 구역 | 벽·바닥·지붕과 개구부를 기준으로 방을 다시 나눈다. 중문으로 연결한 방은 열과 기체의 경계를 유지하면서 접객 공간을 공유한다. | [RoomMap](../../Assets/Scripts/World/Environment/RoomMap.cs) · [CellBoundary](../../Assets/Scripts/World/Spatial/CellBoundary.cs) |
| 011 | 문과 통행 권한 | 문을 여닫고 전체·주민·지정 주민·통행 금지 중에서 선택한다. 인물이 지날 때의 개방 상태와 가로로 놓인 활판문도 처리한다. | [DoorAdmission](../../Assets/Scripts/World/Spatial/DoorAdmission.cs) · [DoorPassages](../../Assets/Scripts/World/Spatial/DoorPassages.cs) |
| 012 | 길 찾기와 작업 위치 | 몸의 이동 능력, 통행 권한, 수심 및 이동 비용을 고려해 도달할 수 있는 길과 작업면을 찾는다. 지형이 바뀌면 경로 유효성을 다시 판단한다. | [NavigationService](../../Assets/Scripts/World/Navigation/NavigationService.cs) · [WorkArea](../../Assets/Scripts/World/Navigation/WorkArea.cs) |
| 013 | 계단·턱과 이동 연결 | 폭과 기울기가 다른 계단, 층간 개구부와 낮은 턱을 처리한다. 구획 도구에 승강기·차원문 연결도 있다. 현장 접근에는 사다리와 밧줄을 쓴다. | [TraversalRules](../../Assets/Scripts/World/Navigation/TraversalRules.cs) · [WorkerFieldAccess](../../Assets/Scripts/World/Construction/WorkerFieldAccess.cs) · [GridSandboxTools](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs) |
| 014 | 얕은 물과 수영 | 물 깊이에 따라 걷기와 수영을 전환하고 물가로 복귀한다. 신체의 침수 노출과 옷의 젖음은 별도로 처리한다. | [WorldSwimming](../../Assets/Scripts/World/Composition/WorldSwimming.cs) · [BodyImmersionExposure](../../Assets/Scripts/World/Actors/BodyImmersionExposure.cs) |
| 015 | 강제 이동과 지면 | 밀기·당기기, 낙하와 착지를 처리하고 얼음의 피복 정도를 이동에 반영한다. 착지는 전투 반응의 계기도 된다. | [ForcedMotion](../../Assets/Scripts/World/Navigation/ForcedMotion.cs) · [WorldSurfaceIce](../../Assets/Scripts/World/Composition/WorldSurfaceIce.cs) |

<a id="group-03"></a>

## 03 탐험과 자원 발견

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 016 | 시야와 탐험 기억 | 미탐험·과거에 본 곳·현재 보이는 곳을 구분한다. 빛과 벽, 문 높이를 반영하고 가려진 곳은 기억한 지형과 시설을 보여 준다. | [LocalExploration](../../Assets/Scripts/World/Exploration/LocalExploration.cs) · [LocalExplorationMask](../../Assets/Scripts/World/Presentation/LocalExplorationMask.cs) |
| 017 | 조사 명령 | 미탐험 범위와 지상 흔적을 지정한다. 주민이 조사 지점과 관측 위치를 정하고 이동한다. 요청 단위로 취소할 수 있다. | [SurveyOrders](../../Assets/Scripts/World/Exploration/SurveyOrders.cs) · [ResidentSurvey](../../Assets/Scripts/World/Residents/ResidentSurvey.cs) |
| 018 | 발견과 알림 | 이어진 지하 공동과 수역을 묶어 발견으로 기록한다. 연결된 영역을 합치고 중복 알림을 막으며 발견자를 일지에 남긴다. | [ExplorationKnowledge](../../Assets/Scripts/World/Exploration/ExplorationKnowledge.cs) · [GridExplorationNotifications](../../Assets/Scripts/World/Presentation/GridExplorationNotifications.cs) |
| 019 | 작업 구역 | 탐험한 범위에서 일반 작업을 허용하거나 보류한다. 지시 종류와 대상을 걸러 범위를 지정하거나 취소한다. | [GridWorkOrders](../../Assets/Scripts/World/Presentation/GridWorkOrders.cs) · [WorldExploration](../../Assets/Scripts/World/Composition/WorldExploration.cs) |
| 020 | 굴착과 채굴 | 일반 암반과 광석을 구별해 지시한다. 시야 밖 계획은 관측 후 작업으로 전환하고, 지지와 접근 조건을 확인한 뒤 땅을 연다. | [GroundResourceField](../../Assets/Scripts/World/Construction/GroundResourceField.cs) · [WorkerNavigation](../../Assets/Scripts/World/Construction/WorkerNavigation.cs) |
| 021 | 천연 자원 지점 | 수원과 광맥의 잔량, 추출 속도, 여러 추출기의 배분을 관리한다. 자연 방출 지점과 펌프 전용 지점을 구분한다. | [ResourceSiteSystem](../../Assets/Scripts/World/ResourceSites/ResourceSiteSystem.cs) · [FacilityNaturalResources](../../Assets/Scripts/World/Industry/FacilityNaturalResources.cs) |

<a id="group-04"></a>

## 04 기후와 환경

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 022 | 달력과 일조 | 날짜·시각과 봄·여름·가을·겨울을 진행한다. 계절에 따라 일조 시간과 외기 온도, 해와 달의 위치가 달라진다. | [WorldCalendar](../../Assets/Scripts/World/Calendar/WorldCalendar.cs) · [CelestialLightProjection](../../Assets/Scripts/World/Presentation/CelestialLightProjection.cs) |
| 023 | 날씨 | 시드와 시각, 기온에 따라 맑음·비·눈과 강도를 정한다. 조도 변화와 시야에 보이는 강수·안개·바람 표현을 연결한다. | [WeatherPattern](../../Assets/Scripts/World/Environment/WeatherPattern.cs) · [DungeonAtmosphereView](../../Assets/Scripts/World/Presentation/DungeonAtmosphereView.cs) |
| 024 | 강수와 결빙 | 비가 고이고 눈이 쌓인다. 표면의 물과 얼음, 해빙·융설, 자연 지면의 배수와 지지면 제거를 처리한다. | [SurfacePrecipitationSimulation](../../Assets/Scripts/World/Liquids/SurfacePrecipitationSimulation.cs) · [SurfacePrecipitationDefinition](../../Assets/Scripts/World/Liquids/SurfacePrecipitationDefinition.cs) |
| 025 | 실내 온도 | 방 부피와 접한 경계에 따라 열을 전달한다. 방 분할·병합 시 온도와 열량을 재분배하고 난방과 냉각기의 흡열·배열을 적용한다. | [RoomTemperatureSystem](../../Assets/Scripts/World/Environment/RoomTemperatureSystem.cs) · [ThermalControl](../../Assets/Scripts/World/Industry/ThermalControl.cs) |
| 026 | 조명 전파 | 외부 햇빛과 실내 광원, 화염, 장착 광원의 밝기를 전파한다. 닫힌 문과 열린 문의 빛 투과량이 다르다. | [LightingField](../../Assets/Scripts/World/Environment/LightingField.cs) · [WorldCombatLighting](../../Assets/Scripts/World/Composition/WorldCombatLighting.cs) |
| 027 | 기체와 노출 | 연기·금속 흄·유독가스·함정 증기·분뇨 악취·가연성 증기 등의 이동과 농도를 계산한다. 물에 잠긴 칸에서는 기체 교환을 멈춘다. | [GasField](../../Assets/Scripts/World/Environment/GasField.cs) · [EnvironmentSimulation](../../Assets/Scripts/World/Environment/EnvironmentSimulation.cs) |
| 028 | 액체 흐름 | 물량·수심·압력과 연결된 통로를 따라 흐름을 계산한다. 다른 종류의 액체는 밀도에 따라 층을 바꾸며 매립 전 밀려날 공간을 검사한다. | [LiquidSimulation](../../Assets/Scripts/World/Liquids/LiquidSimulation.cs) · [LiquidDefinition](../../Assets/Scripts/World/Liquids/LiquidDefinition.cs) |
| 029 | 오염과 수질 | 물의 오염량과 마른 바닥의 잔류 오염을 추적한다. 취수·배출 과정에서 물과 오염이 함께 이동하고 수질이 섭취와 처리에 영향을 준다. | [LiquidSimulation](../../Assets/Scripts/World/Liquids/LiquidSimulation.cs) · [FluidStock](../../Assets/Scripts/World/Inventory/FluidStock.cs) |
| 030 | 연소와 연쇄 발화 | 노출량과 가연물에 따라 점화·연소·확산을 처리한다. 연료를 쓰며 열·연기를 내고 인물과 시설에 피해를 준다. | [FireSimulation](../../Assets/Scripts/World/Fire/FireSimulation.cs) · [WorldFire](../../Assets/Scripts/World/Composition/WorldFire.cs) · [CombustionProfileSO](../../Assets/Scripts/World/FireAuthoring/CombustionProfileSO.cs) |
| 031 | 소화와 대피 | 주민이 물을 확보해 불을 끈다. 스프링클러도 물을 쓰며 가동한다. 주민은 화염·유독가스·침수 위험에서 벗어날 곳을 찾는다. | [FirefightingWork](../../Assets/Scripts/World/FireWork/FirefightingWork.cs) · [ResidentEvacuation](../../Assets/Scripts/World/Residents/ResidentEvacuation.cs) |

<a id="group-05"></a>

## 05 건축과 실내 배치

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 032 | 시설 설계와 배치 | 기능을 조합한 설계도를 선택하고 재료·방향·다칸 점유·지지와 연결 조건을 확인한 뒤 착공한다. | [GridBuildPalette](../../Assets/Scripts/World/Presentation/GridBuildPalette.cs) · [FacilityDefinition](../../Assets/Scripts/World/Industry/FacilityDefinition.cs) |
| 033 | 단계별 시공 | 부지 내 자원을 정리하고 자재를 예약·운반한다. 작업 단계별 재료 소비와 노동, 완공, 취소 시 남은 자재 회수를 처리한다. | [ConstructionSystem](../../Assets/Scripts/World/Construction/ConstructionSystem.cs) · [ConstructionSite](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs) |
| 034 | 벽과 바닥 공사 | 벽·바닥·지붕·문·중문·임시 판자 다리·활판문을 계획한다. 공사 중에는 진척을 표시하고 완공 시 경계와 통행에 반영한다. | [BoundaryConstruction](../../Assets/Scripts/World/Construction/BoundaryConstruction.cs) · [BoundaryConstructionDefinition](../../Assets/Scripts/World/Construction/Sites/BoundaryConstructionDefinition.cs) |
| 035 | 내구·수리·재건 | 시설과 건물 경계의 내구도, 손상 비율에 따른 수리비, 자동 복구, 파괴 후 잔해와 재고, 재건과 철거를 처리한다. | [ConstructionMaintenance](../../Assets/Scripts/World/Construction/ConstructionMaintenance.cs) · [BoundaryIntegrity](../../Assets/Scripts/World/Construction/BoundaryIntegrity.cs) |
| 036 | 시설 이용과 자리 | 접근 위치와 이용 조건을 검사해 좌석·침대·작업 자리를 예약한다. 이용에 필요한 물품을 소비하고 배출물을 넘긴다. | [FacilitySeating](../../Assets/Scripts/World/Industry/FacilitySeating.cs) · [FacilityServiceResources](../../Assets/Scripts/World/Industry/FacilityServiceResources.cs) |
| 037 | 가구 부착과 개인 소품 | 식탁보와 꽃병 같은 물품을 요청하고 실제로 배송된 물건을 설치·교체·회수한다. 개인 잠자리 배정과 소품 요청도 연동한다. | [FacilityFurnishings](../../Assets/Scripts/World/Industry/FacilityFurnishings.cs) · [WorldPersonalFurnishings](../../Assets/Scripts/World/Composition/WorldPersonalFurnishings.cs) |
| 038 | 방 꾸밈 판정<br>**검사 실패** | 같은 방에 있는 시설, 이용 가능한 좌석 수, 지정한 가구에 설치한 물품을 함께 검사한다. 기존 검사에서 부착 직후 충족 판정 1건이 실패했다. | [RoomArrangementQuery](../../Assets/Scripts/World/Industry/RoomArrangementQuery.cs) · [RoomArrangement](../../Assets/Scripts/World/Industry/RoomArrangement.cs) |
| 039 | 던전 출입로 | 손님이 이용할 수 있는 입구와 통로 연결 상태를 판정하고 통로가 끊기면 접객 상태와 알림에 반영한다. | [WorldDungeonAccess](../../Assets/Scripts/World/Composition/WorldDungeonAccess.cs) · [GridDungeonAccessNotification](../../Assets/Scripts/World/Presentation/GridDungeonAccessNotification.cs) |

<a id="group-06"></a>

## 06 채집·사냥·재배

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 040 | 채집과 개간 | 풀·열매·돌·버섯 등을 채집하고 다 자란 나무와 쓰러진 나무를 수거한다. 묘목·그루터기·덤불은 따로 개간할 수 있다. | [GridWorkOrders](../../Assets/Scripts/World/Presentation/GridWorkOrders.cs) · [GroundResourceField](../../Assets/Scripts/World/Construction/GroundResourceField.cs) |
| 041 | 야생 식생 | 묘목과 수확한 식물의 성장 시간을 추적하고 성숙한 자원으로 바꾼다. 물가 식생은 수변 조건을 검사한다. | [GroundSurfaceLife](../../Assets/Scripts/World/Construction/GroundSurfaceLife.cs) · [HarvestDefinition](../../Assets/Scripts/World/Construction/Sites/HarvestDefinition.cs) |
| 042 | 야생동물 행동 | 사슴·멧돼지·산토끼 등 동물의 배회와 위협 감지, 주변 개체에 대한 경계 전달, 도주와 반격을 처리한다. | [GroundWildlifeMovement](../../Assets/Scripts/World/Construction/GroundWildlifeMovement.cs) · [WildlifeState](../../Assets/Scripts/World/Construction/WildlifeState.cs) |
| 043 | 사냥과 사체 | 사냥 대상을 지정하면 주민이 접근해 공격한다. 사냥 결과와 사체, 수거 가능한 산출물과 접촉 오염을 처리한다. | [WorkerHunting](../../Assets/Scripts/World/Construction/WorkerHunting.cs) · [GroundCarcass](../../Assets/Scripts/World/Construction/GroundCarcass.cs) |
| 044 | 물고기와 낚시 | 물고기가 수심과 물길을 따라 이동한다. 야생 물고기 사냥과 낚시터의 생산 작업은 별도로 작동한다. 낚싯줄은 작업 진척에 맞춰 표시한다. | [GroundSurfaceLife](../../Assets/Scripts/World/Construction/GroundSurfaceLife.cs) · [FishingCastView](../../Assets/Scripts/World/Presentation/FishingCastView.cs) |
| 045 | 재배 계획 | 버섯·토양·관개 재배대의 슬롯에 작물을 지정한다. 일괄 변경·제거, 파종·관수·수확과 반복 재배를 지원한다. | [GridCultivationPanel](../../Assets/Scripts/World/Presentation/GridCultivationPanel.cs) · [CultivationSimulation](../../Assets/Scripts/World/Cultivation/CultivationSimulation.cs) |
| 046 | 생육과 수확량 | 작물별 성장 단계와 환경 조건, 수분과 강수, 손상과 고사를 계산한다. 수확물은 운반할 수 있는 바닥 물품으로 나온다. | [CultivationPlot](../../Assets/Scripts/World/Cultivation/CultivationPlot.cs) · [CultivationConditions](../../Assets/Scripts/World/Composition/CultivationConditions.cs) |

<a id="group-07"></a>

## 07 재고와 운반

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 047 | 수량 재고 | 품목별 수량·용량·무게와 예약을 뺀 사용 가능량을 구분한다. 재료와 산출 공간을 함께 확보한다. | [StockInventory](../../Assets/Scripts/World/Inventory/StockInventory.cs) · [StockExchange](../../Assets/Scripts/World/Inventory/StockExchange.cs) |
| 048 | 개별 물품 | 장비와 개별 관리 물품에 고유 ID를 붙여 위치·소유자·내구도·사용 상태를 추적한다. 같은 물건을 지정해 옮기거나 수선한다. | [ItemInstances](../../Assets/Scripts/World/Inventory/ItemInstances.cs) · [IndividualExchange](../../Assets/Scripts/World/Inventory/IndividualExchange.cs) |
| 049 | 보관 정책과 보충 | 창고별 허용 품목과 비축 목표를 정한다. 진열대·작업장에 들어올 물량을 고려해 부족한 품목의 보충 작업을 만든다. | [FacilityRestocking](../../Assets/Scripts/World/Industry/FacilityRestocking.cs) · [FacilityReplenishment](../../Assets/Scripts/World/Industry/FacilityReplenishment.cs) |
| 050 | 바닥 물품 | 떨어진 더미와 생산 산출물의 수거·입고를 예약한다. 지지하던 바닥이 사라지면 다시 떨어져 안착한다. | [GroundStock](../../Assets/Scripts/World/Construction/Sites/GroundStock.cs) · [GroundResourceField](../../Assets/Scripts/World/Construction/GroundResourceField.cs) |
| 051 | 운반 배정 | 출고처·입고처와 가방 여유를 확인하고 가까운 수거 후보를 묶는다. 운반 거리와 단위당 비용을 따져 경로를 정한다. | [HaulPlanner](../../Assets/Scripts/World/Hauling/HaulPlanner.cs) · [NearbyHaulPlanner](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs) |
| 052 | 배송과 인계 | 건설 자재·시설 보충·병상 물자·개별 실물·원정 보급·교역 출하를 처리한다. 취소와 중단 시 이미 들고 있는 물건과 예약을 정리한다. | [WorkDeliveryDirectory](../../Assets/Scripts/World/Construction/WorkDeliveryDirectory.cs) · [OutboundShipments](../../Assets/Scripts/World/Construction/OutboundShipments.cs) |
| 053 | 식품 보존과 부패 | 생산 시점이 다른 식품을 구분하고 보관 온도에 따라 변질을 진행한다. 운반 후에도 나이를 유지하며 부패한 물량과 예약을 정리한다. | [StockLifecycle](../../Assets/Scripts/World/Inventory/StockLifecycle.cs) · [WorldStockStorage](../../Assets/Scripts/World/Composition/WorldStockStorage.cs) |
| 054 | 폐기물과 식품 안전 | 부패물과 분뇨·슬러지의 보관, 노출과 악취, 분리 운반·폐기, 음식 사용 가능 여부를 처리한다. | [WorldStockExposure](../../Assets/Scripts/World/Composition/WorldStockExposure.cs) · [FacilityFoodSafety](../../Assets/Scripts/World/Industry/FacilityFoodSafety.cs) |

<a id="group-08"></a>

## 08 전력·물류·생산

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 055 | 연결망과 전력 | 시설의 회전과 포트 방향에 맞춰 전선을 연결한다. 발전량과 실제 전력 수요를 비교해 공급률과 가동 여부를 계산한다. | [FacilityConnections](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs) · [FacilityNetworkLayout](../../Assets/Scripts/World/FacilityNetworks/FacilityNetworkLayout.cs) |
| 056 | 시설 가동과 배출 | 가동 시간과 연료 사용에 맞춰 열·빛·기체를 내보낸다. 침수와 온도 조건이 작동에 영향을 준다. | [FacilityOperation](../../Assets/Scripts/World/Industry/FacilityOperation.cs) · [FacilityEnvironmentInputs](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs) |
| 057 | 자동 운송 | 배출기·벨트·분류기가 품목 필터에 따라 물품을 목적지로 보낸다. 수신처와 들어갈 공간을 확인해 운송 중인 화물을 관리한다. | [MaterialTransport](../../Assets/Scripts/World/Industry/MaterialTransport.cs) · [FacilityTransportStrategy](../../Assets/Scripts/World/Industry/FacilityTransportStrategy.cs) |
| 058 | 급수와 배관 | 지표수·지하수를 퍼 올려 저장조에 넣고 배관과 분기관으로 보낸다. 액체별 용량·수질과 예정된 입출고를 관리한다. | [FacilityReservoirs](../../Assets/Scripts/World/Industry/FacilityReservoirs.cs) · [FluidExchange](../../Assets/Scripts/World/Inventory/FluidExchange.cs) |
| 059 | 배수·정수·오수 | 배수 펌프와 배출구, 끓이기와 정수, 세면·샤워·수세식 화장실 배출, 오수 처리와 슬러지 회수를 연결한다. | [DrainageControl](../../Assets/Scripts/World/Industry/DrainageControl.cs) · [FluidTreatment](../../Assets/Scripts/World/Inventory/FluidTreatment.cs) |
| 060 | 제작과 가공 | 여러 재료와 액체, 산출 공간을 확보해 작업자가 가공하거나 설비가 자동 생산한다. 제련·석재 절단·재봉·조리 등은 레시피에 따라 달라진다. | [FacilityProduction](../../Assets/Scripts/World/Industry/FacilityProduction.cs) · [ProductionStationWork](../../Assets/Scripts/World/Industry/ProductionStationWork.cs) |
| 061 | 제작 대기열 | 수량·순서·담당자를 정하고 우선 제작과 취소를 지시한다. 중단한 작업물과 완료 수량을 구분해 이어 만든다. | [ProductionQueue](../../Assets/Scripts/World/Production/ProductionQueue.cs) · [GridProductionPanel](../../Assets/Scripts/World/Presentation/GridProductionPanel.cs) |
| 062 | 자동 생산 목표 | 재고가 보충 기준 이하로 줄면 목표량까지 생산한다. 시설 또는 거점 재고에 예약과 제작 중인 물량을 반영한다. | [ProductionRefillPlan](../../Assets/Scripts/World/Production/ProductionRefillPlan.cs) · [FacilityProductionPlans](../../Assets/Scripts/World/Industry/FacilityProductionPlans.cs) |
| 063 | 정비와 분해 | 특정 실물을 지정해 수선하거나 분해한다. 작업에 쓰는 물품과 반환할 물품, 필요한 재료를 관리한다. | [ItemServiceWork](../../Assets/Scripts/World/Industry/ItemServiceWork.cs) · [ItemMaintenance](../../Assets/Scripts/World/Inventory/ItemMaintenance.cs) |

<a id="group-09"></a>

## 09 주민 AI와 노동

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 064 | 개인 정보와 역할 | 이름·종족·성별·나이·출신·외형을 보관한다. 고객·경비·침공자·주민 등의 역할이나 소속이 바뀌어도 같은 인물의 신체와 이력을 쓴다. | [ActorPopulation](../../Assets/Scripts/World/Actors/ActorPopulation.cs) · [WorldAdmissions](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) |
| 065 | 성격과 특성 | 시작 특성을 뽑고 성격·시간·장소·환경·소속 등 조건에 따라 업무 능력, 욕구 변화와 기분 보정을 적용한다. | [CharacterProfile](../../Assets/Scripts/World/Residents/CharacterProfile.cs) · [ResidentTraits](../../Assets/Scripts/World/Residents/ResidentTraits.cs) |
| 066 | 능력과 숙련 | 신체 능력과 주·보조 숙련으로 작업 속도·운반량·이동·접객·전투 성능을 계산한다. 수행한 활동에 따라 숙련 경험을 쌓는다. | [CharacterPerformance](../../Assets/Scripts/World/Actors/CharacterPerformance.cs) · [CharacterPractice](../../Assets/Scripts/World/Actors/CharacterPractice.cs) |
| 067 | 자율 행동 선택 | 욕구와 기분, 자율성, 위험과 할 수 있는 일을 평가한다. 역할별 행동 트리와 행동 실행기가 선택한 일을 진행한다. | [ResidentRoleDecisions](../../Assets/Scripts/World/Residents/ResidentRoleDecisions.cs) · [ResidentSimulation](../../Assets/Scripts/World/Residents/ResidentSimulation.cs) |
| 068 | 시간표와 업무표 | 주민별로 24시간을 자유·업무·여가·수면으로 짠다. 직무별 허용과 우선순위를 개별 또는 일괄 변경한다. | [GridWorkBoard](../../Assets/Scripts/World/Presentation/GridWorkBoard.cs) · [ResidentDaySchedule](../../Assets/Scripts/World/Residents/ResidentDaySchedule.cs) |
| 069 | 작업 배정과 교대 | 작업 자격·경로·도구와 물품을 확인하고 일감을 맡긴다. 작업장 근무와 현장 보급, 중단 후 인계·복귀를 처리한다. | [WorkforceSimulation](../../Assets/Scripts/World/Construction/WorkforceSimulation.cs) · [ResidentWorkResumption](../../Assets/Scripts/World/Residents/ResidentWorkResumption.cs) |
| 070 | 수동 지시와 징집 | 선택한 주민에게 작업·운반·조리·착용을 우선 지시하거나 징집해 전술 명령을 내린다. 기존 작업을 넘기고 명령을 취소하거나 복귀시킨다. | [WorldDirectedOrders](../../Assets/Scripts/World/Composition/WorldDirectedOrders.cs) · [GridCharacterOrders](../../Assets/Scripts/World/Presentation/GridCharacterOrders.cs) · [DirectedOrders](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs) |
| 071 | 후천 특성 각성<br>**연결 미확인** | 일지에서 생활 경험을 쌓는다. 모델 추론과 특성 효과·저장·알림 코드가 있지만, 일지에 쌓인 경험으로 자동 각성을 호출하는 경로는 찾지 못했다. | [ResidentAcquiredTraitsSystem](../../Assets/Scripts/World/Residents/ResidentAcquiredTraitsSystem.cs) · [AcquiredTraitDualEncoder](../../Assets/Scripts/World/Residents/AcquiredTraitDualEncoder.cs) |

<a id="group-10"></a>

## 10 생활과 감정

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 072 | 일상 욕구 | 식사·갈증·수면·재미·배변·위생의 변화와 회복량을 계산한다. 음식 소비율과 피로 누적률은 별도 능력치에 반영한다. | [ResidentNeeds](../../Assets/Scripts/World/Residents/ResidentNeeds.cs) · [ResidentRoutine](../../Assets/Scripts/World/Residents/ResidentRoutine.cs) |
| 073 | 식사와 음수 | 좌석과 음식을 확보해 식사하거나 개인 비축식·바닥 음식·창고 음식을 먹는다. 급하면 접근 가능한 자연수에서 직접 마신다. | [ResidentVisitingIntake](../../Assets/Scripts/World/Residents/ResidentVisitingIntake.cs) · [NaturalIntakeAccess](../../Assets/Scripts/World/Composition/NaturalIntakeAccess.cs) |
| 074 | 시설 이용과 긴급 자가관리 | 잠자리·화장실·세면 시설을 이용한다. 사정이 급하면 바닥에서 자거나 야외에서 용변을 보고 간이 세척을 한다. | [ResidentFacilityUseExecutor](../../Assets/Scripts/World/Residents/ResidentFacilityUseExecutor.cs) · [WorldPrimitiveCare](../../Assets/Scripts/World/Composition/WorldPrimitiveCare.cs) |
| 075 | 손과 몸의 위생 | 분뇨·사체·생고기·전투·굴착 접촉과 손 오염을 기록한다. 조리·식사·치료 전 손 씻기와 씻지 않았을 때의 노출을 처리한다. | [ResidentHygiene](../../Assets/Scripts/World/Residents/ResidentHygiene.cs) · [ResidentPrimitiveCare](../../Assets/Scripts/World/Residents/ResidentPrimitiveCare.cs) |
| 076 | 놀이와 여가 | 상대를 고르고 함께 놀거나 술래잡기·가게놀이를 한다. 물놀이의 입수·수영·물가 복귀와 활동별 보상을 처리한다. | [ResidentPlayRounds](../../Assets/Scripts/World/Residents/ResidentPlayRounds.cs) · [ResidentWaterPlayExecutor](../../Assets/Scripts/World/Residents/ResidentWaterPlayExecutor.cs) |
| 077 | 기분과 인상 | 욕구 불편과 만족, 특성·공동 수면·사건의 기분 효과를 합산한다. 원인별 기여도와 남은 시간을 보여 준다. | [ResidentMood](../../Assets/Scripts/World/Residents/ResidentMood.cs) · [MoodImpressions](../../Assets/Scripts/World/Residents/MoodImpressions.cs) |
| 078 | 정신붕괴와 회복 | 결핍이 이어지면 폭식, 수원·침대·세척 집착, 위축, 위로 찾기 등의 행동이 나타난다. 이동·자리·음식·동료와의 상호작용과 복귀를 처리한다. | [ResidentBreakdownEpisode](../../Assets/Scripts/World/Residents/ResidentBreakdownEpisode.cs) · [WorldBreakdownActions](../../Assets/Scripts/World/Composition/WorldBreakdownActions.cs) |
| 079 | 위험 대응 | 하던 일을 중단하고 예약을 정리한 뒤 안전한 위치를 찾는다. 가족과 스스로 이동하기 어려운 아이를 데리고 대피한다. | [EvacuationTree](../../Assets/Scripts/World/Residents/EvacuationTree.cs) · [FamilyEvacuation](../../Assets/Scripts/World/MedicalCare/FamilyEvacuation.cs) |

<a id="group-11"></a>

## 11 관계와 세대

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 080 | 활동 일지 | 식사·작업·생산·수확·판매·장비·건강·원정 등에서 확정된 결과를 인물별로 남긴다. 최근 기록과 과거 요약을 관리한다. | [ResidentJournal](../../Assets/Scripts/World/Residents/ResidentJournal.cs) · [ResidentJournalPersistence](../../Assets/Scripts/World/Residents/ResidentJournalPersistence.cs) |
| 081 | 목격과 소문 | 거리와 시야에 따라 사건을 목격한다. 대화로 소문을 옮기고 주제별 기억 기간·출처·중복·전달 횟수를 관리한다. | [ResidentObservations](../../Assets/Scripts/World/Residents/ResidentObservations.cs) · [GridConversationBubble](../../Assets/Scripts/World/Presentation/GridConversationBubble.cs) |
| 082 | 호감과 연애 | 관계 이력, 나이·성별·성향을 반영해 상호 관심과 교제, 혼인을 판정한다. 추파·외도와 배우자의 목격에 따른 기분과 관계 변화도 있다. | [CourtshipRules](../../Assets/Scripts/World/Residents/CourtshipRules.cs) · [ResidentRomanticIncidents](../../Assets/Scripts/World/Residents/ResidentRomanticIncidents.cs) |
| 083 | 가구와 잠자리 | 가구를 구성하고 잠자리를 배정한다. 동반 수면 시간과 기분 효과를 계산하고 부모와 자녀의 관계를 보관한다. | [ResidentHouseholdRest](../../Assets/Scripts/World/Residents/ResidentHouseholdRest.cs) · [HouseholdRegistry](../../Assets/Scripts/World/Relationships/HouseholdRegistry.cs) |
| 084 | 임신과 출산 | 임신 가능성과 피임, 태아 상태, 출혈·질환 등 위험 요인과 합병증, 유산·안정 처치·분만을 처리한다. 출생 시 새 인물을 등록한다. | [BodyPregnancy](../../Assets/Scripts/World/Actors/BodyPregnancy.cs) · [ResidentBirth](../../Assets/Scripts/World/Residents/ResidentBirth.cs) |
| 085 | 성장·노화·돌봄 | 성장 단계에 따라 자율성과 능력이 달라진다. 보호자는 피부양자에게 음식을 전달하고 수면과 이동을 돕는다. | [ResidentBodyAging](../../Assets/Scripts/World/Actors/ResidentBodyAging.cs) · [ResidentChildCare](../../Assets/Scripts/World/MedicalCare/ResidentChildCare.cs) |

<a id="group-12"></a>

## 12 신체와 의료

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 086 | 신체 구조와 생리 | 종족별 신체 부위와 연결 관계, 체력과 의식, 보행·조작 능력, 생리 부담을 계산한다. 손상은 실제 작업과 이동에 영향을 준다. | [ResidentBodySystem](../../Assets/Scripts/World/Actors/ResidentBodySystem.cs) · [BodyCapacityFactor](../../Assets/Scripts/World/Actors/BodyCapacityFactor.cs) |
| 087 | 외상과 회복 | 부위별 상처·출혈·화상·절단을 다룬다. 상처가 아물거나 드레싱·봉합·부목으로 회복 상태가 달라진다. | [BodyHealth](../../Assets/Scripts/World/Actors/BodyHealth.cs) · [ResidentBodyMending](../../Assets/Scripts/World/Actors/ResidentBodyMending.cs) |
| 088 | 질병과 노출 | 상처·기체·섭취·침수·접촉에서 질환이 발생할 수 있다. 잠복·발병·회복과 능력 저하를 추적한다. | [BodyIllness](../../Assets/Scripts/World/Actors/BodyIllness.cs) · [BodyIngestion](../../Assets/Scripts/World/Actors/BodyIngestion.cs) |
| 089 | 전염과 면역 | 거리와 벽, 같은 여행 무리의 접촉을 반영한다. 병원체별 노출·면역 기억과 예방접종 효과를 관리한다. | [ContactTransmission](../../Assets/Scripts/World/Epidemiology/ContactTransmission.cs) · [BodyImmunity](../../Assets/Scripts/World/Actors/BodyImmunity.cs) |
| 090 | 약물과 금단 | 투여량, 체내 잔류·독성·내성·의존과 금단을 추적한다. 질병·금단 상태와 투여 간격에 따라 복용 여부를 정한다. | [BodySubstances](../../Assets/Scripts/World/Actors/BodySubstances.cs) · [BodyMedicationPolicy](../../Assets/Scripts/World/Actors/BodyMedicationPolicy.cs) |
| 091 | 구조와 병동 | 쓰러진 주민을 찾아 병상을 예약하고 운반한다. 입원 환자에게 식수·음식·치료물을 배달하고 간병과 퇴상을 처리한다. | [ResidentRescue](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs) · [BedsideNursing](../../Assets/Scripts/World/MedicalCare/BedsideNursing.cs) |
| 092 | 진료와 수술 | 환자·부위·시술을 선택하면 치료 인력과 재료를 확보한다. 단계별 처치·중단·취소·재개와 포로 치료, 야전 응급 처치가 있다. | [MedicalOperations](../../Assets/Scripts/World/MedicalCare/MedicalOperations.cs) · [GridMedicalPanel](../../Assets/Scripts/World/Presentation/GridMedicalPanel.cs) |
| 093 | 보철과 이식 장치 | 의수·보강 장치를 달거나 뗀다. 검은 힘줄 같은 이식물의 활성·억제·노출과 부담 완화가 있다. | [BodyAugmentations](../../Assets/Scripts/World/Actors/BodyAugmentations.cs) · [BodyImplantActivation](../../Assets/Scripts/World/Actors/BodyImplantActivation.cs) |
| 094 | 장기 적출과 이식 | 적출한 조직을 개별 물품으로 보관·운반한다. 기증자와 적합성, 이식 후 거부반응과 면역억제를 처리한다. | [TissueBank](../../Assets/Scripts/World/Medicine/TissueBank.cs) · [BodyGrafts](../../Assets/Scripts/World/Actors/BodyGrafts.cs) |

<a id="group-13"></a>

## 13 방문객과 상업

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 095 | 방문객 여정 | 주변 마을의 손님이 대기하고 이동해 입장한 뒤 귀향한다. 상점 안팎에서 같은 인물의 욕구와 소지품을 이어 간다. | [PatronTravel](../../Assets/Scripts/World/PatronJourneys/PatronTravel.cs) · [WorldAdmissions](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) |
| 096 | 소매점 | 진열 품목과 가격, 판매 중지, 보충 목표와 계산원을 설정한다. 손님은 물건과 장비를 고르고 계산을 기다린 뒤 결제한다. | [ShopMerchandise](../../Assets/Scripts/World/Shops/ShopMerchandise.cs) · [ShopStaffing](../../Assets/Scripts/World/Shops/ShopStaffing.cs) |
| 097 | 식당 주문 | 메뉴·가격과 담당 조리사를 정한다. 손님이 주문하면 주방 조리, 좌석 예약, 배달과 식사를 처리한다. 주민의 무료 식사 경로도 있다. | [RestaurantService](../../Assets/Scripts/World/Shops/RestaurantService.cs) · [KitchenRecipes](../../Assets/Scripts/World/Industry/KitchenRecipes.cs) |
| 098 | 뷔페 | 보충 기준에 맞춰 음식을 준비하고 진열한다. 손님이 접시를 들고 결제한 뒤 식탁으로 옮겨 먹는다. 중단 시 남은 음식도 관리한다. | [RestaurantDishes](../../Assets/Scripts/World/Shops/RestaurantDishes.cs) · [GridDiningPanel](../../Assets/Scripts/World/Presentation/GridDiningPanel.cs) |
| 099 | 손님의 생활과 체험 | 구매한 음식 섭취, 휴식과 잠자리, 놀이·관람, 위험 시 대피와 퇴장 처리를 지원한다. | [ShopCustomerExperiences](../../Assets/Scripts/World/Shops/ShopCustomerExperiences.cs) · [ShopCustomerRest](../../Assets/Scripts/World/Shops/ShopCustomerRest.cs) |
| 100 | 단골과 영입 | 출신·선호 물품, 방문 이력과 호감을 추적한다. 재방문한 고객의 영입 제안을 받아들이거나 보류한다. | [Patronage](../../Assets/Scripts/World/Shops/Patronage.cs) · [GridEventNotifications](../../Assets/Scripts/World/Presentation/GridEventNotifications.cs) |
| 101 | 매출과 금고 | 소매·식당 거래 건수와 계산대별 매출을 기록한다. 상점 수입과 교역 수지를 공용 잔액에 반영한다. | [ShopSalesLedger](../../Assets/Scripts/World/Shops/ShopSalesLedger.cs) · [CaravanMarket](../../Assets/Scripts/World/Trade/CaravanMarket.cs) |
| 102 | 상단 거래 | 방문을 요청하고 매매 가격·한도와 출고 창고를 지정한다. 상품 하역과 운반 인계 시 정산한다. 동시 방문을 지원하며 데모 상단 정의는 1개다. | [CaravanVisit](../../Assets/Scripts/World/Trade/CaravanVisit.cs) · [GridCaravanPanel](../../Assets/Scripts/World/Presentation/GridCaravanPanel.cs) |
| 103 | 현지 교역과 화물 | 여행 중 상단과 조우하면 가방을 기준으로 매매한다. 포획한 상단의 화물을 따로 보존하고 하역한다. | [CaravanFieldTrade](../../Assets/Scripts/World/Trade/CaravanFieldTrade.cs) · [CaravanJourney](../../Assets/Scripts/World/Trade/CaravanJourney.cs) |

<a id="group-14"></a>

## 14 연구·의뢰·관습

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 104 | 연구 계획 | 선행 지식과 재료를 확인해 연구를 예약하고 순서 변경·취소를 한다. 연구대·연구자·전력과 실제 납품을 반영한다. | [ResearchSimulation](../../Assets/Scripts/World/Research/ResearchSimulation.cs) · [GridResearchPanel](../../Assets/Scripts/World/Presentation/GridResearchPanel.cs) |
| 105 | 해금과 던전석 성장 | 연구와 외부 보상으로 시설·제작·작물을 해금한다. 단계 진입에 필요한 연구와 건물 자체의 업그레이드를 구별한다. | [ResearchLedger](../../Assets/Scripts/World/Research/ResearchLedger.cs) · [GridFacilityUpgrade](../../Assets/Scripts/World/Presentation/GridFacilityUpgrade.cs) |
| 106 | 의뢰 제안과 진행 | 의뢰 창에서 의뢰인·대상을 지정해 제안한다. 수락·여러 단계·기한·포기·실패·대상 재지정·보상 수령을 관리한다. NPC의 자동 발급 경로는 확인하지 못했다. | [GridQuestPanel](../../Assets/Scripts/World/Presentation/GridQuestPanel.cs) · [QuestSimulation](../../Assets/Scripts/World/Quests/QuestSimulation.cs) |
| 107 | 의뢰 조건과 보상 | 방 배치·생산·건설·납품·방어 명중·답사·관찰·조건 유지 등을 판정한다. 물품·지식·기분 등 보상별 지급과 재시도를 처리한다. | [QuestCampaign](../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs) · [WorldQuests](../../Assets/Scripts/World/Composition/WorldQuests.cs) |
| 108 | 식사 풍습과 관람 | 습득한 풍습과 방 조건을 실제 식사에 적용한다. 손님이 조건을 갖춘 장소에서 포로의 식사를 관람하면 기분·호감·활동 기록과 의뢰에 반영한다. | [CustomsSimulation](../../Assets/Scripts/World/Customs/CustomsSimulation.cs) · [WorldCustoms](../../Assets/Scripts/World/Composition/WorldCustoms.cs) |

<a id="group-15"></a>

## 15 장비와 전투

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 109 | 장비 착용과 교체 | 몸 부위·옷의 겹·손 점유를 따져 실물을 장착한다. 확보·교체 시간·취소, 신체 부위 상실과 장비 반환을 처리한다. | [EquipmentRuntime](../../Assets/Scripts/World/Equipment/EquipmentRuntime.cs) · [EquipmentLoadout](../../Assets/Scripts/World/Equipment/EquipmentLoadout.cs) |
| 110 | 자동 착장 정책 | 계절과 전시, 상시 무장, 내구 기준과 규칙 순서를 설정한다. 교체품을 구해 입고 이전 장비를 가방에 보관하거나 창고에 돌려놓는다. | [EquipmentOutfitter](../../Assets/Scripts/World/Equipment/EquipmentOutfitter.cs) · [GridEquipmentPolicyPanel](../../Assets/Scripts/World/Presentation/GridEquipmentPolicyPanel.cs) |
| 111 | 보호와 착용 효과 | 재질·품질·내구도와 덮는 부위에 따라 방어력·보온·화염 보호와 활동 부담을 적용한다. 장비는 사용하면서 마모된다. | [EquipmentWear](../../Assets/Scripts/World/Equipment/EquipmentWear.cs) · [WorldEquipmentComfort](../../Assets/Scripts/World/Composition/WorldEquipmentComfort.cs) |
| 112 | 무기와 공격 계산 | 근접 공격·투사체·회수 가능한 투척, 베기·찌르기·둔격, 거리별 명중·회피·관통과 부위 피해를 판정한다. | [WeaponDefinition](../../Assets/Scripts/World/Combat/WeaponDefinition.cs) · [WeaponRules](../../Assets/Scripts/World/Combat/WeaponRules.cs) |
| 113 | 사격과 탄약 | 조준·속사·제압, 점사·산탄, 탄창·재장전·사격 간격, 특수탄과 동력 잔량을 관리한다. 상황에 맞는 예비 무기도 선택한다. | [WeaponArsenal](../../Assets/Scripts/World/Equipment/WeaponArsenal.cs) · [EquipmentWeaponHandling](../../Assets/Scripts/World/Equipment/EquipmentWeaponHandling.cs) |
| 114 | 방패 | 방패의 방향과 각도, 거리, 해당 부위와 실제 장착·내구 상태를 바탕으로 투사체 차단과 마모를 판정한다. | [EquipmentShield](../../Assets/Scripts/World/Equipment/EquipmentShield.cs) · [ProjectileShieldDefinition](../../Assets/Scripts/World/Combat/ProjectileShieldDefinition.cs) · [EquipmentShieldSO](../../Assets/Scripts/World/EquipmentAuthoring/EquipmentShieldSO.cs) |
| 115 | 개인 전술 | 징집한 인물의 이동·공격·후퇴, 표적 추적, 시선·사거리와 사격 위치 선택을 본거지·요새·야전 교전에 적용한다. | [TacticalActions](../../Assets/Scripts/World/Tactics/TacticalActions.cs) · [WorldTacticalControl](../../Assets/Scripts/World/Composition/WorldTacticalControl.cs) |
| 116 | 상태 이상과 연쇄 반응 | 피격·이동·착지·시간 경과에 따라 출혈, 부식, 기절, 동결, 화상, 전격, 암흑, 공포 등을 처리한다. 가연성 증기 점화·지면 결빙·마나 차단과 연결한다. | [CombatReactions](../../Assets/Scripts/World/Combat/CombatReactions.cs) · [WorldCombatReactions](../../Assets/Scripts/World/Composition/WorldCombatReactions.cs) |

<a id="group-16"></a>

## 16 침공과 방어

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 117 | 첫 침공과 회복기 | 거점 준비 상태와 평화 기간을 보고 첫 습격을 정한다. 이후 회복 상태·동원 가능 병력과 출정 예정 인원을 고려한다. | [FirstRaid](../../Assets/Scripts/World/Campaign/FirstRaid.cs) · [RaidPacing](../../Assets/Scripts/World/Campaign/RaidPacing.cs) |
| 118 | 적의 자율 판단 | 귀환 보고·단서·경계도와 피로, 보급과 이동 시간을 바탕으로 정찰·지원 요청·출정 여부와 병종 조합을 결정한다. | [AutonomousRaidPlanner](../../Assets/Scripts/World/Campaign/AutonomousRaidPlanner.cs) · [CampaignAwareness](../../Assets/Scripts/World/Campaign/CampaignAwareness.cs) |
| 119 | 습격대 진행 | 준비·행군·외곽 접근·순차 진입·교전·퇴각과 생환을 처리한다. 확인된 소식은 알림에 반영하고 상점·상단과 대피를 연동한다. | [DefenseRaidSchedule](../../Assets/Scripts/World/Defense/DefenseRaidSchedule.cs) · [GridFirstRaidNotification](../../Assets/Scripts/World/Presentation/GridFirstRaidNotification.cs) |
| 120 | 침공자 행동 | 던전석 공격·창고 약탈·정찰 목표를 수행한다. 관측한 위험을 기억하고 경로를 조정하며 배급식이나 전리품을 소비한다. | [DefenseRaidMissions](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs) · [RaidRiskMemory](../../Assets/Scripts/World/Defense/RaidRiskMemory.cs) |
| 121 | 문과 방벽 돌파 | 일반 경로와 문·벽을 파괴하는 경로를 비교한다. 접근 가능한 위치에서 경계를 공격하고 무너진 뒤 다시 길을 찾는다. | [DefenseBoundaryBreach](../../Assets/Scripts/World/Defense/DefenseBoundaryBreach.cs) · [WorldBoundaryCombat](../../Assets/Scripts/World/Composition/WorldBoundaryCombat.cs) |
| 122 | 공성 공사와 회수 | 임시 판자 설치·등반·굴착의 비용을 비교하고 인력과 자재를 들여 시공한다. 주민은 남은 공성 구조물을 회수할 수 있다. | [DefenseSiegeWorks](../../Assets/Scripts/World/Defense/DefenseSiegeWorks.cs) · [SiegeRecovery](../../Assets/Scripts/World/Construction/SiegeRecovery.cs) |
| 123 | 포탑과 감지 장치 | 방·범위·감지 조건, 표적 우선순위, 공격 주기와 실제 탄약 상태에 따라 포탑과 방어 장치가 작동한다. | [DefenseEmplacementController](../../Assets/Scripts/World/Defense/DefenseEmplacementController.cs) · [DefensePolicies](../../Assets/Scripts/World/Defense/DefensePolicies.cs) |
| 124 | 함정 조정과 재장전 | 프레임별 슬롯·충전물·중량·출력 한도를 검사한다. 희망 설정과 실제 장전 상태를 구분하고 여러 발 분량의 탄약을 보충한다. | [GridTrapTuningPanel](../../Assets/Scripts/World/Presentation/GridTrapTuningPanel.cs) · [FacilityDefenseSupply](../../Assets/Scripts/World/Industry/FacilityDefenseSupply.cs) |
| 125 | 함정 효과 | 타격·열·기체 방출·점화·상태 이상·밀치기와 활판문 개폐를 처리한다. 장치가 복귀할 때 점유 여부를 검사한다. | [TrapEffects](../../Assets/Scripts/World/Defense/TrapEffects.cs) · [WorldTrapEffects](../../Assets/Scripts/World/Composition/WorldTrapEffects.cs) |
| 126 | 훈련 표적과 수동 발동<br>**연결 미확인** | 시설을 훈련 표적으로 등록해 공격하거나 실제 함정을 수동으로 발동하는 명령이 있다. 데모 조작 화면에서 이 두 명령을 호출하는 곳은 확인하지 못했다. | [WorldDefenseOccupants](../../Assets/Scripts/World/Composition/WorldDefenseOccupants.cs) · [GridWorld.Runes](../../Assets/Scripts/World/Composition/GridWorld.Runes.cs) |

<a id="group-17"></a>

## 17 기질 공방과 룬 회로

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 127 | 공방과 시작 지급 | 데모 기본 구성은 기질 30종, 문양 7종을 정의한다. 새 게임에는 기질 6종과 문양 4종을 먼저 지급한다. | [RuneDefaultCatalogFactory](../../Assets/Scripts/World/Content/Runes/RuneDefaultCatalogFactory.cs) · [GridDefinitionSO](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs) |
| 128 | 문양과 슬롯 편집 | 함정·무기·인물에 문양을 장착한다. 트리의 슬롯에 기질과 재료를 넣고 빼며 발동 위치와 릴레이 대상을 바꾼다. | [RuneWorkshopLedger](../../Assets/Scripts/World/Runes/RuneWorkshopLedger.cs) · [GridRuneWorkshopPanel](../../Assets/Scripts/World/Presentation/GridRuneWorkshopPanel.cs) |
| 129 | 회로 실행 | 문양의 분기와 연결을 검사하고 발동 순서를 계산한다. 피격·이동·작업·빈사 같은 조건, 지연·축적·연발·연쇄·반사를 처리한다. | [CircuitCompiler](../../Assets/Scripts/World/Runes/CircuitCompiler.cs) · [CircuitExecutionEngine](../../Assets/Scripts/World/Runes/CircuitExecutionEngine.cs) |
| 130 | 월드 효과와 시험 | 실제 회로는 공급품·신체 비용, 대상과 환경 반응을 처리한다. 공방 시험은 허수아비에 줄 예상 피해와 기절, 과부하 위험을 계산해 보여 준다. | [WorldRuneHostPort](../../Assets/Scripts/World/Composition/WorldRuneHostPort.cs) · [RunePreviewSimulator](../../Assets/Scripts/World/Runes/RunePreviewSimulator.cs) · [GridRuneWorkshopPanel](../../Assets/Scripts/World/Presentation/GridRuneWorkshopPanel.cs) |
| 131 | 촉매·재각인·금기 각인<br>**재료 미등록** | 기질 변환, 슬롯 변화, 보너스·저주 잠금·파괴, 광물 결제와 무료권 처리가 있다. 기본 비용 품목인 deep-mineral은 데모 등록 품목에서 찾지 못했다. | [RuneWorkshopEngraving](../../Assets/Scripts/World/Runes/RuneWorkshopEngraving.cs) · [RuneDefaultCatalogFactory](../../Assets/Scripts/World/Content/Runes/RuneDefaultCatalogFactory.cs) |
| 132 | 유적·원정·의뢰 보상<br>**연결 미확인** | 기질·문양 추첨과 지급, 원정 보상 보관 및 의뢰 보상 코드가 있다. 데모에서 유적·원정지에 추첨표를 연결한 곳과 룬 보상을 쓰는 의뢰는 확인하지 못했다. | [ExpeditionMap.RuneDrops](../../Assets/Scripts/World/Expeditions/ExpeditionMap.RuneDrops.cs) · [QuestRuneRewardSO](../../Assets/Scripts/World/QuestsIntegration/QuestRuneRewardSO.cs) · [LocalExploration](../../Assets/Scripts/World/Exploration/LocalExploration.cs) |

<a id="group-18"></a>

## 18 포로·정보·세력

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 133 | 생포와 수감 | 무력화된 침공자나 원정에서 잡은 경비에게 감옥 자리를 확보한다. 호송 인력을 보내고 귀환 인계와 감옥 변경을 처리한다. | [CaptiveEscort](../../Assets/Scripts/World/Custody/CaptiveEscort.cs) · [WorldAdmissions](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) |
| 134 | 포로 생활과 전향 | 포로의 욕구·식사·치료와 작업장 노역을 진행한다. 회유·협박으로 정보를 얻거나 조건을 채워 전향·권속화를 시도한다. | [Captivity](../../Assets/Scripts/World/Custody/Captivity.cs) · [GridMembershipPanel](../../Assets/Scripts/World/Presentation/GridMembershipPanel.cs) |
| 135 | 주민 납치와 구조 | 적이 무력화된 주민을 운반해 외곽에서 귀환 부대에 인계한다. 운반 중단과 억류 상태, 후속 원정의 포로 구조와 귀환을 관리한다. | [DefenseHostileCapture](../../Assets/Scripts/World/Defense/DefenseHostileCapture.cs) · [TravelParties.Captivity](../../Assets/Scripts/World/Travel/TravelParties.Captivity.cs) |
| 136 | 정보 수집 | 손님 탐문·죄수 임무 탐문·정보 구매·현지 답사를 지원한다. 주민 접근과 면담 진행, 대금 지불, 중단과 재개를 처리한다. | [InformationOffice](../../Assets/Scripts/World/IntelligenceWork/InformationOffice.cs) · [GridInformationPanel](../../Assets/Scripts/World/Presentation/GridInformationPanel.cs) |
| 137 | 첩보와 관측 기록 | 출처와 유효 기간, 서로 다른 예측과 중복 보고를 관리한다. 알려진 거점, 목격한 부대의 마지막 위치와 관측 시점을 보여 준다. | [KnowledgeArchive](../../Assets/Scripts/World/Intelligence/KnowledgeArchive.cs) · [PartySighting](../../Assets/Scripts/World/Intelligence/PartySighting.cs) |
| 138 | 거점 세력과 목표 | 국가·소속·관계에 따라 거점과 부대의 역할이 달라진다. 거점 함락에 따른 지원 변화를 적용하고 주성 점령 목표를 별도로 판정한다. | [CampaignSimulation](../../Assets/Scripts/World/Campaign/CampaignSimulation.cs) · [GridWorld.Campaign](../../Assets/Scripts/World/Composition/GridWorld.Campaign.cs) |
| 139 | 적 거점 생산과 모집 | 요새마다 비축품·생산 진척·징집 여력을 관리한다. 병종별 훈련과 무기 확보를 거쳐 실제 주둔군에 편입한다. | [FortEconomy](../../Assets/Scripts/World/Expeditions/FortEconomy.cs) · [FortRecruitment](../../Assets/Scripts/World/Expeditions/FortRecruitment.cs) |
| 140 | 적 보급로 | 보급대가 물품을 운반하고 입고량과 손실을 남긴다. 경로 차단과 거점 점령은 다음 보급 출발에 영향을 준다. | [FortSupplyRoute](../../Assets/Scripts/World/Expeditions/FortSupplyRoute.cs) · [RaidOriginSupply](../../Assets/Scripts/World/Expeditions/RaidOriginSupply.cs) |

<a id="group-19"></a>

## 19 세계지도와 원정

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 141 | 육각 세계지도 | 평원·숲·구릉·산맥을 배치하고 거점을 연결한다. 데모 배치에는 동부 감시 요새·인간 주성·보급 요새와 주변 마을 두 곳이 있다. | [HexWorld](../../Assets/Scripts/World/WorldMap/HexWorld.cs) · [WorldMapGenerationSO](../../Assets/Scripts/World/CampaignAuthoring/WorldMapGenerationSO.cs) |
| 142 | 부대 여행 | 원정대·습격대·상단·손님·보급대와 생포된 주민의 명단, 목적지와 칸별 이동을 추적한다. 도착 인계와 목적지 변경을 지원한다. | [TravelParties](../../Assets/Scripts/World/Travel/TravelParties.cs) · [HexJourney](../../Assets/Scripts/World/Travel/HexJourney.cs) |
| 143 | 원정 준비 | 대원과 집결지, 보급품을 고른다. 실제 운반과 가방 용량을 확인하고 출정한다. 취소 시 예약과 이미 옮긴 물품을 정리한다. | [ExpeditionOutfitting](../../Assets/Scripts/World/Expeditions/ExpeditionOutfitting.cs) · [GridJourneySuppliesPanel](../../Assets/Scripts/World/Presentation/GridJourneySuppliesPanel.cs) |
| 144 | 여행 중 생존 | 이동과 현지 대기 중에도 식사·야영·휴식·치료를 진행한다. 인물별 가방의 물자와 실제 신체·욕구를 사용한다. | [JourneyCare](../../Assets/Scripts/World/JourneyCare/JourneyCare.cs) · [TravelParties.Rest](../../Assets/Scripts/World/Travel/TravelParties.Rest.cs) |
| 145 | 조우와 선택 | 같은 칸에 있거나 길에서 엇갈리는 부대를 감지한다. 관측·진영 관계에 따라 통과·후퇴·교역·교전 중 가능한 행동을 제시한다. | [EncounterDirector](../../Assets/Scripts/World/Encounters/EncounterDirector.cs) · [GridEncounterPanel](../../Assets/Scripts/World/Presentation/GridEncounterPanel.cs) |
| 146 | 야전 전투 | 조우에서 전장을 만들고 실제 대원을 배치한다. 이동·표적 선택·공격·철수와 승패·포획 후 여행 처리를 연결한다. | [BattlefieldSimulation](../../Assets/Scripts/World/Battlefields/BattlefieldSimulation.cs) · [GridBattlefieldScene](../../Assets/Scripts/World/Presentation/GridBattlefieldScene.cs) |
| 147 | 답사와 원정 지휘 | 목적지를 골라 답사하거나 이동한 뒤 현지에 대기한다. 이동을 계속하거나 요새에 진입해 직접 공략 또는 자동 공성을 진행한다. | [ExpeditionMap](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs) · [GridCampaignPanel](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs) |
| 148 | 요새 잠입과 점령 | 입구별 투입, 잠입·대기·돌격, 레버 조작과 개별 성문 열기, 경보와 저항, 점령에 필요한 지휘 작업을 처리한다. | [SiegeMember](../../Assets/Scripts/World/Expeditions/SiegeMember.cs) · [FortGate](../../Assets/Scripts/World/Expeditions/FortGate.cs) |
| 149 | 경비 생활과 순찰 | 경비가 초소와 순찰로를 지키고 시야 안의 상대를 발견한다. 식사와 수면 후 맡았던 초소로 돌아간다. | [FortGarrison](../../Assets/Scripts/World/Expeditions/FortGarrison.cs) · [FortGuardPost](../../Assets/Scripts/World/Expeditions/FortGuardPost.cs) |
| 150 | 전리품과 철수 | 식량고·무기고 상자에 접근해 남은 물품을 가방 한도만큼 가져간다. 패전 시 억류될 수 있으며 철수할 때는 투입 지점으로 돌아간다. | [ExpeditionMap.Containers](../../Assets/Scripts/World/Expeditions/ExpeditionMap.Containers.cs) · [FortContainer](../../Assets/Scripts/World/Expeditions/FortContainer.cs) |
| 151 | 전송진과 귀환 | 공략한 거점의 전이 지점을 해금한다. 출정 경유와 귀환에 사용하며 본거지에 도착하면 주민과 포로를 인계한다. | [TravelParties.Transfer](../../Assets/Scripts/World/Travel/TravelParties.Transfer.cs) · [ExpeditionMap](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs) |

<a id="group-20"></a>

## 20 화면·소리·저장

| 번호 | 시스템 | 구현 범위 | 대표 코드 |
|---:|---|---|---|
| 152 | 카메라와 선택 | 화면 이동·확대·축소, 한 명과 여러 명 선택, 인물 추적과 실행 중인 경로 표시를 지원한다. 우클릭으로 대상별 명령을 고른다. | [GridCameraNavigation](../../Assets/Scripts/World/Presentation/GridCameraNavigation.cs) · [GridMultiSelection](../../Assets/Scripts/World/Presentation/GridMultiSelection.cs) |
| 153 | 미니맵과 거점 지도 | 미니맵을 접고 펼치거나 M으로 큰 지도를 연다. 탐험 범위와 화면 위치·던전석·주요 표식을 보고 원하는 위치로 이동한다. | [LocalMapHud](../../Assets/Scripts/World/Presentation/LocalMapHud.cs) · [LocalMapMarkers](../../Assets/Scripts/World/Presentation/LocalMapMarkers.cs) |
| 154 | 인물과 시설 상세창 | 건강·부위·장비·특성·욕구·기분·관계·활동을 조회한다. 시설별로 재고·제작·좌석·정비와 사용 가능한 설정을 표시한다. | [GridCharacterInspector](../../Assets/Scripts/World/Presentation/GridCharacterInspector.cs) · [GridFacilityPanel](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs) |
| 155 | 거점 현황과 알림 | 물품별 재고와 고정 목록, 분류 펼침, 식품 보존 경고, 영입 제안, 침공 소식, 탐험 발견과 통로 단절을 표시한다. | [GridColonyHud](../../Assets/Scripts/World/Presentation/GridColonyHud.cs) · [ColonyStockWindow](../../Assets/Scripts/World/Presentation/ColonyStockWindow.cs) · [GridEventNotifications](../../Assets/Scripts/World/Presentation/GridEventNotifications.cs) |
| 156 | 지형과 환경 표현 | 지표·동굴·건물 경계와 계단, 조명·그림자, 비·눈과 수면, 지하 어둠 및 가림을 겹쳐 그린다. 실내외 풍경과 생물 표현을 포함한다. | [DungeonTerrainView](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs) · [DungeonLightingView](../../Assets/Scripts/World/Presentation/DungeonLightingView.cs) |
| 157 | 캐릭터 외형과 동작 | 체형·종족·장식과 의복 레이어, 염색, 옷의 손상·젖음, 걷기·수영·운반·식사 자세와 표정·대화 말풍선을 표시한다. | [CharacterSpriteBatch](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs) · [GridCharacterDyePanel](../../Assets/Scripts/World/Presentation/GridCharacterDyePanel.cs) |
| 158 | 작업과 교전 연출 | 장비와 소품, 작업물·접시·낚싯줄, 화염과 입자, 발사체·명중 효과, 승리·패배 시 카메라와 던전석 파괴 연출을 제공한다. | [WeaponShotEffects](../../Assets/Scripts/World/Presentation/WeaponShotEffects.cs) · [FacilitySpriteView](../../Assets/Scripts/World/Presentation/FacilitySpriteView.cs) |
| 159 | 음향과 음악 | 낮·밤·비·동굴 환경음과 건설·사건 효과음을 재생한다. 평시와 습격 음악, 카메라 거리·확대율·실내 여부에 따른 소리를 조절한다. | [WorldAudioController](../../Assets/Scripts/World/Presentation/WorldAudioController.cs) · [GridView](../../Assets/Scripts/World/Presentation/GridView.cs) |
| 160 | 저장 파일 관리 | 저장 선택·덮어쓰기 확인, 시작 기록과 현재 상태의 보관, 임시 파일 검사와 직전 정상본 백업, 이어 하기를 지원한다. | [DemoSaveFile](../../Assets/Scripts/World/SaveFiles/DemoSaveFile.cs) · [GridWorldPersistence](../../Assets/Scripts/World/SaveFiles/GridWorldPersistence.cs) |
| 161 | 월드 복원 | 신체·소유·재고·예약·작업·환경·원정·전투·의뢰와 룬의 상태를 복원한다. 방·경로·회로처럼 다시 계산할 값은 재구성한다. 현재 저장 버전은 126이고 복원 코드는 125도 허용한다. | [WorldCheckpoint](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs) · [GridWorldSaveData](../../Assets/Scripts/World/Persistence/GridWorldSaveData.cs) |
