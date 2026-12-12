# 새 월드의 어셈블리 경계

이번 분리에서 추적한 61개 파일의 호출 경로와 현재 어셈블리는 [월드 조립과 도메인 소유권](../architecture/world-composition-callers.md)에 있다. 아래 수치와 설명은 이전 분리 시점의 기록이다.

2026-11-20 기준. `Assets/Scripts/World`와 `Assets/Tests/WorldContracts`에서 상태를 바꾸는 호출을 기준으로 검토했다. 이번에 분리하는 책임은 고객의 구매·결제와 샌드박스 저장 파일 입출력이다. 나머지는 다음과 같이 유지한다. 표의 이름에는 공통 접두사 `DungeonStory.World.`를 생략했다.

| 어셈블리 | 소유권과 분리 근거 |
|---|---|
| Grid | 공간 배치와 경계 변경, 방·환경·경로 갱신을 함께 처리한다. 문을 바꾸면 `WorldGridSimulation.TryChangeBoundaries`가 같은 변경으로 방을 다시 계산하고 환경에 알린다. Navigation과 Environment는 asmref로 여기에 속한다. 건설·상점·방어에서 함께 쓰는 `WorkArea`는 점유 모양에서 접근 가능한 자리를 계산한다. [공간 명령](../../Assets/Scripts/World/Spatial/WorldGridSimulation.cs) |
| Actors | 액터의 논리 위치와 신체를 소유한다. 실제 이동 한 걸음은 `WorldActor.CompleteStep`에서 확정한다. 주민의 목표 선택과 욕구 처리는 Residents에 남긴다. [액터와 신체](../../Assets/Scripts/World/Actors/ActorPopulation.cs) |
| ContentDefinitions | 여러 모듈이 Inspector에서 참조하는 태그, 환경 채널, ID 규약을 공유한다. 환경 채널은 Grid의 가스 정의를 만든다. 시설 등록이나 월드 생성 책임을 추가하면 Runtime과 참조가 순환한다. [환경 채널 정의](../../Assets/Scripts/World/Content/Shared/EnvironmentChannelSO.cs) |
| Residents | 주민 일과·욕구·시설 이용·근무·활동 기록과 소문을 소유한다. `ResidentSimulation`이 작업·시설·근무 계약을 받아 실행하고, 실제 결제가 확정된 뒤 점원의 활동을 기록한다. 주민 행동 SO는 이 실행 규칙을 조립하므로 같은 어셈블리에 둔다. [주민 실행 계약](../../Assets/Scripts/World/Residents/ResidentSimulation.cs) |
| Shops | 고객·장바구니·결제 순서·점원 배정과 계산대별 매출을 소유한다. Grid와 Residents만 참조한다. 진열대의 물품 한 개를 꺼낼 때 Runtime의 `ShopFacilityAccess`가 현재 설치된 진열대인지 확인하고 출고한다. 대피 때는 바닥에 내려놓은 뒤 장바구니에서 뺀다. 월드는 `ShopSimulation`을 보유하고 UI에는 `ShopSystem`을 제공한다. [상점 실행 권한](../../Assets/Scripts/World/Shops/ShopSimulation.cs) · [진열대 재고 접근](../../Assets/Scripts/World/Industry/ShopFacilityAccess.cs) |
| Runtime | `GridWorld`가 공간·시설·건설·주민·상점·방어 시스템을 생성하고 같은 작업 틱에서 진행시킨다. 건설 예약, 시설 설치, 방어 설비 등록, 여러 도메인의 복원을 묶는 책임도 여기 둔다. [월드 조립과 틱](../../Assets/Scripts/World/Composition/GridWorld.cs) |
| SaveFiles | 샌드박스 저장 파일의 UTF-8 JSON·gzip 읽기와 쓰기, 크기·형식 검사, 임시 파일 교체를 담당한다. `GridSandboxTools.LoadCheckpoint`가 파일을 읽은 뒤 Runtime의 복원 명령에 월드 데이터를 전달한다. Runtime은 파일 경로·압축 구현을 참조할 필요가 없다. [파일 입출력](../../Assets/Scripts/World/SaveFiles/GridSandboxSaveFile.cs) |
| Presentation | 씬 컴포넌트가 입력과 화면을 연결한다. `GridWorldBehaviour`가 씬의 환경 제공자를 수집해 `GridDefinitionSO.CreateWorld`에 넘긴다. Authoring 폴더의 이 SO도 Presentation에 속하며 실제 씬 에셋이 참조한다. [씬 진입점](../../Assets/Scripts/World/Presentation/GridWorldBehaviour.cs) |
| Editor / Contracts.Tests | Editor는 에셋 작성, Player 빌드, 내부 검사를 맡는다. 별도 Editor 전용 Contracts.Tests는 friend 권한 없이 씬 에셋과 공개 명령으로 구축·결제·복원 성공과 거절을 검사한다. [어셈블리 검사](../../Assets/Scripts/World/Editor/GridCoreTests.cs) · [콘텐츠 공개 계약](../../Assets/Tests/WorldContracts/WorldContentContractTests.cs) |

## Runtime에 함께 두는 경계

- **건설·시설·운반.** `ConstructionSystem.TryStart`는 시설 부지를 예약한 다음 현장을 등록한다. 완공은 같은 예약을 설비로 바꾸며 창고 설치도 건설 공급처에 전달된다. `IConstructionSites`와 `IConstructionStock`은 내부에서 예약·재고 명령을 제한한다. 어셈블리를 나누려면 먼저 시설 정의, 부지 예약과 완공 사이에서 외부에 허용할 권한을 정해야 한다. [건설 명령](../../Assets/Scripts/World/Construction/ConstructionSystem.cs) · [시설과의 계약](../../Assets/Scripts/World/Construction/ConstructionPorts.cs)
- **방어.** 터렛 설치·철거는 시설에서 방어 시스템에 전달한다. 약탈이 확정되면 월드가 이를 주민 목격 기록에 연결한다. 방어를 분리하려면 창고 반출과 전리품 처리, 설비의 공격·전력 상태를 넘기는 계약이 필요하다. [방어 시스템](../../Assets/Scripts/World/Defense/DefenseSystem.cs) · [습격 목표](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs)
- **콘텐츠 조립.** `WorldContentCatalogSO.CreateWorld`는 각 에셋의 등록 여부를 검사하고 새 월드에 신체·물품·시설·침공자·주민 일과를 등록한다. 시설 설계도는 공정·환경 출력·단자 기능을 조합해 내부 시설 정의를 만든다. 이 작성 경로를 독립시키려면 월드 생성 때 쓸 등록 계약이 먼저 필요하다. 기존 에셋에는 스크립트 GUID와 어셈블리 이름이 함께 기록돼 있으므로 SO를 옮길 때는 기존 씬 카탈로그로 재검증한다. [월드 카탈로그](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs) · [기존 씬 에셋](../../Assets/Settings/World/GridSandbox.asset)
- **월드 저장·복원.** `GridWorldPersistence`는 새 월드 후보에 시설·건설·액터·주민·방어·상점을 복원한다. 서로 참조하는 예약·물품·배치가 유효해야 호출자가 후보를 넘겨받는다. 각 영역의 복원 권한은 Runtime과 해당 소유자에 두고, 파일 포맷 처리를 SaveFiles로 분리한다. [월드 복원](../../Assets/Scripts/World/SaveFiles/GridWorldPersistence.cs)

## Player와 검증 도구

`DUNGEONSTORY_GRID_RENDERED_QA`를 적용한 Player에서는 벤치마크가 커맨드라인으로 시작된다. 월드 틱과 뷰에서 벤치마크의 CPU 계측 구간을 사용하므로 QA를 독립시킬 때는 이 역참조를 먼저 풀어야 한다. Windows Mono Player가 로딩 중 실행하는 `WorldCodePreparation`은 별도 경로다. 준비 대상으로 표시한 타입의 어셈블리가 바뀌면 검색 대상에도 반영해야 한다. [Player 빌드](../../Assets/Scripts/World/Editor/GridRenderedPlayerBuild.cs) · [벤치마크 진입점](../../Assets/Scripts/World/Presentation/GridRenderedBenchmark.cs) · [Mono 코드 준비](../../Assets/Scripts/World/Presentation/WorldCodePreparation.cs)
