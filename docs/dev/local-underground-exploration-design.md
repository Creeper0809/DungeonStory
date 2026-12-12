# 지하 발견과 던전 운영 편입 설계

2026-12-07. 상태: 코드 설계안. 이번 작업은 문서 작성이며 게임 구현·Unity 검증은 수행하지 않았다.

## 2026-12-08 표시 규칙 변경 — 아래 초기 시야 설계보다 우선

사용자는 주민 중심의 RTS식 시야 대신 테라리아처럼 카메라에 잡힌 공간을 보되, 어두우면 가리는 방향을 선택했다.

- 화면 표시의 기준은 실제 조도다. 주민이 떠났다는 이유로 밝은 공간을 기억 화면으로 바꾸지 않는다.
- 지상의 햇빛·달빛과 실내외 조명은 기존 환경 조명 계산을 사용한다. 불이 켜진 지하는 볼 수 있고, 광원이 사라져 어두워지면 다시 가린다.
- 탐험 기록·작업 허용은 화면 밝기와 분리해 보존한다. 암반 너머 미발견 공동은 카메라 이동만으로 공개하지 않는다.
- 어두운 곳의 인물·물품·실시간 변화는 표시하지 않는다. 재고 등 자기 시설의 운영 보고는 기존 정책을 유지한다.
- 어둠이 시작되는 조도와 경계 표현은 SO로 설정하고, 도트 밀도를 유지한다. 카메라 표시·클릭·선택·상세 정보가 같은 표시 가능 판정을 사용해야 한다.

조도 기반 전환은 LightVisibility/play-02에서 현재 소스 컴파일, 공개 계약과 실제 Demo 낮·밤/지하 광원 on-off 화면으로 확인했다. 전체 지하 굴착→취수 운영과 Release/GC 검증은 별도 미완료 범위다.

### 맵 안팎 공통 가림 구현 (2026-12-08)

실제 격자의 조명/관측과 바깥 시드 높이/광량을 `DungeonReadVisibilityCell`에서 같은 표본으로 읽는다. 내부/외부 마스크와 지형 표면 조명은 `DungeonSurfaceVisibility`의 거리·벽 차단·픽셀 양자화를 공유한다. 좌우 끝 및 CPU 모서리 전용 태그와 외부 깊이 차광은 제거했다. 일반 인물/물품 공개와 탐험 저장 권한은 기존 원장을 유지한다.

현재 소스 Unity 데모6화면과 공통 HLSL의 위치 이동 비교6조건, 벽 차단, GPU 관측 원장 일치와 깊은 지하 누출 검사를 완료했다. 전체 Release/GC는 재측정하지 않았다.

## 1. 플레이 범위

지하는 던전을 확장하면서 발견하고 생산·생활 공간으로 편입하는 장소다. 별도 탐험 화면, 지속적인 탐험대 조작, 동굴마다 반복되는 습격 전선은 도입하지 않는다.

첫 장면: 침실 확장을 위해 채굴 → 벽 너머 공동 일부 발견 → 주민이 접근하며 호수 확인 → 입구를 봉쇄하거나 조사 지시 → 작업 허용 구역으로 지정 → 기존 펌프·배관·운반·시설 건설로 운영에 편입.

첫 구현에는 시야·탐험 기억·조사 작업·일반 작업 허용 범위와 동굴/물가 표현을 넣는다. 기존 동굴·지하 호수를 사용한다. 버섯 군락은 기존 채집 자원으로 소량 추가한다. 금지된 힘의 유적·지하 적·생태계·새 전투는 후속 콘텐츠로 남긴다. 발견 자체로 전투나 자원 보상을 자동 발생시키지 않는다.

## 2. 확인한 기존 경로

지식베이스 query는 freshness 검사에서 stale로 거절됐다. 아래 판단은 현재 원본 C# 호출 경로를 확인한 결과다.

| 기능 | 현재 코드 | 설계에 미치는 영향 |
|---|---|---|
| 시선 | [Grid.cs](../../Assets/Scripts/World/Spatial/Grid.cs), `HasLineOfSight` / `SightStepIsClear` | 막힌 목표 셀도 거절. 암반의 노출면을 발견하는 용도로 그대로 쓰면 안 됨 |
| 굴착 | [GroundResourceField.cs](../../Assets/Scripts/World/Construction/GroundResourceField.cs) → [IExcavationTerrain](../../Assets/Scripts/World/Construction/ConstructionPorts.cs) → [GridWorld.SpaceAccess](../../Assets/Scripts/World/Composition/GridWorld.cs) → [WorldGridSimulation](../../Assets/Scripts/World/Spatial/WorldGridSimulation.cs) | 작업·산출·지지 검사·환경 변경을 재사용. 탐험이 셀을 직접 변경하지 않음 |
| 변경 통지 | [GridChange](../../Assets/Scripts/World/Spatial/PlacementModels.cs), `GridWorld.Changed` | 셀/경계 변경으로 필요한 관찰자만 무효화. 새 전역 이벤트 버스 불필요 |
| 이동 | [ResidentWorkContracts.cs](../../Assets/Scripts/World/Residents/ResidentWorkContracts.cs) | `TryPlanActivityPositionAvoiding` / `TryMoveForActivityAvoiding` / `StopActivityMovement` 재사용 |
| 시설 작업 | [ResidentStationDuty.cs](../../Assets/Scripts/World/Residents/ResidentStationDuty.cs) | 실제 시설 ID로 접근함. 조사 지점을 가짜 시설 ID로 만들어 끼우지 않음 |
| 수동 지시 | [DirectedOrders.cs](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs), [ResidentDirectedWork.cs](../../Assets/Scripts/World/Residents/ResidentDirectedWork.cs) | 명령 평가·취소·긴급 욕구 우선 처리 재사용. 조사 목적지/진행은 조사 소유자에 둠 |
| 월드맵 지식 | [KnowledgeArchive.cs](../../Assets/Scripts/World/Intelligence/KnowledgeArchive.cs) | HexWorld용. 로컬 CellCoord 시야를 이 원장에 넣지 않음 |
| 지형/수역 | [LocalTerrainGenerator.cs](../../Assets/Scripts/World/TerrainGeneration/LocalTerrainGenerator.cs), [NaturalCaveCarver.cs](../../Assets/Scripts/World/TerrainGeneration/NaturalCaveCarver.cs) | 현재 공동·통로·호수 생성 유지. 발견할 때 지형을 새로 생성하지 않음 |
| 자원 | [ResourceSites 지침](../../Assets/Scripts/World/ResourceSites/AGENTS.md), GroundResourceField | 영구 채취 지점과 일회 채집물의 기존 수량·생산 권위 유지 |
| 저장 | [WorldCheckpoint.cs](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs), [GridWorldSaveData.cs](../../Assets/Scripts/World/Persistence/GridWorldSaveData.cs) | 조사 시점 버전 101. 구현 시 최신 버전에서 새 마이그레이션을 추가 |
| 알림 | [GridEventNotifications.cs](../../Assets/Scripts/World/Presentation/GridEventNotifications.cs) | 우측 알림 표현 재사용. 현재 합류·건강 등 개별 연결이 있어 범용 발견 알림 API가 이미 있다고 가정하지 않음 |

## 3. 상태와 권위

| 상태 | 소유자 | 저장 |
|---|---|---|
| 실제 암반·공동·경계·문 | 기존 Grid | 기존 저장 |
| 실제 물량·오염 | 기존 Liquids | 기존 저장 |
| 광맥·버섯·현장 물품·시설 | 기존 ResourceSites / GroundResourceField / Inventory / Facilities | 기존 저장 |
| 탐험한 셀·마지막 관측 외형·발견 알림 처리 | 새 LocalExploration의 내부 ExplorationKnowledge | 저장 |
| 일반 작업 허용 셀 | LocalExploration | 저장. 탐험 여부와 별도 비트 |
| 조사 요청·요청 범위·진행 상태·배정 의도 | 내부 SurveyOrders | 저장 |
| 현재 시야·관찰자별 가시 셀·dirty 목록 | ExplorationKnowledge 파생 버퍼 | 재구성 |
| 주민 활동·욕구·신체·이동 | 기존 Residents / Actors / Workforce | 기존 저장 |
| 안개 텍스처·기억 지형 메시·장식 풀 | Presentation | 재구성 |

지식은 로컬 맵 인스턴스별로 보관한다. 첫 적용은 본거지이며, 요새 전투에 새 안개 규칙을 일괄 적용하지 않는다. 원정 맵으로 이동해도 본거지 지식을 좌표만으로 공유하지 않는다. 하늘·원경 배경은 유지하고 실제 미탐험 지형과 그 안의 오브젝트를 가린다.

탐험 기억은 플레이어가 알고 있는 정보다. 자원 수량이나 물리 지형을 결정하는 두 번째 원장이 아니다. 실제 소비·채굴·건설은 현장 도착 시 각 소유자가 다시 검사한다.

### 시야 3상태

- 미탐험: 내부 지형·호수·광맥·물품·생물을 숨긴다. 검은 영역의 외곽선이 실제 공동 모양을 미리 드러내지 않는다.
- 기억: 마지막 관측 지형·경계·시설의 정적 외형과 발견 자원 위치만 어둡게 보여준다. 현재 생물·떨어진 물품·시설 진행도·물의 최신 변화는 보여주지 않는다.
- 관찰 중: 현재 실제 모습과 조회 가능한 정보를 보여준다.

벽·문 경계의 가까운 면을 발견한 상태는 셀 공개와 별도로 기억한다. 문 앞쪽 면을 알게 됐다고 문 뒤 셀을 공개하지 않으며, 가림 마스크도 이 경계를 보존한다.

현재 시야는 실제 조도로 결정한다. 주민이 없어도 밝은 셀을 공개하며, 주민이 있어도 임계값 미만이면 숨긴다. 광원이 닿는 열린 공간과 인접 암반 표면만 공개하고 벽 너머는 숨긴다. 자원 상세 수량·오염은 기존 정보 정책을 유지한다.

현지의 의식 있는 주민 관찰자는 조사와 발견 개인 기록의 귀속을 제공한다. 고객·적·포로와 원격 여행자는 관찰자로 등록하지 않는다. 화면 공개는 이 등록과 독립적으로 실제 빛을 따른다.

### 암반과 문의 노출면

기존 `HasLineOfSight`의 전투·목격 의미는 유지한다. Grid에 관찰용 추적 계약을 추가하고 내부 격자 교차 계산을 공유한다.

- 빈 셀은 보인다. 처음 부딪힌 막힌 셀의 노출면은 발견한다. 그 뒤 셀은 보이지 않는다.
- 벽·닫힌 문은 해당 경계의 가까운 면까지만 보인다. 경계 너머의 셀을 공개하지 않는다.
- 대각선 모서리 통과는 기존 엄격한 경계 검사를 유지한다.
- 문이 열려 빛이 통과하는 비율과 시선 통과 여부는 같은 수치로 대신하지 않는다. 시야는 실제 열림/경계 규칙을 따른다.

첫 구현은 제한된 반경의 셀 후보를 기존 격자 추적기로 검사한다. 측정에서 필요해지면 같은 계약의 배치 FOV 알고리즘으로 교체하며, 물리 레이캐스트와 Collider는 추가하지 않는다.

## 4. asmdef 경계

새 실행 어셈블리는 `DungeonStory.World.Exploration` 하나만 추가한다. 플레이어의 로컬 지식과 조사 요청을 소유하고 Grid의 공간 계약만 참조한다. Residents·Presentation·Persistence를 역참조하지 않는다.

```mermaid
flowchart TD
  Composition --> Exploration
  Composition --> Residents
  Composition --> Workforce
  Presentation --> Exploration
  Persistence --> Exploration
  ContentDefinitions --> Exploration
  Exploration --> Grid
  Residents --> Grid
  Workforce --> Grid
  Presentation --> ContentDefinitions
```

화살표는 참조 방향이다. 기존 전체 어셈블리 그래프가 아니라 이번 변경 경계다.

- Grid: 관찰 추적과 경로 셀 제한 계약을 소유. Exploration 참조를 추가하지 않는다.
- Exploration: 불변 규칙, 로컬 지식, 조사 요청의 명령/조회. SO·MonoBehaviour 없음.
- Residents: 조사 행동 실행기와 작은 `IResidentSurveyWork` 포트. Exploration 구체 타입을 몰라도 실행 가능.
- Composition: 기존 `IResidentWork`, 주민 소속/신체/좌표, GridChange와 Exploration을 연결한다. 계산식·조사 완료 규칙을 복사하지 않는다.
- ContentDefinitions: 탐험 SO를 불변 규칙으로 컴파일. 신규 Exploration 참조는 허용하되 역방향 참조 금지.
- Presentation: 시야/기억 조회, 입력 전달과 그리기. 클릭으로 탐험 상태를 직접 바꾸지 않는다.
- Persistence: 저장 변환과 복원 순서. Exploration 내부 버퍼에 직접 쓰지 않는다.
- TerrainGeneration: 초기 실제 지형·자원 배치만 담당. 플레이어 시야에 의존하지 않는다.

새 `Exploration.Work` 어셈블리는 만들지 않는다. 조사 실행은 기존 주민 활동 수명에 붙이고 필요한 작은 어댑터는 Composition에 둔다. 별도 Jobs/ECS, DI 컨테이너, 범용 행동 프레임워크는 추가하지 않는다.

## 5. 타입과 공개 계약 초안

아래 신규 이름은 설계안이며 아직 존재하는 코드로 취급하지 않는다.

| 타입 | 책임 |
|---|---|
| `LocalExploration` | 외부에 공개하는 도메인 루트. 관찰자 입력, 공간 변경 반영, 조사/작업 허용 명령, 저장 캡처·검증 복원 |
| `ExplorationKnowledge` (internal) | 탐험/현재 시야, 관측 기억, 발견 중복 방지와 dirty chunk |
| `SurveyOrders` (internal) | 조사 요청 수명·경계·선점·중단·재개·완료. 물품과 신체를 소유하지 않음 |
| `ResidentSurveyExecutor` (internal, Residents) | 기존 활동 수명 안에서 이동·도착 보고·중단을 수행 |
| `WorldExploration` (internal, Composition) | 주민/명령/공간 포트 연결. 관찰자를 실제 현재 맵의 인원에서 수집 |
| `LocalExplorationView` (internal, Presentation) | 안개 마스크와 마지막 관측 지형의 표시 버퍼. 규칙을 판단하지 않음 |

루트 내부 컴포넌트는 실제 독립 상태가 있는 위 두 개만 분리한다. 전달만 하는 별도 Manager/Service/Repository 계층은 두지 않는다.

```csharp
// 의도와 반환 의미를 설명하는 초안. 오류/결과 값은 구현 시 프로젝트 형식에 맞춘다.
public interface ILocalKnowledgeQuery
{
    long Revision { get; }
    CellKnowledge Read(CellCoord cell); // Unknown / Remembered / Visible
    bool TryReadRemembered(CellCoord cell, out RememberedCell value);
    bool IsWorkAllowed(CellCoord cell);
    bool TryReadRememberedBoundary(BoundaryCoord edge, out RememberedBoundary value);
}

// Grid가 소유하는 제한된 경로 계약. Exploration 쪽 어댑터가 구현한다.
public interface ITraversalCellAccess
{
    long Revision { get; }
    bool Allows(CellCoord cell);
}
```

`LocalExploration`의 명령은 `TryRequestSurvey`, `TryCancelSurvey`, `TrySetWorkAccess`, `UpdateObserver`, `RemoveObserver`, `ApplyTopologyChange`, `Capture/Restore`로 한정한다. 탐험 전체 공개 같은 디버그 명령은 일반 UI/AI 계약에 넣지 않는다.

읽기 조회에 수정 가능한 배열·Dictionary를 노출하지 않는다. 바뀐 셀/청크는 caller-owned 버퍼로 복사하거나 revision 기반 순회 계약으로 전달한다. HUD용 기억 값은 실제 Grid/Facility 인스턴스를 포함하지 않는다.

## 6. 조사 행동과 기존 작업 재사용

조사는 시설 작업이 아니라 좌표를 따라 관찰 범위를 넓히는 주민 활동이다. 기존 StationDuty는 시설 접근을 전제로 하므로 가짜 시설을 만들지 않는다.

- `ResidentSurveySO`가 조사 행동을 기존 역할 행동 구성에 제공한다. 주민별 진행은 기존 ResidentAgent/실행기 수명에 둔다. 역할 ID별 실행 분기를 추가하지 않는다.
- SurveyOrders가 조사 범위와 알려진 통행 가능한 가장자리에서 다음 관찰 지점을 고른다. 실제 숨겨진 공동/호수 위치를 먼저 읽어 최적 경로를 고르지 않는다.
- 이동은 `TryPlanActivityPositionAvoiding` / `TryMoveForActivityAvoiding`을 재사용한다. 기존 신체 보행·턱·계단·수영·문 접근·보간을 그대로 거친다.
- 도착 후 실제 시야 갱신 결과를 받아 다음 지점을 선택한다. 목표에 도착했다는 이유로 원형 영역 전체를 공개하지 않는다.
- 조사 명령은 알려진 가장자리에서 시작한다. 검은 영역 방향을 지정할 수 있지만, 벽이면 굴착 필요 상태로 멈춘다. 조사 명령이 암반을 자동 제거하거나 물을 건너는 능력을 부여하지 않는다.
- 배고픔·수면·긴급 대응은 기존 주민 중단 규칙을 따른다. 조사 요청은 남기고 선점을 해제해, 회복 후 재배정하거나 다른 주민이 이어받는다.
- 취소하면 진행된 발견은 유지하고 다음 진입을 중단한다. 주민은 실제 경로로 허용된 생활권에 돌아온다. 물품/주민 위치를 이동시키는 보정은 없다.
- 막힘은 `경로 없음 / 굴착 필요 / 문 잠김 / 수영 불가 / 위험`으로 표시하고, 관련 revision 변경 때만 재시도한다. 매 틱 전체 길찾기를 반복하지 않는다.

UI의 조사 지시는 기존 DirectedOrders의 평가/취소 흐름과 연결할 수 있다. 실제 조사 예약·진행은 SurveyOrders 단일 소유이며 DirectedOrders에는 참조만 둔다.

## 7. 발견과 작업 허용을 분리

동굴이 보였다는 이유로 모든 운반꾼이 몰려들지 않도록, 발견한 지하의 일반 작업 허용 여부를 별도로 둔다.

- 초기 생활권은 허용. 새로 발견한 공동은 기본 보류. 사용자는 필요한 영역에 `작업 허용`을 지정하거나 문으로 출입을 제어한다. 관측한 곳에 직접 건설·채집을 지시하면 그 대상과 확인된 접근 동선의 작업 허용을 함께 명시해, 같은 장소를 다시 허용하는 조작을 줄인다. 숨은 동굴 전체를 자동 허용하지 않는다.
- 기존 문 권한은 그대로 유지된다. 작업 허용은 문을 열 권한을 주지 않는다.
- 일반 작업 후보와 경로의 중간 셀 모두 같은 접근 정책을 검사한다. 목적지만 검사하면 미탐험 공간을 지름길로 통과하게 된다.
- 새 제한은 기존 Navigation 검색·이동 검증에 읽기 포트로 연결한다. 캐시 키/유효성에 접근 revision을 포함한다. 함수 객체 주소를 정책 ID로 삼지 않는다.
- 조사 중에는 그 요청 범위의 알려진 관찰 지점까지만 이동을 허용한다. 조사 권한을 일반 운반/식사에 전파하지 않는다.
- 구역 허용을 철회했을 때 이미 안에 있는 인원의 퇴출 경로는 유지한다. 기존 긴급 대피·구조의 권한은 일반 작업 제한과 구분하고, 실제 통행/신체/문 안전 검사는 유지한다. 제어를 잃거나 현장에 갇히는 정책을 만들지 않는다.
- 고객·적의 실제 AI와 세계 시뮬레이션은 플레이어 안개 때문에 정지하지 않는다. 플레이어 소유 인원에 적용하는 지식 제한을 전 세력 공용 물리 규칙으로 만들지 않는다.

### 굴착 계획과 정보 누출

현재 GridWorkOrders는 GroundResourceField의 노드를 읽어 채취 지시를 만든다. 미탐험 영역에서 이 조회 결과로 광물 종류나 유무를 노출하면 안 된다.

검은 영역의 건설·수확·물품 선택은 거절한다. 굴착은 범위 좌표만 가진 보류 계획으로 접수할 수 있다. 이 계획은 기존 GroundResourceField의 명령 의도로 소유하며 아직 자원 수량을 예약하거나 자재 비용을 계산하지 않는다. 암반 면이 관찰되고 작업 접근이 가능해질 때 기존 채굴 지시로 승격한다. 빈 공동이면 채굴 산출 없이 계획을 정리한다. 승격은 한 번만 실행하며 취소/저장 대상이다.

## 8. 발견 알림과 정보 차단

관측 셀이 늘어날 때만 실제로 확인한 빈 공간·수면·채집 자원 사실을 분류한다. 아직 보이지 않은 공동의 총 면적·호수 수량·광맥 전체 범위는 알리지 않는다.

발견 기록은 알려진 셀의 연결 그룹을 기준으로 관리한다. 그룹 확장에 따라 매번 새 알림을 만들지 않고, 두 알려진 그룹이 합쳐지면 기존 기록을 병합한다. 기록 ID·소속 관측 셀·알림 처리 상태를 저장한다. ResourceSite처럼 원래 안정 ID가 있는 대상은 그 ID를 사용한다. 새 글로벌 CaveSystem은 만들지 않는다.

`DiscoveryRecorded` 같은 명시적 값 이벤트를 Composition에서 우측 알림/주민 기록에 연결한다. 알림은 자동 카메라 이동·정지·팝업을 발생시키지 않는다. 읽음/닫음 상태를 저장하며 복원 중 발견 이벤트를 재발행하지 않는다. GridWorld.Changed는 시야 무효화용, 발견 이벤트는 실제 신규 관측 결과용이다.

화면의 검은 오버레이만으로 완료하지 않는다. 다음 소비자에도 같은 지식 조회를 적용한다.

- 셀/시설 호버, 이름표, 선택 외곽선, 우클릭 메뉴, 미니맵, 자원 목록, 건설 가능 사유.
- 자동 운반·채집·식사·원수 취수의 후보 검색과 실제 경로 중간 셀.
- 적 목표 선택은 해당 아군의 실제 인지 범위와 기존 전투 규칙을 유지. 안개만 보고 실제 공격 가능 여부를 새로 판단하지 않음.
- 동적 인물/짐/파문/반짝임/빛 번짐은 보이는 영역에서만 렌더. 화면 밖 시뮬레이션의 물량·작업·피해는 계속 처리.

자기 시설이 보고하는 재고·정전·생산 완료 같은 기존 운영 정보는 유지한다. 시설의 보고와 현장 시야를 구분하며, 이런 운영 알림으로 숨은 적이나 동굴 지형을 공개하지 않는다.

어두운 기억 영역은 불투명 마스크로 숨긴다. 마지막 관측 데이터는 작업 허용·조사·저장을 위해 보존하며 숨은 실물을 화면에 그리지 않는다. 플레이어가 내린 굴착 계획은 별도로 유지한다.

## 9. 지하 아트·자원 SO

- `LocalExplorationProfileSO`: 표시 조도 임계값과 조사 관찰 반경, 발견 알림 최소 관측량, 조사 범위/중단 조건의 불변 설정. 런타임 탐험 비트와 활성 주민을 저장하지 않는다.
- `ResidentSurveySO`: 기존 행동 SO 방식으로 조사 실행기를 구성. 작업 우선순위·시간표·생존 욕구와 함께 평가.
- `UndergroundSceneryProfileSO`: 암반/동굴 안쪽 벽 스프라이트, 천장 접합부, 건조/습윤 조건별 이끼·자갈·드문 종유석, 원화 픽셀 밀도와 배치 밀도. 기존 WorldSiteArtSO에 참조 연결.
- 버섯: 기존 아이템/채집 정의를 공유하는 실제 GroundResourceField 노드. 생성 위치는 초기 지형의 바닥·수역·시작 부지와 충돌 검사 후 결정. 장식 버섯과 채집 가능한 버섯은 외형/선택 표시로 구별.

장식 위치는 시드·지형·표시 프로필에서 재구성하며 저장하지 않는다. 채집 자원 수량은 기존 원장에 저장한다. 굴착/침수로 조건이 바뀐 청크만 다시 그린다. 고정 장식은 타일맵 또는 청크 메시로 묶고 장식 하나마다 MonoBehaviour를 만들지 않는다. 원화 팔레트·픽셀 밀도·기존 지상 숲은 보존한다.

## 10. 틱 순서·성능

1. 기존 Grid 명령이 굴착/경계를 확정하고 GridChange를 발행한다.
2. 주변 관찰자의 시야를 dirty 처리한다. 닫힌 문/가려짐은 stale 시야를 즉시 무효화한다.
3. 주민의 기존 논리 이동·신체 상태 변화를 관찰자 입력으로 반영한다. 화면 보간 좌표는 사용하지 않는다.
4. 지형 변경/이동 관찰자를 재계산하고, 실제 신규 관측을 기억과 발견에 반영한다.
5. UI·조사 다음 지점·일반 작업 후보가 확정된 지식을 읽는다.

조도/지형 revision이 바뀔 때 고정 크기 배열로 현재 시야를 갱신한다. 화면은 변경된 16×16 청크만 갱신한다. 주민 관찰자 갱신은 조사·발견 귀속에 사용하며 조도 모드의 Visible을 덮어쓰지 않는다.

일반 재계산은 기존 스케줄러의 예산 안에서 분산할 수 있다. 단, 지연된 결과를 현재 시야로 계속 표시하지 않는다. 유효한 관측이 계산되기 전에는 기억/미탐험으로 처리한다. 신규 관측이 필요한 조사 이동은 관측 완료 후 다음 지점을 선택하며, 계산 지연을 이동 성공이나 정체 없는 운영으로 숨기지 않는다.

안개는 Point 필터 마스크와 dirty chunk 갱신을 사용한다. 안개 상태를 픽셀별 GameObject로 만들지 않는다. Jobs/Burst는 처음부터 추가하지 않고 실제 관찰자 수·시야 셀 수·비용을 측정한 뒤 판단한다.

## 11. 저장·취소·호환

새 저장: 탐험 비트셋, 마지막 관측의 정적 기억, 작업 허용 비트셋, 조사 요청/배정 의도, 발견 기록/알림 상태, 보류 굴착 계획. 현재 시야·경로·거리장·GPU 마스크·메시·dirty 큐는 저장하지 않는다.

관측 기억은 지형/경계 표시용 작은 값과 필요한 정의 ID만 담고 실제 재고/물량 원장을 복제하지 않는다. 물 표면 기억은 표시 정밀도로 양자화한다. 파일 전체/내부 배열 바이트 동일성을 요구하지 않는다.

복원: 실제 Grid/문/인물/수역/시설 → 탐험 기억과 계획 전체 검증 → 원자적 적용 → 현재 관찰자 재구성 → 시야 확정 → 작업 재개. 잘못된 좌표, 지도 크기 불일치, 중복/모순 배정, 필수 정의 누락은 실패로 반환한다. 새 버전에서 탐험 데이터 누락을 임의 전체 공개로 덮지 않는다.

탐험 기능 이전 저장의 마이그레이션은 기존 공개 정보 의미를 유지하도록 로컬 맵을 탐험한 상태로 한 번 이행한다. 초기 기억은 해당 저장의 실제 정적 상태에서 작성하고, 현재 시야는 환경 조도로 다시 계산한다. 기존 시설/작업은 허용 상태로 유지한다. 새 게임은 시작 생활권을 실제 관측한 상태에서 시작한다. 이 호환 경로를 버전별 명시 처리한다.

조사 취소/긴급 중단은 관측 결과를 되돌리지 않는다. 재개 시 경로를 새로 검사한다. 주민 실물·가방·수량은 기존 소유자에 유지한다. 조사자는 물품 보상을 자동 받지 않는다.

## 12. 구현 순서와 수용 검사

### A. 발견 시야와 기억

새 도메인/SO/관찰 추적, GridChange·관찰자 입력, 마스크·기억 표현·클릭 차단, 저장 경로까지 연결한다. 작은 벽/문/동굴 공개 계약과 실제 새 게임 화면으로 확인한다.

### B. 조사·접근·굴착 계획

기존 주민 활동/이동/DirectedOrders와 연결하고 일반 작업 후보·경로에 접근 정책을 적용한다. 검은 공간 채굴 계획은 관측된 면부터 순서대로 승격한다. 조사 중 욕구 해결/습격 대응/다른 주민 인계/귀환을 확인한다.

### C. 운영 편입과 아트

기존 동굴/호수의 접합부·물가·작은 채집 군락을 추가하고 발견→조사→작업 허용→펌프 건설/물 운반까지 실제 데모로 검증한다. 여기까지가 첫 완성 묶음이다.

필수 공개 계약/실제 화면 검사:

1. 벽 밖 공동을 못 보고, 노출 암반면만 발견. 대각 모서리와 닫힌 문 뒤가 새지 않음.
2. 벽을 뚫었을 때 실제 입구 빛과 조명이 닿는 곳만 공개한다.
3. 주민 부재/이동/기절과 무관하게 실제 밝기에 따라 공개한다. 무주민 광원 on/off를 확인한다.
4. 미탐험 자원은 목록·호버·자동 식사/취수/운반·우회 경로에 나타나지 않음. 숨겨진 실제 물/적은 정상 진행.
5. 기억 지역에서 보이지 않는 물 변화·적 이동·시설 상태가 실시간으로 새지 않음.
6. 탐험만 한 구역에 일반 작업자가 자동 진입하지 않음. 작업 허용 후 기존 물류로 연결. 허용 취소 시 인원은 실제로 빠져나옴.
7. 조사 중 식사/수면/습격 중단, 취소·재배정·저장 복원에 순간이동/선점 중복/발견 재알림 없음.
8. 미탐험 굴착 계획의 중도 취소/복원/승격에 이중 산출·암반 정보 누출 없음.
9. 호수 발견 후 실제 펌프/배관/운반/재고로 운영. 단순 화면 fixture와 실제 AI 완료를 구분.
10. 기존 버전 이행과 새 버전 손상 파일 거절. 관측 기억 재구성으로 저장 수량을 변경하지 않음.

최종 성능은 기능 정상 운영을 확인한 묶음에서 HUD 포함 QHD 3·4배속을 측정하고 GC 진단을 분리한다. 시각 조정 중에는 실제 PNG/GIF와 현재 컴파일만 좁게 반복한다. 이번 설계 문서는 구현/검증 PASS를 뜻하지 않는다.
