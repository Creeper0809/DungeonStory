# 새 월드 어셈블리 책임 점검 · 2026-11-22

새 월드 24개 어셈블리와 Platform, Contracts.Tests의 지침을 수정 후 C# 416개와 대조했다. 네 곳의 `.asmref`는 실제 컴파일 소유자에 포함했다. 대상 소스에서 선언, 형식 참조, 메서드 호출과 생성 지점을 Roslyn으로 조회하고, 경계 후보는 구체 구현·외부 호출자·역직렬화·Inspector·에디터 및 QA 전용 진입점과 대조했다. 표는 모듈별 판단과 그 근거가 되는 대표 소스를 가리킨다.

| 어셈블리 | C# 파일 | 책임과 호출 경로에서 확인한 사항 |
|---|---:|---|
| [Actors](../../Assets/Scripts/World/Actors/AGENTS.md) | 22 | `WorldActor`와 신체 시스템이 캐릭터 상태를 소유한다. 신체 구현에서만 읽는 멤버의 접근을 줄였다. [ActorPopulation.cs](../../Assets/Scripts/World/Actors/ActorPopulation.cs) |
| [Residents](../../Assets/Scripts/World/Residents/AGENTS.md) | 72 | 주민 행동과 기록의 소유자를 확인했다. 기록 정렬에만 쓰는 시각과 특성 효과 설명 도우미의 외부 노출을 줄였다. [ResidentJournal.cs](../../Assets/Scripts/World/Residents/ResidentJournal.cs) |
| [Admissions](../../Assets/Scripts/World/Admissions/AGENTS.md) | 2 | 역할 전환과 방문객 좌석 충돌 확인을 추적했다. 수감 중 명령, 병상 예약 권한, 전체 장비·숙련도 저장을 분리했다. [WorldAdmissions.cs](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs) |
| [Custody](../../Assets/Scripts/World/Custody/AGENTS.md) | 3 | 호송·노역·회유·심문이 성공한 지점에서 활동 기록을 발행한다. 신분이 바뀌는 포획·편입은 Admissions로 이어진다. [Captivity.cs](../../Assets/Scripts/World/Custody/Captivity.cs) |
| [Defense](../../Assets/Scripts/World/Defense/AGENTS.md) | 7 | 방어 정책과 침공 결과가 저장 단면으로 이어지는 경로를 확인했다. 이전 저장의 포섭 수치는 보존하고 공개 조회를 줄였다. [DefenseSystem.cs](../../Assets/Scripts/World/Defense/DefenseSystem.cs) |
| [Defense.Authoring](../../Assets/Scripts/World/Content/Defense/AGENTS.md) | 17 | 센서·발동 조건·대상·침공 목표의 파생 SO와 Inspector 경로를 확인했다. 직접 호출 수가 적은 가상 메서드는 실제 파생 구현의 진입점이다. [RaidObjectiveSO.cs](../../Assets/Scripts/World/Content/Defense/RaidObjectiveSO.cs) |
| [Medicine](../../Assets/Scripts/World/Medicine/AGENTS.md) | 9 | 시술은 의료진·환자 핸들을 내부에서 사용한다. 연동에 필요한 ID와 위치만 외부에 제공한다. [MedicalTreatment.cs](../../Assets/Scripts/World/Medicine/MedicalTreatment.cs) |
| [MedicalCare](../../Assets/Scripts/World/MedicalCare/AGENTS.md) | 6 | 치료 진행·병상 간병·구조자는 작업자와 시설 계약을 통해 연결한다. 화면에 제공하던 미사용 슬롯 조회는 제거했다. [MedicalOperations.cs](../../Assets/Scripts/World/MedicalCare/MedicalOperations.cs) |
| [Production](../../Assets/Scripts/World/Production/AGENTS.md) | 3 | 제작 큐와 품목 선택 UI가 동일한 목표 수량 판정을 쓴다. 배치의 재고 교환 예약은 ProductionOrder가 소유한다. [ProductionQueue.cs](../../Assets/Scripts/World/Production/ProductionQueue.cs) |
| [Facilities](../../Assets/Scripts/World/Industry/AGENTS.md) | 38 | 시설 출력이 변하면 시설의 환경 입력 캐시를 무효화한다. 의료·감옥·방문자 좌석 접근과 시설 식사 재료 소비 경로도 분리했다. [FacilityEnvironmentInputs.cs](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs) |
| [FacilityNetworks](../../Assets/Scripts/World/FacilityNetworks/AGENTS.md) | 3 | 포트 연결과 전력 배분을 추적했다. 네트워크가 제련 진척과 환경 출력 캐시 무효화까지 맡던 의존을 제거했다. [FacilityConnections.cs](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs) |
| [Inventory](../../Assets/Scripts/World/Inventory/AGENTS.md) | 7 | 출고 티켓·가용량·재고 교환은 이 모듈에 둔다. 내부에서만 사용하는 수량 계산의 접근을 좁혔다. [StockInventory.cs](../../Assets/Scripts/World/Inventory/StockInventory.cs) |
| [Hauling](../../Assets/Scripts/World/Hauling/AGENTS.md) | 3 | 시설 폴더에 있던 운반 수거 예약을 옮겼다. 건설·간병이 같은 예약 어댑터를 사용하고 실제 재고 이전은 Inventory가 처리한다. [HaulPickup.cs](../../Assets/Scripts/World/Hauling/HaulPickup.cs) |
| [Workforce](../../Assets/Scripts/World/Construction/AGENTS.md) | 16 | 작업자가 자재 수요를 자체 계산하던 경로를 정리했다. 배정과 주변 경유 판단에서 현장에 예약 가능한 수량을 묻는다. [NearbyHaulPlanner.cs](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs) |
| [Construction](../../Assets/Scripts/World/Construction/Sites/AGENTS.md) | 4 | 미예약 납품량은 현장이 이미 받은 양과 다른 작업자의 예약을 포함해 계산한다. 실제 납품 예약과 복원에서도 같은 판정을 쓴다. [ConstructionSite.cs](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs) |
| [Construction.Authoring](../../Assets/Scripts/World/Content/Construction/AGENTS.md) | 5 | 단계·자재·기술 정의를 현장 사양으로 컴파일하는 경로를 확인했다. 설치 건별 진척과 인력 배정은 각각 Construction과 Workforce가 소유한다. [ConstructionStageSO.cs](../../Assets/Scripts/World/Content/Construction/ConstructionStageSO.cs) |
| [Shops](../../Assets/Scripts/World/Shops/AGENTS.md) | 11 | 조리·판매와 뷔페 보충 판단을 추적했다. 식당 내부에서만 읽는 메뉴 설정의 공개 범위를 줄였다. [RestaurantService.cs](../../Assets/Scripts/World/Shops/RestaurantService.cs) |
| [Grid](../../Assets/Scripts/World/Spatial/AGENTS.md) | 29 | 셀·방·환경·경로의 결과를 만드는 생성자와 내부 조회를 좁혔다. 환경 모듈 확장 계약과 토폴로지 변경 알림은 유지한다. [WorldGridSimulation.cs](../../Assets/Scripts/World/Spatial/WorldGridSimulation.cs) |
| [ContentDefinitions](../../Assets/Scripts/World/Content/Shared/AGENTS.md) | 10 | 카탈로그와 설비에서 참조하는 아이템·태그·환경·문 접근 정의를 확인했다. 정의와 실행 중인 재고·환경 상태의 경계는 유지한다. [WorldItemSO.cs](../../Assets/Scripts/World/Content/Shared/WorldItemSO.cs) |
| [Composition](../../Assets/Scripts/World/Composition/AGENTS.md) | 3 | 감옥·호송 인력을 연결하는 CustodyAccess만 내부에 둔다. 기록할 인물과 문구 선택은 Custody에, 장비 체크포인트는 Persistence에 둔다. [GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs) |
| [Persistence](../../Assets/Scripts/World/Persistence/AGENTS.md) | 2 | 체크포인트가 전체 캐릭터의 장비·숙련도를 Actors에서 읽는다. 이전과 같은 저장 필드명과 복원 순서를 유지하고, 장비 복원은 비공개로 처리한다. [WorldCheckpoint.cs](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs) |
| [SaveFiles](../../Assets/Scripts/World/SaveFiles/AGENTS.md) | 2 | 파일 교체·압축·읽기 제한과 씬 재로드 진입점을 추적했다. 복원 후보의 생성과 각 도메인의 복원은 Composition과 Persistence에 위임한다. [GridSandboxSaveFile.cs](../../Assets/Scripts/World/SaveFiles/GridSandboxSaveFile.cs) |
| [Presentation](../../Assets/Scripts/World/Presentation/AGENTS.md) | 39 | 수량을 편집하거나 거절 사유를 표시할 때 품목의 수량 판정을 쓴다. 화면 선택·경계 편집 상태와 씬 정의의 미사용 조회를 줄였다. Windows Mono의 시작 시 메서드 준비는 현재 로드된 월드 어셈블리에서 표시를 찾아, 파일 이동 후에도 운반 메서드를 포함한다. [GridProductionPanel.cs](../../Assets/Scripts/World/Presentation/GridProductionPanel.cs) |
| [Platform](../../Assets/Scripts/Platform/AGENTS.md) | 1 | Windows Player의 주사율 연동은 유지한다. 벤치마크가 프레임 제한을 중지하는 진입점은 QA Player로 한정했다. [DesktopFramePacing.cs](../../Assets/Scripts/Platform/DesktopFramePacing.cs) |
| [Editor](../../Assets/Scripts/World/Editor/AGENTS.md) | 40 | 콘텐츠 준비와 검증을 분리해 호출처를 확인했다. 내부 준비 메서드의 노출을 줄이고 Unity 배치 실행과 NUnit 진입점을 유지했다. [GridSandboxVerification.cs](../../Assets/Scripts/World/Editor/GridSandboxVerification.cs) |
| [Contracts.Tests](../../Assets/Tests/WorldContracts/AGENTS.md) | 62 | 공개 API로 주문 수량 거절·허용과 실제 생산을 검사한다. 포로의 성공·거절·저장 복원 경로에서 같은 결과가 중복 기록되지 않는지도 검사한다. [MixedProductionOrderTests.cs](../../Assets/Tests/WorldContracts/MixedProductionOrderTests.cs) |

소스에서 직접 호출하지 않는다는 이유만으로 계약을 닫지는 않았다. 예를 들어 `IEnvironmentModule.Step`은 Grid가 호출하고 외부 모듈이 구현한다. 저장 DTO의 필드는 Unity가 이름으로 읽으며 Windows 전용 프레임 제한은 Editor 컴파일에서 호출되지 않는다. C# 접근 제한 축소는 이런 경로와 구분했다.

## 실행 결과

- Unity 6000.3.28f1 격리 Play에서 건설·운반, 의료, 방어·포획·편입, 수감 기록, 제작 주문 공개 계약을 실행했다. 별도 시설 검증에서 전력·연기, 배관 분류, 분배기, 정전과 재가동 경로를 확인했다.
- 이전 Player의 v42 저장을 불러와 제련 대기열의 첫 주문을 취소한 뒤 가공석 4개를 완성했다. 뷔페 재고 목표를 줄이고 취소·재개한 뒤 음식, 재료와 활동 기록 수량을 확인했다.
- Windows Mono Player에서 Hauling의 표시된 수거 예약 메서드 1개를 월드 로딩 중 준비했다. 주민 100명·침공자 최대 200명으로 3·4배속 모두 건설 현장 162곳을 완공했다. 실행 창은 2560×1440, 월드 카메라 보고 크기는 2560×868이었다. 프레임 시간 p99는 3배속 1.004ms, 4배속 1.182ms였고 6.94ms 초과는 각각 190,574프레임 중 5개와 173,486프레임 중 4개였다.

로컬 증거는 [Unity Play](../../Artifacts/QA/WorldBoundaries20261122/play/grid-play.txt), [제작 중단·취소](../../Artifacts/QA/WorldBoundaries20261122/play/production-interruptions.txt), [이전 저장 복원](../../Artifacts/QA/WorldBoundaries20261122/play/prior-production-save.txt), [시설 검증](../../Artifacts/QA/WorldBoundaries20261122/facility/unity.log), [Player 실측](../../Artifacts/QA/WorldBoundaries20261122/player/grid-rendered-profile.json)에 있다. 정적 점검 자료에는 [파일별 소유 어셈블리](../../Artifacts/QA/WorldBoundaries20261122/qa-files.tsv)와 [선언별 참조 어셈블리](../../Artifacts/QA/WorldBoundaries20261122/qa-api.tsv)를 남겼다.
