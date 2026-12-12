# 월드 Runtime 원본 125개 파일의 소유권

이번 분리에서 추적한 61개 파일의 호출 경로와 현재 어셈블리는 [월드 조립과 도메인 소유권](../architecture/world-composition-callers.md)에 있다. 아래 수치와 설명은 이전 분리 시점의 기록이다.

2026-11-21 작업 시작 때 Unity가 `DungeonStory.World.Runtime`에 포함한 C# 파일 125개를 원래 스크립트 GUID로 대조했다. 그중 71개 GUID의 파일은 다른 어셈블리에 있고 54개는 Runtime에 있다. 분리 과정에서 생긴 새 파일까지 포함하면 현재 Runtime은 57개다. 아래 추적표에는 원본 하나당 한 행만 두고, 한 파일의 타입을 여러 모듈로 나눈 사례는 별도 표에 적었다.

원본 집합은 로컬 QA 기록 `Artifacts/QA/RuntimeOwnership20261121/baseline.json`에서 가져왔다. 현재 위치는 C# 파일의 `.meta` GUID로 찾고, 소속은 가장 가까운 `.asmdef` 또는 `.asmref`의 대상에서 읽었다. 분리 전 Roslyn 심볼 참조에서 찾은 호출을 출발점으로 현재 명령의 구현과 직접 호출자를 확인했다. 어셈블리 이름에는 공통 접두사 `DungeonStory.World.`를 생략했다.

## 원본 파일의 현재 분포

| 현재 어셈블리 | 원본 GUID 파일 수 | 현재 월드 C# 파일 수 |
|---|---:|---:|
| [Runtime](../../Assets/Scripts/World/Composition/DungeonStory.World.Composition.asmdef) | 54 | 57 |
| [Actors](../../Assets/Scripts/World/Actors/DungeonStory.World.Actors.asmdef) | 7 | 21 |
| [Construction](../../Assets/Scripts/World/Construction/Sites/DungeonStory.World.Construction.asmdef) | 2 | 3 |
| [Construction.Authoring](../../Assets/Scripts/World/Content/Construction/DungeonStory.World.Construction.Authoring.asmdef) | 3 | 4 |
| [ContentDefinitions](../../Assets/Scripts/World/Content/Shared/DungeonStory.World.ContentDefinitions.asmdef) | 5 | 10 |
| [Custody](../../Assets/Scripts/World/Custody/DungeonStory.World.Custody.asmdef) | 2 | 3 |
| [Defense](../../Assets/Scripts/World/Defense/DungeonStory.World.Defense.asmdef) | 6 | 7 |
| [Defense.Authoring](../../Assets/Scripts/World/Content/Defense/DungeonStory.World.Defense.Authoring.asmdef) | 17 | 17 |
| [FacilityNetworks](../../Assets/Scripts/World/FacilityNetworks/DungeonStory.World.FacilityNetworks.asmdef) | 1 | 3 |
| [Grid](../../Assets/Scripts/World/Spatial/DungeonStory.World.Grid.asmdef) | 1 | 29 |
| [Hauling](../../Assets/Scripts/World/Hauling/DungeonStory.World.Hauling.asmdef) | 0 | 2 |
| [Inventory](../../Assets/Scripts/World/Inventory/DungeonStory.World.Inventory.asmdef) | 1 | 7 |
| [Medicine](../../Assets/Scripts/World/Medicine/DungeonStory.World.Medicine.asmdef) | 5 | 9 |
| [Residents](../../Assets/Scripts/World/Residents/DungeonStory.World.Residents.asmdef) | 18 | 71 |
| [Shops](../../Assets/Scripts/World/Shops/DungeonStory.World.Shops.asmdef) | 3 | 11 |

Runtime의 57개 중 이번 원본 집합에 없던 세 파일은 [ConstructionSupply](../../Assets/Scripts/World/Construction/ConstructionSupply.cs), [RaidFacilityAccess](../../Assets/Scripts/World/Industry/RaidFacilityAccess.cs), [CustodyAccess](../../Assets/Scripts/World/Composition/CustodyAccess.cs)다. 각각 시설 창고, 습격 표적, 감옥·호위 인부의 접근을 연결한다. 세 번째 열은 해당 어셈블리에 편입된 기존 파일과 새로 추가한 파일까지 센다. 원본 GUID 파일을 하나도 받지 않은 모듈도 새 타입을 가져갈 수 있다. 예를 들어 Hauling은 원본 GUID를 받은 파일 없이 경로와 경유지 선택 규칙을 가져갔다.

분리 전 Roslyn 심볼 참조표에는 Captivity → FacilityNode.ContainsWorkCell·AdvancePrisonWork, WardDelivery → ConstructionWorker.FreeCarryUnits·CollectAdditionalCareMaterial, WorldContentCatalogSO → BodyPlanSO.SupportsImplant·Compile이 있었다. 이 세 경계에서 현재 호출 권한은 각각 감옥 노역 계약, 재료를 운반하는 인부, 신체 정의 컴파일로 나뉜다. 아래 표의 링크는 이동 뒤 구현이다.

## 한 파일에서 갈라진 책임과 호출 권한

| 시작 파일·기능 | 현재 호출 경로와 보존할 경계 | 구현 |
|---|---|---|
| BuildSpecification · ConstructionSite | ConstructionSite<TBlueprint>가 IConstructionBlueprint에서 공정과 점유 형상을 받고, 자격을 검사한 뒤 현장 재료와 진척을 함께 변경한다. 현장과 달리 창고 공급처는 Runtime의 ConstructionSupply가 시설의 픽업 권한에 연결한다. 작성 조건과 공정 SO는 Construction.Authoring에서 정의를 만든다. | [ConstructionSite](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs) · [BuildSpecification](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs) · [ConstructionSupply](../../Assets/Scripts/World/Construction/ConstructionSupply.cs) · [ConstructionStageSO](../../Assets/Scripts/World/Content/Construction/ConstructionStageSO.cs) |
| GroundResourceField · ConstructionSnapshots | Runtime의 GroundResourceField는 채집 주문·진척·산출을 확정하고 작업자 경험과 월드 변경을 알린다. Construction의 GroundStock은 셀·품목별 더미를 만들고 마지막 물량이 나가면 더미를 지운다. GroundPickup은 해당 더미가 발급한 예약만 인수하거나 해제한다. 바닥에 실제로 있는 수량은 각 더미의 StockInventory가 소유한다. | [GroundResourceField](../../Assets/Scripts/World/Construction/GroundResourceField.cs) · [GroundStock](../../Assets/Scripts/World/Construction/Sites/GroundStock.cs) · [StockInventory](../../Assets/Scripts/World/Inventory/StockInventory.cs) |
| FacilityInventory · 가방·창고·공정 | 건설 현장은 TransferPort로 물품을 넘기거나 회수한다. 창고가 발급한 예약은 해당 재고에서만 확정된다. 시설 레시피는 시설이 생성 때 받은 StockExchange로 재료 소비와 제품 입고를 함께 수행한다. | [ConstructionSite](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs) · [SupplyPickupAccess](../../Assets/Scripts/World/Industry/SupplyPickupAccess.cs) · [StockInventory](../../Assets/Scripts/World/Inventory/StockInventory.cs) · [StockReservation](../../Assets/Scripts/World/Inventory/StockReservation.cs) · [StockExchange](../../Assets/Scripts/World/Inventory/StockExchange.cs) · [FacilityOperation](../../Assets/Scripts/World/Industry/FacilityOperation.cs) |
| FacilityFluidStock · 유체 배관 | MaterialTransport가 이번 틱에 받을 수량과 배관 방향을 결정한다. FluidStock이 현재 종류·용량·원산지·수질을 검사하며 유효한 선두 물량만 차감한다. | [MaterialTransport](../../Assets/Scripts/World/Industry/MaterialTransport.cs) · [FluidStock](../../Assets/Scripts/World/Inventory/FluidStock.cs) |
| NearbyHaulPlanner · GroundHauling · WardDelivery | Runtime이 실제 공급처·환자·인부와 통행 비용을 후보로 제공한다. HaulPlanner가 경로와 추가 경유지를 고르고, 운반 예약은 HaulBooking이 소유자의 명령으로 확보·해제한다. | [NearbyHaulPlanner](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs) · [GroundHauling](../../Assets/Scripts/World/Construction/GroundHauling.cs) · [WardDelivery](../../Assets/Scripts/World/MedicalCare/WardDelivery.cs) · [HaulPlanner](../../Assets/Scripts/World/Hauling/HaulPlanner.cs) · [HaulBooking](../../Assets/Scripts/World/Hauling/HaulBooking.cs) |
| FacilityDefinition · FacilityNode · FacilityConnections | 시설 정의와 설치 노드가 담당하던 단자 형상·방향·이웃·전력 배분은 네트워크가 소유한다. 건설은 점유를 예약하고 완공 시 회로에 연결한다. 노드는 실제 공급 비율을 읽어 생산과 방출을 계산한다. | [FacilityDefinition](../../Assets/Scripts/World/Industry/FacilityDefinition.cs) · [FacilityNode](../../Assets/Scripts/World/Industry/FacilityNode.cs) · [FacilityConnections](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs) · [FacilityNetworkLayout](../../Assets/Scripts/World/FacilityNetworks/FacilityNetworkLayout.cs) · [FacilityNetworkNode](../../Assets/Scripts/World/FacilityNetworks/FacilityNetworkNode.cs) |
| DefenseSystem · DefenseRaidMissions | 방어 도메인이 탐지·표적·발사·습격을 진행한다. IRaidFacilities로 설치된 표적을 확인하고 채취한 전리품을 IRaidLootGround에 내려놓는다. 월드는 시설 설치·철거·틱·저장 순서를 DefenseSimulation에 전달한다. | [DefenseSystem](../../Assets/Scripts/World/Defense/DefenseSystem.cs) · [DefenseSimulation](../../Assets/Scripts/World/Defense/DefenseSimulation.cs) · [RaidFacilityAccess](../../Assets/Scripts/World/Industry/RaidFacilityAccess.cs) · [DefenseCheckpoint](../../Assets/Scripts/World/Defense/DefenseCheckpoint.cs) |
| CaptiveEscort · Captivity · WorldAdmissions | CustodySimulation이 수감·호위·심문 상태를 바꾼다. ICustodyAccess가 유효한 감옥과 호위 인부만 제공한다. 수감자에서 주민으로 전환할 때 월드가 기존 신원·몸·장비를 인계한다. | [CustodyContracts](../../Assets/Scripts/World/Custody/CustodyContracts.cs) · [Captivity](../../Assets/Scripts/World/Custody/Captivity.cs) · [CaptiveEscort](../../Assets/Scripts/World/Custody/CaptiveEscort.cs) · [CustodyAccess](../../Assets/Scripts/World/Composition/CustodyAccess.cs) · [WorldAdmissions](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) |
| MedicalOperations · 의료 SO | MedicalProcedure가 환자와 슬롯을 검사하고 MedicalTreatment가 치료 진행·중단·효과를 맡는다. 재료를 쓰는 완료는 StockReservation에서 담당자·단일 품목·수량 1이 맞아야 효과를 적용하고 소비한다. 인부·병상·재료를 배정하고 저장된 주문과 다시 연결하는 작업은 월드 의료 조립부가 담당한다. | [MedicalOperations](../../Assets/Scripts/World/MedicalCare/MedicalOperations.cs) · [MedicalProcedure](../../Assets/Scripts/World/Medicine/MedicalProcedure.cs) · [MedicalTreatment](../../Assets/Scripts/World/Medicine/MedicalTreatment.cs) · [MedicalEffect](../../Assets/Scripts/World/Medicine/MedicalEffect.cs) · [CareSupplyTrip](../../Assets/Scripts/World/MedicalCare/CareSupplyTrip.cs) |
| BuildSpecification · CharacterPerformance · BodyCapacityFactor | 인부 자격과 능력 계산은 Actors에 둔다. 주민·신체 정의를 참조하는 저작 계산은 BodyContentCompiler가 수행한다. 건설이 자격을 확인한 뒤 공정에서 소비할 물량과 작업 진척을 정한다. | [BuilderQualifications](../../Assets/Scripts/World/Actors/BuilderQualifications.cs) · [CharacterPerformance](../../Assets/Scripts/World/Actors/CharacterPerformance.cs) · [BodyCapacityFactor](../../Assets/Scripts/World/Actors/BodyCapacityFactor.cs) · [BodyContentCompiler](../../Assets/Scripts/World/Residents/Content/BodyContentCompiler.cs) · [BuildSpecification](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs) |
| Patronage · WorldAdmissions | 후원객의 인연·선물·다시 방문할 조건은 Shops가 관리한다. 월드는 후원객과 침입자에 서로 다른 방문 계약을 전달하고, 같은 신원에 연결된 몸·장비·소속을 확인한다. | [Patronage](../../Assets/Scripts/World/Shops/Patronage.cs) · [WorldAdmissions](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) · [DungeonKin](../../Assets/Scripts/World/Actors/DungeonKin.cs) |
| WorldContentCatalogSO · 기능 SO | 카탈로그가 등록 관계를 조립한다. 공통 품목·통행·유체 ID, 주민 신체, 방어 정책, 의료 효과, 후원 규칙은 사용하는 도메인의 작성 경계에서 검증한다. 기존 시설 기능 SO는 FacilityFeatures에서 한 정의로 통합한다. | [WorldContentCatalogSO](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs) · [WorldItemSO](../../Assets/Scripts/World/Content/Shared/WorldItemSO.cs) · [InvaderBlueprintSO](../../Assets/Scripts/World/Content/Defense/InvaderBlueprintSO.cs) · [SurgerySO](../../Assets/Scripts/World/Medicine/SurgerySO.cs) · [PatronageSettingsSO](../../Assets/Scripts/World/Shops/Content/PatronageSettingsSO.cs) · [FacilityFeatureSO](../../Assets/Scripts/World/Content/Facilities/FacilityFeatureSO.cs) |

## Runtime에 남은 변경 권한

- **현장과 인부.** Runtime의 ConstructionSystem은 점유를 예약하고 인부 배정·중단·이동을 조정한다. 공정 진척과 현장 소비는 ConstructionSite<TBlueprint>에 요청한다. 주민 일과·환자 구조·호위가 같은 인부를 사용할 수 있어 현재 배정과 반납을 한곳에서 확인한다. 가방과 창고의 물품 변경은 재고 명령으로, 경유지 비교는 운반 정책으로 보낸다.
- **시설 운영.** 시설은 배치·철거, 좌석 점유, 레시피 진행, 보충 목표와 환경 출력의 생산자를 보유한다. 좌석과 음식, 공정과 유체, 보충 목적지와 실제 설치 노드가 함께 유효해야 명령이 성립한다. 공정 정의·시설 기능·운송 조정은 여전히 같은 Runtime 어셈블리의 내부 타입을 참조한다.
- **인계·저장.** 의료 배정·구조·역할 전환과 전체 복원은 환자나 방문객의 신원, 인부, 병상, 물품을 한 건으로 묶는다. 세계는 각 소유자의 명령을 호출하고 순서를 정한다. 시설·건설 저장 형식에도 각 도메인 사이의 예약 소유자와 실제 설치 ID가 남는다.
- **작성.** 시설 설계도의 공정·조건·공통 기능 입력과 월드 카탈로그는 같은 등록 과정에 묶여 있다. 여러 모듈의 정의를 함께 등록해야 하는 시설 기능 SO와 달리 공정 및 배치 조건 SO는 Construction.Authoring에서 Construction의 정의를 만든다.

## 원본별 추적표

각 소제목은 원본 경로 `Assets/Scripts/World/` 아래의 폴더다. 링크는 현재 소스로 이동한다. **현재 소속**은 해당 GUID를 보유한 파일의 어셈블리이고, **책임과 호출**은 파일 밖으로 옮긴 권한까지 설명한다.

### Construction · 13개

| 원본 파일 | 현재 소속 · 파일 | 책임과 호출 |
|---|---|---|
| `BuildSpecification.cs` | [Construction / BuildSpecification](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs) | 공정별 재료·시간·필요 자격을 정의한다. 배치 조건은 IBuildLocationQueries로 방과 포트만 조회하고, 시설은 IConstructionBlueprint로 접근한다. |
| `ConstructionPorts.cs` | [Runtime / ConstructionPorts](../../Assets/Scripts/World/Construction/ConstructionPorts.cs) | 현장 점유·완공·해제·품목 규칙을 계약으로 구분한다. ConstructionSystem이 GridWorld와 시설 조립부에 필요한 명령만 요청한다. |
| `ConstructionSite.cs` | [Construction / ConstructionSite](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs) | ConstructionSite가 미납량·단계·작업량을 변경한다. 가방에서는 TransferPort만 받아 납품·회수하고, 현장 소유 재고에서 실제 소비한다. |
| `ConstructionSnapshots.cs` | [Runtime / ConstructionSnapshots](../../Assets/Scripts/World/Construction/ConstructionSnapshots.cs) | 현장·야적장·채집원 조회값을 만든다. 공정과 작업량에서 소비량을 읽고, 바닥 물자 조회값 GroundPileSnapshot은 Construction의 GroundStock에 둔다. |
| `ConstructionSystem.cs` | [Runtime / ConstructionSystem](../../Assets/Scripts/World/Construction/ConstructionSystem.cs) | 공간 점유와 시설 포트 예약이 모두 맞아야 현장을 등록한다. 완공·취소 시 작업 배정과 시설 전환을 함께 조정한다. |
| `ConstructionWorkforce.cs` | [Runtime / ConstructionWorkforce](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs) | 작업자 배정·단계와 이동을 진행한다. 배송 계약은 HaulBooking, 가방 수량은 StockInventory, 액터의 논리 위치는 WorldActor가 바꾼다. |
| `EscortWorker.cs` | [Runtime / EscortWorker](../../Assets/Scripts/World/Construction/EscortWorker.cs) | 이미 확보한 호위 인부의 이동·걸음 동기화·해제만 제공한다. 포로의 상태 전이는 Custody가 맡는다. |
| `GroundHauling.cs` | [Runtime / GroundHauling](../../Assets/Scripts/World/Construction/GroundHauling.cs) | 바닥 더미와 가용 인부를 경로 후보로 제공하고 선택된 인부에게 픽업을 요청한다. 경로 후보의 비용 비교는 HaulPlanner가 한다. |
| `GroundResourceField.cs` | [Runtime / GroundResourceField](../../Assets/Scripts/World/Construction/GroundResourceField.cs) | 채집 주문과 작업량을 실제 산출량으로 바꾸고 GroundStock에 입고한다. 셀·품목별 더미 수명은 Construction, 더미 속 수량·예약은 Inventory가 관리한다. |
| `NearbyHaulPlanner.cs` | [Runtime / NearbyHaulPlanner](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs) | 현장과 시설의 수요·가방 여유·접근 가능한 셀을 후보로 제공한다. 추가 경유지 비교와 우회 허용량은 Hauling에서 계산한다. |
| `ResidentRescueCarry.cs` | [Runtime / ResidentRescueCarry](../../Assets/Scripts/World/Construction/ResidentRescueCarry.cs) | 구조 인부와 환자가 같은 걸음을 완료하도록 이동을 조정하고 작업 종료 시 인부를 반환한다. |
| `ResidentWorkAccess.cs` | [Runtime / ResidentWorkAccess](../../Assets/Scripts/World/Construction/ResidentWorkAccess.cs) | 주민 일과에서 작업 배정·중단·대피 이동을 요청받는다. 실제 인부와 시설 접근 위치를 시설·건설에서 구한다. |
| `WorkerNavigation.cs` | [Runtime / WorkerNavigation](../../Assets/Scripts/World/Construction/WorkerNavigation.cs) | 작업자의 경로·문 통과·상호작용 위치를 관리하고 논리 이동 완료를 액터에 요청한다. 경로 비용과 실제 목적지 수명은 공간 조회로 확인한다. |

### Content · 71개

| 원본 파일 | 현재 소속 · 파일 | 책임과 호출 |
|---|---|---|
| `BodyAgingSO.cs` | [Residents / BodyAgingSO](../../Assets/Scripts/World/Residents/Content/BodyAgingSO.cs) | 신체 계획의 연령 구간과 능력 변화를 컴파일한다. |
| `BodyCapacityFactorSO.cs` | [Residents / BodyCapacityFactorSO](../../Assets/Scripts/World/Residents/Content/BodyCapacityFactorSO.cs) | 효율식의 신체 기여 항목이 대상 신체 계획에서 계산 가능한지 검사한다. |
| `BodyCapacityInputsSO.cs` | [Residents / BodyCapacityInputsSO](../../Assets/Scripts/World/Residents/Content/BodyCapacityInputsSO.cs) | 능력 입력을 신체 계획에 등록된 능력과 연결해 효율식의 입력을 만든다. |
| `BodyCapacitySO.cs` | [Residents / BodyCapacitySO](../../Assets/Scripts/World/Residents/Content/BodyCapacitySO.cs) | 신체 능력의 안정 ID를 제공한다. 신체 계획과 효율식이 같은 정의를 참조한다. |
| `BodyImplantSO.cs` | [Residents / BodyImplantSO](../../Assets/Scripts/World/Residents/Content/BodyImplantSO.cs) | 임플란트의 능력 기여를 신체 정의로 변환한다. 장착 여부는 개별 신체가 보유한다. |
| `BodyPartSO.cs` | [Residents / BodyPartSO](../../Assets/Scripts/World/Residents/Content/BodyPartSO.cs) | 부위의 능력 기여를 컴파일한다. 여러 신체 슬롯에서 부위 정의를 공유할 수 있다. |
| `BodyPhysiologySO.cs` | [Residents / BodyPhysiologySO](../../Assets/Scripts/World/Residents/Content/BodyPhysiologySO.cs) | 신체 계획의 능력표를 기준으로 생리 규칙을 만든다. |
| `BodyPlanSO.cs` | [Residents / BodyPlanSO](../../Assets/Scripts/World/Residents/Content/BodyPlanSO.cs) | 부위·슬롯·욕구 부담·질병·회복 규칙을 조립하고 참조를 확인한다. 의료에서는 이 정의로 임플란트 호환성을 검사한다. |
| `BodySlotSO.cs` | [Residents / BodySlotSO](../../Assets/Scripts/World/Residents/Content/BodySlotSO.cs) | 신체 슬롯과 대응 부위를 연결한다. 부상이나 장착 상태는 액터별로 관리한다. |
| `BodyWoundMendingSO.cs` | [Residents / BodyWoundMendingSO](../../Assets/Scripts/World/Residents/Content/BodyWoundMendingSO.cs) | 상처 회복 규칙을 컴파일하고 적용할 성능식을 확인한다. |
| `BuildConditionSO.cs` | [Construction.Authoring / BuildConditionSO](../../Assets/Scripts/World/Content/Construction/BuildConditionSO.cs) | 시설 설계도가 선택한 배치 조건을 IBuildCondition으로 변환한다. |
| `BuilderProfileSO.cs` | [Actors / BuilderProfileSO](../../Assets/Scripts/World/Actors/Content/BuilderProfileSO.cs) | 작업 자격과 인부 프로필을 만든다. 프로필을 갖춘 액터의 실제 현장 배정은 건설에서 결정한다. |
| `CharacterPerformanceSO.cs` | [Residents / CharacterPerformanceSO](../../Assets/Scripts/World/Residents/Content/CharacterPerformanceSO.cs) | 신체 기여·숙련·작업 조건을 CharacterPerformance로 컴파일한다. |
| `ConnectedBuildConditionSO.cs` | [Construction.Authoring / ConnectedBuildConditionSO](../../Assets/Scripts/World/Content/Construction/ConnectedBuildConditionSO.cs) | 설계도가 요구하는 연결 매체와 방향을 건설 배치 조건으로 변환한다. |
| `ConstructionSkillSO.cs` | [Actors / ConstructionSkillSO](../../Assets/Scripts/World/Actors/Content/ConstructionSkillSO.cs) | 작업 자격의 안정 ID를 제공한다. 인부 프로필과 공정이 같은 정의를 참조한다. |
| `ConstructionStageSO.cs` | [Construction.Authoring / ConstructionStageSO](../../Assets/Scripts/World/Content/Construction/ConstructionStageSO.cs) | 공정 재료·시간·필요 작업 자격을 ConstructionStage로 컴파일한다. |
| `CoreSiegeObjectiveSO.cs` | [Defense.Authoring / CoreSiegeObjectiveSO](../../Assets/Scripts/World/Content/Defense/CoreSiegeObjectiveSO.cs) | 핵심 시설 공격의 목표 정의를 만든다. 실제 피해 확정은 습격이 확보한 시설 계약에 요청한다. |
| `DefenseActivatingTargetSO.cs` | [Defense.Authoring / DefenseActivatingTargetSO](../../Assets/Scripts/World/Content/Defense/DefenseActivatingTargetSO.cs) | 감지기를 발동한 침입자를 겨냥하는 표적 정책을 만든다. |
| `DefenseAllTargetsSO.cs` | [Defense.Authoring / DefenseAllTargetsSO](../../Assets/Scripts/World/Content/Defense/DefenseAllTargetsSO.cs) | 범위에 들어온 모든 유효 표적을 고르는 정책을 만든다. |
| `DefenseAttackSO.cs` | [Defense.Authoring / DefenseAttackSO](../../Assets/Scripts/World/Content/Defense/DefenseAttackSO.cs) | 공격 정의를 컴파일해 무기의 사격 설정에 전달한다. |
| `DefenseEntrySO.cs` | [Defense.Authoring / DefenseEntrySO](../../Assets/Scripts/World/Content/Defense/DefenseEntrySO.cs) | 범위 진입 시 발동하는 조건을 만든다. |
| `DefenseFrontmostTargetSO.cs` | [Defense.Authoring / DefenseFrontmostTargetSO](../../Assets/Scripts/World/Content/Defense/DefenseFrontmostTargetSO.cs) | 목표까지 진행한 거리를 사용하는 표적 우선순위를 만든다. |
| `DefenseNearestTargetSO.cs` | [Defense.Authoring / DefenseNearestTargetSO](../../Assets/Scripts/World/Content/Defense/DefenseNearestTargetSO.cs) | 방어 시설과 표적 사이의 거리를 사용하는 우선순위를 만든다. |
| `DefensePolicySO.cs` | [Defense.Authoring / DefensePolicySO](../../Assets/Scripts/World/Content/Defense/DefensePolicySO.cs) | 범위·발동 조건·표적 선택을 별개의 방어 정책으로 컴파일하는 작성 계약을 제공한다. |
| `DefensePresenceSO.cs` | [Defense.Authoring / DefensePresenceSO](../../Assets/Scripts/World/Content/Defense/DefensePresenceSO.cs) | 감지 범위 안에 표적이 머무는 동안의 발동 조건을 만든다. |
| `DefenseRectangleSO.cs` | [Defense.Authoring / DefenseRectangleSO](../../Assets/Scripts/World/Content/Defense/DefenseRectangleSO.cs) | 설정된 직사각형 감지 범위를 방어 규칙으로 컴파일한다. |
| `DefenseRoomSO.cs` | [Defense.Authoring / DefenseRoomSO](../../Assets/Scripts/World/Content/Defense/DefenseRoomSO.cs) | 시설이 있는 방을 대상으로 하는 감지 범위를 만든다. |
| `DefenseSensorSO.cs` | [Defense.Authoring / DefenseSensorSO](../../Assets/Scripts/World/Content/Defense/DefenseSensorSO.cs) | 시설 중심의 원형 감지 반경을 DefenseArea로 컴파일한다. |
| `DiningMenuSO.cs` | [Runtime / DiningMenuSO](../../Assets/Scripts/World/Content/Facilities/DiningMenuSO.cs) | 시설 레시피가 집계 재료를 쓰고 접시 하나를 만드는지 확인한 뒤 가격·식사 시간과 메뉴를 묶는다. |
| `DoorAccessSO.cs` | [ContentDefinitions / DoorAccessSO](../../Assets/Scripts/World/Content/Shared/DoorAccessSO.cs) | 문 통행 등급을 나타내는 정의다. 경로 프로필에서 문 통행 정책으로 연결한다. |
| `DressWoundEffectSO.cs` | [Medicine / DressWoundEffectSO](../../Assets/Scripts/World/Medicine/DressWoundEffectSO.cs) | 드레싱 효과를 의료 명령으로 컴파일한다. 환자의 상처에 적용하는 시점은 치료가 결정한다. |
| `DungeonOriginSO.cs` | [Shops / DungeonOriginSO](../../Assets/Scripts/World/Shops/Content/DungeonOriginSO.cs) | 후원객과 인연 설정에서 참조할 출신 정의를 제공한다. |
| `FacilityBeltSortingSO.cs` | [Runtime / FacilityBeltSortingSO](../../Assets/Scripts/World/Content/Facilities/FacilityBeltSortingSO.cs) | 시설 설계도의 운송 기능에 품목 필터와 분기 방향을 설정한다. |
| `FacilityBlueprintSO.cs` | [Runtime / FacilityBlueprintSO](../../Assets/Scripts/World/Content/Facilities/FacilityBlueprintSO.cs) | 공정·포트·재고·좌석 등 선택한 기능을 하나의 시설 정의로 등록한다. |
| `FacilityCoreSO.cs` | [Runtime / FacilityCoreSO](../../Assets/Scripts/World/Content/Facilities/FacilityCoreSO.cs) | 핵심 시설의 내구도 설정을 시설 정의에 전달한다. 현재 내구도는 설치한 노드에 둔다. |
| `FacilityEmissionSO.cs` | [Runtime / FacilityEmissionSO](../../Assets/Scripts/World/Content/Facilities/FacilityEmissionSO.cs) | 채널·세기·범위·발동 시점을 시설 환경 출력으로 컴파일한다. 실제 출력은 해당 노드의 전력과 가동량을 읽는다. |
| `FacilityFeatureSO.cs` | [Runtime / FacilityFeatureSO](../../Assets/Scripts/World/Content/Facilities/FacilityFeatureSO.cs) | 기능 SO의 Apply 계약과 시설 조립 중인 FacilityFeatures를 갖는다. 중복 기능과 작성 관계를 이 경계에서 확인한다. |
| `FacilityFluidIntakeSO.cs` | [Runtime / FacilityFluidIntakeSO](../../Assets/Scripts/World/Content/Facilities/FacilityFluidIntakeSO.cs) | 종류·원산지·품질 정의를 확인해 FluidIntake를 만든다. 실제 물량 수용과 이전은 FluidStock에서 결정한다. |
| `FacilityInteractionSO.cs` | [Runtime / FacilityInteractionSO](../../Assets/Scripts/World/Content/Facilities/FacilityInteractionSO.cs) | 상호작용의 종류·요구 물자·사용 조건을 시설 정의에 넣는다. |
| `FacilityInventorySO.cs` | [Runtime / FacilityInventorySO](../../Assets/Scripts/World/Content/Facilities/FacilityInventorySO.cs) | 시설의 용량·허용 품목·보급 조건을 조립한다. 실제 창고 수량과 예약은 Inventory가 변경한다. |
| `FacilityKitchenSO.cs` | [Runtime / FacilityKitchenSO](../../Assets/Scripts/World/Content/Facilities/FacilityKitchenSO.cs) | 시설 설계도에 메뉴와 KitchenRecipes를 연결해 주문·뷔페 설정을 검증한다. |
| `FacilityPowerSO.cs` | [Runtime / FacilityPowerSO](../../Assets/Scripts/World/Content/Facilities/FacilityPowerSO.cs) | 발전·수요·우선순위와 연료 관계를 시설 정의에 전달한다. |
| `FacilityPrisonSO.cs` | [Runtime / FacilityPrisonSO](../../Assets/Scripts/World/Content/Facilities/FacilityPrisonSO.cs) | 수용·심문·노역 설정을 시설에 연결한다. 포로 상태는 Custody, 생산 재료는 시설 재고가 관리한다. |
| `FacilityRecipeSO.cs` | [Runtime / FacilityRecipeSO](../../Assets/Scripts/World/Content/Facilities/FacilityRecipeSO.cs) | 재료·제품·유체와 작업 시간을 시설 레시피로 변환해 설계도에 넣는다. |
| `FacilitySeatsSO.cs` | [Runtime / FacilitySeatsSO](../../Assets/Scripts/World/Content/Facilities/FacilitySeatsSO.cs) | 설계도의 좌석 수를 정한다. 실제 좌석 점유·해제는 설치된 시설에 요청한다. |
| `FacilityTurretSO.cs` | [Runtime / FacilityTurretSO](../../Assets/Scripts/World/Content/Facilities/FacilityTurretSO.cs) | 방어 정책과 공격 정의로 무기를 조립하고 설계도에 연결한다. 설치 후 표적 선택·사격은 Defense가 담당한다. |
| `FitImplantEffectSO.cs` | [Medicine / FitImplantEffectSO](../../Assets/Scripts/World/Medicine/FitImplantEffectSO.cs) | 시술에서 선택한 임플란트를 장착 효과로 변환하고 신체와의 호환성을 검사한다. |
| `FluidOriginSO.cs` | [ContentDefinitions / FluidOriginSO](../../Assets/Scripts/World/Content/Shared/FluidOriginSO.cs) | 유체 원산지 ID를 제공한다. 공급원과 유입 필터가 같은 정의를 참조한다. |
| `FluidQualitySO.cs` | [ContentDefinitions / FluidQualitySO](../../Assets/Scripts/World/Content/Shared/FluidQualitySO.cs) | 수질 ID를 제공한다. 수질이 다른 유체 물량의 실제 순서는 FluidStock에 남는다. |
| `GasExposureTriggerSO.cs` | [Residents / GasExposureTriggerSO](../../Assets/Scripts/World/Residents/Content/GasExposureTriggerSO.cs) | 가스 채널에서 읽은 노출을 질병 발동 조건에 연결한다. |
| `IllnessTriggerSO.cs` | [Residents / IllnessTriggerSO](../../Assets/Scripts/World/Residents/Content/IllnessTriggerSO.cs) | 질병 발동 조건을 신체 정의에 연결하는 작성 계약이다. |
| `InvaderBlueprintSO.cs` | [Defense.Authoring / InvaderBlueprintSO](../../Assets/Scripts/World/Content/Defense/InvaderBlueprintSO.cs) | 이동·내구·목표 정의를 침입자 정의 하나로 조립한다. |
| `InvaderDurabilitySO.cs` | [Defense.Authoring / InvaderDurabilitySO](../../Assets/Scripts/World/Content/Defense/InvaderDurabilitySO.cs) | 침입자의 내구도 설정을 제공한다. 전투 중 남은 내구도는 Defense가 보유한다. |
| `InvaderMovementSO.cs` | [Defense.Authoring / InvaderMovementSO](../../Assets/Scripts/World/Content/Defense/InvaderMovementSO.cs) | 침입자가 따를 통행 정책을 컴파일한다. |
| `MonsterAdornmentSO.cs` | [Actors / MonsterAdornmentSO](../../Assets/Scripts/World/Actors/Content/MonsterAdornmentSO.cs) | 외형 부속 요소를 혈족·외형 정의에 넣는다. |
| `MonsterFormSO.cs` | [Actors / MonsterFormSO](../../Assets/Scripts/World/Actors/Content/MonsterFormSO.cs) | 종족 외형과 부속 요소를 KinShape으로 컴파일한다. |
| `NeedBurdenSO.cs` | [Residents / NeedBurdenSO](../../Assets/Scripts/World/Residents/Content/NeedBurdenSO.cs) | 신체 상태가 주민 욕구에 주는 부담을 계산할 규칙을 만든다. |
| `PatronageSettingsSO.cs` | [Shops / PatronageSettingsSO](../../Assets/Scripts/World/Shops/Content/PatronageSettingsSO.cs) | 출신·선물 품목·후원 조건을 PatronageRules로 변환한다. |
| `RaidObjectiveSO.cs` | [Defense.Authoring / RaidObjectiveSO](../../Assets/Scripts/World/Content/Defense/RaidObjectiveSO.cs) | 습격 목표와 작업 설정을 검증하여 RaidObjectiveDefinition을 만드는 작성 계약이다. |
| `SurgeryEffectSO.cs` | [Medicine / SurgeryEffectSO](../../Assets/Scripts/World/Medicine/SurgeryEffectSO.cs) | 상처 처치와 임플란트 수술의 효과를 MedicalEffect로 컴파일하는 계약이다. |
| `SurgerySO.cs` | [Medicine / SurgerySO](../../Assets/Scripts/World/Medicine/SurgerySO.cs) | 재료·작업량·성공 조건·효과를 MedicalProcedure로 묶는다. |
| `TraversalProfileSO.cs` | [ContentDefinitions / TraversalProfileSO](../../Assets/Scripts/World/Content/Shared/TraversalProfileSO.cs) | 문 접근과 이동 비용을 TraversalPolicy로 컴파일한다. 실제 한 걸음의 완료는 액터와 이동 시스템이 처리한다. |
| `WarehousePlunderObjectiveSO.cs` | [Defense.Authoring / WarehousePlunderObjectiveSO](../../Assets/Scripts/World/Content/Defense/WarehousePlunderObjectiveSO.cs) | 약탈할 품목·수량과 목표 조건을 습격 정의로 조립한다. |
| `WorkPerformanceFormulaSO.cs` | [Residents / WorkPerformanceFormulaSO](../../Assets/Scripts/World/Residents/Content/WorkPerformanceFormulaSO.cs) | 작업 맥락에 사용할 숙련·신체 기여 규칙을 정의한다. |
| `WorkProficiencySO.cs` | [Residents / WorkProficiencySO](../../Assets/Scripts/World/Residents/Content/WorkProficiencySO.cs) | 효율식과 작업 경험에서 참조하는 숙련 ID를 제공한다. |
| `WorldContentCatalogSO.cs` | [Runtime / WorldContentCatalogSO](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs) | 품목·시설·신체·침입자·주민·의료 정의를 등록하고 GridWorld를 생성한다. 등록 순서와 서로 다른 모듈의 정의 확인을 조립한다. |
| `WorldHarvestSourceSO.cs` | [Runtime / WorldHarvestSourceSO](../../Assets/Scripts/World/Content/Construction/WorldHarvestSourceSO.cs) | 산출 품목·작업량을 확인해 건설 시스템에 채집원 정의를 등록한다. |
| `WorldItemSO.cs` | [ContentDefinitions / WorldItemSO](../../Assets/Scripts/World/Content/Shared/WorldItemSO.cs) | 집계·개별 취급, 태그, 단위 질량을 컴파일한다. 카탈로그가 실제 품목을 등록하고 재고가 취급 조건을 적용한다. |
| `WoundIllnessSO.cs` | [Residents / WoundIllnessSO](../../Assets/Scripts/World/Residents/Content/WoundIllnessSO.cs) | 상처·노출과 능력 변화를 신체 질병 규칙으로 컴파일한다. |
| `WoundRepairEffectSO.cs` | [Medicine / WoundRepairEffectSO](../../Assets/Scripts/World/Medicine/WoundRepairEffectSO.cs) | 상처 복구를 의료 효과로 컴파일한다. 대상 슬롯과 적용 시점은 시술 실행에서 확인한다. |
| `WoundTriggerSO.cs` | [Residents / WoundTriggerSO](../../Assets/Scripts/World/Residents/Content/WoundTriggerSO.cs) | 상처 조건을 질병의 발동 규칙에 연결한다. |

### Industry · 23개

| 원본 파일 | 현재 소속 · 파일 | 책임과 호출 |
|---|---|---|
| `DefenseHitAudit.cs` | [Defense / DefenseHitAudit](../../Assets/Scripts/World/Defense/DefenseHitAudit.cs) | QA에서 사격 판정 결과를 관찰한다. 실제 타격 결과와 같은 DefenseSystem의 세부 정보를 읽는다. |
| `DefensePolicies.cs` | [Defense / DefensePolicies](../../Assets/Scripts/World/Defense/DefensePolicies.cs) | 범위·발동 시점·표적 우선순위를 계산한다. 터렛이 현재 배치를 읽어 정책을 실행하고 사격 결과를 확정한다. |
| `DefenseRaidMissions.cs` | [Defense / DefenseRaidMissions](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs) | 습격 예고·파견·목표 진행을 관리한다. 코어 피해와 물자 반출은 현재 시설·전리품 계약에 요청한다. |
| `DefenseSystem.cs` | [Defense / DefenseSystem](../../Assets/Scripts/World/Defense/DefenseSystem.cs) | 침입자 위치·체력·경로, 터렛·사격을 관리한다. 월드는 DefenseSimulation으로 설치·틱·복원을 연결한다. |
| `FacilityConnections.cs` | [FacilityNetworks / FacilityConnections](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs) | 배치가 겹치는 포트, 같은 위치의 시설 연결과 전력 공급을 다룬다. 점유 예약·해제와 노드의 유효 수명은 시설 조립부가 확인한다. |
| `FacilityDefinition.cs` | [Runtime / FacilityDefinition](../../Assets/Scripts/World/Industry/FacilityDefinition.cs) | 공정·운송·재고·좌석·방출·형상 관계를 검증한 불변 시설 정의다. 노드의 실제 재고나 작업 진행도는 보유하지 않는다. |
| `FacilityEnvironmentInputs.cs` | [Runtime / FacilityEnvironmentInputs](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs) | 설치된 시설의 전력·가동 비율과 방출 설정을 EnvironmentStepInputs로 만든다. 열전달·가스 확산은 공간 환경 모듈이 처리한다. |
| `FacilityFluidStock.cs` | [Inventory / FluidStock](../../Assets/Scripts/World/Inventory/FluidStock.cs) | FluidStock이 허용 종류·원산지·수질·용량을 검사하고 순서 있는 유체 물량을 입고·배출한다. 거절한 물량이 흐름의 맨 앞에 남는다. |
| `FacilityInteraction.cs` | [Runtime / FacilityInteraction](../../Assets/Scripts/World/Industry/FacilityInteraction.cs) | 상호작용 종류와 설정값을 로컬 시설 정의에 둔다. 실제 진열대·계산대·좌석 사용은 각 소비자에게 연결한다. |
| `FacilityInventory.cs` | [Runtime / SupplyPickupAccess](../../Assets/Scripts/World/Industry/SupplyPickupAccess.cs) | 원래 GUID는 창고 픽업 권한 SupplyPickupAccess에 남았다. 실제 스택·무게·예약·원자적 교환은 Inventory로 이동했다. 현장에 전달하는 가방은 TransferPort다. |
| `FacilityItems.cs` | [Runtime / FacilityItems](../../Assets/Scripts/World/Industry/FacilityItems.cs) | 기본 품목과 기본 태그 판정을 제공한다. 시설 등록 품목과 사용자 태그의 실제 조회는 FacilitySystem이 통합한다. |
| `FacilityNode.cs` | [Runtime / FacilityNode](../../Assets/Scripts/World/Industry/FacilityNode.cs) | 설치한 시설별 작업 진행·좌석·재고 목표와 이용 자격을 소유한다. 물품은 StockInventory, 레시피 교환은 StockExchange, 유체는 FluidStock에 요청한다. |
| `FacilityOperation.cs` | [Runtime / FacilityOperation](../../Assets/Scripts/World/Industry/FacilityOperation.cs) | FacilityRecipe가 시간·유체·재료 관계를 검증하고 StockExchange로 재료 소비와 제품 입고를 한 번에 요청한다. 시설 방출 조건도 정의한다. |
| `FacilityRestocking.cs` | [Runtime / FacilityRestocking](../../Assets/Scripts/World/Industry/FacilityRestocking.cs) | 시설의 보충 목표와 운반 예약, 벨트와 인부를 통해 들어올 양을 비교한다. 실제 물품 인계는 가방 이동 권한과 목적 시설이 확인한다. |
| `FacilitySeating.cs` | [Runtime / FacilitySeating](../../Assets/Scripts/World/Industry/FacilitySeating.cs) | 좌석 점유와 방문객·주민의 음식 예약을 함께 묶는다. 입장·취소·식사 완료 때 해당 예약을 확보·해제·소비한다. |
| `FacilitySystem.cs` | [Runtime / FacilitySystem](../../Assets/Scripts/World/Industry/FacilitySystem.cs) | 배치·철거·시설 등록·복원과 창고 공급처 공개를 조정한다. 설치된 노드를 보유하고 외부 조회에는 스냅샷을 제공한다. |
| `FacilityTransportStrategy.cs` | [Runtime / FacilityTransportStrategy](../../Assets/Scripts/World/Industry/FacilityTransportStrategy.cs) | 벨트·파이프·배출기·제품 출고별로 방향과 제안량을 결정하고 MaterialTransport에 넘긴다. |
| `HaulPickup.cs` | [Runtime / HaulPickup](../../Assets/Scripts/World/Hauling/HaulPickup.cs) | PickupReservation이 발급받은 StockReservation 하나를 운반 및 식사 예약 계약에 연결한다. 다른 소유자의 재고 변경 권한을 전달하지 않는다. |
| `KitchenRecipes.cs` | [Runtime / KitchenRecipes](../../Assets/Scripts/World/Industry/KitchenRecipes.cs) | 메뉴 ID와 레시피를 연결하고 뷔페 목표·완성 음식·재료 수용 조건을 검사한다. 현재 수량과 조리 진행도는 시설이 관리한다. |
| `MaterialTransport.cs` | [Runtime / MaterialTransport](../../Assets/Scripts/World/Industry/MaterialTransport.cs) | 설치 노드와 도착지 수요를 바탕으로 벨트·유체 운송 제안을 처리한다. 물품·유체 인계는 각 재고 소유자가 확정한다. |
| `PrisonWorkshop.cs` | [Runtime / PrisonWorkshop](../../Assets/Scripts/World/Industry/PrisonWorkshop.cs) | 감옥 정원·심문·수감 작업 레시피와 자격을 시설 정의로 보관한다. 포로의 심문·호위 진행은 Custody가 담당한다. |
| `RaidObjectiveDefinition.cs` | [Defense / RaidObjectiveDefinition](../../Assets/Scripts/World/Defense/RaidObjectiveDefinition.cs) | 코어 공격과 창고 약탈의 대상·진행·결과 판정 규칙이다. 현재 시설에 대한 유효성·재고 명령은 IRaidTarget으로 제한한다. |
| `ShopFacilityAccess.cs` | [Runtime / ShopFacilityAccess](../../Assets/Scripts/World/Industry/ShopFacilityAccess.cs) | 실제 설치된 상점 시설을 찾아 물품 반출, 준비 음식 예약, 식탁 착석을 연결한다. 고객 결제와 장바구니 상태는 Shops에서 확정한다. |

### Persistence · 5개

| 원본 파일 | 현재 소속 · 파일 | 책임과 호출 |
|---|---|---|
| `ConstructionCheckpoint.cs` | [Runtime / ConstructionCheckpoint](../../Assets/Scripts/World/Construction/ConstructionCheckpoint.cs) | 현장·자재 더미·인부·운반 예약을 저장하고 동일한 건설 시스템에 복원한다. 위치·예약 소유자·물품 수량을 함께 검사한다. |
| `DefenseCheckpoint.cs` | [Defense / DefenseCheckpoint](../../Assets/Scripts/World/Defense/DefenseCheckpoint.cs) | 침입자·전리품·터렛 재사용 대기시간의 저장 표현이다. DefenseSimulation이 방어 상태를 캡처·복원하고 세계 저장 문서가 이를 포함한다. |
| `FacilityCheckpoint.cs` | [Runtime / FacilityCheckpoint](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs) | 시설 가동 설정·목표·좌석과 물품·유체 묶음을 저장 값으로 변환한다. 복원 시 시설의 허용 품목·용량·유체 규칙을 다시 거친다. |
| `GridWorldPersistence.cs` | [Runtime / GridWorldPersistence](../../Assets/Scripts/World/SaveFiles/GridWorldPersistence.cs) | 새 월드 후보에 공간·시설·인부·주민·방어·상점 등을 복원한다. 도메인별 복원이 모두 끝난 후 월드 후보를 반환한다. |
| `SavedTraversalPolicy.cs` | [Grid / SavedTraversalPolicy](../../Assets/Scripts/World/Navigation/SavedTraversalPolicy.cs) | 통행 범위·지형별 비용·문 접근 규칙의 저장 표현이다. 인부·포로·방어 등에서 같은 경로 정책을 재구성한다. |

### Runtime · 13개

| 원본 파일 | 현재 소속 · 파일 | 책임과 호출 |
|---|---|---|
| `BedsideNursing.cs` | [Runtime / BedsideNursing](../../Assets/Scripts/World/MedicalCare/BedsideNursing.cs) | 간호할 환자와 섭취 물자를 고르고 인부의 물자 예약·접근·투여를 조정한다. 치료 효과와 실제 가방 수량은 담당 소유자에게 요청한다. |
| `BodyCapacityFactor.cs` | [Actors / BodyCapacityFactor](../../Assets/Scripts/World/Actors/BodyCapacityFactor.cs) | 신체 능력 입력과 가중치를 이용한 효율 계산을 소유한다. 인부와 다른 액터가 같은 계산식을 쓴다. |
| `CaptiveEscort.cs` | [Custody / CaptiveEscort](../../Assets/Scripts/World/Custody/CaptiveEscort.cs) | 포로 호위의 걸음 진행과 호위 해제를 소유한다. ICustodyGuard를 통해 이미 배정한 인부와 이동을 맞춘다. |
| `Captivity.cs` | [Custody / Captivity](../../Assets/Scripts/World/Custody/Captivity.cs) | 포로·동의·심문·노역·호위 상태를 변경한다. 수용 장소와 인부는 계약으로 조회하고, 외부에는 Captivity의 조회 및 호위 명령을 제공한다. |
| `CareSupplyTrip.cs` | [Runtime / CareSupplyTrip](../../Assets/Scripts/World/MedicalCare/CareSupplyTrip.cs) | 치료 물자의 출처·픽업 위치·수령 여부를 보유한다. 실제 출고 예약과 가방 운반은 인부와 공급처에 요청한다. |
| `CharacterPerformance.cs` | [Actors / CharacterPerformance](../../Assets/Scripts/World/Actors/CharacterPerformance.cs) | 작업 종류·숙련·신체 능력을 조합해 효율을 계산한다. 호출자는 계산 결과를 실제 작업과 이동에 적용한다. |
| `DungeonKin.cs` | [Actors / DungeonKin](../../Assets/Scripts/World/Actors/DungeonKin.cs) | 혈족·외형과 그 저장 표현을 소유한다. 방문객의 입장·퇴장과 주민 전환은 월드가 조정한다. |
| `GridWorld.cs` | [Runtime / GridWorld](../../Assets/Scripts/World/Composition/GridWorld.cs) | 공간·인부·시설·신체·방어·상점·수감 객체를 조립하고 월드 틱을 진행한다. 횡단 등록·복원과 모듈 사이 콜백을 연결한다. |
| `MedicalOperations.cs` | [Runtime / MedicalOperations](../../Assets/Scripts/World/MedicalCare/MedicalOperations.cs) | 시술 주문·인부·재료·병상을 조정한다. 절차·대상·치료 진행과 효과는 Medicine, 예약한 물자 소비는 Inventory에서 확인한다. |
| `Patronage.cs` | [Shops / Patronage](../../Assets/Scripts/World/Shops/Patronage.cs) | 후원 관계·선물·재방문 상태와 저장 표현을 보유한다. 방문객 신원과 입·퇴장은 WorldAdmissions의 역할 계약으로 연결한다. |
| `ResidentRescue.cs` | [Runtime / ResidentRescue](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs) | 쓰러진 주민의 구조·운반·병상 인계 과정을 조정한다. 환자의 신체 상태, 인부, 시설 좌석을 같은 구조 건으로 묶는다. |
| `WardDelivery.cs` | [Runtime / WardDelivery](../../Assets/Scripts/World/MedicalCare/WardDelivery.cs) | 병상 공급을 단일 운반과 복수 경유지에 묶는다. 가방 무게·예약분·경로 후보·환자 수요를 각 권한에서 읽는다. |
| `WorldAdmissions.cs` | [Runtime / WorldAdmissions](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) | 입장 중인 액터의 역할·신체·장비를 관리하고 상점·습격·수감·주민 전환을 조정한다. 모듈에는 해당 역할의 입장·퇴장 권한을 제공한다. |
