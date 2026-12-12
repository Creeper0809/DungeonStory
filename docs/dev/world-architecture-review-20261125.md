# 새 World 아키텍처 리뷰 — 확인된 지적과 개선 후보

작성: 2026-11-25 · **2026-11-26 재검증 반영**

이 문서는 기존 리뷰의 지적을 코드와 호출 경로에 대조한 뒤, 수정 근거가 있는 항목만 남긴 목록이다. 기능·저장 결함, 실행 권한의 노출, 측정이 필요한 비용 후보를 구분한다. **확인된 기능·실행 권한 결함은 수정하고 Unity에서 검증했다. 비용 수정 배치와 전후 성능, 추가 계측이 필요한 범위는 [수정·검증 결과](world-architecture-review-fixes-20261126.md)에서 확인한다.**

![채택한 리뷰의 범위와 우선순위](../../Artifacts/Design/ArchitectureReview-20261126/adopted-review-summary.png)

## 확인 범위

- 대상은 새 월드 `Assets/Scripts/World`와 관련 공개 계약 테스트다. 이전 `old` 구현은 제외했다.
- 기존 번호 항목 41묶음(S 10, P 12, G 10, B 9)과 본문·어셈블리 표의 주장을 검토했다. 아래에는 채택한 부분만 남겼으며, 원문과 대조할 수 있도록 기존 ID를 유지한다. 한 원인이 여러 항목에 걸치므로 ID 수를 독립 결함 수로 세지 않는다.
- 수정 전 재검증 시점의 소속·참조 집계는 43 asmdef, 4 asmref, C# 639파일이다. 당시 World 어셈블리 참조 순환은 0건이다. 공개 계약 테스트는 142파일·525개 테스트 특성이며, 실행한 테스트 수나 수정 후 집계가 아니다.
- 이번 재검증은 지적된 코드와 직접 호출 경로, 모듈 지침, 기존 측정 JSON을 확인한 작업이다. 모든 파일의 모든 동작을 새로 실행해 검증한 결과는 아니다.
- **이 문서의 최초 재검증은 소스에서 발생 조건과 실패 경로를 확인한 결과다.** 이후 수정·Unity 실행과 전후 측정은 [수정 검증 기록](world-architecture-review-fixes-20261126.md)에 별도로 기록한다. 아래 비용 후보는 연산·할당의 존재를 확인한 목록이며, 각 후보의 개별 CPU 기여도나 개선 효과까지 확정한 목록은 아니다.
- 항목별 채택·제외 근거는 [재검증 기록](world-architecture-review-validation-20261126.md)에 보존한다.

## 1. 기능·수명·저장 경계에서 수정할 항목

우선순위는 정상 플레이의 진행·저장·전투 실패를 먼저 두고, 잘못된 입력의 거절과 드문 수명 전환을 뒤에 둔다.

| 기존 ID | 확인된 조건과 문제 | 수정할 책임과 확인할 동작 |
|---|---|---|
| **S01 · 우선** | 캠프는 운반 주체만 소유하지만 동행·포로 일행도 `Resting`으로 조회된다. 복원이 이들에게 독립 캠프를 요구하므로, 동행 일행과 야영 중 만든 정상 저장을 거절할 수 있다. [JourneyCareCheckpoint](../../Assets/Scripts/World/JourneyCare/JourneyCareCheckpoint.cs#L71) | JourneyCare에서 캠프 소유자와 동행 상태를 같은 규칙으로 해석한다. 포로 동행 야영 저장·복원과 단독 야영을 확인한다. |
| **S02 · 우선** | 작업 중 침입자가 전투 이동·끌어당김으로 작업 칸을 벗어날 때 먼저 `EndWork`하지 않는다. 옛 작업 칸 예약과 Working 상태가 남아 복원 조건과 충돌한다. [DefenseCombat](../../Assets/Scripts/World/Defense/DefenseCombat.cs#L26) · [임무 정리](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs) | Defense의 임무 전환에서 옛 위치의 작업을 정리한 뒤 이동한다. 작업→전투 이동·끌어당김·복원에서 작업 칸이 해제되는지 확인한다. |
| **S03 · 우선** | 최초 전투 목표를 정할 때 기존 `CombatGoal`이 없으면 정리 함수가 조기 반환한다. 임무의 Path·Step·BlockedGrid가 남아 전투 이동에 사용될 수 있다. [목표 전환](../../Assets/Scripts/World/Defense/DefenseCombat.cs#L36) · [경로 소비](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L291) | 이동 목적이 바뀌는 경계에서 이전 경로 상태를 정리한다. 기존 임무 경로와 전투 목표가 다른 경우를 검사한다. |
| **S04 · 우선** | A가 사용한 무기를 B가 소지한 뒤, B가 한 번도 사용하지 않고 퇴장하면 사용 기록은 A를 가리킬 수 있다. B의 실물은 제거되지만 사용 기록이 남아 복원에서 사라진 무기를 참조한다. [WeaponArsenal](../../Assets/Scripts/World/Equipment/WeaponArsenal.cs#L109) | Equipment가 마지막 사용자와 실제 무기 수명을 구분해 정리한다. 소유자 변경→새 소유자 퇴장→저장·복원을 확인한다. |
| **S05 · 우선** | 주민 Unenroll 후 지시·징집 기록이 남을 수 있다. 원정 출발은 징집·진행 업무를 일부 차단하지만 대기 지시를 빠뜨린다. 남은 지시가 복원 시 존재하지 않는 주민을 참조한다. [주민 이탈](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L304) · [지시 복원](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs#L279) | 주민 이탈과 지시 수명을 연결한다. 대기·수행 중 지시를 가진 주민의 이탈·원정·복원에서 취소 또는 거절 정책을 일관되게 적용한다. |
| **S06 · API 거절 경계** | 구출·정착 후 `CaptureSite`가 남고 셀 점유 목록에서는 빠진 부대가 전이 허용 검사를 통과할 수 있다. 나머지 전이 조건까지 충족하면 없는 셀 점유 접근이나 잘못된 재등록으로 이어질 수 있다. 현재 UI에서 이 조합을 실행하는 경로는 미확인이다. [TravelParties.Transfer](../../Assets/Scripts/World/Travel/TravelParties.Transfer.cs#L12) | Travel의 허용 판정과 실행 명령이 이동 가능한 상태를 함께 검사한다. 거절 시 위치·점유·포로 관계가 바뀌지 않는지 공개 API로 확인한다. |
| **S07 · 상태 보존** | 개인 상태 보존 판정에서 combat·closedWounds가 빠져 있고, 신체 없는 저장의 검증에서도 combat을 빠뜨린다. [ResidentBody](../../Assets/Scripts/World/Actors/ResidentBody.cs#L63) · [ActorPopulation](../../Assets/Scripts/World/Actors/ActorPopulation.cs#L415) | Actors가 유지해야 할 상태와 저장 검증을 맞춘다. 해당 상태만 남은 인물의 보존과 모순된 입력의 거절을 확인한다. |
| **S08 · 우선** | 무장 경비 처리의 `continue`가 비무장 Assault 대원의 반격을 건너뛴다. 뒤의 대원 공격 루프도 무장 대원만 처리한다. [FortGarrison](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L306) | 경비의 무장 여부와 공격 대원의 반격 가능 판정을 분리한다. 비무장 대원 대 무장 경비, 양쪽 무장 조건을 같은 전투 규칙으로 확인한다. |
| **S09 · 신생아 롤백** | 신생아 등록 실패 시 worker는 제거하지만 미리 등록한 실물 가방과 ContentsChanged 구독은 정리하지 않는다. 공동부모 identity는 있으나 아군 주민 등록 조건을 만족하지 못하는 경우가 관련된다. [등록·롤백](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L1312) · [출산 콜백](../../Assets/Scripts/World/Actors/BodyPregnancy.cs#L118) | 생성한 자원의 소유자가 실패 시 가방·구독까지 회수한다. 성공 출산과 등록 거절 후 재시도에서 고아 상태가 남지 않는지 확인한다. |
| **S09 · 복원 입력** | 수감 배경 생성자는 빈 문자열을 null로 정규화하지만 검증은 원래 문자열의 null 여부를 본다. objective가 빈 문자열이고 target만 있는 불완전 관계를 허용할 수 있다. [JourneyPopulation.Captivity](../../Assets/Scripts/World/Admissions/JourneyPopulation.Captivity.cs#L63) | 정규화한 값으로 관계를 검증하고 어느 항목이 잘못됐는지 반환한다. 정상 포획 저장과 불완전 배경 입력을 구분한다. |
| **S10 · 표시 수명** | GridFacilityView 컴포넌트만 disable하면 ShowDrawings가 캐릭터 배치 4개를 숨기지 않는다. 부모 GameObject 전체를 끄는 경우에는 자식도 함께 숨겨진다. [OnDisable](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L1283) | View가 소유한 모든 배치의 표시 수명을 정리한다. 컴포넌트 disable→enable과 전체 오브젝트 비활성화를 각각 확인한다. |
| **S10 · UI 재연결** | Unbind는 답사 버튼의 클릭 구독을 해제하지만 생성한 버튼을 제거하지 않아 재바인드 시 버튼이 추가된다. [GridCampaignPanel](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs#L1096) | UI가 생성한 요소의 제거·재사용 수명을 맞춘다. 같은 패널 재연결 후 버튼 수와 실행 횟수를 확인한다. |
| **S10 · 참조 정리** | 의료·편입 패널의 드롭다운 formatter가 Unbind 후에도 패널·월드 참조를 잡는다. 재설정은 대입이므로 콜백이 계속 누적되는 구조는 아니다. [GridMedicalPanel](../../Assets/Scripts/World/Presentation/GridMedicalPanel.cs#L33) · [GridMembershipPanel](../../Assets/Scripts/World/Presentation/GridMembershipPanel.cs#L33) | 해제 시 소유 formatter 참조를 정리한다. 월드 교체 후 이전 월드를 참조하지 않는지 확인한다. |

추가로 유지할 검증 공백은 두 곳이다.

| 항목 | 근거와 수정 범위 |
|---|---|
| **자동 제작 복원 필드 대조** | `usesProductionOrders=false`에서 plans·automaticRecipe·기본 계획 조합을 충분히 대조하지 않는다. 모순된 입력을 거절할 근거가 있으며, 정상 Capture 파일 전체가 깨진다는 의미는 아니다. 시설의 복원 검증에서 해당 관계를 확인한다. [FacilityCheckpoint](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L147) |
| **지시 상태 변경 revision** | 이미 준비 불가인 징집 주민에게 새 지시를 넣으면 다음 Advance에서 지시만 Pending→Suspended로 바뀌고 revision은 그대로일 수 있다. revision 기반 조회가 상태 변화를 놓치지 않도록 CharacterOrders가 변경을 알린다. [DirectedOrders](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs#L234) |

## 2. 실제로 전달되는 실행 권한을 좁힐 항목

공개 도메인 명령은 소유자가 규칙을 검증하는 정상 호출 경계다. 아래에서는 플레이 명령·조회에 필요하지 않은 실행·설정·복원 권한이 함께 전달되는 부분만 다룬다.

| 기존 ID | 확인한 공개 경로 | 수정 방향 |
|---|---|---|
| **B01** | GridWorld가 InformationOffice·KnowledgeArchive의 실제 객체를 공개해 Configure·Advance·Restore 등의 권한도 전달한다. [GridWorld](../../Assets/Scripts/World/Composition/GridWorld.cs#L194) | 정보 요청·조회 계약과 조립·틱·복원 실행 핸들을 분리한다. 실제 UI가 사용하는 요청·조회는 유지한다. |
| **B02** | `GridWorld.Bodies`가 ResidentBodySystem을 공개하므로 전투 피해·상태·마나·가스 적용까지 접근할 수 있다. Actors 지침의 조회 경계와 맞지 않는다. [Actors 지침](../../Assets/Scripts/World/Actors/AGENTS.md) · [피해 API](../../Assets/Scripts/World/Actors/BodyCombat.cs#L75) | 공개 조회와 전투·의료 실행 권한을 역할에 맞게 전달한다. 필요한 의료·시술 명령까지 일괄 private으로 바꾸지 않는다. |
| **B06 · 정보 결제** | `TryPayForInformation`은 정보 획득 절차와 분리된 결제 실행 권한이다. 실제 절차 소유자는 InformationSources다. [소비자](../../Assets/Scripts/World/Composition/InformationSources.cs#L172) | 정산 포트를 절차 소유자에게 주입하고, 일반 UI에는 정보 구매 요청을 제공한다. 결제 실패·정보 반영 순서를 유지한다. |
| **B06 · 전투 변위** | 원정의 `TryPull`은 실제 전투 효과에서 호출하는 실행 권한이다. [배선](../../Assets/Scripts/World/Composition/GridWorld.cs#L419) | 전투 실행 포트로 좁힌다. 틱 안에서는 acceptsCommands가 false이므로 일반 UI 명령 가드를 붙이는 방식은 정상 전투 효과를 막는다. |

새 인터페이스나 asmdef는 위 권한을 실제로 차단할 만큼만 추가한다. 현재 실행 핸들·생성자 주입으로 충분하면 재사용한다. 게임 명령, 저작 도구, 기존 테스트의 정당한 접근을 보존한 채 바뀐 경계를 공개 계약 테스트로 확인한다.

## 3. 반복 계산을 줄일 후보

**아래는 정적 비용이 확인된 후보이며, 개별 실측 병목 순위가 아니다.** 기존 facilityView 등의 큰 계측 구간만으로 특정 하위 연산의 기여도를 확정하지 않는다. 영향 구간을 계측하고 관련 수정을 한 배치로 비교한다.

| 기존 ID | 확인한 반복 비용 | 안전한 개선 범위 |
|---|---|---|
| **P01 · 표시** | 전원 표시 순회·정점 전송, 인원/순서 변화 시 topology 갱신, 전역 장비 revision과 시설 인디케이터 갱신 범위가 넓다. 화면 숨김·revision 가드는 이미 있다. [CharacterSpriteBatch](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L111) · [End](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L202) | 개별 컬링·변경 범위 축소를 검토한다. 인원 수 감소도 topologyDirty를 만들므로 안정 슬롯만으로 해결되지 않는다. 투명 그리기 순서, 가시성 밖 캐시 수명, 추가 메모리를 함께 확인한다. |
| **P02 · 제작 공급** | 매 Step의 OperationRevision 증가가 공급 캐시를 무효화하고 반환 예정량은 조회마다 순회한다. 실물 전체 스캔은 실물 또는 실물 입고가 있는 컨테이너에서 발생한다. [공급 캐시](../../Assets/Scripts/World/Industry/FacilityProductionPlans.cs#L29) · [실물 조회 조건](../../Assets/Scripts/World/Inventory/InventoryProductStock.cs#L19) | 공급량에 필요한 변경을 구분한다. 다른 소비자가 쓰는 OperationRevision을 일괄 중단하지 않는다. 실물 인덱스는 대상 컨테이너 수와 조회 빈도에 맞춰 결정한다. |
| **P03 · 벨트 입고** | 내부 이동 알림이 incoming 집계를 dirty로 만들고, 이후 Incoming 조회가 있으면 벨트 전체를 다시 센다. 모든 배출기에서 항상 재스캔하는 것은 아니다. [MaterialTransport](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L210) | 같은 이동의 알림·증분 집계를 묶는다. 목적지 변경, 외부 입출고, countDemand와 예약된 입고량은 그대로 반영한다. |
| **P04 · 장비 경로** | 시설 컨테이너 ID를 찾는 중첩 순회·문자열 생성, 캐시 확인 전 반환 계획 탐색, 넓은 revision 의존이 있다. [시설 조회](../../Assets/Scripts/World/Industry/FacilityIndividualItems.cs#L14) · [창고 후보](../../Assets/Scripts/World/Composition/EquipmentSupplyRoutes.cs#L28) | ID 직접 조회와 유효한 거리 하한을 사용한다. 환경 위험이 통행 비용·허용에 영향을 주므로 환경 revision을 일괄 제거하지 않고 실제 경로 정책의 의존성으로 좁힌다. |
| **P05 · 전술 위치** | 거리 검사 전에 sight 인자가 평가되며, 선호 위치 실패 후 재검색한다. 탐색은 성공하면 멈춘다. [TacticalActions](../../Assets/Scripts/World/Tactics/TacticalActions.cs#L31) | 거리 밖 LOS를 생략한다. 탐색 통합 시 선호 거리 우선과 경로 비용 선택을 보존한다. |
| **P06 · 방어 대상** | CombatIndex 선형 검색, 포탑×침입자 검색, 범위 공격 중첩 순회와 원점 방 조회가 있다. 중첩 순회에는 첫 적중 break가 있다. [개인 전투](../../Assets/Scripts/World/Defense/DefenseCombat.cs#L14) · [범위 공격](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L477) | ID 조회와 반복 방 조회부터 줄인다. 공간 인덱스는 실제 표적 수·질의 빈도로 판단하고 대상 선정·중복 피격 방지를 유지한다. |
| **P07 · 작업 배정** | 넓은 revision과 여러 상호작용 위치 조합의 경로 탐색이 있다. 주민 상위 판단 예산·경로 캐시도 작동한다. [배정](../../Assets/Scripts/World/Construction/ResidentWorkAccess.cs#L159) · [경로](../../Assets/Scripts/World/Construction/WorkerNavigation.cs#L152) | 의미 없는 무효화와 같은 후보의 재탐색을 줄인다. 예약·해제 알림은 유지하며, 예산 소진을 도달 불가로 저장하지 않는다. |
| **P08 · 목격·서비스** | 목격은 사건당 O(N)이고 거리를 통과한 후보에 LOS를 수행한다. 서비스 첫 후보 실패 후 탐색, 침대별 경로 비교도 있다. [목격](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L114) · [시설 선택](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L829) | 실제 사건 빈도와 경로 호출을 측정한다. 공간 후보·거리 하한으로 줄이되 긴급 욕구, 도달 가능한 대체 시설과 선택 규칙을 보존한다. |
| **P09 · 조리 일감** | AdvancePrepBatch와 RefreshWorkOffers에서 같은 뷔페 후보를 다시 평가할 수 있다. 활성 배치와 정상 작업대 주소에는 빠른 경로가 있다. [RestaurantService](../../Assets/Scripts/World/Shops/RestaurantService.cs#L518) | 상태가 같은 구간의 결과만 재사용한다. 퇴장 중 고객 휴식 등 행동 정책을 비용 절감 명목으로 바꾸지 않는다. |
| **P10 · 기타 후보 검색** | 구조 일감×구조자 경로 비교, 평지전 상대 탐색, 작업대 후보 안의 담당자 검색, 시설·품목·관계 목록 반복 순회가 있다. [구조](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs#L192) · [평지전](../../Assets/Scripts/World/Battlefields/BattlefieldSession.cs#L39) · [작업대](../../Assets/Scripts/World/Industry/ProductionStationWork.cs#L28) | 호출 주기와 목록 크기를 먼저 구분한다. 같은 입력의 중복 계산부터 줄이고, 작은 목록까지 역인덱스를 늘리지 않는다. |
| **P11 · 열린 UI** | 열린 패널의 반복 문자열 생성과 선택 경로 재계산이 있다. [거래 표시](../../Assets/Scripts/World/Presentation/GridEncounterPanel.cs#L110) · [월드맵](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs#L434) | 의미 있는 값·revision 변화에 맞춰 갱신하고 이미 계산한 경로를 재사용한다. 실제 위치 변화·문자열 생성·레이아웃 시간을 구분해 측정한다. |
| **P12 · 작업 틱·경로 캐시** | 여러 도메인 작업과 표시가 같은 작업 프레임에 모이며, 경로 캐시는 한도 초과 시 전량 Clear한다. [틱 순서](../../Assets/Scripts/World/Composition/GridWorld.cs#L692) · [경로 캐시](../../Assets/Scripts/World/Navigation/NavigationService.cs#L214) | 실제 프레임 집중 구간과 축출 뒤 미스를 계측한다. 권위 처리 순서를 유지하고, 부분 축출의 유지 비용까지 비교한 뒤 선택한다. |

## 4. 할당을 줄일 후보

할당 횟수·바이트·발생 조건을 먼저 확인한다. 외부에 반환한 불변 결과의 수명을 지키며, 내부 임시 자료와 반복 생성부터 줄인다. P 항목과 같은 원인이 중복될 수 있다.

| 기존 ID | 확인한 할당 | 개선할 때 지킬 경계 |
|---|---|---|
| **G01 · 건설 표시** | snapshot마다 remainingNeed 배열을 만들지만 DrawConstruction은 그 값을 쓰지 않는다. [ConstructionSnapshots](../../Assets/Scripts/World/Construction/ConstructionSnapshots.cs#L27) · [표시 소비자](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L629) | 표시용 값만 조회하거나 revision별 불변 snapshot을 재사용한다. 외부 snapshot에 소유자 내부의 가변 배열을 돌려주지 않는다. |
| **G02 · 경로 결과** | 성공 경로·단계 목록·도달 비용 지도 생성이 있다. 탐색 횟수를 그대로 성공 결과 할당 수로 세면 안 된다. [NavigationService](../../Assets/Scripts/World/Navigation/NavigationService.cs#L214) | 비공개 탐색 버퍼부터 재사용한다. 캐시·호출자가 보관하는 PathResult에는 반환 수명 없이 풀링을 적용하지 않는다. |
| **G03 · 장비 후보** | 적합 평가의 List·ToArray·읽기 전용 포장, 캐시 미스 시 계획 목록·문자열 생성이 있다. [EquipmentRuntime](../../Assets/Scripts/World/Equipment/EquipmentRuntime.cs#L147) | 가능 여부만 필요한 조회와 상세 결과 생성을 구분하고 내부 임시 버퍼를 재사용한다. 공개 binding은 불변으로 유지한다. |
| **G04 · 열거·정렬** | 인터페이스 열거의 IEnumerator·박싱, 구조 환자 정렬의 Comparison delegate 생성이 있다. 후자는 현재 C# 9 설정과 DLL에서도 확인했다. 환자가 둘 이상인 정렬 분기에 해당한다. [ResidentRescue](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs#L100) | 인덱스 조회·읽기 전용 struct 열거와 비교 delegate 캐시를 검토한다. 원본 HashSet·Dictionary를 public으로 반환하지 않는다. |
| **G05 · 콜백** | 행동 선택·교전·간병 분기의 캡처 lambda·인스턴스 delegate와 SharedPolicy 배열 복제가 있다. [주민 배정](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L742) · [호송 정책](../../Assets/Scripts/World/Custody/CaptiveEscort.cs#L77) | 빈도 높은 분기부터 줄인다. 공용 context 필드로 바꿀 때 중첩 호출이 이전 호출의 입력을 덮지 않도록 한다. |
| **G06 · 방문·문 변경** | 방문·포로 일행 진행의 임시 List, 단일 경계 변경의 배열·사전·목록 생성이 있다. [방문](../../Assets/Scripts/World/PatronJourneys/PatronTravel.cs#L91) · [문](../../Assets/Scripts/World/Spatial/Grid.cs#L220) | 소유한 임시 버퍼를 재사용한다. 단일 문 최적화에서도 일괄 변경의 검증·방 갱신·이벤트 규칙을 공유한다. |
| **G07 · 값 타입 콜백** | Enum.IsDefined의 object 인자와 유체 예약 struct의 메서드 그룹에서 박싱·delegate 비용이 발생한다. [무기 값](../../Assets/Scripts/World/Combat/WeaponContracts.cs#L67) · [StockExchange](../../Assets/Scripts/World/Inventory/StockExchange.cs#L64) | enum 유효성 검사와 내부 콜백을 좁게 개선한다. 소비·해제 실패 시 물품·예약의 원자성을 유지한다. |
| **G08 · 외형** | 캐시 미스의 외형 Compile에서 목록·배열을 만든다. Material 배열은 기존 길이와 runCount가 다를 때 생성한다. [CharacterSpriteBatch](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L144) · [재질 배열](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L231) | 캐시 수명과 실제 생성 빈도를 확인한 뒤 임시 자료를 재사용한다. 메시가 보관하는 결과를 중간에 덮어쓰지 않는다. |
| **G09 · UI·조회** | 열린 패널의 문자열·목록과 정보·여행 조회 snapshot 생성이 있다. [GridEquipmentPanel](../../Assets/Scripts/World/Presentation/GridEquipmentPanel.cs#L151) · [InformationOffice](../../Assets/Scripts/World/IntelligenceWork/InformationOffice.cs#L20) | 자주 읽는 경계만 revision·Collect 방식으로 개선한다. Collect에는 Clear/Append 계약을 정하고 스냅샷의 외부 수정 차단을 유지한다. |
| **G10 · 사건** | 실패 설명, 놀이 후보, 식사·결제 완료 등 사건성 할당이 있다. [ResidentPlayExecutor](../../Assets/Scripts/World/Residents/ResidentPlayExecutor.cs#L104) | 도달 판정 후 생성·반복 문구 재사용부터 검토한다. 저빈도 사건까지 일괄 풀링하지 않는다. |

### GC 계측 기준

현재 측정 Player는 Unity 6000.3.28f1 Mono다. Boehm 기반 incremental GC를 고려해 할당 바이트·힙 크기·GC 실행 시간을 구분해 확인한다. 캡처의 `CollectionCount(0)` 증가가 0이어도 GC 처리 시간이 0이라고 결론 내릴 수 없다. [Unity 6.3 GC 설명](https://docs.unity.com/en-us/engine/6000.3/manual/analysis/performance-memory/managed-memory/incremental-garbage-collection)

이번 후보들의 할당량·GC 기여도는 새로 측정하지 않았다. 장시간 누적 검사는 메모리 잔존을 조사할 때 선택하며 모든 국소 수정의 필수 절차로 두지 않는다.

## 5. 현재 비교 가능한 성능 기록

QHD 2560×1440, 주민 100명·침입자 200명·착용품 200개·장비 정책 100개 조건이다. 최신 기록에는 자동 제작 계획 8개가 추가되어 있다. 작업 틱 비교 기준은 180게임초다.

| 측정 상태 | 3× 프레임 p99 | 4× 프레임 p99 | 3× 단일 작업 틱 p99 | 4× 단일 작업 틱 p99 |
|---|---:|---:|---:|---:|
| 자동 제작 추가 전 | 1.4550ms | 1.6948ms | 1.3429ms | 0.9940ms |
| 자동 제작 8개 추가 후, 최적화 전 | 2.5654ms | 2.9489ms | 2.2305ms | 2.0290ms |
| **자동 제작 8개, 현재 최적화 기록** | **1.7143ms** | **2.0657ms** | **1.7209ms** | **1.2015ms** |

- 원본: [추가 전](../../Artifacts/QA/EquipmentProvisioning/perf-optimized/grid-rendered-profile.json) · [현재](../../Artifacts/QA/AutomaticProduction/perf-optimized/grid-rendered-profile.json) · [비교 요약](../../Artifacts/QA/AutomaticProduction/performance-summary.json).
- 현재 기록의 6.94ms 초과 프레임은 3× 5건, 4× 0건이다. 162개 현장 완료와 산업 라인의 생산량이 유지된 조건이다.
- **프레임 p99 1.5ms와 단일 작업 틱 p99 1ms 목표는 현재 기록에서 미달이다.** 4× 한 실행의 6.94ms 초과 0건을 모든 플레이 조건의 144fps 보장으로 확대하지 않는다.
- 제작 계획 0개와 8개의 결과는 부하 차이를 포함한다. 같은 8개 조건의 최적화 전후를 구현 효과 비교로 쓰고, 0개 기록은 기능 추가 비용을 보는 참고선으로 사용한다.

## 6. 수정·검증 순서

1. **정상 동작 실패부터 수정한다.** S01, S02/S03, S04의 무기 수명, S05, S08과 신생아 롤백을 먼저 다룬다. 관련 정상·취소·저장 복원 경계를 공개 API로 확인한다.
2. **허용 상태·입력·표시 수명을 맞춘다.** S06/S07/S09 입력 검증, S10, 자동 제작 복원과 지시 revision을 해당 소유자에서 보강한다.
3. **불필요한 실행 권한만 분리한다.** B01/B02/B06의 실제 호출자를 유지하며 조회·요청과 실행·복원 권한을 구분한다.
4. **측정한 구간의 반복 비용을 한 배치로 줄인다.** 불필요한 snapshot 배열, ID 중첩 검색, LOS 선평가, 공급 캐시 무효화, 반복 UI 갱신부터 검토한다. 같은 기능·부하로 프레임 시간, 작업 틱 시간, 처리량과 예약·복원을 비교한다.
5. **큰 구조 변경은 효과가 확인될 때 선택한다.** 공간 인덱스·경로 캐시 축출·표시 자료 공유는 유지 비용과 수명을 포함해 판단한다. 변경한 경계와 직접 소비자만 다시 설계 검토한다.

이 목록은 확인한 결함과 근거 있는 비용 후보의 수정 계획이다. 실제 수정과 Unity 검증 결과는 후속 작업에서 별도로 기록한다.
