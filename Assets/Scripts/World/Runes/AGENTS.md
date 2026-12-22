# DungeonStory.World.Runes

[기질 회로 설계](../../../../docs/dev/world-rune-circuit-design.md)와 [저장소 지침](../../../../AGENTS.md)을 따른다. 이 어셈블리는 C# 표준 라이브러리만 사용한다. 정의를 작성하는 코드와 월드 어댑터가 이 어셈블리를 참조한다.

## 상태와 변경

- `RuneCatalog`는 불변 정의를 보관한다. 작성 모듈에서 기질, 문양, 재료, 정책, 시작 물품을 등록한다. `RuneReactionHint`는 기존 전투 정의에서 뽑은 미리보기 정보다. 실제 반응과 피해는 전투 모듈이 확정한다.
- 월드마다 `RuneWorkshopLedger` 한 개를 만들고 UI에는 `IRuneWorkshopQueries`와 `IRuneWorkshopCommands`를 전달한다. 새 게임에서만 `grantStarterKit`을 켠다. 시작 문양의 인스턴스 ID는 목록 순서대로 `starter-1`부터 부여한다.
- 원장은 여분 기질 수량, 무료 각인권, 문양별 트리와 균열, 타락 결과, 호스트 장착 상태, 축적 횟수와 피격 쿨다운, 난수 상태를 관리한다. 조회 컬렉션은 읽기 전용이다. `Revision`이 바뀌면 조회 결과를 다시 얻는다.
- 문양 하나는 한 호스트만 장착한다. 캐릭터의 호스트 키에는 피격, 이동·작업, 빈사 중 한 슬롯을 지정한다. 필수 재료는 기질을 장착할 때 지정하고 이후에는 `TrySetMaterials`로 바꾼다. 재료를 받는 기질은 카탈로그에 등록된 모든 실물 아이템(흙·돌·목재·잡템 포함)을 투입할 수 있다. `RequiredMaterialTags`는 적성(추천) 판정에 쓰며, 비적성 고체를 `[분사]`·`[기화]`에 강제 투입하면 과부하가 소폭 증가하고 분진/암흑(`#combat-darkness`)·물리 파편 효과로 작동한다. 재료를 받는 기질은 기본 1개를 사용하며 명시적으로 0개를 설정할 수 있다.
- 장착·해제와 트리 변경은 새 배치가 컴파일된 후 확정한다. 트리거와 연결되지 않는 위치에 기질을 둘 수 없다. 이동할 트리거 칸을 먼저 비운다. 저주로 잠긴 문양은 편집할 수 없다. 파괴 시 장착 기질을 반환하고 해당 호스트로 들어오는 릴레이를 끊는다.
- `IRuneEngravingPayment.TryPay`는 광물과 촉매 한 개를 함께 차감한다. 촉매가 null이면 광물만 차감한다. 각인 비용은 정책에 지정하며 무료권은 성공한 명령에만 쓴다. 결제 거절 시 재고, 기질과 난수 상태를 모두 보존한다. 원장 명령을 결제 도중 다시 호출하지 않는다.

## 실행과 저장

- 호스트가 감지 대상을 고를 때 컴파일 결과의 감지 반전, 방 감지, 은폐와 무차별 감지 플래그를 사용한다. 함정 프레임의 출력과 질량 상한, 방 크기와 물류 예약은 호스트가 검사한다. 컴파일러는 자식 목록 순서대로 깊이 우선 탐색하며 한 가지에서 바뀐 수식어를 형제 가지에 전달하지 않는다. 선형 경로의 수식 기질(누적 시간 오프셋인 `[지연]` 제외)은 바로 다음 실행 효과 1회에만 적용된 뒤 소모·초기화되며, Y자 분기 앞 수식 기질은 분기 시점 상태가 각 자식 가지로 복사되어 양쪽에 모두 적용된다. 구조 기질 `[연발]`(`Burst`)은 동시 산개인 `[분열]`(`MultiSplit`)과 달리 `BurstIntervalSeconds` 간격으로 시간차 `CompiledExecutionStep`을 발행해 발당 대상·재료를 독립 실행하며, 선형 경로에서 다음 효과 1회 뒤 초기화되고 Y자 분기 앞에서는 양쪽 가지에 공유된다.
- 문양 트리는 고정 깊이 3 제한 없이 총 슬롯 수(`MinSlotCount`~`MaxSlotCount`)와 연결 트리 규칙으로 검증하며, `CircuitPatternGenerator`와 `TryGrantRandomPattern`으로 `(노드 수, Y자 분기 수)` 기반의 결정론적 랜덤 문양을 생성·저장·복원할 수 있다.
- 월드마다 실행 엔진 하나를 유지한다. 사건마다 안정적인 원인 ID로 `Trigger`를 호출하고 월드 시간이 흐를 때 `AdvanceTime`을 한 번 호출한다. 피격은 아군과 역류 피해를 차단한다. 릴레이 신호는 대상, 좌표, 사건 ID와 홉 수를 전달하며 수신 호스트에서 새로 계산한다. 같은 사건의 대상과 호스트 조합은 최근 발동 이력에서 한 번만 받는다. `eventCapacity`는 사건 처리 중 동시에 유지할 발동 수 이상으로 잡는다.
- `IRuneHostWorldPort`가 재고와 신체 비용을 결제하고 대상과 효과를 실제 월드에 연결한다. 서로 다른 재료를 섞으려면 같은 객체가 `IRuneMixedMaterialPort`도 구현해 두 품목을 한 거래로 차감한다. 지급 실패 시 일부만 차감하면 안 된다. 재료 부족은 그 슬롯에 보고하며 기본 공격은 계속한다. 흡수 변환은 실제 흡수한 값을 `RuneStepExecutionOutcome.AbsorbedPower`로 돌려주고 뒤 효과가 요청의 `AbsorbedPower`를 적용한다.
- 선택 포트 `IRuneBounceTrajectoryPort`를 구현한 월드는 `CircuitBounceTracer`(순수 C# 2D 격자 DDA 반사 추적기)로 `[벽 튕김]`(`Bounce`)의 실제 벽·천장·바닥 반사 경로와 경로상 2차 적중 대상을 계산한다. 선택 포트 `IRuneEnvironmentHookPort`는 `[점화]`·`[폭발]`·`[전격]` 등 속성 효과의 타격 셀을 환경 반응(유막 점화·가스 폭연·웅덩이 감전 등)에 전달한다. 카탈로그 기본 재료 `water`·`oil`은 각각 `#wet`·`#oil` 주 키워드를 가지므로 `[분사(물/기름)]`이 피격 대상에 즉시 표면 상태를 부여한다.
- `CollectTargets`는 전달받은 빈 버퍼에 대상 ID를 한 번씩 쓴다. `targetCapacity`는 최대 동시 대상 수에 맞춘다. `pendingCapacity`는 지연 작업과 동시에 실행 중인 릴레이를 포함한다. 실행 보고서는 다음 호출 전까지만 유효하다. 포트 콜백에서 발생한 별도 사건은 현재 호출이 끝난 뒤 처리한다. 주민 활동 기록은 실제 피해·회복 등을 확정한 소유자가 남긴다. 시험 발동과 공방 조립은 주민 행동을 만들지 않는다.
- `RuneWorkshopCheckpoint` 버전 1은 수량, 난수 상태, 트리의 순서와 연결, 기질과 투입 품목, 각인 상태, 릴레이, 축적과 쿨다운을 정확히 저장한다. 복원은 별도 상태에 전부 읽고 트리와 릴레이를 검증한 뒤 원장을 교체한다. 호스트의 실제 존재는 월드 조립부에서 확인한다. 보고서, 중간 지연 작업, 실행 이력, 파생 회로와 미리보기는 저장하지 않는다. 복원하거나 장착 구성이 바뀌면 이전 지연 작업은 취소한다.

## 공개 계약

모두 `DungeonStory.World.Runes` 네임스페이스에 있다. [명령과 조회](RuneWorkshopContracts.cs), [월드 포트와 실행 결과](IRuneHostWorldPort.cs), [저장 DTO](RuneWorkshopPersistence.cs)의 선언을 따른다.

```csharp
RuneWorkshopLedger(RuneCatalog catalog, uint seed = 1, IRuneEngravingPayment payment = null, bool grantStarterKit = false)
RuneWorkshopCheckpoint Capture()
void Restore(RuneWorkshopCheckpoint checkpoint)
CircuitHostKey(CircuitHostKind kind, string hostId, CharacterTriggerSlot triggerSlot = CharacterTriggerSlot.None)
CircuitTriggerContext(CircuitHostKey host, string primaryTargetId, int originX, int originY, long causeEventId,
    RuneDamageSource damageSource = RuneDamageSource.Hostile, int relayHopDepth = 0)
CircuitExecutionEngine(RuneWorkshopLedger ledger, int pendingCapacity = 64, int targetCapacity = 512, int eventCapacity = 4096)
CircuitExecutionReport Trigger(in CircuitTriggerContext context, IRuneHostWorldPort world)
CircuitExecutionReport AdvanceTime(double seconds, IRuneHostWorldPort world)
static CompiledCircuit CircuitCompiler.Compile(RuneCatalog catalog, CircuitPatternInstance pattern,
    IReadOnlyDictionary<int, string> slotRunes, IReadOnlyDictionary<int, string> primaryItemIds = null,
    IReadOnlyDictionary<int, string> secondaryItemIds = null)
static RunePreviewSimulationResult RunePreviewSimulator.Simulate(CompiledCircuit circuit, RuneCatalog catalog,
    RunePreviewDummy dummy = null)
```

`CompiledCircuit`은 원장의 `HostCircuitBinding.CompiledCircuit`으로 조회한다. 임시 배치를 컴파일했을 때는 `ValidationError`가 null인지 먼저 확인한다. `Steps`가 실제 실행 순서이며 지연 시간을 명시한 효과는 예정 시각에 발동한다.
