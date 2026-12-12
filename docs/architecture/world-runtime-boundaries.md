# 월드 시뮬레이션의 모듈 경계

이번 분리에서 추적한 61개 파일의 호출 경로와 현재 어셈블리는 [월드 조립과 도메인 소유권](world-composition-callers.md)에 있다. 아래 수치와 설명은 이전 분리 시점의 기록이다.

2026-11-21 분리 이후의 실제 어셈블리·스크립트·명령 권한은 [원본 125개 파일의 소유권](../dev/world-runtime-ownership.md)에 정리했다. 아래는 주민·건설·시설 사이의 기존 강결합 묶음에서 출발한 호출 경로다.

주민은 어떤 일을 할지 정한다. 작업자 배정·이동과 시설 좌석 이용은 각 운영자가 조정한다. 현장은 공정과 반입 수요를, 재고 모듈은 가방·창고 수량과 예약을 관리한다. 월드는 이들 모듈을 조립하고 틱과 복원 순서를 정한다. 아래 표는 분리 전 파일 의존 그래프의 최대 강결합 요소(SCC)에 속한 원본 31개를 현재 구현과 대조한 것이다. 같은 파일에 선언된 인터페이스나 값 타입을 참조해도 그래프에는 파일 간 의존이 생긴다.

## 어셈블리와 호출 권한

주민 분리 당시 같은 도구로 전후를 비교했을 때 서로 도달할 수 있는 가장 큰 파일 묶음은 31개에서 23개로 줄었다. 당시 묶음은 건설 11개, 산업 11개, `GridWorld.cs`였다. 주민 행동 파일 8개는 주민 어셈블리 안에서 서로 연결된다. 콘텐츠 정의 쪽에서 가장 큰 묶음도 25개에서 6개로 줄었다. 이 수치는 소스 파일의 참조를 센다. 런타임의 호출 횟수나 변경 비용은 아래의 실제 작업 흐름에서 판단한다.

| 어셈블리 | 소유하는 기능과 호출 경계 |
|---|---|
| [DungeonStory.World.Residents](../../Assets/Scripts/World/Residents/DungeonStory.World.Residents.asmdef) | 주민 행동 선택·실행·저장과 행동 SO를 소유한다. 작업 상태는 `IRoutineWorker`로 관찰하고 배정·이동은 `IResidentWork`, 음식 예약·소비는 `IResidentDining`으로 요청한다. 신체·효율식 저작은 주민 모듈에서 액터에 적용할 계산 규칙을 컴파일한다. |
| [DungeonStory.World.ContentDefinitions](../../Assets/Scripts/World/Content/Shared/DungeonStory.World.ContentDefinitions.asmdef) | 주민과 시설이 함께 쓰는 태그·환경 채널 정의, ID 검증과 Inspector 식별자 속성을 소유한다. 환경 채널이 만드는 가스 정의 타입은 Grid가 제공한다. |
| [DungeonStory.World.Composition](../../Assets/Scripts/World/Composition/DungeonStory.World.Composition.asmdef) | `GridWorld`가 작업·시설·신체 노출 조회를 `ResidentSimulation`에 전달한다. 월드는 틱·저장·복원용 핸들을 보관하고 외부에는 `ResidentSystem`을 제공한다. 작업자·시설 운영을 조립한다. 공정과 현장 상태, 재고, 운반 후보 평가, 회로와 포트는 별도 어셈블리가 맡는다. |

주민의 식사 실행기는 IResidentDining.TryOrder로 주문과 경로를 확인한다. AdvanceMeal의 진행 상태를 읽고 식사가 끝나면 욕구를 완화하며, 행동을 중단하면 CancelMeal을 호출한다. 시설 방문의 좌석과 비품 예약은 IResidentServices의 명령으로 분리한다. [서비스와 식사 계약](../../Assets/Scripts/World/Residents/ResidentServices.cs) · [좌석과 비품 예약](../../Assets/Scripts/World/Industry/FacilitySeating.cs)

## 주민 파일 8개

| 파일 | 실제 호출과 소유권 |
|---|---|
| [ResidentSystem.cs](../../Assets/Scripts/World/Residents/ResidentSystem.cs) | `Advance`와 `Choose`가 주민별 행동을 선택하고, `TryBookPortion`이 이동과 식사 예약을 조율한다. 작업 진행과 식탁 재고는 주입받은 계약으로 접근한다. |
| [ResidentRoutine.cs](../../Assets/Scripts/World/Residents/ResidentRoutine.cs) | 작업 실행기의 `Start`는 `TryAssignAvailableWork`를 요청한다. 식사 실행기의 `Step`은 `TryApproachFacilityForActivity`의 도착과 실제 소비를 확인한다. 행동 진행과 중단은 주민이 소유한다. |
| [ResidentConsideration.cs](../../Assets/Scripts/World/Residents/ResidentConsideration.cs) | `Evaluate`가 욕구 비율·자유 시간·작업 유무로 점수를 계산한다. 건설은 작업 유무를 알려주며 점수식은 주민 행동 정의에 속한다. |
| [ResidentNeeds.cs](../../Assets/Scripts/World/Residents/ResidentNeeds.cs) | `Advance`와 `Relieve`가 주민별 욕구를 변경하고 `Capture`와 `Restore`가 해당 값을 처리한다. 식사 실행기가 실제 소비 후 이 기능을 호출한다. |
| [ResidentMood.cs](../../Assets/Scripts/World/Residents/ResidentMood.cs) | `Advance`가 욕구 평가와 지속 시간으로 기분·고착 상태를 갱신한다. `AcceptsRoutineCommands`가 고착 여부를 알려주므로 작업자에게 기분 상태를 복사할 필요가 없다. |
| [ResidentEvacuation.cs](../../Assets/Scripts/World/Residents/ResidentEvacuation.cs) | `DetectEmergencies`와 `FindRefuge`가 위험과 대피 응답을 결정한다. 주민이 안전 판정을 제공하고 작업·이동 측이 `TryPlanEvacuation`으로 이동 가능한 경로를 찾는다. |
| [ResidentPlayExecutor.cs](../../Assets/Scripts/World/Residents/ResidentPlayExecutor.cs) | `MatchForPlay`와 `Step`이 두 주민의 놀이 진행을 관리한다. 실제 이동은 `TryMoveForActivity`로 요청하고 놀이 결과는 주민 관계에 반영한다. |
| [ResidentPersistence.cs](../../Assets/Scripts/World/Residents/ResidentPersistence.cs) | `Capture`와 `Restore`가 일과·욕구·활동·관계를 다룬다. `RestoreActivity`가 식사 실행기를 재개하면 해당 주민이 보유한 좌석과 음식 예약을 시설에서 대조한다. |

## 건설·운반 파일 11개

| 파일 | 실제 호출과 소유권 |
|---|---|
| [BuildSpecification.cs](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs) | `Allows`가 배치 조건을 평가한다. `BuildLocation.IsEnclosed`는 회전한 점유 셀별 방을 확인하고 `HasConnection`은 시설에 포트 연결을 묻는다. 조건에는 읽기 전용인 `IBuildLocationQueries`만 전달한다. |
| [ConstructionSite.cs](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs) | Construction의 현장은 TryDeliver·TryRecover로 가방에서 전달받은 이동 권한을 사용하고, TryApplyLabour가 현장 재고를 소비한다. 창고 공급처는 Runtime의 [ConstructionSupply](../../Assets/Scripts/World/Construction/ConstructionSupply.cs)가 연결한다. |
| [ConstructionSnapshots.cs](../../Assets/Scripts/World/Construction/ConstructionSnapshots.cs) | `ConstructionSiteSnapshot.Consumed`와 `RemainingNeed`가 공정 정의와 기록된 작업량으로 수량을 계산한다. 현장·공급처·바닥 자원의 조회값을 제공하며 수정 명령은 각 소유자에 둔다. |
| [ConstructionSystem.cs](../../Assets/Scripts/World/Construction/ConstructionSystem.cs) | `TryStart`가 시설의 `TryReserveSite`를 호출하고, 마지막 공정을 마친 `Work`가 `CommissionReservedSite`를 호출한다. 취소 시 `CancelPlacement`가 시설에 `TryReleaseSite`를 요청한다. 점유 해제에 성공하면 시설이 포트를 풀고 건설이 배정과 픽업 예약을 정리한다. 건설과 시설이 맞닿는 배치 수명 경계다. |
| [ConstructionWorkforce.cs](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs) | `AssignAvailableWork`가 인부의 배정 가능 여부를 확인하고 `CollectReservedStock`이 예약분을 가방으로 옮긴다. 작업 소유권, 배정 수량, 가방은 이 모듈에 두며 주민은 작업 명령과 조회만 사용한다. |
| [GroundHauling.cs](../../Assets/Scripts/World/Construction/GroundHauling.cs) | `ChoosePickup`과 `TryDispatch`가 적재 여유·바닥 재고·창고 용량과 왕복 경로를 확인한 뒤 인부에게 `ReserveGroundPickup`을 요청한다. 후보의 왕복 비용 비교는 Hauling의 HaulPlanner가 수행하고, 인부 배정은 Runtime이 처리한다. |
| [GroundResourceField.cs](../../Assets/Scripts/World/Construction/GroundResourceField.cs) | Runtime은 채집 작업과 산출량을 확정하고 Construction의 [GroundStock](../../Assets/Scripts/World/Construction/Sites/GroundStock.cs)에 입고를 요청한다. GroundStock은 셀과 품목별 더미를 관리한다. 더미의 실제 수량과 예약은 StockInventory가 소유한다. |
| [NearbyHaulPlanner.cs](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs) | `Fill`이 첫 배송 경로와 남은 적재량으로 인근 현장의 추가 배송량을 고른다. Runtime이 인부·현장·경로를 후보로 제공하고, Hauling의 HaulPlanner가 우회 예산과 추가 경유지를 결정한다. |
| [ResidentWorkAccess.cs](../../Assets/Scripts/World/Construction/ResidentWorkAccess.cs) | `TryAssignAvailableWork`는 인부에게 배정을 요청하고 `TryApproachFacilityForActivity`는 시설의 접근 정보로 이동을 진행한다. 주민 계약의 구현이므로 건설의 내부 작업자·경로를 공개할 필요가 없다. |
| [WorkArea.cs](../../Assets/Scripts/World/Navigation/WorkArea.cs) | `AccessibleFrom`과 `CanInteract`가 현장 외곽에 선 인부가 실제 작업면에 닿는지 판정한다. 작업 경로 탐색과 도착 판정이 같은 점유 모양을 사용한다. |
| [WorkerNavigation.cs](../../Assets/Scripts/World/Construction/WorkerNavigation.cs) | `TryPlanActivityFacility`와 `ApproachForActivity`가 시설 위치·점유 모양·배치 revision을 담은 `FacilityApproach`로 접근한다. 이동 실행기가 경로와 도착 판정을 소유하고 주민에게 결과를 돌려준다. |

## 시설·산업 파일 11개

| 파일 | 실제 호출과 소유권 |
|---|---|
| [FacilitySystem.cs](../../Assets/Scripts/World/Industry/FacilitySystem.cs) | `TryReserveSite`가 점유와 포트를 예약하고 `CommissionReservedSite`가 예약을 완성 시설로 전환한다. `Attach`에서 운반 가능한 창고가 생기면 건설에 `SupplyPickupAccess`를 전달한다. |
| [FacilityDefinition.cs](../../Assets/Scripts/World/Industry/FacilityDefinition.cs) | 시설 정의는 `Construction`으로 공정·재료를 참조하고 `ShapeAt`으로 배치 모양을 제공한다. 같은 정의로 세운 시설도 인스턴스별 재고와 진행도는 따로 가진다. |
| [StockInventory.cs](../../Assets/Scripts/World/Inventory/StockInventory.cs) | Inventory가 수량·질량·입출고·예약 인수를 확정한다. 현장은 가방의 TransferPort만 받고 시설 레시피는 별도로 발급한 StockExchange를 사용한다. |
| [FacilityConnections.cs](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs) | `Fits`·`Reserve`·`Release`가 건설 중 중복 포트를 막는다. 완공 후 `Attach`가 인접 시설을 연결하고 `RefreshPower`가 공급 비율을 갱신한다. 건설에는 예약·해제·연결 조회만 필요하다. |
| [FacilityNode.cs](../../Assets/Scripts/World/Industry/FacilityNode.cs) | 시설 인스턴스의 `Process`와 `TryTransferTo`가 생산과 재고 이전을 수행한다. 인부에게 필요한 접근 위치는 `FacilityApproach` 값으로 전달한다. `FacilitySystem.TryGet`과 `Nodes`는 가변 노드를 돌려주는 내부 API다. 건설 복원은 존재 확인에 `TryGet`을 쓰고 일부 Editor 검사는 노드를 직접 읽는다. 다른 어셈블리의 조회에는 스냅샷을 제공한다. |
| [FacilityOperation.cs](../../Assets/Scripts/World/Industry/FacilityOperation.cs) | FacilityRecipe가 투입·산출·시간·유체 규칙을 검증한다. 공정과 공유하는 ConstructionMaterial은 Construction에서 제공하고 제품과 재료의 실제 교환은 StockExchange에 요청한다. |
| [FluidStock.cs](../../Assets/Scripts/World/Inventory/FluidStock.cs) | Inventory가 수용 용량·종류·원산지·품질을 확인하고 선두 유체 물량을 이전한다. 배관의 처리량·제안 방향은 산업의 MaterialTransport가 결정한다. |
| [FacilityTransportStrategy.cs](../../Assets/Scripts/World/Industry/FacilityTransportStrategy.cs) | 벨트·파이프·배출기 전략의 `Prepare`가 연결 방향과 운반량을 보고 `OfferBeltCargo`, `OfferFluid`, `OfferDispatch`를 호출한다. 시설별 동작 선택은 산업 정의가 담당한다. |
| [MaterialTransport.cs](../../Assets/Scripts/World/Industry/MaterialTransport.cs) | `Step`이 전략별 제안을 모으고 `AcceptItems`·`AcceptFluid`로 이번 틱의 이동을 반영한다. 운송 중인 재고와 도착지별 유입량은 같은 네트워크가 관리한다. |
| [FacilityEnvironmentInputs.cs](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs) | `Combine`이 시설의 실제 전력·가동 비율과 방출 정의로 `EnvironmentStepInputs`를 만든다. 방출량을 만드는 산업과 그 입력으로 열·가스를 계산하는 환경 모듈의 경계다. |
| [FacilitySeating.cs](../../Assets/Scripts/World/Industry/FacilitySeating.cs) | IResidentServices.TryBook이 방문에 필요한 자리를 확보하고, ConsumeReservedSupply와 EndVisit가 실제 방문의 예약분을 소비하거나 해제한다. |

## 월드 조립 파일 1개

[GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs)는 생성할 때 `ResidentWorkAccess`, `Facilities.ResidentServices`, 환경 조회와 신체 노출 연결 함수를 `ResidentSimulation`에 주입한다. `WarehousePlaced`는 `Construction.RegisterWarehouse`에 연결한다. 개별 작업 틱에서는 시설 처리, 긴급 상황 감지, 건설 진행, 주민 행동 순으로 호출한다. 주민 저장·복원은 같은 월드의 시뮬레이션 핸들로 전달한다.

**건설에서 월드로 가는 호출.** 건설 폴더에는 `GridWorld` 직접 참조가 없다. 배치 조건은 `IBuildLocationQueries`로 실내 여부와 포트 연결만 묻는다. `ConstructionSystem`은 `IConstructionSites`로 현장을 예약·해제·완공하고, `IConstructionSpace`로 야적장 점유와 변경 알림을 요청한다. 알림은 건설 쪽 등록·취소까지 끝난 후에 발행한다. 인부는 `IActorTravelWorld`로 경로·장애물·접근 지점을 조회하고 이동 중 문 열기를 요청한다. 인부와 채집이 받는 품목 규칙에는 창고 입출고 명령이 없다. [건설 계약](../../Assets/Scripts/World/Construction/ConstructionPorts.cs) · [작업자 이동 계약](../../Assets/Scripts/World/Construction/WorkerNavigation.cs)

**이전 측정과 현재 경계.** 주민 분리 직후 Roslyn 파일 그래프의 최대 순환 묶음은 23개에서 13개로 줄었다. 이후 진행한 재고·운반·건설·방어 등의 분리는 현재 파일 소유권과 호출 권한으로 확인할 수 있다. 시설과 인력의 운영은 Runtime에서 만나고, 현장 공정·예약 수량·경유지 판단은 각 도메인에 둔다. [현재 소유권](../dev/world-runtime-ownership.md)

## SO 배치와 참조

주민 일과 SO 15개는 주민 어셈블리로 옮겼다. `ResidentRoutineSO.Compile`이 욕구 슬롯, 행동, 긴급 응답, 기분 규칙을 엮고 검증한다. `ResidentMealSO`는 식품 태그를, `ResidentHighExposureSO`는 환경 채널을 참조한다. 이때 월드 카탈로그가 등록된 태그·채널 확인 함수를 제공한다. 카탈로그와 주민 양쪽이 실제로 사용하는 `WorldTagSO`, `EnvironmentChannelSO`, `WorldContentKey`, `WorldContentIdentityAttribute`는 공용 정의에 둔다. 시설 제작법과 주민 행동은 각자 담당 모듈에서 작성한다. [주민 SO 원본](../../Assets/Scripts/World/Residents/Content) · [공용 정의 원본](../../Assets/Scripts/World/Content/Shared) · [월드 카탈로그 조립](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs)
