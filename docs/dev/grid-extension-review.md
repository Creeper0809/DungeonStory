# 새 그리드의 확장성과 시나리오 의존성 점검

아래 표는 2026-11-18 수정 전 감사 기록이다. 당시 `Assets/Scripts/World`의 런타임 C# 32개에서 공간·배치, 환경, 이동, 표시, 저장의 호출 경로를 조사했다.

후속 수정에서 시설마다 출력을 구분하고, 불러오기 버튼에 추가 환경 모듈의 생성과 이동자 정책 복원을 연결했다. 씬에서 저장·복원 후 같은 칸에 연기를 내는 시설 하나를 철거하면 다른 시설의 출력은 유지됐다. 위층을 지지해 철거가 거절될 때는 기존 출력을 보존했다. 경계 변경은 지지가 사라진 곳만 검사하고, 배치물과 경계 메시는 변경된 구역별로 갱신한다. [기능 및 성능 측정](grid-local-environment.md)

## 콘텐츠 이식을 막는 지점

| 우선순위 | 실제로 걸리는 경우 | 현재 동작 | 필요한 수정과 확인 |
|---|---|---|---|
| 높음 | 다른 시설 두 곳이 같은 칸에 같은 환경 채널을 출력 | 시뮬레이션은 발생원 목록을 받지만 샌드박스 편집기는 `(셀, 채널)`을 키로 사용해 나중 값으로 덮어쓴다. 호스트에 목록을 직접 넣으면 저장은 두 항목 모두 쓰고, 불러오기는 두 번째 항목을 중복으로 거절한다. 시설별로 호스트 입력을 설정해도 마지막 목록만 남는다. | 시설이 자기 출력의 추가·수정·철거를 소유하고, 시계에는 한 번 모은 목록을 전달한다. 같은 칸의 두 발생원을 켜고 저장·복원한 뒤 하나만 철거해 나머지 효과가 유지되는지 확인한다. 광원 반경 등이 다를 수 있어 임의로 합산하지 않는다. |
| 높음 | 별도 상태를 가진 새 환경 모듈을 등록한 월드를 실제 저장 버튼으로 복원 | 코어는 복원 전에 추가 모듈을 등록하는 콜백을 받는다. 샌드박스의 불러오기 버튼은 이 콜백을 전달하지 않는다. 모듈 집합이 달라 복원이 거절된다. 기존 소음 모듈 검사는 콜백을 **직접 전달**한 경로를 확인했다. 저장된 정의에서 재생성하는 추가 가스 종은 이 경우와 다르다. | 신규 월드와 복원 후보가 같은 모듈 조립 함수를 사용하도록 연결한다. 첫 추가 모듈은 실제 저장·불러오기 버튼으로 상태를 왕복시킨다. |
| 높음 | 건물이 있는 대형 맵에서 주민이 문을 여닫음 | 값이 바뀐 경계 묶음마다 모든 배치물의 지지를 검사한다. 같은 프레임의 `GridView.LateUpdate`는 그리드 변경 번호 하나를 보고 전체 배치 및 가로·세로 경계 메시를 다시 만든다. 문 개폐는 지지 여부가 그대로여도 두 경로를 탄다. | 지지 성질이 바뀐 경계와 영향을 받는 배치물을 검사하고, 표시는 변경 종류와 범위에 맞춰 갱신한다. 지지벽을 실제로 철거하는 실패 조건을 보존한다. 기존 맵에 배치물을 채워 문 개폐 때 지지 검사와 실제 표시 시간을 함께 측정한다. |
| 주민 이식 전 | 서로 다른 이동 능력을 가진 두 주민을 생성하고 불러옴 | 길찾기는 요청별 정책을 받지만 실제 샌드박스 이동점에는 기본 정책 하나가 고정돼 있다. 최근 속도 검사는 리플렉션으로 이 필드를 바꿨다. 측정한 속도 차이는 유효하지만 캐릭터 능력이 정상 생성 경로에서 주입된다는 증거는 아니다. 이동점 저장도 셀·목적지만 보관한다. | 캐릭터 생성·복원 시 그 캐릭터의 능력에서 정책을 제공한다. 서로 다른 두 캐릭터가 같은 문을 통과하는 결과를 일반 진입점에서 확인한다. 정책 사본을 그리드 저장에 중복할 필요는 없다. |

근거 파일

- 발생원 입력과 저장의 비대칭은 [GridSandboxTools](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs)의 `Apply`, `SaveCheckpoint`, `LoadCheckpoint` 및 [GridWorldBehaviour](../../Assets/Scripts/World/Presentation/GridWorldBehaviour.cs)의 `SetEnvironmentInputs`에서 확인할 수 있다.
- 모듈 복원은 [GridWorldPersistence](../../Assets/Scripts/World/SaveFiles/GridWorldPersistence.cs)의 `TryCreateWorld`, [EnvironmentSimulation](../../Assets/Scripts/World/Environment/EnvironmentSimulation.cs)의 `RestoreCheckpoint`, [복원 테스트](../../Assets/Scripts/World/Editor/GridPersistenceTests.cs)를 대조했다.
- 경계 수정·표시는 [Grid](../../Assets/Scripts/World/Spatial/Grid.cs), [PlacementRules](../../Assets/Scripts/World/Spatial/PlacementRules.cs), [GridView](../../Assets/Scripts/World/Presentation/GridView.cs)의 `TryChangeBoundaries → CanChangeBoundaries`와 `LateUpdate → RefreshContents` 두 경로를 확인했다.
- 이동자 구성은 [GridNavigationView](../../Assets/Scripts/World/Presentation/GridNavigationView.cs), [SavedMover](../../Assets/Scripts/World/SaveFiles/GridSandboxSaveFile.cs), [씬 검증](../../Assets/Scripts/World/Editor/GridSandboxVerification.cs)을 대조했다.

## 콘텐츠 종류가 늘 때 다시 확인할 계약

- **새 지형과 통로.** 현재 보행 시간은 평지·얕은 물·그 밖의 지형을 구분한다. 새 지형을 추가하면 별도 수정 전에는 마지막 분기의 심수 배율 3을 받는다. 저장 복원도 지형·경계 종류의 상한을 현재 마지막 열거값으로 제한한다. 새 이동 링크는 종류 목록, 생성자 허용 목록, 샌드박스 도구도 함께 바꿔야 한다. 첫 새 종류를 넣을 때 이동과 저장이 같은 정의를 쓰게 하고 기존 저장 숫자 ID를 보존한다. [이동 규칙](../../Assets/Scripts/World/Navigation/TraversalRules.cs) · [링크](../../Assets/Scripts/World/Navigation/TraversalModels.cs) · [저장 형식](../../Assets/Scripts/World/SaveFiles/GridWorldPersistence.cs)
- **새 환경의 경계 감지.** 새 모듈은 방·열·공기·빛 중 필요한 경계 변경을 구독할 수 있다. 예를 들어 바닥과 지붕의 차이에 반응하는 소리 모듈을 추가하면, 둘 사이의 교체는 기존 네 속성이 같아 환경에 전달되지 않는다. 첫 독립 경계 속성을 추가할 때 편집 기록에서 그 변화를 전달할 방법을 정한다. [영향 분류](../../Assets/Scripts/World/Spatial/CellBoundary.cs) · [월드 전달 경로](../../Assets/Scripts/World/Composition/GridWorld.cs)
- **환경 간 반응.** 시계는 한 모듈에서 이번 프레임의 게임 시간을 전부 소비한 뒤 다음 모듈을 진행한다. 현재처럼 독립적으로 진행하는 온도·가스·조명에는 맞는다. 향후 발화처럼 한 모듈이 다른 모듈의 중간 상태를 읽으면 등록 순서나 시간 분할에 따라 결과가 달라질 수 있다. 첫 반응에서 입력을 읽는 시점과 결과를 쓰는 소유자를 정하고, 같은 게임 시간을 다르게 나눠도 의도한 결과가 나오는지 확인한다. [환경 시계](../../Assets/Scripts/World/Environment/EnvironmentSimulation.cs)
- **채널 추가와 회피 조건.** 새 가스 종과 선형 회피 비용은 기존 정의를 조합하면 된다. 기본 이동자는 환경 채널을 조회하지 않는다. 고온 전용 옵션과 온도 비용 규칙을 동시에 설정하면 두 비용이 합산되므로 같은 페널티를 양쪽에 넣지 않는다. 위험으로 인한 체력 피해나 출입 금지는 별도의 게임 규칙이다. [정책](../../Assets/Scripts/World/Navigation/TraversalPolicy.cs) · [비용 규칙](../../Assets/Scripts/World/Navigation/TraversalCostBand.cs)
- **주민 수 증가.** 길찾기 서비스는 한 검색용 비용·이전 단계 배열과 힙을 재사용한다. 순차 탐색이 전제이며 가까운 목적지 한 건에도 비용 배열 전체를 초기화한다. 주민 100명의 동시 재탐색 비용은 환경 벤치마크에 없다. 실제 요청 빈도와 지연을 계측한 뒤 처리량을 결정한다. [탐색 코드](../../Assets/Scripts/World/Navigation/NavigationService.cs)

## 1ms 수치의 적용 범위

기존 1ms 측정은 벽·문 편집 호출, 환경 틱, 가스 오버레이의 CPU 시간을 합친 값이다. 측정 맵에는 구획 벽과 환경 발생원이 있고 배치 건물은 없다. `GridView`의 경계·배치 메시 갱신도 타이머 밖이다. 반복되는 칸 수나 배속을 검사해 계산을 생략하는 런타임 분기는 점검 범위에서 찾지 못했다. 가스의 희소·밀집 경로는 실제 활성 셀 비율로 선택되며, 가로 구간 기반 방 구획은 구간이 짧은 불규칙한 배치에서 비용이 달라진다. 불규칙 배치의 기존 회귀 검사는 연결 결과를 확인했고 이 조건의 p99는 측정하지 않았다. [벤치마크](../../Assets/Scripts/World/Editor/GridEnvironmentCompoundBenchmark.cs) · [방 구획 검증](../../Assets/Scripts/World/Editor/GridLocalEnvironmentTests.cs) · [기존 측정값](grid-local-environment.md)
