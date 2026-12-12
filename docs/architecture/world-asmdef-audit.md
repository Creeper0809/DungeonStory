# 새 월드 asmdef 경계 검토

**2026-11-22 기준, 현재 모듈 배치는 유지할 만하다.** 컴파일 의존성에는 순환이 없고, 주민·시설은 Research를 직접 참조하지 않고도 연구 일감과 해금 판정을 사용한다. 우선 손볼 곳은 불필요한 참조 3개, 정상 명령과 저장 복원의 판정 차이, 공급 계약에 드러나지 않는 선행 조건이다.

[전체 28개 어셈블리 참조도 · SVG](diagrams/world-asmdef-matrix.svg) · [PNG](diagrams/world-asmdef-matrix.png) · [연구 실제 호출 경로 · SVG](diagrams/world-asmdef-call-paths.svg) · [PNG](diagrams/world-asmdef-call-paths.png)

## 검사 범위와 근거

- 새 월드 26개와 Editor·공개 계약 테스트 각 1개를 포함했다. C# 469개의 소속을 가장 가까운 asmdef·asmref로 결정한 뒤 Unity Bee의 Editor 컴파일 입력과 파일별로 대조했다. 누락 0개, 모듈별 AGENTS.md 누락 0개다. 환경·경로는 Grid, 씬 작성 코드는 Presentation, 시설 SO는 Facilities로 연결되는 asmref 4개를 적용했다. 공용 Platform과 Unity 패키지는 외부 참조로 구분했다. 폐기 예정 old의 내부 구조는 조사 범위 밖이다.
- 새 월드 간 **직접 참조 189개**를 전부 분류했다. 일반 Windows Player 조건의 DLL에 나타나는 참조 137개, Editor·공개 계약 테스트가 사용하는 참조 48개, 컴파일러가 상속 타입 해석을 위해 요구하는 참조 1개, 삭제 실험을 통과한 참조 3개다. 선언 밖의 새 월드 DLL 참조와 선언 그래프의 순환은 없었다.
- 현재 소스와 Unity 6000.3.28f1의 Win64 컴파일 인자로 QA 심볼을 제거한 26개 DLL을 임시 위치에서 의존 순서대로 컴파일했다. 기존 Unity Editor DLL, 직전 연구 QA Player DLL과 비교했다. 제거 후보는 임시 컴파일 인자에서만 빼서 일반 Player·QA Player·Editor 조건에서 확인했다. 씬 실행·성능 측정·다른 플랫폼 빌드는 이번 범위 밖이다.
- 의존성 전체를 기계적으로 확인하고, 쓰기 권한·저장·교체 가능한 공급자 등 위험이 큰 경로는 소스로 추적했다. 아래 동작상 위험은 별도 표기가 없으면 정적 판정이다. 임시 분리 실험 및 컴파일 결과와 게임에서 재현한 결함을 구분했다.

## 실제로 제거할 수 있는 참조

| 참조 | 임시 컴파일 결과 | 판단 |
|---|---|---|
| Persistence → Construction | Custody 참조와 함께 제외해도 세 조건에서 성공 | 제거 가능 |
| Persistence → Custody | Construction 참조와 함께 제외해도 세 조건에서 성공 | 제거 가능 |
| Presentation → Admissions | 제외해도 세 조건에서 성공 | 제거 가능 |
| SaveFiles → Admissions | 세 조건 모두 CS0012 발생 | 유지. GridWorldSaveData의 기반 클래스 WorldMembershipSave를 컴파일러가 해석해야 한다. |

저장 파일 코드가 Admissions 메서드를 한 번도 호출하지 않아도 기반 클래스는 컴파일 의존성에 포함된다. DTO 상속 변경은 저장 호환성에 영향을 주므로 참조 한 줄을 없애려고 변경할 이유가 작다. [저장 DTO](../../Assets/Scripts/World/Persistence/GridWorldSaveData.cs#L54) · [오류가 난 저장 검사](../../Assets/Scripts/World/SaveFiles/GridSandboxSaveFile.cs#L74)

## 먼저 고칠 경계

| 우선순위 | 실제 호출 경로와 영향 | 수정 방향 |
|---|---|---|
| 저장 무결성 | 일반 진열대 명령은 잔여 재고·입고 예약이 있으면 판매품 변경을 거절한다. 복원은 실재고 → 판매품 → 보충 목표 순으로 읽으면서 실재고·목표가 최종 판매품과 독립 보충 기능의 허용 품목에 맞는지 함께 검증하지 않는다. 품목을 바꾼 비정상 저장에서 상태가 어긋날 수 있다. [일반 명령](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L468) · [복원](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L145) · [목표 복원](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L524) | 시설 소유자가 복원된 최종 조합을 검사한다. 정상 저장에는 이미 진열된 재고가 있으므로 UI의 ‘교체 시 비어 있어야 함’ 조건을 그대로 재사용하면 안 된다. 독립 보충 기능을 같이 가진 시설도 허용한다. |
| 시설 등록 권한 | Presentation의 GridDefinitionSO가 정식 카탈로그 조립 뒤 additionalTables를 읽어 시설 정의를 직접 추가한다. 문자열 재료 ID는 정식 WorldItemSO 등록 여부를 확인하는 경로를 건너뛴다. 현재 샌드박스의 해당 배열은 비어 있다. [씬 조립](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L42) · [별도 등록](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L62) · [시설 정의 명령](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L247) | 기존 씬·테스트의 사용처를 구분하고 일반 씬은 카탈로그의 타입이 있는 시설 정의를 참조하게 한다. 필요한 호환 입력도 같은 재료 검사를 거치게 한다. |
| 가게와 식당의 계약 | ShopSimulation 생성자는 IShopFacilities를 받는다. 뷔페 설정은 이를 IRestaurantFacilities로 형변환하고 바로 MaximumServings를 호출한다. 뷔페를 제공하면서 첫 계약만 구현한 공급자는 거절 결과 대신 null 역참조 경로에 들어간다. 기본 시설 어댑터는 둘 다 구현한다. [생성 계약](../../Assets/Scripts/World/Shops/ShopSimulation.cs#L23) · [형변환](../../Assets/Scripts/World/Shops/RestaurantService.cs#L175) · [뷔페 명령](../../Assets/Scripts/World/Shops/RestaurantService.cs#L211) | 조립 시 식당 기능 계약을 명시하고 뷔페 제공 시설의 필수 계약을 검증한다. 상점만 있는 공급자는 그대로 쓸 수 있어야 한다. |
| 약탈 출고 권한 | 방어 모듈에 주는 조회가 모든 시설 노드를 IRaidTarget으로 돌려준다. 현재 습격은 목표를 고를 때 약탈 가능 여부를 검사하지만, 포트의 TryWithdraw 자체는 OffersLoot 확인 없이 재고를 꺼낼 수 있다. 현재 약탈 AI가 잘못 출고했다는 관측은 없다. [노드 제공](../../Assets/Scripts/World/Industry/RaidFacilityAccess.cs#L10) · [출고 구현](../../Assets/Scripts/World/Industry/FacilityNode.cs#L97) · [현재 호출자 검사](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs#L47) | 약탈 출고 명령에서도 권한과 가용 재고를 검사한다. 피해 대상·전리품 대상의 실제 규칙이 더 갈라질 때 포트를 분리한다. |
| 주민의 작업 공급자 교체 | ResidentSystem이 IResidentStationWork의 구체 타입을 검사한다. WorldStationWork일 때만 등록된 업무 목록을 읽고, 단독 구현에는 조리·계산·제작 세 종류를 준다. 현재 조립은 연구를 정상 등록하지만 같은 인터페이스를 단독 주입하면 연구 업무를 발견하지 못한다. [분기](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L110) · [고정 목록](../../Assets/Scripts/World/Residents/ResidentStationDuty.cs#L35) · [실제 조립](../../Assets/Scripts/World/Composition/GridWorld.cs#L259) | 공급자가 제공하는 업무 목록과 도착 조건을 계약 또는 필수 조립 인자로 전달한다. 기존 단독 공급자 사용처를 같이 확인한다. |
| 전투 피해의 진입점 | 월드에서 얻는 Bodies가 TryApplyCombatHit를 직접 공개한다. 정상 침공자의 ReceiveHit는 피해 직후 쓰러짐을 확인하고 기록한다. 다른 호출자가 본체에 직접 피해를 주면 이 후속 처리를 건너뛸 수 있다. [월드 공개 루트](../../Assets/Scripts/World/Composition/GridWorld.cs#L150) · [피격 명령](../../Assets/Scripts/World/Actors/ResidentBodySystem.cs#L119) · [정상 호출](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs#L301) | 전투 피해를 적용하는 권한은 전투 조립 경로에 제공하고, 부상·치료 등 다른 용도의 도메인 명령과 구별한다. |

### 콘텐츠 확장과 디버그 권한

- **운반 목적지.** 예약은 IHaulDestination을 공유한다. 경로 정책과 저장 복원은 RestockDemand 여부로 판단해 나머지를 건설 현장으로 처리한다. 세 번째 종류를 추가하면 경로·작업 단계·저장을 같이 고쳐야 한다. 세 번째 목적지가 생길 때 목적지 종류의 안정 키와 도착·복원 방식을 명시하는 편이 낫다. 기존 두 종류에서 배송 실패를 관측한 결과는 아니다. [경로 선택](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs#L122) · [도착 처리](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L634) · [저장](../../Assets/Scripts/World/Construction/ConstructionCheckpoint.cs#L117)
- **외부 가스 SO.** 씬 설정은 에셋을 ID로 바꾼 뒤 런타임 채널을 확인한다. 등록한 것과 ID가 같은 다른 SO를 고르면 그 차이를 잃는다. 정식 카탈로그에서 해당 에셋 인스턴스와 채널 종류를 함께 확인하게 한다. [씬 입력](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L48) · [카탈로그와 비교](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs#L83)
- **샌드박스 전용 권한.** 주민 상세창의 신체 디버그 버튼은 일반 컴파일에서도 직접 치료·부상·절단 명령으로 이어진다. 샌드박스를 일반 플레이 화면에 포함할 때는 디버그 모드로 제한할지 결정해야 한다. 출시 씬에 이 UI가 포함됐다는 뜻으로 해석하지 않았다. [버튼 처리](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs#L409) · [표시 조건](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs#L1288)
- **테스트만 호출하는 명령.** TryAddHouseholdMember는 월드에서 도달할 수 있지만 현재 소스의 직접 호출자는 공개 계약 테스트다. 실제 가구원 편입 기능에서 쓸 계약인지 확인 후 유지·축소를 판단한다. [명령](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L304) · [테스트](../../Assets/Tests/WorldContracts/ResidentPartnershipTests.cs#L197)

## 지금 나눌 곳과 같이 둘 곳

- **Facilities는 콘텐츠 작성과 설치 후 동작의 경계를 먼저 설계할 후보**다. 39개 파일에서 시설 작성 코드 17개를 제외한 나머지 22개는 임시 컴파일에서 Construction.Authoring과 Defense.Authoring 참조를 모두 빼도 통과했다. 작성 코드 17개를 독립 DLL로 옮기면 첫 컴파일에서 접근 제한 오류 10건이 발생했다. FacilityRecipe·FacilityTransportStrategy·KitchenRecipes 등을 일괄 public으로 바꾸는 방식은 API를 넓힌다. 설치 전 불변 정의를 만드는 좁은 생성 계약을 먼저 정한 뒤 물리적 분리를 결정하는 편이 낫다. [시설 SO 조립](../../Assets/Scripts/World/Content/Facilities/FacilityFeatureSO.cs) · [시설 정의 생성자](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L91)
- **Residents도 크지만 지금 파일 수를 이유로 분리할 근거는 약하다.** 83개 중 Content가 55개이며, 이를 제외한 28개는 별도로 컴파일된다. 반대편을 독립 어셈블리로 옮기면 ResidentExecutor·ResidentActivity·JournalKind 등 접근 제한 오류가 첫 컴파일에서 62건이다. 이 숫자는 고유 타입 개수도, 분리에 필요한 최종 변경 건수도 아니다. 현재는 내부 실행기를 숨길 이점이 있다. 업무 목록의 구체 타입 분기부터 고치는 편이 작고 효과가 확실하다. [실행기 작성](../../Assets/Scripts/World/Residents/Content/ResidentExecutorSO.cs)
- **Composition, Persistence와 Grid는 유지한다.** Composition의 참조 19개는 월드의 생성·서비스 연결·틱 순서를 책임지는 조립부에 집중돼 있다. Persistence는 도메인별 복원 명령을 순서대로 호출한다. Grid는 셀·경계·방·환경·길찾기의 내부 변경을 공유하며 새 월드 도메인 참조가 0개다. 셋의 참조 수 또는 하위 폴더 수만으로 분할할 이유는 없다. [월드 조립](../../Assets/Scripts/World/Composition/GridWorld.cs#L220) · [복원 순서](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs) · [Grid 책임](../../Assets/Scripts/World/Spatial/AGENTS.md)
- **Research는 현재 분리 방식이 맞다.** 던전별 진행도·작업자 예약·완료 기록이 한 모듈에 있고, SO 조립은 Research.Authoring에 있다. Facilities에는 해금 여부만 묻는 함수가 주입되고, 주민은 기존 작업 공급 계약을 사용한다. 공개 연구 원장(감사 당시 ResearchSystem, 현재 ResearchLedger)으로는 임의로 진행도를 올리거나 완료 기록을 삽입할 수 없다. [연구 조립](../../Assets/Scripts/World/Composition/GridWorld.cs#L226) · [공개 명령](../../Assets/Scripts/World/Research/ResearchLedger.cs)
- **Editor 예외를 구분한다.** Facilities와 Workforce는 UNITY_EDITOR에서만 World.Editor에 내부 접근을 준다. 공개 계약 테스트 어셈블리는 friend가 아니다. Grid·ContentDefinitions·Residents·Presentation에는 autoReferenced가 켜져 있다. 기본 Editor DLL은 이 중 3개를 직접 사용하므로 일괄 비활성화할 근거가 없다. [시설 예외](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L9) · [작업자 예외](../../Assets/Scripts/World/Construction/WorkforceSimulation.cs#L9)

## 어셈블리별 대장

파일 수는 소속 C# 원본, 참조는 새 월드 내부의 선언된 직접 참조다. 모듈명을 누르면 해당 책임 지침을 볼 수 있다.

| 어셈블리 | 파일 | 참조하는 모듈 |
|---|---:|---|
| [Actors](../../Assets/Scripts/World/Actors/AGENTS.md) | 23 | ContentDefinitions, Grid |
| [Admissions](../../Assets/Scripts/World/Admissions/AGENTS.md) | 2 | Actors, Custody, Defense, Grid, Residents, Shops, Workforce |
| [Composition](../../Assets/Scripts/World/Composition/AGENTS.md) | 3 | Actors, Admissions, Construction, Construction.Authoring, ContentDefinitions, Custody, Defense, Defense.Authoring, Facilities, FacilityNetworks, Grid, MedicalCare, Medicine, Persistence, Research, Research.Authoring, Residents, Shops, Workforce |
| [Construction](../../Assets/Scripts/World/Construction/Sites/AGENTS.md) | 4 | Actors, FacilityNetworks, Grid, Hauling, Inventory |
| [Construction.Authoring](../../Assets/Scripts/World/Content/Construction/AGENTS.md) | 5 | Actors, Construction, ContentDefinitions, FacilityNetworks, Residents |
| [ContentDefinitions](../../Assets/Scripts/World/Content/Shared/AGENTS.md) | 10 | Grid |
| [Contracts.Tests](../../Assets/Tests/WorldContracts/AGENTS.md) | 72 | Actors, Admissions, Composition, Construction, ContentDefinitions, Custody, Defense, Facilities, FacilityNetworks, Grid, Hauling, Inventory, MedicalCare, Persistence, Presentation, Production, Relationships, Research, Residents, SaveFiles, Shops, Workforce |
| [Custody](../../Assets/Scripts/World/Custody/AGENTS.md) | 3 | Actors, Grid, Residents |
| [Defense](../../Assets/Scripts/World/Defense/AGENTS.md) | 8 | Actors, Grid, Residents |
| [Defense.Authoring](../../Assets/Scripts/World/Content/Defense/AGENTS.md) | 17 | Actors, ContentDefinitions, Defense, Grid, Residents |
| [Editor](../../Assets/Scripts/World/Editor/AGENTS.md) | 52 | Actors, Admissions, Composition, Construction, Construction.Authoring, ContentDefinitions, Contracts.Tests, Custody, Defense, Defense.Authoring, Facilities, FacilityNetworks, Grid, Hauling, Inventory, MedicalCare, Medicine, Persistence, Presentation, Production, Relationships, Research, Residents, SaveFiles, Shops, Workforce |
| [Facilities](../../Assets/Scripts/World/Industry/AGENTS.md) | 39 | Actors, Construction, Construction.Authoring, ContentDefinitions, Custody, Defense, Defense.Authoring, FacilityNetworks, Grid, Hauling, Inventory, Production, Residents, Shops |
| [FacilityNetworks](../../Assets/Scripts/World/FacilityNetworks/AGENTS.md) | 3 | Grid |
| [Grid](../../Assets/Scripts/World/Spatial/AGENTS.md) | 29 | 없음 |
| [Hauling](../../Assets/Scripts/World/Hauling/AGENTS.md) | 3 | Grid, Inventory |
| [Inventory](../../Assets/Scripts/World/Inventory/AGENTS.md) | 7 | 없음 |
| [MedicalCare](../../Assets/Scripts/World/MedicalCare/AGENTS.md) | 8 | Actors, Facilities, Grid, Hauling, Inventory, Medicine, Residents, Workforce |
| [Medicine](../../Assets/Scripts/World/Medicine/AGENTS.md) | 11 | Actors, ContentDefinitions, Grid, Inventory, Residents |
| [Persistence](../../Assets/Scripts/World/Persistence/AGENTS.md) | 2 | Actors, Admissions, Construction, Custody, Defense, Facilities, Grid, MedicalCare, Research, Residents, Shops, Workforce |
| [Presentation](../../Assets/Scripts/World/Presentation/AGENTS.md) | 44 | Actors, Admissions, Composition, Construction, ContentDefinitions, Custody, Defense, Facilities, FacilityNetworks, Grid, Inventory, MedicalCare, Persistence, Production, Relationships, Research, Residents, SaveFiles, Shops, Workforce |
| [Production](../../Assets/Scripts/World/Production/AGENTS.md) | 3 | Inventory |
| [Relationships](../../Assets/Scripts/World/Relationships/AGENTS.md) | 3 | 없음 |
| [Research](../../Assets/Scripts/World/Research/AGENTS.md) | 4 | Grid, Residents |
| [Research.Authoring](../../Assets/Scripts/World/Content/Research/AGENTS.md) | 2 | ContentDefinitions, Facilities, Research, Residents |
| [Residents](../../Assets/Scripts/World/Residents/AGENTS.md) | 83 | Actors, ContentDefinitions, Grid, Relationships |
| [SaveFiles](../../Assets/Scripts/World/SaveFiles/AGENTS.md) | 2 | Admissions, Composition, Grid, Persistence |
| [Shops](../../Assets/Scripts/World/Shops/AGENTS.md) | 11 | ContentDefinitions, Grid, Production, Residents |
| [Workforce](../../Assets/Scripts/World/Construction/AGENTS.md) | 16 | Actors, Construction, Custody, Defense, Facilities, FacilityNetworks, Grid, Hauling, Inventory, Residents |
