# 새 그리드의 네임스페이스와 클래스 설계

상태: 2026-11-18. 새 씬의 공간·배치·방·환경·탐색 구현과 격리 Unity 실행 검증을 마쳤다. 이번 변경은 **1×1 셀, 층당 세로 3칸, 방 단위 온도, 셀별 가스, 환경 모듈 확장**이다. 새 그리드의 저장·복원도 구현하고 검증했다. 저장 기준은 사용자가 정한 자연스러운 플레이 재개이며 기존 주민·시설의 연결은 아직 남았다. 기존 구현은 `Assets/Scripts/old`에 보존한다.

## 현재 공간 규칙

- `CellCoord(X, Y)`는 1×1 배치 셀의 좌표다. 세로 세 칸이 한 층에 해당한다. 기본 설정은 가로12칸×3층, `CellsPerFloor=3`, 실제 `Grid.Height=9`다. 1×3 크기의 건물은 세로 세 셀을 차지하는 footprint로 표현한다.
- `GridDefinitionSO`가 `Width`, `FloorCount`, `CellsPerFloor`, `CellWidth`, `CellHeight`를 작성한다. `Height`는 층수×층당 셀 수다. `GridCoordinates`는 셀 크기와 생성 시 Transform으로 좌표를 변환하며, Grid가 범위를 검사한다.
- 공간 점유, 경계, 이동 연결, 방 구획은 각 소유자에 둔다. 건물 연료·전력·생산·주민 욕구는 해당 기능의 책임으로 남긴다.
- 층 높이는 방 높이를 강제하지 않는다. 바닥·천장·벽으로 실제 밀폐한 영역이 한 방이다. 복층 공간도 연결된 셀 집합으로 취급한다.

## 네임스페이스와 파일 배치

새 코드 루트는 `Assets/Scripts/World`다. 런타임은 하나의 `DungeonStory.World.Runtime` asmdef이며 기존 게임 어셈블리를 참조하지 않는다. Editor 검사와 작성 도구는 별도 `DungeonStory.World.Editor` asmdef다.

| 네임스페이스 | 책임 |
|---|---|
| `DungeonStory.World.Spatial` | 셀·좌표 변환·지형·물리 경계·배치 점유 |
| `DungeonStory.World.Navigation` | 경로·도달 비용·이동 연결·통행 정책 |
| `DungeonStory.World.Environment` | 방 분류, 환경 모듈·시간 조정·조회 |
| `DungeonStory.World.Runtime` | 세계 생성, 공간 변경과 환경 갱신 연결 |
| `DungeonStory.World.Authoring` | 초기 설정 SO |
| `DungeonStory.World.Presentation` | 씬 수명·입력·표시·임시 이동 실행 |
| `DungeonStory.World.Persistence` | 버전별 저장 DTO, 검증된 복원 후보 생성, 샌드박스 압축 파일 I/O |

기존 `DungeonStory.Environment`와 새 `DungeonStory.World.Environment`는 구분된다. `Spatial.Grid`의 전체 이름은 `DungeonStory.World.Spatial.Grid`이며 기존 전역 Grid와 함께 쓰는 연결부에서는 별칭을 사용한다.

## 구현된 클래스 관계

그림은 2026-11-18의 샌드박스 구현을 기준으로 한다. 채운 마름모는 수명 소유, 화살표는 참조·호출, 점선 삼각형은 인터페이스 구현이다. 각 그림은 해당 작업과 관련된 관계를 보여준다.

### 월드 조립과 공간 변경

![월드 조립과 공간 변경](grid-classes-world.png)

```mermaid
classDiagram
direction TB
class GridWorldBehaviour {
    -Update()
    +ReplaceWorld(candidate, mapping)
}
class GridWorld {
    +TryPlace(request)
    +TryChangeBoundaries(edits)
    +Tick(gameDelta, inputs)
}
class Grid {
    +GetBoundary(edge)
    +GetPlacements(cell)
}
class RoomMap {
    ~Apply(change) RoomChange
    +TryGetRoom(cell, outRoom)
}
class NavigationService {
    +FindPath(start, goal, policy)
    +IsStepCurrent(step, policy)
}
class EnvironmentSimulation {
    ~TopologyChanged(change, roomChange)
    ~Advance(gameDelta, inputs)
}
GridWorldBehaviour --> GridDefinitionSO : 초기 설정
GridWorldBehaviour *-- GridWorld : 현재 세계
GridWorld *-- Grid : 셀과 경계
GridWorld *-- RoomMap : 방 구획
GridWorld *-- NavigationService : 이동 연결
GridWorld *-- EnvironmentSimulation : 환경 시계
RoomMap --> Grid : 경계 조회
NavigationService --> Grid : 통행 검사
NavigationService --> EnvironmentQuery : 온도 비용
EnvironmentSimulation *-- EnvironmentQuery : 읽기 API
```

벽 철거는 `GridWorld.TryChangeBoundaries`로 들어온다. 그리드가 편집을 적용하면 방 구획이 바뀌는 경우에만 `RoomMap.Apply`가 영향받은 방을 구한다. 월드는 변경 결과를 환경 시계에 전달하고, 시계는 영향 종류를 구독하는 모듈을 갱신한다.

### 환경 상태와 읽기 API

![환경 상태와 읽기 API](grid-classes-environment.png)

```mermaid
classDiagram
direction TB
class IEnvironmentModule {
    <<interface>>
    +Accumulate(seconds, inputs)
    +Step(seconds)
    +TopologyChanged(change, roomChange)
    +TrySample(channel, cell, outValue)
}
class ICellFieldReader {
    <<interface>>
    +TryGetCellValues(channel, outValues)
}
class EnvironmentQuery {
    +TryGetValue(channel, cell, outValue)
    +TryGetCellValues(channel, outValues)
    +TrySample(cell, outSample)
}
EnvironmentSimulation *-- "1..*" IEnvironmentModule : 등록 및 틱
EnvironmentQuery --> IEnvironmentModule : 단일 셀 조회
EnvironmentQuery ..> ICellFieldReader : 연속 셀 조회
GridGasOverlay --> EnvironmentQuery : 농도 읽기
GasField ..|> IEnvironmentModule
GasField ..|> ICellFieldReader
LightingField ..|> IEnvironmentModule
RoomTemperatureSystem ..|> IEnvironmentModule
GasField --> GasDefinition : 확산과 반감기 설정
RoomTemperatureSystem *-- CellConnections : 열전도 경계
LightingField --> RoomMap : 실내외 구분
RoomTemperatureSystem --> RoomMap : 방 체적과 노출
```

`GasField`는 각 셀에서 공기가 통하는 네 방향 이웃을 보관한다. `LightingField`는 동쪽·북쪽 면의 빛 투과율을 셀 순서대로 보관한다. `RoomTemperatureSystem`은 `CellConnections`에서 열이 통하는 방 경계를 읽는다. 표시와 길찾기는 환경값을 읽고, 환경 틱은 월드 시계가 진행한다.

### 저장과 세계 교체

![저장과 세계 교체](grid-classes-persistence.png)

```mermaid
classDiagram
direction LR
class GridWorldPersistence {
    +Capture(world)
    +TryCreateWorld(data, outWorld, outFailure)
}
class IEnvironmentCheckpoint {
    <<interface>>
    +CaptureCheckpoint()
    +RestoreCheckpoint(payload)
}
GridSandboxTools --> GridSandboxSaveFile : 파일 읽기와 쓰기
GridSandboxTools --> GridWorldPersistence : 변환과 복원
GridSandboxTools --> GridWorldBehaviour : 후보 세계 적용
GridWorldPersistence ..> GridWorld : 저장 또는 생성
GridWorldPersistence --> EnvironmentSimulation : 모듈 상태 수집과 복원
EnvironmentSimulation ..> IEnvironmentCheckpoint : 모듈별 저장 위임
GasField ..|> IEnvironmentCheckpoint
LightingField ..|> IEnvironmentCheckpoint
RoomTemperatureSystem ..|> IEnvironmentCheckpoint
```

방 ID와 연결 캐시는 복원한 공간으로 다시 만든다. 가스 정의의 저장 필드는 `GridWorldPersistence`가 매핑하고, 셀별 가스 농도는 `GasField`가 저장한다.

## 상태와 메서드의 책임

건물·주민 이식 전 확인할 저장·복원 및 표시 비용은 [새 그리드 확장성 점검](../dev/grid-extension-review.md)에 기록했다.

### 다른 모듈에서 사용하는 API

이동 조건의 소유자는 이동자다. 샌드박스에서는 `GridNavigationView`가 그 역할을 한다. 주민·침공자를 연결할 때도 각 캐릭터가 가진 능력과 권한을 `TraversalPolicy`로 넘긴다. 샌드박스 이동점은 `PlaceMover(cell, policy)`에서 정책을 받고 v2 저장에 보관하며, v1 저장은 종전 기본 정책으로 재개한다. 길찾기 서비스는 요청 사이에 이 값을 보관하지 않는다. 실제 이동을 시작할 때는 `TryGetStepDuration`으로 현재 경계와 연결을 확인해 한 걸음의 게임 시간을 구하고, 이동 도중에는 `IsStepCurrent`로 통행 가능 여부만 다시 확인한다.

| 호출하는 쪽 | 공개 진입점 | 읽거나 변경하는 대상 |
|---|---|---|
| 스포너·이동 | `GridCoordinates.WorldToCell`, `GetCellCenterWorld`, `world.Navigation.CanOccupy(cell, policy)` | 좌표 변환과 해당 이동 조건에서 설 수 있는지 확인. 캐릭터 생성은 스포너의 책임이다. |
| 주민 AI·이동 | `world.Navigation.FindPath`, `FindReachableCosts`, `TryGetStepCost`, `TryGetStepDuration`, `IsStepCurrent` | 경로와 도달 비용, 한 걸음의 경로 점수·실제 소요 시간·통행 가능 여부. 환경 회피 조건은 경로 점수를 계산할 때만 읽는다. |
| 건축·문 | `world.TryPlace`, `TryRemove`, `TryChangeBoundary`, `TryChangeBoundaries` | 성공 여부와 `GridChange`·`GridFailure`를 반환한다. 방·연결 갱신은 월드가 전파한다. |
| 셀·방 정보 소비자 | `world.Grid.TryGetCell`, `GetBoundary`, `GetPlacements`, `world.Rooms.TryGetRoom` | 지형·경계·배치·방 크기·외부 노출. 방 ID는 현재 세계 안에서만 쓴다. |
| 주민 노출·시설·HUD | `world.Environment.Query.TryGetValue(channel, cell, out value)`, `TrySample(cell, out sample)` | 지정 채널 하나 또는 온도·공기질·조명 묶음 조회. 조회는 시간을 진행시키지 않는다. |
| 환경 오버레이 | `world.Environment.GetChannelRevision`, `Query.TryGetCellValues` | 선택 채널 변경 감지와 읽기 전용 셀 값. 지원 채널에서만 성공한다. 행 우선 순서(`y * width + x`), 막힌 칸은 0이며 같은 호출 안에서 읽는다. 일괄 조회 미지원 채널은 개별 조회가 가능하다. |
| 발생·환기 시설과 시계 | `EnvironmentSource`, `EnvironmentStepInputs`, `world.Tick(gameDelta, inputs)` | 생산자는 출력과 좌표를 제공하고 월드 시계가 입력을 모아 한 번 진행한다. 시설은 `host.SetProducerOutputs(시설 ID, 출력 목록)`로 자기 출력만 갱신한다. 같은 위치·채널의 다른 시설과 독립적이며, 빈 목록을 넘기면 해당 시설만 꺼진다. `SetEnvironmentInputs`는 전체 스냅샷 교체용이다. |
| 확장·저장 | `world.RegisterEnvironmentModule`, `GridWorldPersistence.Capture`, `TryCreateWorld` | 새 환경 규칙 등록과 후보 세계 복원. 추가 모듈의 상태는 해당 모듈의 `IEnvironmentCheckpoint`가 처리하고 씬용 모듈은 생성 함수로 등록한다. 씬의 `IGridEnvironmentModuleProvider`가 초기 월드를 구성하고, 불러오기 버튼은 현재 구성의 생성 함수로 후보에 새 인스턴스를 만든다. |

**수정 범위.** 농도 계산과 환기·반감기 적용은 `GasField`, 가스의 색·농도 텍스처 표현은 `GridGasOverlay`, 방 합병·분할은 `RoomMap`, 온도 합산·전도는 `RoomTemperatureSystem`에서 시작한다. 가스 모듈은 방 번호를 읽지 않는다. 좌표와 막힌 셀 여부는 공간 그리드에서, 공기가 통하는지는 경계 규칙에서 얻는다. 표시 계층은 구체적인 가스 클래스 대신 `EnvironmentQuery`로 채널을 읽는다.

문처럼 여러 기능이 공유하는 규칙은 `CellBoundary`와 `BoundaryDelta.Impact`를 함께 확인한다. 방이 잘못 나뉘면 구획을, 방은 맞는데 온도만 튀면 열 재분배를 먼저 본다. 새 가스 정의에 영구 필드를 추가할 때는 정의와 저장 DTO 매핑을 함께 바꾼다. World의 공간·환경·이동·표시는 같은 런타임 어셈블리에 있으므로 이 구분은 API와 상태 소유권으로 유지한다.

환경 모듈은 생성될 때 `EnvironmentModuleContext`로 격자·방·환경값을 조회할 수 있다. 새 게임과 복원 모두 같은 팩토리를 호출해 월드마다 새 모듈을 만든다. 시설, 주민, 시계, 복원 중인 월드의 명령은 팩토리에 전달하지 않는다.

경계 명령의 검증이 실패하면 지형과 알림은 그대로다. 벽이 적용된 뒤 확장 모듈의 지형 변경 처리에서 예외가 나면 `GridWorld.Changed`가 적용된 변경을 한 번 전달한다. 환경은 `IsFaulted` 상태에서 다음 진행을 거절하고, 예외에 실패한 모듈과 격자 리비전을 남긴다.

### 환경 회피 비용과 행동의 경계

`TraversalCostBand`는 읽을 환경 채널과 허용 최솟값·최댓값, 범위를 벗어난 한 단위당 비용을 담는다. 길찾기는 발을 디딜 셀에서 이동자에게 설정된 규칙만 평가하고, 각 추가 비용을 올림해 합산한다. 예를 들어 연기는 상한을, 어둠은 조도 하한을 둘 수 있다. 비용 규칙이 비어 있으면 환경값을 읽지 않는다. 정책에 지정된 채널을 월드에서 읽을 수 없으면 설정 오류로 보고한다.

경로 점수는 물리적인 이동 비용에 이동자의 환경 회피 비용을 더한 값이다. 실제 소요 시간은 보행·지형·문 개방 또는 연결 통과 비용으로만 계산하며, 기존 이동 비용 100은 게임 시간 1초에 해당한다. 같은 평지라면 가스가 있는 경로를 꺼리는 이동자도 그 칸에서는 같은 속도로 걷는다. 이동 금지 여부는 `CanTraverse`에서 판정한다. 문 개방은 이동 실행자가 월드에 요청한다. 향후 시설 예약·자원 소비·피해 같은 행동은 해당 상태를 소유한 시스템에서 처리한다. 경로를 검토하는 도중에는 실행하지 않는다.

### 내부 상태 소유자

| 소유자 | 메서드·상태와 호출 계약 |
|---|---|
| `GridCoordinates` | `WorldToCell`, `GetCellOriginWorld`, `GetCellCenterWorld`. 표시 여부와 무관하게 좌표를 변환한다. |
| `Grid`, `PlacementRules` | Grid가 셀·경계·배치 원본을 소유한다. Rules가 전체 footprint와 지지를 검사하고 internal 명령이 적용한다. 실패한 배치·철거는 일부 점유를 남기지 않는다. |
| `GridWorld` | 외부 `TryPlace`, `TryRemove`, `TryChangeBoundary` 진입점. 경계의 방 분리 여부가 바뀌면 RoomMap을 재계산하고 환경에 알린다. 문 개폐처럼 분리 여부가 같은 변화는 방을 재분류하지 않는다. |
| `RoomMap` | `TryGetRoom`, `IsExterior`, internal `Apply`. 셀별 방 번호, 방별 소속 셀, 외부 노출 여부를 소유하고 `RoomChange`로 영향 범위를 전달한다. 온도·가스는 소유하지 않는다. |
| `EnvironmentSimulation` | 등록된 모듈과 채널 라우팅, 모듈별 누적 시간을 소유한다. internal `Advance`가 전체 입력을 검증한 뒤 구간별 `Accumulate`와 고정 간격 `Step`을 호출한다. |
| `EnvironmentQuery` | `TryGetValue(channel, cell)`와 기본 온도·공기질·조명의 `TrySample`. 실제 소유 모듈에 조회를 전달하며 가변 상태를 복사해 보관하지 않는다. |
| `RoomTemperatureSystem` | 방별 온도·잔여 열량·체적, 방 사이 열 전달 연결. `TopologyChanged`가 방 합병·분할을 반영하고 연결 계수를 재구성한다. |
| `GasField` | 가스 종류별 셀 농도·누적 방출·환기량. `Step`에서 인접 셀의 이전 농도로 확산량을 계산한 뒤 함께 적용한다. 공기질은 농도에서 계산한다. |
| `LightingField` | 셀 조명·구간별 광원 입력. 조명 전달과 실내외 밝기 계산을 담당한다. |
| `TraversalPolicy` | 이동자가 제공하는 불변 값. 문 개방·수영 능력, 허용 연결과 접근 권한, 보행·문 비용과 환경 비용 규칙을 담는다. 기존 고온 옵션도 생성 시 같은 규칙으로 변환한다. |
| `NavigationService`, `TraversalRules` | 서비스는 경로 탐색과 연결의 수명을 맡는다. 내부 규칙은 이동 조건을 현재 지형·발판·점유·경계·온도에 적용한다. 스폰, 탐색, 실제 이동 모두 같은 규칙을 쓴다. |
| `GridWorldBehaviour` | 씬 참조와 단일 시계 조립. `Update`가 배속을 반영한 시간을 한 번 전달한다. 모듈 예외 시 컴포넌트를 비활성화하고 예외를 보고한다. |
| `GridView`, `GridGasOverlay`, `GridSandboxTools` | 공간 표시, 가스 농도 표시, UI 입력. Overlay는 농도가 있는 셀을 하나의 Mesh로 그리며 시뮬레이션 상태를 소유하지 않는다. |

`IEnvironmentModule`의 실행 메서드는 인터페이스 구현을 위해 public이다. 실제 실행 호출자는 `EnvironmentSimulation`으로 제한한다. 모듈은 다른 모듈의 상태를 직접 변경하지 않는다. 같은 어셈블리 안의 접근 제한을 보안 경계처럼 취급하지 않는다.

## 방과 온도

`RoomMap`은 벽·바닥·지붕·문 경계로 나뉜 연결 영역을 찾는다. 한 행에서 벽 없이 이어진 셀을 구간으로 묶고, 위아래 행과 통하는 구간만 너비 우선으로 탐색한다. 열린 문도 구조적인 방 경계는 유지하고 열과 가스만 통과시킨다. 경계를 아예 제거하면 두 영역을 합친다. 지도 바깥으로 열린 영역이나 Exterior 셀을 포함한 영역은 외부로 분류하며 Blocked 셀은 방에서 제외한다.

온도는 방마다 하나다. 방의 셀 수를 열용량으로 사용하므로 같은 열원으로 작은 방이 더 빨리 데워진다. 열 입력 단위는 **도·셀/게임초**이며 방 전체에 들어오는 총량이다. 가열 입력을 방 안의 모든 셀에 반복해서 더하지 않는다. 외부 영역은 지도 외기 온도를 사용하며, 그곳의 열원으로 지구 전체 외기 온도를 올리지 않는다.

- 합병: 겹치는 셀 수로 기존 방 온도를 가중 평균한다.
- 분할: 각 새 방이 기존의 균일한 방 온도를 이어받는다.
- 아직 틱에 적용하지 않은 열량: 겹치는 체적 비율로 새 방에 배분한다.
- 실내 사이 전달: 양쪽에 같은 크기의 반대 부호 열량을 적용한다. 외기는 공통 온도 공급원으로 취급한다.
- 방 사이 연결은 물리 경계 변경 때 집계한다. 온도 틱마다 지도 전체의 경계를 다시 스캔하지 않는다.

현재 고정 간격은 1게임초, 경계 한 면의 전달 계수는 벽·바닥·지붕0.01, 닫힌 문0.04, 열린 경계·열린 문0.2다. 온도 범위는 −50~80°C다. 이 계수와 범위 제한은 새 샌드박스의 게임 규칙이며 물리 단위의 열전도율을 뜻하지 않는다. 외부 노출·온도 상하한에서는 실내 전체 열량 보존을 보장하지 않는다.

## 경계 묶음·채널 정의·표시 갱신 계약

2026-11-17 후속 구현·격리 Unity 검증 완료(`environment-expansion-play-r4`). 상태 소유자는 유지하고 변경 진입점과 소비 범위를 정리했다. 실제 결과는 [환경 검증 보고](../dev/grid-environment-performance.md#후속-구조-변경-공간-묶음과-채널별-표시)에 기록한다.

```mermaid
flowchart TD
    UI[GridSandboxTools: 경계 편집안] --> W[GridWorld.TryChangeBoundaries]
    W --> G[Grid: 최종 경계와 지지 검증 후 커밋]
    G --> D[GridChange: 실제 변경 경계와 영향]
    D --> R[Rooms 영향: 관련 방의 셀만 재구성]
    D --> E[EnvironmentSimulation: 의존 영향이 겹치는 모듈만 갱신]
    R --> E
    E --> M[환경 모듈: 값과 채널 revision 소유]
    M --> V[GridGasOverlay: 선택 채널 revision 조회]
    C[불변 EnvironmentChannelDefinition] --> U[디버그 버튼·셀 정보·색상]
```

### 공간 변경의 처리 단위

- `BoundaryEdit`는 좌표와 목표 경계값을 갖는 불변 요청이다. `Grid.TryChangeBoundaries`가 범위·방향·중복·최종 배치의 지지 조건을 쓰기 전에 검사한다. 같은 경계가 두 번 들어오면 `InvalidRequest`로 거절한다. UI의 편집안은 좌표별 최종 선택을 보관해 이 API에 넘긴다.
- 유효한 묶음은 한 번에 반영하고 Grid revision을 한 번 올린다. 값이 모두 같으면 올리지 않는다. 실패하면 경계·revision·방·환경을 변경하지 않는다. 기존 단일 경계 API도 같은 묶음 경로를 사용한다.
- `PlacementRules`는 최종 후보 경계에서 기존 부착물의 지지를 확인한다. 한쪽 벽을 없애면서 다른 쪽 지지벽을 만드는 요청을 중간 상태 때문에 거절하지 않는다.
- `GridChange`의 `BoundaryDelta`는 이전/이후 값과 좌표를 보존하고 `BoundaryImpact`로 방 구획·열전도 계수·공기 통과·빛 투과율 변화를 구분한다. 공간 계층은 환경 모듈 타입을 알지 않는다.
- `GridWorld`는 방 구획 변경이 있으면 변경 전 경계 양쪽 방의 셀만 다시 구획하고 `RoomChange`를 환경에 전달한다. 관계없는 방의 ID와 셀 목록은 유지한다. 모듈은 `TopologyDependencies`를 선언한다. 현재 가스는 공기, 온도는 방·열전도, 조명은 방·빛에 의존한다. 닫힌 문→열린 문은 방 구획과 빛 계수가 같아 조명을 갱신하지 않는다.
- 각 영향 모듈의 연결 재구성은 묶음당 한 번이다. 경계가 바뀐 행과 이음부의 통로를 고친 뒤 영향받은 방을 다시 구획한다. 이번 묶음 API는 경계 편집용이며 건물 배치·철거·물품 거래를 함께 원자적으로 처리하는 API는 아니다.

### 채널 정의와 상태 소유

`IEnvironmentModule.Channels`는 문자열 목록 대신 불변 `EnvironmentChannelDefinition` 목록을 제공한다. 정의에는 안정 ID·표시 이름·단위·조회값 범위·Cell/Room/Derived/Input 구분·디버그 증분 지원·선택적 Overlay 색이 있다. 이는 값 표현의 설명이며 생산자 입력의 단위·검증 규칙은 해당 모듈이 유지한다. 예를 들어 온도 조회 범위와 초당 열 공급량은 다르다.

`EnvironmentSimulation`은 정의 등록과 ID 중복 검사를 맡고 값은 모듈에 조회한다. 샌드박스는 등록된 정의에서 디버그 버튼과 셀 정보 표시를 만들고, Overlay는 정의의 색을 사용한다. 새 가스 추가 때문에 디버그 UI에 가스 ID 분기를 추가하지 않는다. 기본 가스 이름·색의 호환 기본값은 정의 생성 경계 한 곳에 있다.

### 표시 변경 알림

`GetChannelRevision(channel)`은 모듈이 소유한다. 가스는 종류별 실제 농도 변경, 조명은 실제 셀 값 변경, 온도는 온도 또는 방 재구성에 맞춰 올린다. 디버그 증분과 복원도 같은 소유자를 거친다. revision과 연결 캐시는 저장하지 않는다.

`GridGasOverlay`는 선택 채널 revision, 세계 참조, 좌표계와 변환을 확인한다. 온도만 바뀌거나 다른 가스만 변하면 선택 가스를 다시 훑지 않는다. 농도 조회가 필요할 때도 형상·색 전송은 실제 표시 변경에 맞춘다. 지도 전체 통계·여러 채널을 함께 표시하는 Inspector는 기존 전체 revision을 사용할 수 있다.

### UI와 저장 호환

샌드박스에서 **Boundary batch → 경계 도구 선택/셀 클릭 → Apply batch**로 적용한다. **Cancel batch**는 편집안을 버린다. 미적용 편집안은 게임 상태나 저장 대상이 아니며 세계 교체 시 비운다. 사용자의 씬에 새 Inspector 연결을 요구하지 않는다.

가스 저장 정의에 선택적 `displayName`·`overlayRgb`를 추가한다. 기존 version1 저장에 이 필드가 없으면 기존 ID에 대응하는 기본 이름·색을 사용한다. 새 값이 있으면 색 범위를 검사하고 보존한다. 온도·가스의 수치 저장 정밀도와 기존 상태 계약은 유지한다.

## 가스와 조명

가스는 방 평균으로 합치지 않고 종류별 셀 농도를 유지한다. 통과 가능한 셀 연결은 공간 변경 시 갱신하며 틱에서는 연결 인덱스를 사용한다. 0.25게임초마다 인접 셀로 확산하며, 이전 농도를 읽고 변화량을 별도 배열에 모아 한 번에 적용한다. 한 번의 루프 순서 때문에 가스가 먼 칸까지 즉시 번지는 현상을 피한다. 벽·닫힌 문은 통과하지 않고 열린 문·열린 경계는 통과한다. 지도 바깥의 열린 경계에서는 빠져나간다.

기본 가스는 연기와 독성 가스다. `GasDefinition`은 채널·확산 계수·공기질 감점·`HalfLifeSeconds`를 가진 불변 정의다. 반감기는 게임 시간 기준이며 기본60초, 0은 자연 감소 없음이다. 양수 반감기에서는 환기가 없어도 감소한다. 반감기0이고 발생원·환기·외부 배출이 없으면 확산 중 총량을 유지한다. 개별 셀의 농도는 주변으로 퍼지면서 달라질 수 있다. 농도는0~100이며 입력은 농도/게임초다. 환기는 해당 셀의 각 가스 농도를 지정 속도로 줄인다. `air.quality`는 `max(0, 100 - Σ(농도×감점))` 조회값으로만 제공하고 직접 입력은 거절한다. 산소 농도나 실제 피해 판정은 아직 연결하지 않았다.

조명은 별도 셀 배열과 1게임초 틱을 사용한다. 광원 입력에는 반경을 허용하고 온도·가스 입력에는 반경0을 요구한다. 셀 조명과 방 온도가 같은 계산 단위를 쓸 필요는 없다. 조명 전달 연결·실내외 정보는 공간 변경 시 갱신하고, 불변 광원 입력의 영향 셀을 재사용한다. 가스 표시는 상태 revision 또는 세계가 바뀔 때 농도를 확인한다. 불투명도는 셀마다 1바이트(R8)로 표현하며 값이 달라진 타일만 업로드한다. 타일마다 가스가 보이는 범위를 사각형 하나로 그린다. 틱 사이 보간은 하지 않는다.

Editor/Development의 DEBUG 도구는 채널과+1/+10/+100을 선택한 뒤 셀 클릭으로 단발 증분을 적용한다. 온도는 밀폐 방 전체, 가스·조명은 해당 셀에 적용하며 외부 온도 증분은 거절한다. 상한과 실제 적용량을 표시한다. 새 World 코드에 API·저장·내부 처리·디버그 영역 주석을 추가했다. 사용법과 전후 측정은 [환경 디버그·성능 보고](../dev/grid-environment-performance.md)를 참조한다.

## 국소 공간 갱신과 활성 가스 계산 (2026-11-18)

- `RoomMap`은 방별 셀 목록과 재사용 가능한 ID 슬롯을 소유한다. 벽 철거·설치 시 경계 양쪽의 기존 방을 모아 그 방의 가로 구간만 다시 연결한다. `RoomChange`의 이전/새 방과 관련 경계는 이번 변경의 결과이며 별도 쓰기 권위가 아니다. 방이 매우 크거나 여러 방을 한 번에 연결하면 방문 범위도 커진다. 최초 생성·복원은 전체 구획을 만든다.
- `RoomTemperatureSystem`은 영향받은 방의 셀 수로 온도와 미처리 열 입력을 재분배한다. 공간 편집은 바뀐 경계의 열전도 면만 목록에 반영한다. 열 틱에서는 목록의 각 면 양쪽에 현재 어느 방이 있는지 읽고, 같은 방에 속한 면을 건너뛰어 두 방 사이의 열 교환량을 누적한다. 방 합병·분할 직후 새 소속이 적용된다. 관계없는 방은 재번호화·상태 복사를 하지 않는다. 저장은 런타임 방 ID 대신 대표 셀과 방 크기를 사용한다.
- 공기 통로는 `GasField`의 이웃 배열에, 빛 투과율은 `LightingField`의 두 방향 배열에 보관한다. 조명 틱은 경계 양쪽의 이전 밝기로 전달량을 먼저 계산하고, 셀마다 사방의 전달량을 합쳐 새 밝기를 정한다. 각 모듈은 바뀐 경계의 연결만 고친다. 조명은 영향받은 방의 실내외 정보와 그 방에 있는 광원의 캐시만 무효화한다.
- `GasField`는 종류별 양수 농도/미처리 발생량 셀 목록을 유지한다. 희소 상태는 Burst 루프에서 해당 셀과 열린 경계의 이웃만 처리한 뒤, 활성이 달라진 셀만 종류별 목록에 반영한다. 유효 셀의 1/4을 넘는 셀에 가스가 있으면 이전 틱 농도 배열에서 이웃 값을 읽는 Burst 루프를 사용한다. 확산은 양쪽 모두 이전 농도에서 동시에 계산하며 작은 농도를 임의로 삭제하지 않는다. 가스 없는 종류의 틱은 건너뛴다.
- 환기 입력은 해당 셀의 각 가스를 입력 속도로 제거한다. 지도 밖으로 열린 경계는 자연 환기로 취급한다. 환기 입력을 제거하고 외부 경계도 닫으면 자연 감소만 남는다. 반감기0이면 남은 총량을 유지한다. 농도 상한100에서 넘치는 발생량과 정수 저장 반올림은 기존 게임 규칙이다.
- 이전 저장의 `decay`는 적용하지 않는다. World 저장v2는 `halfLifeSeconds`를 보존하며 명시적0도 유지한다. v1 저장은 최신 규칙의 기본 반감기60초로 이행한다. 샌드박스 파일 v2에는 시설 출력 소유자와 이동자 정책도 기록한다. v1 파일은 계속 읽는다.

가스 계산 배열 자체는 여전히 셀 수에 비례하고, 조명 틱·변화한 가스의 Overlay 조회도 전체 셀을 볼 수 있다. 이번 변경의 국소화 범위는 방 구획·공간 연결 갱신과 희소 가스 계산이다. 결과와 측정 범위는 [국소 갱신·가스 보존 검증](../dev/grid-local-environment.md)을 참조한다.

## 가스 반감기 (2026-11-18 후속 변경)

가스 틱마다 종류별로 `r = 2^(-dt / HalfLifeSeconds)`를 한 번 계산한다. 셀마다 지수 함수를 호출하지 않는다. 기존의 희소/연속 배열 양쪽 경로에서 `다음 농도 = clamp((현재 농도 + 확산 변화량) × r + 발생량 − 환기량, 0, 100)`을 적용한다. 반감기0은 r=1이다. 입력은 기존0.25게임초 틱 말에 적용하므로 이번 틱에 새로 발생한 양은 다음 틱부터 자연 감소한다.

밀폐된 공간에서 추가 발생·환기 없이 반감기60초라면 농도80은60게임초 뒤40,120게임초 뒤20이 된다. 4배속에서는60게임초가 정상 진행될 때 실시간15초에 해당한다. 확산이 있으면 개별 셀 대신 전체 가스량에 이 비율이 적용된다. 작은 양의 강제 삭제나 별도 정리 타이머는 추가하지 않았다.

생성 예: `new GasDefinition("gas.mist", .4f, 1, halfLifeSeconds: 120)`; `halfLifeSeconds: 0`으로 자연 감소를 끌 수 있다. 음수·NaN·무한대는 정의 생성과 저장 복원에서 거절한다. 기본60초는 조정 가능한 샌드박스 초기 밸런스이며 현실 가스의 물리 상수가 아니다.

검증: `Artifacts/QA/GridHalfLife-20261118/play-r2/`에서 현재 컴파일, 기본60초·사용자 지정2초의 희소/밀집 확산, 시간 분할·발생원/환기, v2 저장 및 명시적0·v1 이행·잘못된 값 거절을 통과했다. 실제 씬의4배속 Update에서도 시험용 반감기1초 가스가 환기 없이80에서40 이하로 감소했다. 기존 씬 UI/배치/문 개폐/저장 회귀도 통과했다. 이번 작은 기능 변경에서 전체 도시 성능을 재측정하지 않았다.

## 새 환경 요소를 추가하는 방법

같은 확산 규칙을 쓰는 가스는 `GridWorld`의 `additionalGases`에 `GasDefinition`을 전달한다. 새 가스 종류 때문에 확산 계산기에 콘텐츠 ID 분기를 추가하지 않는다.

계산 단위나 규칙이 다른 환경 요소는 `IEnvironmentModule` 구현을 등록한다. 실제 확장 경로는 다음과 같다.

1. 모듈이 고유 `Id`, 조회·입력 채널, 고정 갱신 간격과 자기 상태를 정의한다.
2. 생산자가 실제 가동 시간을 반영한 `EnvironmentSource(cell, channel, value, radius)`를 만든다. 배치된 시설은 배치 ID를 `SetProducerOutputs`에 넘긴다. 연료·전력·작업 상태가 출력을 결정하고, 빈 목록을 보내면 방출이 멈춘다. 배치 ID로 철거에 성공하면 호스트가 그 시설의 모든 출력을 지운다. 지지 조건 때문에 철거가 거절되면 계속 작동한다. 샌드박스의 발생원 지우기는 해당 칸에 수동으로 놓은 출력만 지운다.
3. `GridWorld.RegisterEnvironmentModule`로 등록하고 기존 `Tick`에 입력을 전달한다. 등록 시 중복 ID·채널과 유효하지 않은 간격을 거절한다.
4. 소비자는 `Environment.Query.TryGetValue`로 읽는다. UI·AI·효과를 새 채널에 연결하는 일은 해당 기능 구현에 포함한다.

`ValidateSource`는 상태를 바꾸지 않는 검사다. `Accumulate`는 실제 구간의 입력을 모으고 `Step`이 소비한다. `TopologyChanged(GridChange, RoomChange)`는 필요한 모듈만 수정 경계와 영향받은 방의 파생 정보를 갱신하며, `TrySample`은 읽기만 수행한다. 등록 후 ID·채널·간격은 바꾸지 않는다. 새로운 모듈의 상태는 등록 전에 초기화한다.

현재 모듈들은 공통 입력과 공간을 읽으며 독립적으로 진행한다. 모듈 사이의 즉각적인 반응 순서나 화학 반응을 자동으로 해결하는 프레임워크는 제공하지 않는다. 그런 기능이 생기면 반응의 상태 소유자와 입력 시점을 먼저 정한다. 아직 쓰지 않는 습도·방사선·소음의 런타임 구현을 미리 추가하지 않았다. 검증에는 작은 소음 모듈을 사용해 공통 등록·입력·조회 경로를 확인했다.

## 시간·실패·저장 경계

게임 시간이3~4배속이면 그만큼 누적 입력과 고정 틱을 처리한다. 처리 시간을 버리거나 내부에서 배속을 두 번 곱하지 않는다. 같은 게임 시간과 입력을1/3/4 단위로 나누어 전달한 결과의 동등성을 확인했다. 화면 가시성으로 환경 진행을 멈추지 않는다.

등록되지 않은 채널, 범위 밖 위치, 잘못된 값은 어떤 모듈에도 입력을 누적하기 전에 거절한다. 모듈 실행 중 예외는 명시적으로 보고하고 시뮬레이션을 fault 상태로 멈춘다. 이미 실행된 다른 모듈까지 되돌리는 범용 롤백은 제공하지 않는다.

저장·복원은 **불러온 뒤 플레이가 자연스럽게 이어지는 수준**을 기준으로 구현했다. SO에는 초기 설정만 두고 플레이 상태를 기록하지 않는다.

| 데이터 | 저장·복원 방식 |
|---|---|
| 셀·벽·문·배치·이동 연결 | 실제 공간 원본을 저장한다. 지지 관계는 복원할 수 있는 배치부터 적용해 파일의 나열 순서에 의존하지 않는다. |
| 방 온도 | 방당0.1°C 단위로 저장한다. 방 분류는 다시 계산하고 대표 셀과 체적으로 연결한다. 임시 방 번호를 영구 ID로 쓰지 않는다. |
| 가스 | 정의와 종류별 정수 농도를 저장한다. 0농도 셀은 생략한다. 반올림 오차는 최대0.5이며 0.5 미만 농도는 사라질 수 있다. |
| 조명·경로 | 저장하지 않고 광원·공간·이동 목적지에서 재계산한다. 조명은 새 환경 틱에서 다시 반영된다. |
| 계산 중간 상태 | 환경 틱 잔여 시간·미적용 입력·확산 버퍼·이동 보간 진행률을 저장하지 않는다. 환경은 새 틱에서 시작한다. |
| 샌드박스 조작 | 외기·환경 생산자 설정·배속/정지·셀 크기·선택·가스 표시 종류를 보존한다. 도구 모드는 Select로 초기화한다. |
| 이동 의도 | 마지막 확정 논리 셀과 목적지를 저장한다. 복원 후 그 위치에서 경로를 다시 찾으며 이동 불가 시 정상 경로 실패 상태를 표시한다. |

`GridWorldPersistence.Capture`는 런타임을 DTO로 옮기고 `TryCreateWorld`는 별도 후보를 만든다. 후보의 공간·지지·연결·모듈과 UI 입력을 검증한 다음 `GridSandboxTools.LoadCheckpoint`가 `GridWorldBehaviour.ReplaceWorld`로 교체하고 View·선택·이동·입력·가스 표시를 연결한다. 유효하지 않은 파일은 현재 세계와 생산자 입력을 바꾸지 않는다.

`GridSandboxSaveFile`은 버전1 JSON을 GZip으로 압축한다. 같은 디렉터리의 임시 파일을 완전히 쓴 뒤 기존 파일을 교체하며 쓰기 실패 시 기존 저장을 유지한다. 기본 위치는 `Application.persistentDataPath/GridSandbox/world.grid.gz`다. 새 씬의 Save/Load 버튼으로 조작하며 기존 게임 저장 형식과는 별개다.

확장 환경 모듈은 `IEnvironmentCheckpoint`로 자기 저장 표현을 구현한다. 복원 호출자가 모듈을 등록한 뒤 저장 상태를 적용하며, 미등록 모듈이나 저장 계약이 없는 모듈을 조용히 생략하지 않는다. 새 가스는 저장한 정의로 구성하므로 별도 가스 종류 분기가 필요 없다. UI의 추가 효과·표현 연결은 여전히 해당 기능의 책임이다.

앞으로 연결할 주민·시설의 물품 수량·소유권·소비/완료 여부·필요 예약은 손실·중복 방지를 위해 정확히 보존한다. 이번 환경 근사를 거래나 작업 결과에 그대로 적용하지 않는다.

## 이번 검증과 남은 범위

- `modules-edit-r1`: 현재 소스 컴파일, 공간6·배치4·탐색3·환경5의 총18개 검사 묶음 PASS. 방 체적별 가열, 합병·분할과 잔여 열량, 가스의 국소 확산·문 차단·환기, 새 모듈·가스 등록과 입력 거절을 포함한다.
- `modules-play-r1`: 실제 `GridSandbox.unity`의108셀·선택·배치·문·난방·배속·임시점/포털·가스 UI 입력·농도 차이·렌더·Mesh 정리 PASS. `grid-gas.png`, `grid-controls.png`를 직접 확인했다.
- 실행은 비대화형 station/desktop의 격리 런처에서 수행했다. 증거 위치는 `Artifacts/QA/GridRedesign-20261117/`다.
- `persistence-play-r2`: 현재 소스 컴파일, 저장 회귀4묶음과 실제 Save/Load UI·후보 거절·이동/난방 재개·반복 교체·표시/정리 PASS. 격리 Unity 종료0. 108셀 샌드박스 저장 파일은762바이트이며 전체 게임 용량의 추정치로 사용하지 않는다.
- 기존 주민·시설의 전체 이식, 가스 피해·부력·화학 반응, 대규모 성능과 QHD144fps는 이번 완료 범위에 포함하지 않는다.

## 설계 근거


- **변경 이유가 다르다.** 건물 겹침 규칙은 배치 요구에 따라, 난방 계산은 환경 규칙에 따라, 그리드 선과 선택 색은 UI 요구에 따라 바뀐다. 같은 이유로 바뀌는 코드를 모으고 다른 이유로 바뀌는 코드를 분리하자는 [Robert C. Martin의 SRP 설명](https://blog.cleancoder.com/uncle-bob/2014/05/08/SingleReponsibilityPrinciple.html)을 이 게임의 변경 사례에 적용한 설계 판단이다. 클래스 개수나 메서드 길이 자체를 기준으로 나누지 않는다.
- **배치 실패가 일부 점유를 남기면 실제 게임이 깨진다.** 현재 여러 칸 건물, 레이어 공존, 지지 조건 때문에 배치는 일관된 변경 경계가 필요하다. [Microsoft의 도메인 모델 설명](https://learn.microsoft.com/en-us/dotnet/architecture/microservices/microservice-ddd-cqrs-patterns/ddd-oriented-microservice)은 관련 규칙을 단일 진입점으로 통제하는 원리를 설명한다. 여기서는 그 원리를 배치·철거에만 적용한다. 별도 서버, 메시지 버스, 전체 게임 거래 프레임워크를 도입하는 근거로 쓰지 않는다.
- **환경 계산은 셀들을 반복 처리한다.** 연속 배열은 [Game Programming Patterns의 Data Locality](https://gameprogrammingpatterns.com/data-locality.html)가 설명하는 접근 방식과 맞는다. 기존 환경 코드에도 같은 배열 구조가 있으므로 유지할 장점이다. 이 자료가 새 구조의 FPS 향상이나 144fps 달성을 증명하지는 않는다.
- **작성 설정과 진행 상태는 수명이 다르다.** [Unity 6.3 ScriptableObject 문서](https://docs.unity3d.com/6000.3/Documentation/Manual/class-ScriptableObject.html)는 작성한 에셋을 런타임 데이터로 사용하는 방식을 설명한다. 이 프로젝트에서는 SO를 불변 작성 설정으로 제한하고, 플레이 중 상태와 저장 DTO를 분리한다. SO가 기술적으로 수정 불가능해서 정한 규칙은 아니다.
- **좌표 변환은 표시 외에도 필요하다.** 건물 배치, 이동과 셀 선택이 공통으로 쓴다. 따라서 `GridView`에서 `Spatial.GridCoordinates`로 옮겼다. Unity도 [WorldToCell](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/GridLayout.WorldToCell.html)과 [GetCellCenterWorld](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Grid.GetCellCenterWorld.html)를 좌표 관련 API로 제공한다. 특히 직사각형 Grid의 `CellToWorld`가 셀의 왼쪽 아래를 반환한다는 문서에 따라, 새 API에서는 원점과 중심을 명시적으로 구분한다. 캐릭터 발 위치와 시설 사용 위치는 별도 앵커로 정하며 셀 중심으로 고정하지 않는다.


## 이전 구현의 참고 및 단계별 이력

이하 기록은 각 단계 당시의 상태다. 현재 셀 크기와 환경 계약은 위 내용을 따른다.

## 확인한 기존 구현

- [Grid](../../Assets/Scripts/old/Models/Grid/Core/Grid.cs), [GridCell](../../Assets/Scripts/old/Models/Grid/Core/GridCell.cs)
- [이동 비용](../../Assets/Scripts/old/Models/Grid/Core/GridNavigationCost.cs), [경로 요청 브로커](../../Assets/Scripts/old/Models/Grid/Core/GridPathSearchBroker.cs)
- [기존 환경 배열과 상태](../../Assets/Scripts/old/Models/Environment/Core/EnvironmentalFieldSimulationRules.cs), [환경 조회·저장 계약](../../Assets/Scripts/old/Models/Environment/Core/EnvironmentalFieldModels.cs)
- [방 탐지](../../Assets/Scripts/old/Models/Rooms/Core/RoomDetectionDomain.cs)

코드 이동 검증: `Artifacts/QA/ScriptsArchive-20261117/`에 이동 목록·메타 검사·격리 Unity 로그가 있다. 기존 파일 8,761개와 GUID 4,518개 보존, 메타 검사 오류 0개(경고 97개), Unity 종료 코드 0, 그리드 탐색·현재 방문 자격 회귀 PASS. 이 결과는 새 설계의 구현·실행 검증이 아니다.

## 과거 구현 기록: 1단계 기록

- 새 씬: `Assets/Scenes/GridSandbox.unity`. 씬을 열고 Play한 뒤 셀을 클릭하면 주황색으로 선택된다. 그리드 밖을 클릭하면 선택이 해제된다.
- 설정: `Assets/Settings/World/GridSandbox.asset`. 기본 12칸×3층, 셀 폭1·층 높이3. 기존 플레이 씬과 빌드 목록은 변경하지 않았다.
- 코드: `Assets/Scripts/World`. `DungeonStory.World.Runtime`은 기존 게임 어셈블리를 참조하지 않는다. Unity Input System과 UI 입력 차단 의존만 갖는다. Editor 검사는 별도 `DungeonStory.World.Editor` 어셈블리다.
- 구현: `CellCoord`, `CellData`, `Grid`, `GridCoordinates`, `GridDefinitionSO`, `GridWorld`, `GridView`, `GridSelectionInput`, `GridWorldBehaviour`. 배치 명령·환경 Tick·세계 교체처럼 후속 단계의 동작은 빈 메서드로 추가하지 않았다.
- 좌표 변환은 초기화 시의 Transform 행렬을 사용한다. 실행 중 씬 루트 Transform을 움직이는 기능은 아직 제공하지 않는다. 표시용 선과 선택 영역은 두 Mesh로 만들며 셀별 GameObject/Update를 생성하지 않는다.
- 검증: create-r1의 공개 동작 NUnit assertion 6개, repair-r1의 정의 에셋 참조 저장/재로드, play-r3의 실제 씬 Play·InputAction 가상 마우스 선택·범위 밖 해제·렌더 픽셀·표시 비활성 중 공간 조회·종료 후 생성 Mesh 정리 PASS.
- 실패 이력: play-r1은 씬 정의 에셋 참조 누락으로 실패. 작성기에서 새 씬 전환 후 정의를 다시 로드하고 저장 참조를 검사하도록 수정했다. play-r2는 격리 Game View의 가상 입력 전달 실패. play-r3에서는 검증 프로세스의 임시 InputSettings 복제본으로만 입력을 전달하고 종료 시 복원했다. 프로젝트 입력 설정이나 사용자 데스크톱 포커스를 변경하지 않았다.
- 증거: `Artifacts/QA/GridRedesign-20261117/`. Play 렌더 이미지 `play-r3/grid-sandbox.png`를 직접 확인했다. 성능 목표나 전체 게임 이식 완료를 뜻하지 않는다.

2026-11-17 메타/참조 검사 완료: meta-check.json exit0, 오류0·경고97개. 새 코드·씬·설정의 메타 짝과 참조도 확인했다. 좁은 검사에서 Unity 내장 e/f GUID를 외부 참조로 잘못 분류한 두 항목은 내장 참조로 구분했으며, 전체 공식 스킬 검사도 오류0이다. 모든 검증 프로세스 종료.

## 과거 구현 기록: 2단계

- `GridWorld.TryPlace/TryRemove/TryChangeBoundary`가 쓰기 진입점이다. `PlacementRules`는 여러 칸 전체의 겹침·범위·지지를 검사하고 `Grid`의 internal 명령이 적용한다. 실패 시 점유와 revision은 유지한다.
- `Footprint`는 호출자가 전달한 오프셋을 복사한다. 구조물·바닥 덮개·벽 부착물·천장 부착물은 같은 레이어끼리 겹치지 않고 유틸리티는 같은 칸에 여럿 들어갈 수 있다. `GetPlacements(cell)`은 해당 칸의 읽기 전용 목록을 반환한다. 레이어별 조회를 위해 매번 새 목록을 만들지 않는다.
- 바닥·벽·천장 지지 조건과 구조물의 지지 제공 여부를 구분했다. 맵 바닥은 명시적인 Floor 경계로 초기화한다. 지지하는 배치나 경계를 제거했을 때 남은 배치가 떠버리면 `WouldRemoveSupport`로 거절한다. 벽/문은 수직 경계, 바닥/천장은 수평 경계다.
- 새 씬의 UI Toolkit 도구로 선택, 1칸/2칸/L자/유틸리티 배치, 철거, 바닥/벽/천장/닫힌 문을 조작한다. 벽은 선택 칸 왼쪽, 바닥은 아래, 천장은 위 경계에 적용하며 같은 도구로 같은 경계를 다시 클릭하면 제거한다. 실패 사유는 패널에 표시한다.
- `GridView`는 배치와 물리 경계를 두 Mesh로 표시하고 revision이 바뀔 때만 갱신한다. 셀마다 GameObject를 만들지 않는다. 현재 도형은 배치 규칙을 조작하기 위한 임시 표현이며 기존 건물의 시설 운영 기능은 아직 이식하지 않았다.
- 검증: `placement-edit-r2`에서 현재 소스 컴파일과 4개 공개 동작 검사 묶음 PASS. `placement-play-r1`에서 실제 UI 버튼 제출 이벤트, InputAction 가상 마우스, 2칸 배치, 상층 지지 배치, 철거 거절/상태 문구, 렌더 Mesh/픽셀, 표시 비활성 중 조회, 종료 정리 PASS. 이미지는 카메라 출력이며 UI 패널 전체 시각 검사는 아직 별도다.
- `placement-edit-r1`은 검증 코드의 두 `MouseButton` 이름 충돌로 컴파일 실패했다. Input System 타입 별칭으로 수정했다. 모든 Unity 실행은 비대화형 station/desktop 격리와 가용 RAM 기준을 유지했다.

## 과거 구현 기록: 3단계

- `Environment.RoomMap`이 물리 경계를 기준으로 연결 영역을 탐색한다. 외곽의 열린 경계 또는 Exterior 셀에 연결되면 외기 노출 영역이다. Blocked 셀은 방/환경 조회 대상에서 제외한다. 벽·바닥·천장·문은 구획을 나누며 열린 문도 방의 구획은 유지한다. 방 ID는 파생값이며 저장용 안정 ID로 쓰지 않는다.
- `GridWorld.TryChangeBoundary`가 성공하기 전에 방 정보를 갱신하므로 직후 조회는 새 구획을 본다. 동일 경계값 재적용과 환경 진행만으로 방을 다시 계산하지 않는다. 당시에는 전체 재탐색이었다. 2026-11-18부터는 변경 전 관련 방에 한정해 재탐색한다.
- `EnvironmentField`는 온도·공기질·조명 배열과 1초 고정 간격을 소유한다. 기존 환경의 범위(-50~80도, 공기질/조명0~100), 인접 평균과 내기/외기 교환 계수를 사용한다. 닫힌 문은 열·공기를 차단하고 빛은 전달한다. 열린 문은 세 값을 전달한다. 이동 연결은 이 계산에 사용하지 않는다.
- `EnvironmentStepInputs`는 외기 온도/밝기와 해당 구간의 실효 환경 출력을 복사해 보관한다. `EnvironmentSource`의 온도·공기질은 초당 변화량, 조명은 밝기 수준이다. 범위는 같은 방 안의 맨해튼 셀 거리이며 중심이 가장 강하다. 연료·전력·시설 가동 판정은 포함하지 않는다. 현재 UI의 열원은 이 입력 경계를 시험하는 임시 생산자다.
- `Advance`는 입력 구간을 고정 틱 경계에서 나누고 부분 틱의 시간·열/공기/조명 입력을 누적한다. 여러 조명은 같은 구간의 최대 밝기를 사용한다. 시간 구간별 실효 밝기를 누적하므로 잠깐 켠 조명을 전체 틱 동안 켜진 것으로 취급하지 않는다. 잘못된 시간/소스 좌표는 누적 전에 거절한다. 당시에는 잔여 상태를 저장 대상으로 계획했으나, 현재 사용자 기준에 따라 저장에서 제외한다.
- `GridWorldBehaviour`가 독립 씬의 시계를 한 번 호출한다. UI에서 일시정지·1/3/4배속, 열원·냉각·연기·환기·조명·입력 삭제, 외기20/-10도를 조작한다. 선택 칸의 방·노출 여부·환경 수치를 표시한다. 기존 게임 시계와 시설에 연결하는 전체 이식은 하지 않았다.
- 검증: `environment-edit-r2` 현재 소스와 4개 회귀 묶음 PASS. 같은24초의1/3/4초 묶음 결과, 0.25초 가동/0.75초 정지, 잘못된 입력 시 무변경, 벽/문 전달 차이, 구획 즉시 갱신, 중복 조명 최대값을 확인했다. `environment-play-r3`에서 실제 씬 UI→열원 입력→4배속 온도 상승→수치 표시·렌더·수명 정리 PASS.
- `environment-play-r1/r2`는 UI 캡처가 빈 화면이라 실패했다. 사용자 정의 테마에 `.unity-ui-document__root`의 화면 채움 스타일을 추가한 뒤 루트/패널 좌표와 실제 이미지를 확인했다. 앞 단계의 버튼 이벤트 PASS만으로 패널이 보인다는 결론을 내리지 않는다.
- 격리 batch 캡처는 [Unity 6.3 공식 패널 렌더 구현](https://github.com/Unity-Technologies/UnityCsReference/blob/6000.3/Modules/UIElements/Core/UIElementsRuntimeUtility.cs)의 offscreen 렌더를 검증 코드에서 호출한다. 게임 코드에는 이 호출이나 캡처용 분기를 넣지 않았다. [UIDocument의 루트 클래스 적용](https://github.com/Unity-Technologies/UnityCsReference/blob/6000.3/Modules/UIElements/Core/GameObjects/UIDocument.cs)도 확인했다.
- 증거: `Artifacts/QA/GridRedesign-20261117/environment-play-r3/grid-controls.png`, `grid-ui-layout.txt`, `grid-play.txt`. 패널 이미지 직접 확인, 새 파일의 메타 짝과 관련 diff 검사 완료. 탐색·임시 이동점·저장 복원은 다음 단계다.

## 과거 구현 기록: 4단계

- `NavigationService`가 경로와 전체 도달 가능 비용을 계산한다. 수평 인접 칸이 기본 이동이며 층간 연결은 명시적인 `TraversalLink`를 사용한다. 경로 요청마다 현재 Grid·환경을 읽고 작업 배열/힙을 재사용한다. 아직 경로 캐시는 없다.
- 목적지 탐색은 링크가 없을 때 수평 거리×기본 이동 비용의 하한을 사용한다. 링크가 있으면 휴리스틱0으로 가중 최단 경로를 찾는다. 도달 가능 비용도 같은 비용 규칙의 Dijkstra 탐색이다. 도달 불가, 범위 밖, 점유/지지 불가를 구분하며 예산 중단을 가짜 도달 불가로 반환하는 기능은 없다.
- `TraversalPolicy`는 문 개방 능력, 수영, 허용 연결 종류, 접근 비트, 이동/문 비용과 선택적인 고온 비용을 소유한다. 기본 지상 이동은 바닥 또는 아래 구조물의 지지를 요구한다. Blocked/배타 이동 장애물/수영 불가 심수 칸에 진입하지 않는다. 시설 이용 자격·대기열과 기존 주민 AI는 포함하지 않는다.
- `GridWorld.TryAddTraversalLink/TryRemoveTraversalLink`가 이동 연결의 쓰기 진입점이고 `NavigationService`가 링크 원본과 출발점 인덱스를 소유한다. 링크는 안정 ID·출발/도착·종류·비용·양방향 여부·접근 조건을 갖는다. 연결을 추가해도 방 revision이나 열 전달 경계는 바뀌지 않는다.
- `GridNavigationView`는 경로선과 분홍색 임시 이동점을 표시한다. 탐색은 문을 열지 않으며 실행자가 현재 단계의 유효성을 확인하고 문을 연다. 연결 삭제나 벽/점유 변경으로 단계가 막히면 마지막 확정 셀에서 `Route invalidated`로 멈춘다. 포털은 이동 시간 후 도착점으로 이동하며 중간 칸을 걸어가지 않는다. 임시점은 기존 주민의 이동 상태가 아니다.
- 새 씬에서 `Place mover`→시작 칸, `Move to`→목표 칸으로 조작한다. `Stairs link/Lift link/Portal link`는 출발과 도착을 차례로 클릭한다. `Remove link`는 클릭한 칸에 연결된 한 항목을 제거한다. 위층 목적지에는 Floor 도구 등으로 지지를 먼저 만든다. 샌드박스 기본 비용은 걷기100·계단800·승강기500·포털100이며 런타임 링크는 자체 양의 비용을 받는다.
- 도구 패널의 실제 높이에 맞춰 카메라 viewport를 위로 조정하므로 패널이 아래층 셀을 덮지 않는다. 선택 입력은 조정된 카메라의 pixelRect를 사용한다.
- 검증: `navigation-edit-r1`의 3개 회귀 묶음 PASS(문/물/지지/점유, 가중 링크·방향·권한·최저 비용, 도달 비용, 링크 삭제 후 무효화, 고온 비용, 포털과 열 경계 분리). `navigation-play-r1`에서 실제 UI·포인터·문 개방·정지/재개·도착·경로 변경 정지, 경로/점 렌더와 정리 PASS. `navigation-play-r2`는 두 번 클릭 포털 생성과 다른 층 도착까지 추가해 PASS했다.
- 증거: `Artifacts/QA/GridRedesign-20261117/navigation-edit-r1/grid-navigation-core.txt`, `navigation-play-r2/grid-play.txt`. `navigation-play-r1/grid-route.png`, `grid-controls.png`도 직접 확인했다. 다음 단계는 별도 후보 세계를 만드는 저장/복원이다.
