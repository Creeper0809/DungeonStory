# 새 World 코드 설계 전수 조사 — 2026-11-25

> 후속 상태: A01~A07의 구현 수정과 Unity 기능 회귀를 마쳤다. 최초 발견 근거는 아래에 보존하며, 수정·검증·성능의 최종 상태는 [수정 보고서](world-architecture-fixes-20261125.md)를 따른다.

현재 구조에는 수정할 문제가 남아 있다. **소스에서 확인한 동작·API 경계 문제 6건과 응집도 개선 대상 1건**을 기록했다. 같은 원인으로 열린 API 6곳은 한 항목으로 묶었다. 파일 수, 클래스 이름, 구체 클래스 참조 자체를 문제 수로 세지 않았다.

우선순위는 **여행 인물 종료 시 장비 정리 → 수비병 강제 이동 → 개별 장비 제작 연결 → 조회 권한 분리 → 사격 위치 판정 → 화면 책임 분리**다. 앞의 세 항목은 각각 저장 복원, 정상 틱 진행, 이미 지원하는 콘텐츠 조합을 막는다.

이번 작업은 조사와 문서 작성이다. 게임 코드·에셋을 수정하지 않았고 Unity 컴파일·실행·성능 측정을 하지 않았다. 아래의 ‘확정’은 현재 소스의 호출 경로와 상태 변경으로 확인했다는 의미다. 실제 실행으로 재현한 결과와 구분한다.

## 1. 범위와 확인 수준

- 대상: `Assets/Scripts/World`의 **43개 asmdef, C# 파일 618개, 83,660줄**, 연결된 공개 계약 테스트와 문제에 해당하는 실제 콘텐츠.
- SO·정의·DTO·Editor·QA 파일을 포함한 **조사 파일 수**다. 게임 실행 클래스 수 집계가 아니다.
- `old`는 제외했다. 이전 기능 이식이나 폐기 코드 개선을 이번 범위에 넣지 않았다.
- 전체 asmdef/asmref 소속, 참조 방향, 모듈별 지침, 선언과 공개 경계를 조사했다. 의심 경계는 생산자 → 명령 → 상태 소유자 → 소비자/저장 순으로 본문을 확인했다.
- 상태·예약·실물·완료 이벤트가 있는 경로는 취소와 복원을 함께 추적했다. 모든 실행 조합이나 모든 분기를 Unity에서 검증한 것은 아니다. Editor/QA는 실행 코드의 책임 감사와 구분해 테스트 권한·연결을 확인했다.
- 지식베이스는 `fresh`였다. 결과가 없는 검색은 원본으로 확인했고 생성 인덱스를 다시 만들지 않았다.
- **어셈블리 참조 순환 0개, 소속을 찾지 못한 C# 파일 0개.** 이것만으로 런타임 권한 분리와 기능 정상성을 보장하지 않는다.

원본 목록: [전체 파일·소속 CSV](../../Artifacts/Design/ArchitectureAudit-20261125/coverage.csv), [참조·정적 후보 JSON](../../Artifacts/Design/ArchitectureAudit-20261125/inventory.json), [메인 조사 경계](../../Artifacts/Design/ArchitectureAudit-20261125/main.md).

## 2. 확인한 문제 목록

| ID | 우선순위 | 문제 | 상태·규칙 소유자 | 판정 |
|---|---|---|---|---|
| A01 | P1 | 여행 인물을 제거할 때 개인 실물·착용 원장이 남는다 | Admissions + Equipment + Inventory의 생명주기 연결 | 소스 확정, 저장 복원 위험 |
| A02 | P1 | 정상 수비병의 강제 이동이 null 실행기를 호출하고 권위 좌표도 갱신하지 않는다 | Expeditions/FortGarrison | 소스 확정, 틱 중단/좌표 불일치 |
| A03 | P1 | 지원하는 개별 실물 산출물을 시설 SO·카탈로그가 거절한다 | Facilities의 콘텐츠 컴파일·등록 | 소스 확정, 콘텐츠 조합 차단 |
| A04 | P2 | 조회·플레이 포트에서 틱·복원·실물 변경 권한까지 얻을 수 있다 | 공개 포트를 반환하는 각 소유 모듈 | 소스 확정, 6개 반환 경계 |
| A05 | P2 | 최적 사격 거리의 하한만 검사해 약한 거리대에서 접근을 끝낼 수 있다 | Tactics/EngagementExecutor | 소스 확정, 전투 선택 오류 |
| A06 | P2 | 시설 패널이 인물·건강·특성·습격·시설의 선택과 표시 상태를 함께 관리한다 | Presentation/GridFacilityPanel | 구조적 개선 대상, 실행 오류로 집계하지 않음 |
| A07 | P2 | 여러 순찰병의 그림이 첫 순찰병의 방향을 공유한다 | Presentation/BattlefieldFigures | 소스 확정, 표시와 시야 판정 불일치 |

### A01. 여행 인물과 개인 물품의 종료 생명주기가 갈라진다

실제 호출 경로:

```text
CaravanTravel / RaidTravel.TryDispatch
  → JourneyPopulation.TryDepart
  → 원격 신체·욕구 등록 → 초기 장비 생성·착용 → Travel.TryStart
  → 출발 거절: RollBack → 프로필·신체만 제거

CaravanTravel.TryEnd
  → JourneyPopulation.TryEndJourney
  → 여행 명부·프로필·신체만 제거

WorldCheckpoint.Capture → 남은 개인 실물·착용 원장 저장
  → Restore.EnsurePersonal → 없는 인물 ID 확인 → 복원 거절
```

근거:

- [JourneyPopulation.cs](../../Assets/Scripts/World/Admissions/JourneyPopulation.cs) 45–66행: 장비 지급 후 출발을 시도하며 실패 정리는 프로필과 신체만 처리한다. 109–121행: 정상 종료도 같은 두 상태만 제거한다.
- [ActorPopulation.Remote.cs](../../Assets/Scripts/World/Actors/ActorPopulation.Remote.cs) 78–83행: 원격 방문 종료는 회복 추적과 명부만 정리한다. 장비 정리 알림도 없다.
- [GridWorld.Equipment.cs](../../Assets/Scripts/World/Composition/GridWorld.Equipment.cs) 35–46행: 초기 지급은 개인 컨테이너와 실제 장비를 만든다.
- [WorldCheckpoint.cs](../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs) 108–109행, 350–367행: 실물·착용 원장 저장 및 개인 소유자 복원. `EnsurePersonalPossessions`는 존재하지 않는 신체 소유자를 거절한다.

**성립 조건:** 장비가 있는 상단의 정상 귀향 또는 장비 생성 후 여행 출발 거절. 장비 없는 여행까지 항상 실패한다는 뜻은 아니다. 현재 실제 저장 파일이 이미 손상됐는지는 이번에 검사하지 않았다.

**수정 방향:** Admissions가 인물 종료 절차를 조정하고 Equipment/Inventory의 명시적 명령으로 예약·착용·실물을 정리하거나 함께 보존한다. 출발 준비 실패는 이번 준비에서 생성한 자원만 회수한다. 정상 귀향은 인물과 개인 물품의 보존 정책을 일치시킨다. 복원 검사를 느슨하게 만들어 고아 실물을 버리는 방식은 피한다.

**검증:** 장비 있는 상단 왕복 후 저장·복원, 출발 거절 후 저장·복원, 재시도 시 중복 생성 방지, 포로 이관 시 동일 실물 ID 보존. 장비 없는 기존 여행도 확인한다.

### A02. 요새 수비병 강제 이동의 단일 위치 권위가 깨진다

```text
WeaponArsenal의 PullOnHit 명중
  → WorldWeaponCombat → GridWorld의 전장 이동 연결
  → ExpeditionMap.TryPull → FortGarrison.TryPull
```

- [FortGarrison.cs](../../Assets/Scripts/World/Expeditions/FortGarrison.cs) 21, 33–37, 52–56, 233–236행: 정지·순찰 상태의 `Movement`는 null일 수 있는데 바로 `TryForceStep`을 호출한다.
- 같은 메서드는 실행기가 있는 식사·휴식 이동 중에도 실행기 좌표만 변경한다. 조회·접촉·시야·저장은 `guard.Cell`을 읽는다.
- [WeaponArsenal.cs](../../Assets/Scripts/World/Equipment/WeaponArsenal.cs) 168행 및 [ExpeditionMap.cs](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs) 39–47행으로 실제 무기 실행에 연결된다. 현재 기본 장비가 모두 끌어당김을 쓴다는 주장은 아니다. 지원하는 무기 효과 조합에서 성립한다.

**영향:** 실행기가 없으면 예외로 틱이 중단된다. 실행기가 있으면 성공 반환과 실제 조회 위치가 어긋난다. 이는 이동 자체의 구현이 부족한 문제보다, 강제 이동이 경비 위치·이동 단계·초소 상태를 함께 변경하는 경계를 우회한 문제다.

**수정 방향:** 경비의 이동 명령 한 곳이 현재 권위 셀에서 이동 조건을 검사하고 셀·실행기·업무 복귀 상태를 함께 바꾼다. 순찰/초소 복원 규칙도 같은 결과를 수용해야 한다. null 예외만 삼키거나 성공을 반환하는 수정으로 끝내지 않는다.

**검증:** 정지·순찰·식사 이동 경비의 강제 이동, 막힌 셀 거절, 이동 후 조회·저장 위치 일치, 복원 후 초소 복귀, 실제 PullOnHit 명중.

### A03. 개별 실물 생산과 보관 필터를 콘텐츠에서 사용할 수 없다

```text
FacilityRecipeSO.outputs / FacilityInventorySO.allowedItems
  → ContentRelations.Item: counted 전용 검사로 개별 품목 거절
  → FacilityDefinition.CountedItems: outputs·허용 목록도 counted로 분류
  → FacilityCatalog: 개별 품목을 포함한 시설 등록 거절

도달하지 못하는 기존 기능:
StockInventory.ApplyExchange → AddOutputUnits → ItemInstances.CreateProductionOutput
```

- [FacilityRecipeSO.cs](../../Assets/Scripts/World/Content/Facilities/FacilityRecipeSO.cs) 27–29행, [FacilityInventorySO.cs](../../Assets/Scripts/World/Content/Facilities/FacilityInventorySO.cs) 28행: 원료·산출물·보관 필터에 같은 counted 변환을 사용한다.
- [ContentRelations.cs](../../Assets/Scripts/World/Content/Facilities/ContentRelations.cs) 57–63행: 개별 품목 거절.
- [FacilityDefinition.cs](../../Assets/Scripts/World/Industry/FacilityDefinition.cs) 98–127행, [FacilityCatalog.cs](../../Assets/Scripts/World/Industry/FacilityCatalog.cs) 46, 68행: SO 변환만 고쳐도 카탈로그의 두 번째 검사에서 막힌다.
- [StockInventory.Instances.cs](../../Assets/Scripts/World/Inventory/StockInventory.Instances.cs) 28행과 [ItemInstances.cs](../../Assets/Scripts/World/Inventory/ItemInstances.cs) 115행에는 개별 생산 산출물의 실물 ID 생성 경로가 이미 있다.

**영향:** 무기·옷 같은 이미 지원하는 개별 품목을 시설 제작 산출물이나 명시적 창고 허용 목록으로 선택할 수 없다. 원료 소비 전에 거절하므로 이 항목에서 물품 유실을 확인한 것은 아니다.

**수정 방향:** ‘등록된 품목 참조’와 ‘수량형 재료 참조’를 구분한다. 원료·연료·건설 자재의 기존 counted 제약은 유지하고, 산출물·보관 필터는 실물 품목도 허용한다. 실물 생성과 수량·무게 검사는 기존 Inventory가 계속 소유한다.

**검증:** 수량형 원료 → 개별 장비 산출물의 SO 등록, 완료·시작 전 취소·중간 저장 복원, 실물 ID 한 번 생성, 이후 운반·착용. 개별 품목을 지원하지 않는 counted 원료로 넣는 경우는 계속 거절한다.

### A04. 좁은 반환 타입과 실제 객체의 권한이 다르다

현재 포트의 선언은 좁지만 실제 객체가 더 넓은 공개 계약을 구현한다. 외부 어셈블리는 리플렉션이나 friend 권한 없이 캐스트할 수 있다. **현재 UI가 실제로 이 캐스트를 사용한다는 증거는 없다.** 사용자 지침의 ‘정해진 API로만 접근’을 컴파일 경계에서 보장하지 못한다는 문제다.

| 공개 반환 | 실제 객체 | 포트 밖에서 얻는 권한 | 근거 |
|---|---|---|---|
| `GridWorld.PatronTraffic: IPatronTraffic` | `PatronTravel` | Configure, Advance, AdvanceWaitingNeeds, Restore | GridWorld.cs 97 / PatronTravel.cs 32, 65, 127, 157 |
| `GridWorld.Battlefields: IBattlefieldQuery` | `BattlefieldSimulation` | Configure, Advance, Restore | GridWorld.cs 104 / BattlefieldSimulation.cs 29, 88, 118 |
| `GridWorld.Outfitting: IExpeditionOutfitting` | `ExpeditionOutfitting` | Restore | GridWorld.cs 133 / ExpeditionOutfitting.cs 185 |
| `GridWorld.JourneyCare: IJourneyCare` | `JourneyCare` | Configure, Advance, Restore | GridWorld.cs 134 / JourneyCare.cs 29, 81 / JourneyCareCheckpoint.cs 41 |
| `GridWorld.EquipmentQuery: IEquipmentQuery` | internal `EquipmentWardrobe` | 공개 IEquipmentWork·IBodyDamageProtection·IEquipmentCommands 캐스트 | GridWorld.Equipment.cs 16 / EquipmentRuntime.cs 14–17, 37 |
| `GridWorld.IndividualItems: IItemInstancesQuery` | public `ItemInstances` | TryCreate, TryCreateBatch, RebindPossessions, Restore 등 | GridWorld.Equipment.cs 17 / ItemInstances.cs 29, 66, 103, 122 |

대표 경로의 소스: [GridWorld.cs](../../Assets/Scripts/World/Composition/GridWorld.cs), [EquipmentRuntime.cs](../../Assets/Scripts/World/Equipment/EquipmentRuntime.cs), [ItemInstances.cs](../../Assets/Scripts/World/Inventory/ItemInstances.cs). Presentation은 이 타입들의 어셈블리를 이미 참조한다.

`internal EquipmentWardrobe`로 숨기는 것만으로도 부족하다. 외부에서 구현 타입 이름을 몰라도 `(IEquipmentWork)world.EquipmentQuery`가 가능하다. `Collect`·`AdvanceWear`와 피격 내구 변경은 주민 실행/전투 경로를 전제로 하며 조회 호출자의 권한을 구분하지 않는다.

**수정 방향:** 상태 소유자는 유지하고, 외부에 실제로 전달되는 포트 객체의 구현 인터페이스를 제한한다. 실행·복원 핸들은 Composition/Persistence만 보유한다. [DirectedOrders.cs](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs)의 private Command/Query/Execution 포트가 같은 저장소의 선례다. 이는 권한 경계가 있는 위임이므로 무의미한 패스스루 분리와 구분한다. 모든 getter에 래퍼를 붙이는 범위로 확대하지 않는다.

**검증:** friend 없는 계약 테스트에서 조회 객체로 실행/복원/실물 변경 권한을 얻지 못하는지 검사한다. 기존 플레이 명령·조회와 정상 틱·저장 경로는 계속 작동해야 한다.

### A05. 전투 위치 선택이 최적 거리대를 표현하지 못한다

[TacticalActions.cs](../../Assets/Scripts/World/Tactics/TacticalActions.cs) 34–44행의 `TryFindPosition`은 `accuracy × damage`가 가장 높은 최초 정수 거리를 구한다. 그런데 선호 위치 조건은 `거리² >= preferred²`라서 그보다 먼 모든 합법 거리도 선호 후보가 된다.

현재 [산탄총 SO](../../Assets/Settings/World/SandboxContent/Equipment/Weapons/weapon_shotgun%20spec.asset)에서 Near의 정확도×피해는 약 **1.536**, Medium은 약 **0.2448**이다. 표적까지 12칸보다 먼 사수가 접근하면, 통로의 11칸 위치가 선호 조건을 통과한다. 2~5칸의 더 좋은 거리대에 접근할 수 있어도 가장 가까운 합법 위치 탐색이 먼저 끝날 수 있다. [BattlefieldMap.cs](../../Assets/Scripts/World/Battlefields/BattlefieldMap.cs) 48–52행과 [WorldTacticalControl.cs](../../Assets/Scripts/World/Composition/WorldTacticalControl.cs) 58–63행에서 공통 선택을 사용한다.

**수정 방향:** 최댓값에 해당하는 거리대/점수를 조건으로 사용한다. 최적 거리대에 도달할 수 없을 때 기존 합법 거리 검색을 사용한다. 무기 ID 예외를 넣지 않는다. 이미 합법 위치에서 사격 중일 때 이동할지와, 사거리 밖에서 접근 목표를 정하는 정책은 구분해 유지한다.

**검증:** Near 최적 산탄총, Medium 최적 무기, 최적 위치만 막힌 지형, 모든 사격 위치가 막힌 지형. 공통 함수와 대표 실제 전장을 확인한다.

### A06. 시설 화면에 독립적인 인물·습격 표시 책임이 쌓여 있다

[GridFacilityPanel.cs](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs)의 크기만을 근거로 잡은 항목은 아니다. 필드 25–99행에 시설·직원·재고와 인물 특성·신체·일지·영입·습격 준비 상태가 함께 있고, `Choose`(249행), `Apply`(616행), `Refresh`(1133행)가 여러 화면 영역의 변경 지점이 된다. 시설을 선택하지 않아도 인물 검사와 습격 조작이 이 클래스에 들어온다.

조리·생산·연구는 이미 하위 패널로 나뉘었지만 신체·특성·일지·외부 인물 선택, 습격 준비의 별도 상태는 여전히 여기 남아 있다. 따라서 인물이나 습격 UI를 늘릴 때 시설 패널의 모드·선택·갱신 코드를 함께 고쳐야 한다. 도메인 상태를 UI가 소유한다는 지적은 아니다. 서로 다른 표시 상태의 응집도가 낮다는 판단이다.

**수정 방향:** 인물 검사 화면과 습격/배치 진단 도구를 각 내부 컨트롤러로 옮긴다. 공통 선택은 작은 불변 선택 값으로 전달하고, 실제 명령은 기존 도메인 API를 사용한다. asmdef를 화면마다 나누거나 버튼마다 핸들러 클래스를 만드는 것은 권장하지 않는다. 시설 주문·재고·직원 설정은 시설 화면에 함께 둔다.

**검증:** 시설↔주민↔방문객 선택 전환, 저장 복원으로 월드 교체, 패널 닫기/재열기, 오래된 선택의 명령 거절, 표시 이벤트 해제. 구조 수정의 FPS 효과는 측정 전 주장하지 않는다.

### A07. 경비별 조회가 있는데 화면은 첫 순찰병의 값을 사용한다

[BattlefieldFigures.cs](../../Assets/Scripts/World/Presentation/BattlefieldFigures.cs) 104–106행은 모든 경비를 그릴 때 `guard.IsPatrol && campaign.PatrolFacing < 0`으로 방향을 결정한다. [FortGarrison.cs](../../Assets/Scripts/World/Expeditions/FortGarrison.cs) 69행의 공통 Facing은 첫 활성 순찰병의 값이다. 반면 76행의 `ExpeditionGuardView`에는 각 경비의 `FacingOf(g)`가 이미 담긴다. 275행의 실제 시야 판정도 경비별 방향을 사용한다.

**성립 조건:** 여러 경비 초소를 배치하고 두 순찰병이 서로 반대 방향으로 움직인다. 현재 표시는 두 경비가 같은 방향을 바라볼 수 있다. 플레이어가 그림을 보고 순찰 시야를 피하려 할 때 실제 판정과 어긋난다.

**설계 원인:** 다중 개체 조회 계약이 추가됐는데 단일 개체용 대표값을 읽는 소비자가 남았다. 새 상태나 추상화가 필요한 문제가 아니다.

**수정 방향:** 표시에는 이미 제공하는 `guard.Facing`을 사용한다. `PatrolFacing`의 다른 호출자가 대표 순찰병 정보만 필요한지 따로 확인하고, 사용자가 없는 구형 대표 API는 그때 줄인다.

**검증:** 서로 반대 방향으로 순찰하는 두 초소, 정지 경비, 한 경비의 식사 이탈·복귀. 각 그림 방향과 개별 시야 조회를 실제 화면에서 대조한다.

## 3. 유지하는 편이 맞는 구조와 제외한 오탐

| 구조/후보 | 판단 근거 |
|---|---|
| `GridWorld`의 큰 참조 범위 | 실제 역할은 모듈 조립, 틱 순서, 도메인 간 어댑터 연결이다. 서로 다른 모듈의 동시 소유를 모두 중복 권위로 세지 않았다. A04의 반환 경계는 별도로 고친다. |
| `WorldCheckpoint`의 많은 복원 인자 | 복원 순서와 교차 명부 검증이 필요한 조정자다. `GridWorld.TryRecreate`가 후보 월드를 만들고 성공 시에만 돌려준다. 일부 내부 Restore의 순차 변경만으로 활성 월드가 손상된다고 결론 내리지 않았다. |
| Grid + 방 + Navigation + 환경의 같은 asmdef | 기하·방 변경과 환경 재분배에 함께 맞춰야 할 규칙이 있다. `Grid`의 배치·경계 쓰기는 internal이고, 외부에는 조회와 조정 명령이 제공된다. 폴더가 다르다는 이유로 asmdef를 추가하지 않는다. |
| 온도·가스 내부 자료구조 | 방 온도는 방 부피와 열량, GasField는 종류별 농도·확산 버퍼를 소유한다. `GasField.Species.Active`의 public List는 private 중첩 타입 안이므로 외부 컬렉션 누출이 아니다. |
| `GridFacilityView`의 대형 표시 코드 | 공유 메시·배치 버퍼·표시 수명을 함께 관리할 근거가 있다. 클래스 줄 수만으로 렌더러나 모노비헤이비어를 더 나누지 않는다. 풀링/캐시 추가도 측정 근거 없이 권하지 않는다. |
| 운반·제작·재고의 별도 모듈 | HaulBooking은 예약 연결 절차, ProductionOrder는 진행 수량, StockInventory는 실물·출고/입고를 소유한다. 동일 상태를 중복 저장하는 것으로 확인하지 않았다. |
| 조리와 가공의 별도 실행 문맥 | 공통 배치·재료 교환은 공유하고, 손님 주문·좌석 및 전력·시설 가동은 각 문맥이 맡을 이유가 있다. 단순히 클래스가 두 개라는 이유로 합치지 않는다. |
| `Release()` 반환값을 검사하지 않는 검색 결과 | 자원 Dispose, void 해제 명령, 중복 해제가 정의된 예약을 포함한다. 검색된 59줄을 59개 결함으로 세지 않았다. |
| Editor friend 2개 | Facilities/Workforce가 World.Editor를 허용한다. 공개 계약 테스트 어셈블리는 friend가 아니다. 런타임 모듈에 internal을 연 것과 구분한다. |
| 원정과 평지 교전의 욕구 이중 갱신 의심 | ExpeditionRoster가 평지에 배치된 인물을 원정 욕구 갱신에서 제외한다. 실제 연결을 확인해 제외했다. |
| 기록·소문·전투의 통합 이벤트 버스 추가 | 이번에 확인한 문제를 전역 버스로 해결할 근거가 없다. 소유자의 명령·결과 전달과 필요한 완료 알림을 유지한다. |

## 4. 전체 모듈별 조사 범위

다음 표의 파일 수는 실제 asmdef/asmref 소속 기준이다. ‘경로’는 본문으로 추적한 대표 생산·소비·실패/복원 경계다. 모든 파일의 모든 줄을 수동 정독했다거나, 모든 행동 조합을 통과시켰다는 표가 아니다. 각 영역의 상세 근거와 파일 목록은 [인물·건강](../../Artifacts/Design/ArchitectureAudit-20261125/people.md), [경제·건설](../../Artifacts/Design/ArchitectureAudit-20261125/economy.md), [캠페인](../../Artifacts/Design/ArchitectureAudit-20261125/campaign.md)에 있다.

| 어셈블리 (`DungeonStory.World.*`) | C# 파일 | 조사한 경계 |
|---|---:|---|
| Actors | 28 | 신체·원격/현지 인물·역할 이관·회복/복원. A01 연결 |
| Admissions | 7 | 출발·영입·포획·귀향·실패 정리. A01 |
| Battlefields | 6 | 전장 시작·이동·철수·완료·복원. A04 |
| Campaign.Authoring | 41 | 지도·여행·조우·보급·방문 SO 컴파일과 관계 검증 |
| CharacterOrders | 1 | 명령·조회·실행 포트 분리, 인계·재시도·저장 |
| Combat | 3 | 불변 무기 정의·거리/피격 계산·실제 실행 연결 |
| Composition | 18 | 조립·틱 순서·타 모듈 어댑터·후보 월드 복원. A01/A04 연결 |
| Construction | 5 | 현장 자재·입고 예약·취소·완공·바닥 수량 |
| Construction.Authoring | 5 | 건설 조건·단계·자재·채취원 SO 참조 |
| ContentDefinitions | 13 | 공통 안정 ID·태그·품목·외형의 불변 정의 |
| Custody | 3 | 수용·전향·호송·면담·귀향 예약·복원 |
| Defense | 10 | 습격 계획·순차 입장·목표·포탑·전리품·포획·복원 |
| Defense.Authoring | 17 | 범위·발동·대상·피해·침공 목표 SO 조합 |
| Editor | 79 | 테스트/QA 목록, asmdef·friend 권한과 관련 검증 진입점. QA 모든 분기 본문은 제외 |
| Encounters | 5 | 접촉·점유·선택·작업 인계·결과·완료 복원 |
| Equipment | 5 | 실물 착용·예약·피격 보호·탄창·장전·저장. A01/A04 |
| Equipment.Authoring | 12 | 부착점·레이어·무기/탄약 타입 참조·컴파일 |
| Expeditions | 9 | 준비·보급·행군·요새·철수·포로·저장. A02/A04 |
| Facilities | 42 | 시설 SO/카탈로그·설치·생산·입고·좌석·상점 포트. A03 |
| FacilityNetworks | 3 | 포트 적합·점유·연결/해제·전력 분배 |
| Grid | 30 | 셀/배치·경계 일괄 변경·방/열/가스·조회·경로·체크포인트 |
| Hauling | 5 | 예약 묶음·추가 화물·수거 실패·납품·취소·복원 |
| Intelligence | 3 | 관측·수신·지도 지식·만료·저장 |
| Intelligence.Work | 2 | 탐문 요청·비용·선점·도착·진행·취소·복원 |
| Inventory | 12 | 수량/무게·출고/입고·교환·실물 ID·가방 이송. A01/A03/A04 |
| JourneyCare | 3 | 휴대품·캠프·식사·야전 치료·중단·저장. A04 |
| MedicalCare | 8 | 치료/구조·간병·보호자 일감·급식/수면·이탈/복원 |
| Medicine | 11 | 시술 정의·준비·성공 효과·재료 소비·중단 |
| PatronJourneys | 3 | 출발 시계·대기·입장·접대·귀향·중복 소유 검사. A04 |
| Persistence | 2 | 교차 명부·실물/예약 복원 순서·호환·실패 원자성 |
| Presentation | 67 | 공개 API 사용·선택/명령·월드 교체·렌더/캐시 수명. A06; QA는 연결 범위 |
| Production | 3 | 배치 시작·완료·취소·목표 축소·다품목 큐·복원 |
| Relationships | 3 | 관계·가구·부모 원장·공동 수면 소비자·저장 |
| Research | 4 | 큐·선점·전력·진척·완료/해금·로그 복원 |
| Research.Authoring | 2 | 선행 연구·시설/레시피 해금 SO 관계 |
| Residents | 92 | 욕구/활동 선택·업무·자가관리·관계/가족·기록·복원 |
| SaveFiles | 2 | 캡처·후보 복원 연결, 압축·제한·임시 파일 교체 |
| Shops | 13 | 주문·주방/계산원 선점·목표 축소·철거/대피·고객·저장 |
| Tactics | 2 | 이동·공격/후퇴·사격 위치 유지·실제 전장 어댑터. A05 |
| Trade | 7 | 거래 합의·출하·실제 납품 정산·취소·저장·현지 교역 |
| Travel | 9 | 구성원·논리 셀·점유·포획·휴식·전이·완료/복원 |
| Workforce | 19 | 건설/보충/바닥/출하 혼합 운반·무게·전환·실물·모든 RestoreJob 단계 |
| WorldMap | 4 | 육각 생성·목표 배치·길 연결·조회·복원 검증 |

## 5. 수정 순서와 검증 범위

1. A01·A02를 먼저 수정한다. 기존 저장 계약과 신체/실물 권위를 유지하면서 오류가 나는 생명주기·이동 명령 경계를 고친다. 각 실패 조건의 공개 계약 테스트와 Unity 대표 경로가 필요하다.
2. A03은 산출물과 원료의 타입 제약을 분리하고 실제 SO→등록→주문→실물 생성까지 확인한다. 기존 counted 제작의 취소·복원을 함께 검사한다.
3. A04는 6개 반환 포트를 한 묶음으로 정리한다. 상태 소유자를 복제하지 않고 실제 객체가 제공하는 권한을 닫는다. 각 asmdef의 지침과 공개 계약 테스트를 함께 고친다.
4. A05는 공통 전투 위치 조건을 수정한다. 특정 무기나 전장에 맞춘 분기를 추가하지 않는다.
5. A06은 인물/습격 화면을 실제로 확장하기 전에 분리한다. UI 분리만을 위해 새 도메인 계약이나 asmdef를 늘리지 않는다.
6. A07은 기존 경비별 조회를 사용하는 국소 수정으로 처리한다. 실제 시야와 그림의 방향을 함께 확인한다.

게임 실행 비용이 달라지는 수정 묶음은 기존 대표 부하의 QHD 3·4배속으로 검증한다. 이번 정적 조사에서는 FPS 저하의 원인이나 최적화 효과를 새로 판정하지 않았다. 소스 구조 문제를 성능 수치로 대체하지 않는다.

## 6. 남은 검증과 이 문서의 한계

- **미실행:** Unity 컴파일·회귀, 실제 UI 조작, 저장 파일 재로드, 장기 운영과 성능 측정. 따라서 실행 PASS를 추가하지 않았다.
- 전체 콘텐츠 에셋의 가능한 조합, 모든 취소 시점, 모든 실패 삽입 조합은 전수 재생하지 않았다. A03·A05는 관련 실제 콘텐츠를 대조했고 다른 에셋 전체의 연결 성공을 선언하지 않는다.
- 이번 코드 경계 조사에서 확인한 항목은 위 목록에 합쳤다. 이후 다른 실행 조건에서 추가 문제가 나올 수 있다. ‘앞으로 결함이 더 나오지 않는다’는 결론은 내리지 않는다.
- 코드 수정은 별도 작업이다. 이 보고서가 존재한다는 이유로 A01~A07을 해결 완료로 취급하면 안 된다.

![설계 조사 요약](../../Artifacts/Design/ArchitectureAudit-20261125/audit-summary.png)
