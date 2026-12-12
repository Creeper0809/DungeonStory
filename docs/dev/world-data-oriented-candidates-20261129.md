# 객체지향 경계를 유지하는 데이터 지향 최적화 후보

2026-11-29. 새 World의 현재 호출 경로와 기존 측정 원본을 대조한 조사다. 게임 코드 수정, 새 Unity 실행, 개선량 측정은 하지 않았다. 여섯 후보와 두 가지 조건부 방향을 정리했으며, 게임 전체의 최적화 가능성을 소진했다는 의미는 아니다.

## 조사 결과와 우선순위

| 순서 | 후보 | 줄일 작업 | 상태 소유자 | 판단 |
|---|---|---|---|---|
| 1 | 운반 후보 비교용 경로 트리 | 도달 셀을 사전으로 복사하고 다시 해시 조회 | Grid/Navigation | 목표·경로 선택 구간의 과거 비용 근거가 있음. 이 함수의 비중은 분리 측정 필요 |
| 2 | 방어시설 표적 입력 | 같은 표적의 위치 재구성, 명중 대상의 선형 재검색 | Defense, 피해는 Actors | 반복 호출 확인. 작은 중복 제거부터 측정 가능 |
| 3 | 신체의 가스 노출 입력 | 채널×인원별 문자열·공간 조회 | Actors, 환경값은 Grid | 현재 샘플 주기를 유지하는 배치 조회 후보 |
| 4 | 벨트·배관 전달 계산 | 반복 Dictionary/HashSet 조회와 초기화 | Industry | 운송 시설 수가 많은 부하에서 우선 측정 |
| 5 | 주민 행동 후보 묶음 | 역할 행동 키의 사전 재구성과 반복 조회 | Residents | 국소 개선 가능하지만 과거 점수 계산 비용은 작음 |
| 6 | 작물 표시 대상 목록 | 모든 시설×모든 재배 정의의 반복 비교 | Presentation | 코드상 반복 확인. 이미 갱신 빈도가 제한되어 후순위 |

단순 중복 호출 제거, 탐색량 감소, 데이터 배치 개선을 구분한다. 표적을 한 번 읽는 변경은 먼저 적용할 수 있는 중복 제거이고, 표적 입력을 연속 버퍼로 구성하는 변경부터 데이터 배치가 달라진다.

## 기존 계측으로 확인한 방향

[2026-11-27 Release 원본](../../Artifacts/QA/FrameSmoothing20261127/perf-release/grid-rendered-profile.json)의 `residentRoutines.reference`는 공통 첫 180게임초 구간이다. QHD, 주민 100명·침입자 200명이며, Profiler/GC 할당 추적을 끈 당시 빌드다.

| 구간 | 3배속 p99 | 4배속 p99 |
|---|---:|---:|
| 주민 행동 점수 계산 | 0.0109ms | 0.0156ms |
| 주민 행동 시작의 목표·경로 선택 | 0.9556ms | 1.1317ms |
| 주민 실행 구간 | 0.4577ms | 0.4225ms |

모두 해당 구간이 실행된 프레임의 `p99MsPerActiveFrame`이다. 전체 프레임 p99나 작업 틱 전체 p99와 다른 통계이며 서로 더하지 않는다. 실행 구간에는 욕구·기분 갱신과 행동 진행 등 함께 계측되는 코드가 들어간다.

최근 UI 수정까지 포함한 현재 소스의 재측정값은 아니다. 이 기록으로 `MapRoutes` 하나가 1ms를 쓴다거나, 아래 변경으로 얼마를 줄일 수 있다고 단정할 수 없다. 우선 목표 선택과 경로 결과 작성의 비용을 분리해 볼 근거로 사용한다.

## 1. 운반 후보 비교용 경로 트리

- 호출: `NearbyHaulPlanner.StorageRoutes.TryRoute` → `WorkerNavigation.RouteQuery.From` → `NavigationService.MapRoutes` → `NavigationRoutes.TryGetCost`/`PathToOrFrom`.
- 이미 적용됨: 첫 후보는 목적지 탐색을 사용하고, 여러 창고를 비교할 때 같은 출발점의 방향성 경로 트리를 재사용한다. 탐색 scratch 배열도 이미 존재한다.
- 남은 부분: `MapRoutes`는 탐색에서 방문한 셀의 비용·이전 이동을 `Dictionary<CellCoord, ...>`에 다시 넣는다. 후보 비용 비교와 최종 경로 조립에서 그 사전을 조회한다.
- 변경 방향: `NavigationRoutes` 내부의 불변 결과를 셀 인덱스 기반 비용·이전 이동 버퍼로 구성한다. 넓고 희소한 지도에서 전체 셀 크기의 배열을 매 출발점마다 만들면 메모리가 증가하므로, 도달 범위별 페이지 또는 밀도에 따른 저장 방식의 비용을 먼저 비교한다. 탐색 scratch를 그대로 반환하거나 재사용 풀에 있는 배열을 외부 결과가 살아 있는 동안 덮어쓰면 안 된다.
- 경계: `TryGetCost`와 `PathToOrFrom` 공개 계약을 유지한다. Construction이 쓰기 가능한 그리드 배열이나 탐색 버퍼를 받지 않는다. 경로는 저장하지 않고 기존 유효성 토큰을 유지한다.
- 확인: 다수 창고, 단방향 이동, 문 권한·위험 정책 차이, 길이 막힌 경우, 지도 변경 뒤 기존 결과의 수명. 경로 비용과 선택 목적지뿐 아니라 출발점당 할당량·유지 메모리·방문 셀 수를 비교한다.
- 원본: [NearbyHaulPlanner](../../Assets/Scripts/World/Construction/NearbyHaulPlanner.cs), [WorkerNavigation](../../Assets/Scripts/World/Construction/WorkerNavigation.cs), [NavigationService](../../Assets/Scripts/World/Navigation/NavigationService.cs), [TraversalModels](../../Assets/Scripts/World/Navigation/TraversalModels.cs).

## 2. 방어시설 표적 입력

- 호출: 작업 틱 → `DefenseEmplacementController.SelectTarget` → `IsInRange` → `IDefenseOccupants.Read` → 명중 명령.
- 남은 부분: `IsInRange`에서 읽은 표적을 점수 계산에서 다시 읽고, 동점 비교에서 현재 최선 표적도 다시 읽는다. 읽기에는 보간 위치 구성과 인물/작업자 조회가 포함된다. `CompositeDefenseOccupants.InPrimary`와 `CombatIndex`는 명중 대상 ID를 선형 검색한다.
- 변경 방향: 같은 후보의 불변 입력을 한 번만 읽어 범위·점수·동점 비교에 전달한다. 다음 단계로 사격 단계에 필요한 위치·목표·정렬 키를 연속 버퍼에 모으고, 명부의 ID→소스/인덱스를 소유 모듈 안에서 유지한다.
- 경계: 피해·쓰러짐·소모는 기존 명령이 확정한다. 사격 중 다른 공격으로 쓰러지거나 위치가 변할 수 있으므로 입력의 유효 범위를 사격 단계/현재 명령으로 제한하고 변경을 반영한다. 이동 중 발동하는 진입 함정에는 틱 시작 스냅샷을 재사용하지 않는다.
- 확인: 연속 발사에서 사망·기절한 표적 제외, 동점 표적, 진입·재진입 함정, 끌어당김 뒤 표적 위치, 포획·퇴장 후 인덱스 갱신. 공격 결과를 같게 유지하면서 occupant 읽기 횟수와 사격 CPU를 비교한다.
- 원본: [DefenseEmplacementController](../../Assets/Scripts/World/Defense/DefenseEmplacementController.cs), [DefenseSystem](../../Assets/Scripts/World/Defense/DefenseSystem.cs), [DefenseCombat](../../Assets/Scripts/World/Defense/DefenseCombat.cs), [WorldDefenseOccupants](../../Assets/Scripts/World/Composition/WorldDefenseOccupants.cs).

## 3. 신체의 가스 노출 입력

- 호출: `ResidentBodySystem.AdvancePhysiology` → `SampleGases` → Composition의 `readGas` → `EnvironmentQuery.TryGetValue` → 신체 `AbsorbGas`.
- 이미 적용됨: 가스가 존재하는 채널만 샘플링하며 1게임초 간격이다. 회복은 `recovering` 목록의 인물만 처리한다. 건강한 인물의 모든 질병을 매 틱 갱신하는 구조로 설명하면 안 된다.
- 남은 부분: 활성 채널마다 인원 목록을 다시 순회하고, 인물별로 채널 문자열과 방·셀 조회를 반복한다. 같은 셀에 여러 인물이 있어도 환경값을 각각 조회한다.
- 변경 방향: 샘플 시점의 인물 셀 인덱스를 모으고, 채널별 읽기 전용 필드를 한 번 얻어 입력을 계산한다. `EnvironmentQuery.TryGetCellValues`가 이미 있으므로 이 공개 조회를 조립부에서 재사용할 수 있다. 현재 Actors 바인딩은 단일 샘플 delegate이므로 실제 배치 연결에는 제한된 입력 샘플 계약의 변경이 필요할 수 있다. 그때도 Actors가 GasField 구현을 직접 참조하지 않게 한다.
- 경계: 노출량만 입력으로 모으고 부위·질병·내성·로그는 Actors에 남긴다. 읽기 전용 필드는 현재 동기 샘플 범위에서만 사용한다. 유효하지 않은 셀 처리와 기존 샘플 시점·노출 누적 시간을 유지한다.
- 확인: 같은 셀의 다른 종족, 지역 밖 인원, 여러 가스, 가스가 사라진 시점, 샘플 직전 이동. 처리량은 채널/인원/점유 셀 수와 함께 기록한다.
- 원본: [BodyIllness](../../Assets/Scripts/World/Actors/BodyIllness.cs), [ResidentBodySystem](../../Assets/Scripts/World/Actors/ResidentBodySystem.cs), [EnvironmentSimulation](../../Assets/Scripts/World/Environment/EnvironmentSimulation.cs), [GridWorld](../../Assets/Scripts/World/Composition/GridWorld.cs).

## 4. 벨트·배관 전달 계산

- 호출: `FacilitySystem` → `MaterialTransport.Step` → 운송 전략 `Prepare` → `ResolveBeltLine`/`AcceptFluid` → 재고 이동 명령.
- 이미 적용됨: 활성 시설 목록, 목적지 캐시, 변경 시 입고량 재집계, 재사용 컬렉션. 매 틱 새 Dictionary를 생성한다는 문제가 아니다.
- 남은 부분: 이동 제안·유체 흐름·방문 여부·입력 방향을 FacilityNode 키의 사전/집합으로 반복 처리한다.
- 변경 방향: 운송망 내부의 시설 슬롯을 구성하고 이동 제안·방문 표식·방향을 배열에 보관한다. 이번 틱에 사용한 슬롯 목록만 초기화한다. 품목마다 값이 다른 `(시설, 품목)` 재고나 동적인 예약까지 무조건 단일 슬롯으로 합치지 않는다.
- 경계: 전략과 실제 재고/예약 권위는 유지한다. 시설 슬롯은 내부 실행 주소이며 안정 ID나 저장 키를 대체하지 않는다. 설치·철거 시 파생 슬롯을 갱신한다.
- 확인: downstream 우선, 틱 시작 현물만 출고, 도착 물품의 같은 틱 재이동 방지, 4방향 순번·분류·목적지 예약, 취소와 복원. 작은 망과 큰 망에서 임시 메모리·CPU·실제 전달량을 함께 비교한다.
- 원본: [MaterialTransport](../../Assets/Scripts/World/Industry/MaterialTransport.cs), [FacilityTransportStrategy](../../Assets/Scripts/World/Industry/FacilityTransportStrategy.cs).

## 5. 주민 행동 후보 묶음

- 호출: `ResidentSystem.AdvanceActors` → `Choose` → 활동 점수와 역할 후보 구성 → `CharacterRoleTree.Select` → 기존 실행기 `Start`.
- 이미 적용됨: `decisionScores`, `preferredSurvival`, `careMargins`, `distressSamples` 재사용 배열. 같은 선택 안에서는 첫 pass의 점수를 재사용하며, 판단 인원과 탐색 노드 예산도 있다.
- 남은 부분: `Choose`가 예약 실패 뒤 다음 후보를 고를 때도 활동을 돌며 `roleActionCandidates` 사전을 비우고 문자열 행동 키로 다시 묶는다.
- 변경 방향: 루틴 구성 시 행동 키를 내부 그룹 인덱스로 변환한다. 활동→그룹과 그룹별 최선 후보를 배열로 관리하고, 실제 역할 트리 호출 때 기존 행동 키로 전달한다. 동적 콘텐츠에서 그룹 수를 구하며 역할 여섯 개 같은 고정 enum 제한을 만들지 않는다. 사용자 정의 역할 행동의 선택 규칙은 그대로 실행한다.
- 경계: 점수 계산과 후보 묶음만 변경한다. 예약 시도·실행기 시작·중단은 기존 순서로 처리한다. 여러 주민의 선택 결과를 일괄 확정하면 같은 물품/좌석을 동시에 확보할 수 있으므로 마지막 권한 확인은 기존 예약 명령에서 수행한다.
- 확인: 생존 욕구 우선, 같은 점수의 수면 활동, 첫 예약 실패 후 다음 후보, 다른 주민이 먼저 예약한 경우, 추가 행동 SO. 과거 점수 비용이 작으므로 복잡한 점수용 VM이나 전체 BT 변환은 우선순위가 낮다.
- 원본: [ResidentSystem](../../Assets/Scripts/World/Residents/ResidentSystem.cs), [ResidentRoutine](../../Assets/Scripts/World/Residents/ResidentRoutine.cs), [CharacterRoleTree](../../Assets/Scripts/World/Actors/CharacterRoleTree.cs).

## 6. 작물 표시 대상 목록

- 호출: `Crops.VisualRevision` 변경 → `GridFacilityView.DrawCrops` → 모든 시설×재배 정의 비교 → 실제 구획 조회 → 메시 작성.
- 변경 방향: 콘텐츠에서 시설 정의→재배 슬롯 관계를 구성하고, 배치 변경 때 실제 재배 시설/슬롯 주소를 연속 목록으로 만든다. 작물이 바뀔 때는 이 목록만 순회한다. 현재의 F×D 비교를 목록 구성 시점으로 옮길 수 있다.
- 경계: Presentation에 주소와 표시 관계만 둔다. 성장·작업·예약 상태는 복사하지 않고 기존 Crops 조회를 사용한다. 월드 교체·배치 변경·사용 중 콘텐츠 교체 시 무효화한다.
- 확인: 한 시설에 여러 재배 정의/슬롯, 설치·철거, 성장 단계와 수확, 저장 복원, 그림 누락 진단. 기존 VisualRevision guard가 있으므로 갱신 빈도와 `CropDrawing` 비용을 함께 보고 적용을 결정한다.
- 원본: [GridFacilityView](../../Assets/Scripts/World/Presentation/GridFacilityView.cs).

## 주민 AI에서 추가 측정 후 결정할 두 방향

### 실행 상태의 자주 쓰는 값과 드물게 쓰는 값 분리

`AdvanceActors`는 모든 주민의 욕구·기분·재시도와 활동 진행을 처리한 뒤 판단 대상을 순회한다. `ResidentAgent`에는 이 값들과 일지·놀이·관계·시설 이용 상태가 함께 있다. 판단에 필요한 플래그·재시도 시점을 내부 연속 저장소로 분리하고 실행/대기 인덱스를 둘 여지는 있다.

다만 현재 활성 작업의 매 틱 진행, 두 놀이 참가자의 순서, 붕괴 난수·로그·예약 순서를 바꾸면 동작이 달라진다. 100명 규모에서 작은 관리 필드를 분리하는 비용보다 이득이 큰지도 미측정이다. 사전 몇 개가 보인다는 이유로 주민 상태 전체를 옮기지 않는다. 변경한다면 원래 상태 소유자 안에 단일 쓰기 권위를 두고 기존 객체와 배열에 같은 값을 이중 저장하지 않는다.

### 욕구를 여러 인원에 걸쳐 배치 처리

`ResidentNeeds`는 이미 공유 정의, 인원별 `double[]`, 컴파일된 욕구 슬롯을 쓴다. 생리 공식도 최초 연결한 delegate를 재사용하고 신체 전용 공식은 `ActorPerformance.Bind`에서 revision으로 캐시한다.

추가 방향은 같은 루틴을 쓰는 인원들의 욕구 값을 청크에 모아 감소·범위 제한을 처리하는 것이다. 욕구 종류 수는 SO 정의에서 정하고 주민·고객·침입자의 같은 프로필을 유지해야 한다. 서로 다른 방문/지역 틱에서 같은 욕구를 두 번 갱신하지 않아야 하며, 특성·신체 공식·즉시 섭취·욕구에 따른 신체 부담도 보존한다. 현재 욕구 갱신만의 비용은 분리 측정되지 않아 전체 배열화의 타당성을 확정하지 않았다.

원본: [ResidentNeeds](../../Assets/Scripts/World/Residents/ResidentNeeds.cs), [ResidentRoleDecisions](../../Assets/Scripts/World/Residents/ResidentRoleDecisions.cs), [ActorPerformance](../../Assets/Scripts/World/Actors/ActorPerformance.cs).

## 유지할 경계와 검증 기준

- 외부는 현재 도메인 명령·조회와 불변 값을 사용한다. 내부 배열, 쓰기 가능한 Span, 수명 제약이 있는 풀 버퍼를 외부 상태로 노출하지 않는다.
- SO와 안정 ID는 콘텐츠/저장 경계에 남긴다. 실행용 인덱스는 로드·등록 시 구성하고 삭제·영입·퇴장·복원 때 갱신한다. 별도 전역 엔티티 저장소를 만들 필요는 없다.
- 예약·소비·피해·작업 완료는 기존 소유자가 확정한다. 순수 조회 입력을 모으는 단계와 실제 명령 적용 단계를 구분한다. 배치 처리로 명령 순서를 바꾸지 않는다.
- 새 asmdef, DOTS/ECS 전환, 공개 setter는 이 여섯 후보의 전제 조건이 아니다. 신체 환경 입력처럼 실제 배치 조회 계약이 필요한 곳만 제한적으로 검토한다.
- 이미 배열/Burst 처리하는 가스·방 온도, 캐릭터 표시 배치, 활성 신체 회복 목록, 주민 욕구 배열과 판단 예산은 새 후보로 세지 않았다.
- 구현 전 현재 Release 대표 부하에서 해당 구간 비중을 확인한다. 구현 후 같은 QHD 100명/200명·3/4배속·첫 180게임초로 전체 프레임과 작업 틱을 비교한다. 모든 작은 치환마다 Player 전체 검사를 반복하지 않는다.
- GC 할당·수집·힙은 별도 진단 실행으로 본다. 경로 결과나 캐시는 유지 메모리를 늘릴 수 있으므로 B/선택·B/탐색, 수명, 실제 처리량도 확인한다. 현재 보고서에는 새 성능 개선 수치가 없다.
