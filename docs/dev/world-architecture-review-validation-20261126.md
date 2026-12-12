# 아키텍처 리뷰 재검증 — 2026-11-26

대상: [2026-11-25 리뷰](world-architecture-review-20261125.md)의 수정 전 내용. 이 기록은 당시 주장에 대한 판정을 보존한다. 원본 리뷰에는 2026-11-26 사용자 요청에 따라 채택한 지적만 반영했다.

**유효한 결함과 개선 후보가 여럿 있지만, 원문의 모든 판정과 수정안이 합당하지는 않다.** 실제 저장 실패 경로, 사용 중인 권한을 제거하라는 제안, 이미 차단된 접근을 누출로 본 지적, 정적 비용을 실측 병목으로 단정한 부분이 섞여 있다.

![코드 대조 결과 요약](../../Artifacts/Design/ArchitectureReview-20261126/review-validation-summary.png)

## 확인 범위와 수준

- 번호가 붙은 **41개 묶음(S 10, P 12, G 10, B 9)**과 본문·어셈블리 표의 추가 주장을 현재 소스, 직접 호출자, 모듈 지침과 대조했다. 서로 겹치는 원인이 있어 독립 결함 41개라는 뜻은 아니다.
- 소속·참조 설정을 다시 집계한 결과 43 asmdef, 4 asmref, C# 639파일, 공개 계약 테스트 142파일·525개 테스트 특성, World 어셈블리 참조 순환 0건이다. 줄 수는 `splitlines()` 기준 85,809줄이다. 원문의 86,448은 각 파일 끝의 빈 줄을 1줄 더 세면 나오는 값으로, 차이 639줄을 코드 변경으로 해석하지 않는다.
- 이번에는 지적된 경계와 호출 경로를 검토했다. 639개 파일의 모든 본문을 다시 정독했다거나, 원 작성자의 정독 여부를 입증했다는 주장은 하지 않는다. 컬렉션 누출·setter 전역 0건 주장도 전체 재증명 범위가 아니다.
- Unity 실행·게임 코드 수정·에셋 수정은 하지 않았다. 아래의 **결함 확인**은 조건과 실패가 소스상 연결된다는 뜻이다. 이번 Unity 재현 PASS와 구분한다.
- 기존 공개 테스트의 존재나 과거 PASS를 이번에 지적된 조합의 통과 증거로 사용하지 않았다. 원본 DLL의 특정 할당 IL과 기존 성능 JSON은 읽기 전용으로 확인했다.

## 먼저 정정할 내용

| 원문 주장 | 재검증 결과 |
|---|---|
| `ItemInstances`가 조회 인터페이스를 구현해서 실제 월드 조회에서 캐스트로 변경 가능 | **현재 공개 경로에서는 틀림.** `GridWorld.IndividualItems`는 private `QueryPort`를 반환한다. [월드 반환](../../Assets/Scripts/World/Composition/GridWorld.Equipment.cs#L15), [포트](../../Assets/Scripts/World/Inventory/ItemInstances.QueryPort.cs#L8) |
| `ResearchSimulation`·가구 원장이 public이므로 UI에서 실행/복원을 우회 가능 | **실제 월드의 노출 경로가 없음.** Research는 private 실행 핸들과 공개 Ledger, 관계는 private ledger와 값 조회로 나뉜다. [Research](../../Assets/Scripts/World/Composition/GridWorld.cs#L252), [관계](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L91) |
| Facilities·Workforce의 Editor friend가 불필요한 잔재일 수 있음 | **현재 사용 중이다.** Facilities의 internal `FacilityCoreSO`, `FacilityPrisonSO`, `FacilityTurretSO.LegacySensor`를 Editor 작성기가 쓴다. Workforce의 internal `Workers`, `ConstructionWorker`, `Bag`도 Editor 검증이 쓴다. 바로 제거하면 컴파일이 깨진다. [시설 작성기](../../Assets/Scripts/World/Editor/WorldDefenseAssetSetup.cs#L55), [건설 검증](../../Assets/Scripts/World/Editor/ConstructionVerification.cs#L62), [채집 검증](../../Assets/Scripts/World/Editor/GroundHaulingTests.cs#L23) |
| `Residents.asmdef`만 `autoReferenced: true` | **사실 오류.** Presentation, Residents, Grid, ContentDefinitions 네 곳이다. 자동 참조 설정 자체도 도메인의 역참조를 의미하지 않는다. |
| 다중 수면 태그면 같은 침대가 중복 등록되어 예외 | **현재 시설 구현에서는 성립하지 않음.** 시설에는 단일 `ServiceTag`가 있고 동등 비교로만 반환한다. 호출자는 같은 태그를 HashSet으로 제거한다. [시설 필터](../../Assets/Scripts/World/Industry/FacilitySeating.cs#L133), [수면 목록](../../Assets/Scripts/World/Residents/ResidentHouseholdRest.cs#L106) |
| 영입 시 `EndEvacuationCarry` 누락 | **호출자에서 이미 처리한다.** [WorldAdmissions.AcceptOffer](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs#L114) |
| 투척 무기가 바닥 만석으로 예외 | 바닥 컨테이너 용량이 `int.MaxValue`다. 정상 플레이의 만석 재현 근거가 없다. 실패 시 throw가 있다는 이유만으로 현행 버그로 세지 않는다. [바닥 생성](../../Assets/Scripts/World/Inventory/IndividualLooseItems.cs#L18) |
| 매 `topologyDirty`마다 `Material[]` 생성 | **조건을 빠뜨림.** `submitted.Length != runCount`일 때만 새 배열을 만든다. [CharacterSpriteBatch](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L231) |
| `style.left/top` 대입마다 레이아웃 재계산 | Unity 6.3 setter는 같은 값이면 변경을 생략한다. 값이 실제로 움직일 때의 비용과 새 문자열 생성은 별도 후보다. “diff가 없으므로 매번 스래싱”은 성립하지 않는다. [Unity 6.3 구현](https://github.com/Unity-Technologies/UnityCsReference/blob/6000.3/Modules/UIElements/Core/Style/InlineStyleAccess.cs#L586) |

## S01~S10: 기능·수명·저장

| ID | 판정 | 현재 호출 경로와 필요한 조건 |
|---|---|---|
| S01 | **타당, 우선 수정** | carrier만 캠프를 저장하는데 follower의 `Resting`도 true로 조회된다. 복원은 follower의 독립 캠프를 요구한다. 포로/동반 일행과 야영 중 저장하면 정상 저장도 거절되는 경로다. 캠프 소유자 판정을 맞추면 된다. [복원](../../Assets/Scripts/World/JourneyCare/JourneyCareCheckpoint.cs#L71) |
| S02 | **타당, 우선 수정** | Working 침입자가 전투 이동/끌어당김으로 옛 작업 칸을 벗어날 때 `EndWork`가 먼저 호출되지 않는다. 옛 workFaces와 Working 상태가 남아 복원 조건과 충돌한다. 전투에 진입했다는 사실만으로 항상 실패하는 것은 아니며, 작업 칸을 벗어나는 조건이 필요하다. [이동](../../Assets/Scripts/World/Defense/DefenseCombat.cs#L26), [임무 소유자](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs) |
| S03 | **타당, 우선 수정** | 최초 전투 목표 설정 시 `CombatGoal`이 없어서 Stop이 조기 반환한다. 기존 임무 Path/BlockedGrid가 남는 경우 잘못된 이동·접근 실패가 가능하다. [초기화](../../Assets/Scripts/World/Defense/DefenseCombat.cs#L36), [경로 사용](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L291) |
| S04 | **타당하나 조건 구분** | A가 쓴 무기를 B가 소지하고, B가 아직 사용하지 않은 채 퇴장하면 A 명의 use가 사라진 실물을 참조할 수 있다. 반환 의도도 별도 이동·삭제로 stale이 되면 복원 거절 가능하다. 다만 정상 재착용은 `SelectedForWear`가 정리하고 활성 반환 예약은 작업과 함께 복원되므로 “예약되면 모두 실패”는 과장이다. [무기 정리](../../Assets/Scripts/World/Equipment/WeaponArsenal.cs#L109), [반환 복원](../../Assets/Scripts/World/Equipment/EquipmentOutfitter.cs#L244) |
| S05 | **타당, 우선 수정** | Unenroll 후에도 지시·징집 원장이 남으면 복원이 존재하지 않는 주민을 거절한다. 원정은 징집과 진행 중 업무를 일부 차단하지만 대기 지시를 빠뜨린다. 인물 이탈 명령과 지시 수명을 함께 정리해야 한다. [퇴장](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L304), [복원](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs#L279) |
| S06 | **가드 누락 타당, 플레이 재현은 조건부** | 구출·정착 상태에서 `CaptureSite`가 남고 occupancy에서 빠진 부대가 전이 API를 통과할 수 있다. 전이 조건까지 충족하면 없는 occupancy 접근 또는 재등록이 가능하다. 현재 UI가 그 부대에 명령하는 경로까지 확인된 것은 아니다. [전이](../../Assets/Scripts/World/Travel/TravelParties.Transfer.cs#L12) |
| S07 | **타당, 영향 구분 필요** | away 인물을 조회하는 AttachmentBody에 피해/상태를 적용한 뒤 TrackRecovery하면 활성 회복 목록에 재등록할 수 있다. 정상 전투가 실제로 떠난 방문객을 표적으로 삼는다는 증거는 별도다. 개인 상태 보존 판단에서 combat/closedWounds, 무신체 복원 검사에서 combat이 빠진 것은 확인했다. [전투](../../Assets/Scripts/World/Actors/BodyCombat.cs#L75), [보존 조건](../../Assets/Scripts/World/Actors/ResidentBody.cs#L63), [복원](../../Assets/Scripts/World/Actors/ActorPopulation.cs#L415) |
| S08 | **타당, 우선 수정** | 무장 경비 분기의 continue가 비무장 Assault 대원의 반격을 건너뛴다. 뒤의 별도 대원 공격 루프도 무장 대원만 처리한다. [실제 분기](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L306) |
| S09 | **서로 다른 판정을 한 행에 묶음** | 신생아 등록 실패의 빈 실물 컨테이너·구독 정리 누락은 타당하다. 배경 복원의 빈 문자열 문제는 불일치 저장 입력 검증 공백이다. Incapacitate의 Stop은 다음 Advance에서도 수행하므로 영구 누락으로 단정할 수 없다. 포획 slot 캡처는 현재 동기 정산 중 swap-remove 경로가 확인되지 않았다. Journey 공유 버퍼도 실제 틱 재진입 호출이 없어 **확정 장애에서 제외**한다. [신생아 롤백](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L1312), [배경 복원](../../Assets/Scripts/World/Admissions/JourneyPopulation.Captivity.cs#L63), [포획](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L562) |
| S10 | **일부 타당** | 컴포넌트만 disable할 때 ShowDrawings가 캐릭터 배치 4개를 숨기지 않는 점, 재바인드 시 답사 버튼을 제거하지 않는 점은 실제 수정 근거다. 부모 GameObject 전체 disable은 자식도 숨기므로 조건을 구분한다. 드롭다운 formatter 해제 누락은 참조 정리 대상으로 타당하지만 `=` 대입이므로 재연결마다 콜백이 누적된다는 설명은 부정확하다. [배치 표시](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L1283), [답사 버튼](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs#L1096), [formatter](../../Assets/Scripts/World/Presentation/GridMedicalPanel.cs#L33) |

## P01~P12: 비용 구조와 실측 원인 구분

**원문의 87개 캡처와 전체 프레임 통계는 EquipmentProvisioning 원본과 일치한다.** 다만 그 측정은 자동 생산 추가 전이다. 큰 구간인 `facilityView`가 느리다는 증거로 그 안의 특정 하위 연산이 1위 병목이라고 확정할 수는 없다. 정적 복잡도·할당 확인과 CPU 시간의 귀속을 구분해야 한다.

| ID | 판정 및 수정안 검토 |
|---|---|
| P01 | 전원 표시 순회·정점 전송, 퇴장 시 topology 재구성, 전역 장비 revision, 시설 인디케이터 전체 갱신은 확인했다. 다만 홈 화면 숨김과 revision 가드가 있다. **안정 슬롯만 넣어서는 해결되지 않는다.** 현재 `End`는 인원 수 감소만으로도 topologyDirty를 켠다. 실제 인덱스 갱신 범위·투명 그리기 순서까지 설계해야 한다. 표시 캐시를 유지하며 개별 컬링하는 방향은 타당하나 증가 메모리도 측정한다. [Draw](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L111), [End](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L202) |
| P02 | 매 Step의 OperationRevision 증가가 생산 공급 캐시를 무효화하고, 반환 예정량도 조회마다 순회한다. 실제 반복 비용이다. 단 실물 전체 스캔은 실물/실물 입고가 있는 K개 컨테이너에서만 수행한다. operation revision은 뷰와 다른 소비자도 쓰므로 공급에 필요한 revision을 분리하거나 정확한 변경 알림을 마련해야 한다. 단순 증가 삭제는 부적절하다. [공급 캐시](../../Assets/Scripts/World/Industry/FacilityProductionPlans.cs#L29), [실물 조건](../../Assets/Scripts/World/Inventory/InventoryProductStock.cs#L19) |
| P03 | 벨트 이동이 자체 incoming 집계를 dirty로 만드는 경로는 있다. 후속 출하가 Incoming을 요구할 때 재스캔한다. 모든 배출기에서 항상 O(E×B)는 아니다. 내부 이동 알림을 묶더라도 목적지 변경·외부 출입고·countDemand의 의미를 보존해야 한다. [이송](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L210) |
| P04 | 컨테이너 ID를 찾는 중첩 순회·문자열 생성과 반환 계획의 캐시 전 탐색은 유효한 후보다. **환경 revision을 일괄 제거하면 안 된다.** 위험 환경이 통행 가능 여부와 비용에 영향을 주는 TraversalPolicy도 있다. 정책이 실제로 의존하는 revision으로 좁혀야 한다. [조회](../../Assets/Scripts/World/Industry/FacilityIndividualItems.cs#L14), [경로](../../Assets/Scripts/World/Composition/EquipmentSupplyRoutes.cs#L28), [배선](../../Assets/Scripts/World/Composition/GridWorld.cs#L417) |
| P05 | 거리 검사 전에 LOS 인자가 평가되는 점과 선호 위치 실패 후 재검색은 맞다. 탐색은 성공 시 멈추므로 항상 전체 맵은 아니다. 거리부터 검사하는 국소 수정은 타당하다. 한 번의 탐색으로 바꿀 때 선호 위치 우선·최단 비용 선택은 유지해야 한다. [탐색](../../Assets/Scripts/World/Tactics/TacticalActions.cs#L31) |
| P06 | ID 선형 검색·포탑×침입자·스플래시 중첩 루프가 존재한다. 40,000은 최악 상한이고 첫 적중 break가 있다. ID 인덱스/원점 방 조회 이동은 후보지만 공간 인덱스 도입 효과는 실제 표적 수·질의 횟수로 판단한다. [개인 전투](../../Assets/Scripts/World/Defense/DefenseCombat.cs#L14), [범위 공격](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L477) |
| P07 | 넓은 revision과 다중 스탠드 경로 탐색은 확인했다. 주민 쪽 상위 판단 예산과 경로 캐시가 있으므로 전체를 무제한 폭주로 부를 근거는 부족하다. 예약·해제는 다른 주민에게 새 일감을 알리는 실제 변화다. 그 알림을 없애거나 예산 초과를 도달 불가로 처리하면 안 된다. [배정](../../Assets/Scripts/World/Construction/ResidentWorkAccess.cs#L159), [경로](../../Assets/Scripts/World/Construction/WorkerNavigation.cs#L152) |
| P08 | 목격은 사건당 O(N), 주민 모두가 사건을 발행해야 O(N²)다. 거리 밖 LOS는 생략한다. 서비스 첫 후보 실패 후 탐색과 침대별 경로 비교도 실제 분기이나 비용 우선순위는 미측정이다. 후보 순서·공정성·긴급 욕구 성공 가능성을 보존해 줄여야 한다. [목격](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L114), [시설 선택](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L829) |
| P09 | 뷔페 평가 중복과 station 호환 탐색은 존재한다. 활성 배치의 빠른 반환과 정상 주소의 직접 조회가 있다. 퇴장 중 고객 휴식 생략은 행동 변경이므로 일반 최적화로 넣지 않는다. 같은 상태 안에서 중복 평가만 제거하는 것이 안전하다. [조리](../../Assets/Scripts/World/Shops/RestaurantService.cs#L518), [휴식](../../Assets/Scripts/World/Shops/ShopCustomerRest.cs#L34) |
| P10 | 구조 후보별 경로 비용, 경비의 반복 판정, 평지전 O(N²), 작업대 후보 안의 AssignedStation 검색, 시설/품목/관계 순회는 후보로 타당하다. 호출 주기를 구분해야 한다. 조우 edges는 방문한 지도 edge를 보관하므로 맵 크기로 제한되며 무한 누수는 아니다. 작은 목록까지 전부 역인덱스화할 근거는 없다. [작업대](../../Assets/Scripts/World/Industry/ProductionStationWork.cs#L28), [조우](../../Assets/Scripts/World/Encounters/EncounterContacts.cs#L15) |
| P11 | 실제 문자열 보간·지도 경로 중복은 확인했다. 동일 style/text 대입이 반드시 레이아웃 재계산이라는 주장은 정정한다. UI가 보이는 상태에서 문자열 생성·위치 변화·레이아웃 CPU를 구분해 측정해야 한다. [말풍선](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs#L653), [거래 표시](../../Assets/Scripts/World/Presentation/GridEncounterPanel.cs#L110) |
| P12 | 작업 틱 편중과 경로 캐시 전량 Clear는 사실이다. Burst 사용 어셈블리가 둘이라는 사실은 결함이 아니다. LRU도 추가 유지 비용이 있으므로 실제 캐시 미스·축출 패턴을 보고 선택한다. 소스에 ComputeBuffer 선언이 없다는 사실만으로 종료 경고의 책임이 엔진이라고 확정할 수 없다. [경로 캐시](../../Assets/Scripts/World/Navigation/NavigationService.cs#L214) |

### 성능 기준선 정정

| 측정 | 3× 프레임 p99 | 4× 프레임 p99 | 3× 단일 작업 틱 p99 | 4× 단일 작업 틱 p99 |
|---|---:|---:|---:|---:|
| 원문 인용: 장비 자동 보급, 자동 제작 계획 0 | 1.4550ms | 1.6948ms | 1.3429ms | 0.9940ms |
| 최신: 자동 제작 계획 8개 활성 | 1.7143ms | 2.0657ms | 1.7209ms | 1.2015ms |

근거: [기존 원본](../../Artifacts/QA/EquipmentProvisioning/perf-optimized/grid-rendered-profile.json), [최신 원본](../../Artifacts/QA/AutomaticProduction/perf-optimized/grid-rendered-profile.json), [같은 기준 비교](../../Artifacts/QA/AutomaticProduction/performance-summary.json). 작업 틱 비교 구간은 180게임초다. 최신 6.94ms 초과 프레임은 3× 5건, 4× 0건이다. 단일 실행 기록이므로 앞으로 모든 조건의 144fps 보장으로 확대하지 않는다. 원문의 수치는 조작된 값이 아니지만 **현재 최신 성능**이라는 제목은 고쳐야 한다.

## G01~G10: 할당 확인과 안전한 개선

| ID | 판정 및 주의점 |
|---|---|
| G01 | snapshot마다 `int[]` 생성은 확실하다. 6,480개/초는 **162개 현장이 계속 존재하고 4×에서 초당 40번 그리는 조건**의 계산값이다. 현장 완료·표시 지연·뷰 숨김도 고려해야 한다. 기존 snapshot에 재사용 가변 배열을 넘기면 불변 계약을 깨므로 경량 표시 값이나 revision별 불변 snapshot으로 줄인다. [배열](../../Assets/Scripts/World/Construction/ConstructionSnapshots.cs#L27) |
| G02 | 경로 결과·단계 List·도달 지도 할당은 존재한다. 약 3,500개의 searches를 전부 성공 경로/List 할당 수로 볼 수는 없다. 캐시·호출자가 `PathResult`를 장기간 보관하므로 반환 수명이 없는 풀링은 위험하다. 비공개 임시 탐색 버퍼와 외부 불변 결과를 구분한다. [생성](../../Assets/Scripts/World/Navigation/NavigationService.cs#L214), [불변 경로](../../Assets/Scripts/World/Navigation/TraversalModels.cs#L41) |
| G03 | 장비 적합 계산과 후보·반환 계획에서 목록/배열/문자열 할당은 확인했다. 캐시 미스·반환 의도 등의 조건에서 발생한다. feasibility만 확인하는 경로를 분리하는 후보는 타당하다. 공개 binding 배열을 임시 버퍼로 재사용하면 안 된다. [적합 계산](../../Assets/Scripts/World/Equipment/EquipmentRuntime.cs#L147) |
| G04 | 인터페이스 열거의 IEnumerator·박싱은 타당한 후보다. `patients.Sort(CompareUrgency)`는 실제 C# 9.0 rsp와 현재 DLL에서 `newobj Comparison<Rescue>`를 확인했다. 환자가 둘 이상인 정렬 분기마다 생성된다. **구체 HashSet/Dictionary를 public으로 반환하는 해법은 참조 유출을 만든다.** indexed 조회나 수정할 수 없는 struct enumerator로 해결한다. [정렬](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs#L100) |
| G05 | 캡처 lambda와 인스턴스 메서드 delegate, SharedPolicy 배열 복제는 해당 분기에 존재한다. 의사결정·교전·돌봄이 없는 모든 틱에서 생기는 것은 아니다. delegate+공용 context 필드로 바꿀 때 중첩 호출과 재진입 가능성을 먼저 확인해야 한다. [주민 배정](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L742) |
| G06 | 방문·포로가 존재하는 동안 임시 List, 단일 문 변경의 일괄 처리 준비 자료가 생성되는 점은 맞다. 문 변경 전용 경로를 따로 구현하면서 검증·이벤트·RoomMap 규칙을 복제하지 않아야 한다. [방문](../../Assets/Scripts/World/PatronJourneys/PatronTravel.cs#L91), [문](../../Assets/Scripts/World/Spatial/Grid.cs#L220) |
| G07 | Enum.IsDefined의 object 인자와 유체 예약 struct의 메서드 그룹 비용은 확인했다. enum ToString이 항상 새 문자열까지 만든다는 부분은 런타임별 확인이 필요하다. 유체 콜백은 원자 소비에 쓰이므로 단순 분기로 바꿀 때 실패 후 물량·예약 보존을 검사해야 한다. [교환](../../Assets/Scripts/World/Inventory/StockExchange.cs#L64) |
| G08 | 외형 Compile의 목록/배열은 맞지만 캐시된 외형을 매 프레임 다시 만드는 것은 아니다. Material 배열도 runCount가 바뀔 때만 생성한다. **빈도 설명 정정 필요.** [외형 Compile](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L144), [재질 배열](../../Assets/Scripts/World/Presentation/CharacterSpriteBatch.cs#L231) |
| G09 | 열린 패널의 문자열·목록과 정보/여행 조회 snapshot 할당은 실제 존재한다. 이벤트/조회 빈도를 측정해 자주 호출하는 경로부터 줄인다. `Collect(destination)`을 도입하면 Clear/Append 계약과 외부의 임시 버퍼 수명을 명시해야 한다. [포로 조회](../../Assets/Scripts/World/Composition/GridWorld.cs#L106), [장비 표시](../../Assets/Scripts/World/Presentation/GridEquipmentPanel.cs#L151) |
| G10 | 실패 문구·놀이 후보·식사/결제 완료의 이벤트성 할당은 확인했다. 할당 위치가 있다는 사실만으로 모두 풀링할 이유는 없다. 도달 판정 뒤 생성, 반복 문구 재사용 등 간단한 중복 제거부터 적용할 수 있다. [놀이](../../Assets/Scripts/World/Residents/ResidentPlayExecutor.cs#L104) |

### GC 설명 자체의 정정

현재 프로젝트는 Unity 6000.3.28f1이며 측정 Player는 Mono다. 원문의 “세대 승격”과 GC0/1/2를 독립 세대처럼 해석하는 설명은 맞지 않는다. Unity 6.3은 Boehm 기반 incremental GC를 사용한다. 할당 바이트·힙 크기·GC 실행 시간을 관찰해야 하고, 캡처의 `CollectionCount(0)` 증가가 0이라고 incremental GC 비용까지 0으로 결론 내릴 수 없다. `GC.GetTotalAllocatedBytes`도 사용 중인 프로파일/백엔드의 지원을 먼저 확인해야 한다. [Unity 6.3 GC 설명](https://docs.unity.com/en-us/engine/6000.3/manual/analysis/performance-memory/managed-memory/incremental-garbage-collection), [Unity의 비세대 GC 설명](https://docs.unity3d.com/kr/2018.3/Manual/BestPracticeUnderstandingPerformanceInUnity4-1.html)

## B01~B09: 공개 API와 실제 권한 전달

| ID | 판정 | 적용할 범위 |
|---|---|---|
| B01 | **타당** | GridWorld가 InformationOffice와 KnowledgeArchive의 실제 객체를 공개하므로 Configure/Advance/Restore 같은 실행 권한이 UI에도 전달된다. 플레이 명령·조회와 실행/복원 핸들을 분리할 근거가 있다. 실제 UI가 잘못 호출한 사고와는 구분한다. [노출](../../Assets/Scripts/World/Composition/GridWorld.cs#L194) |
| B02 | **타당, 범위 제한** | Actors 지침의 조회 경계와 달리 Bodies에서 전투 피해·상태·마나·가스를 직접 적용할 수 있다. 명시된 경계 위반이다. 그러나 의학/시술 등 필요한 외부 명령까지 모두 private으로 닫는 해법은 부적절하다. [지침](../../Assets/Scripts/World/Actors/AGENTS.md), [전투 API](../../Assets/Scripts/World/Actors/BodyCombat.cs#L75) |
| B03 | **부분 타당** | 초기 지급·유체 주입·연구 진행 보고를 플레이 파사드에서 분리하는 것은 검토할 만하다. 하지만 출고·좌석·섭취는 소유자 검증을 거치는 명령이다. public 명령이라는 이유만으로 setter나 규칙 우회라고 분류하지 않는다. 외부의 실제 서비스/건설 소비자를 먼저 나눈다. [시설 명령](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L462) |
| B04 | **부분 타당** | 생성/setup API의 넓은 노출은 후보다. 수동 배정은 실제 플레이 기능이다. ResidentWork는 조립부가 가진 Simulation에서 얻는 포트이며 공개 GridWorld 경로와 구분해야 한다. [실행 핸들](../../Assets/Scripts/World/Construction/WorkforceSimulation.cs#L23) |
| B05 | **설명·해결 범위 정정** | GridNavigationView는 명시적인 샌드박스 이동점이다. gameplay AI를 View로 옮긴 사례가 아니다. UI는 정당한 도메인 명령을 호출할 수 있고, 저장 UI도 후보를 검증한 뒤 교체한다. DTO 사용이나 `candidate.Tick(0)` 자체는 캡슐화 위반이 아니다. QA 분리와 저장 조정자 추출은 유지보수 후보다. `GridDefinitionSO`가 Presentation.asmref에 속하는 것은 모듈 지침·기존 테스트의 의도와 일치하고 도메인의 UI 역참조가 아니다. QA 코드는 define으로 제외되는 부분도 구분한다. [샌드박스](../../Assets/Scripts/World/Presentation/GridNavigationView.cs#L14), [후보 교체](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs#L447), [지침](../../Assets/Scripts/World/Presentation/AGENTS.md) |
| B06 | **일부 타당** | 정보 결제만 호출하는 권한과 원정의 전투 변위 권한은 좁힐 근거가 있다. 결제는 정산 포트로, 변위는 실행 포트로 주는 방향이다. **TryPull에 acceptsCommands를 붙이면 틱 내부의 정상 무기 효과도 막는다.** 입장·영입·재개는 현재 조건을 검증하는 명령이며 실제 전이 소유자에 필요하다. [결제 소비자](../../Assets/Scripts/World/Composition/InformationSources.cs#L172), [변위 배선](../../Assets/Scripts/World/Composition/GridWorld.cs#L419) |
| B07 | **여러 항목 기각/축소** | ItemInstances 공개 조회, Households, Research의 UI 누출은 앞 표의 이유로 기각한다. StockClaim은 기존 의료 소비가 쓰는 한 예약 ticket으로 “제한 없는 원장”이 아니다. TryReturnContents는 일반 재고의 허용/용량을 검사하며 실제 소비자는 개인 탄약 반환이다. Travel의 교차 캐스트 가능성은 남지만 현재 수신자가 우회 호출한다는 근거는 없다. [의료 소비](../../Assets/Scripts/World/MedicalCare/MedicalOperations.cs#L249), [탄약 반환](../../Assets/Scripts/World/Composition/WorldWeaponCombat.cs#L66) |
| B08 | **사실 정정 필수** | autoReferenced true는 네 곳이며, 두 Editor friend 모두 실제 소비자가 있다. friend 없는 WorldContracts와 별도의 내부 Editor 검증을 혼동하지 않는다. PatronJourneys의 noEngineReferences 추가는 순수 도메인의 컴파일 제한 강화로 합리적이나 현행 역참조 결함을 뜻하지 않는다. |
| B09 | **낮은 우선순위 구조 제안** | QA 훅의 위치 정리는 가능하다. 해당 define이 없는 일반 빌드에서 API가 노출된다는 주장은 성립하지 않는다. 테스트 훅 정리 때문에 게임 API를 더 넓히지 않도록 한다. [조건부 코드](../../Assets/Scripts/World/Defense/DefenseHitAudit.cs) |

## 번호 없는 주장과 어셈블리 표 보충

| 주장 | 판정 |
|---|---|
| 모듈별 Restore를 모두 원자화 | 순차 복원은 사실이나 실제 불러오기는 새 후보 월드를 만들고 실패 후보를 버린다. unpublished 전제를 명시한 모듈까지 이중 스테이징을 강제할 근거는 없다. 활성 인스턴스에서 실패 후 재사용을 보장하는 공개 계약이 있을 때 그 경계만 보강한다. [후보 월드](../../Assets/Scripts/World/Composition/GridWorld.cs#L614), [Trade 계약](../../Assets/Scripts/World/Trade/CaravanCheckpoint.cs#L76) |
| 자동 생산 복원 필드 누락 | `usesProductionOrders=false`에서 새 plans/automaticRecipe/default plan을 충분히 대조하지 않는 검증 공백은 타당하다. 정상 Capture 파일의 보편적 손상과 구분한다. [복원](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L147) |
| 연속 가공→자동 계획 전환에서 진행도 0 | 초기화는 사실이다. 아직 재료를 소비하지 않은 연속 작업의 시간을 새 주문에 이월할지 정하는 정책 문제다. 곧바로 물품 손실이라고 할 근거는 없다. [전환](../../Assets/Scripts/World/Industry/FacilityNode.cs#L398) |
| 무기 Engaged 미저장 | 복원한 cooldown을 재교전 초기화가 덮는 경로는 맞다. 공격 위상 보존 수준을 정해 P2로 다룬다. 실물·탄약 중복과 같은 수준의 문제는 아니다. [공격 초기화](../../Assets/Scripts/World/Equipment/WeaponArsenal.cs#L127) |
| 임신 공동부모 이탈 시 출산 불가 | HasIdentity는 away/remote도 포함하므로 원정·일반 이탈만으로 막히지 않는다. 공동부모의 identity가 실제 삭제되는 조건에서만 해당된다. 그 삭제가 정상 가족 수명에서 가능한지를 확인한 뒤 수정한다. [출산 조건](../../Assets/Scripts/World/Actors/BodyPregnancy.cs#L109), [identity](../../Assets/Scripts/World/Actors/ActorPopulation.cs#L293) |
| 환자/의사 이탈 시 End 예외 | 인물이 실제 삭제된 뒤 위치 getter를 호출하면 예외가 날 수 있다. 정상 이탈 명령이 진행 중 수술 인물을 제거하는 경로는 미확인이다. 삭제 후 API 호출 재현과 현재 플레이 재현을 나눈다. [기록](../../Assets/Scripts/World/MedicalCare/MedicalOperations.cs#L258) |
| 영입 시 다운/대피 검사, 구매 후보 실패 | 그런 상태의 영입을 금지한다는 기획이 먼저 필요하다. EndEvacuationCarry 누락은 오탐이다. ChooseOffer 실패 후 구매하지 않고 퇴장하는 경로는 있으나 정상 입장 정책인지 버그인지 계약을 확인해야 한다. [영입](../../Assets/Scripts/World/Shops/ShopSystem.cs#L298), [입장](../../Assets/Scripts/World/Shops/ShopSystem.cs#L249) |
| Dictionary 순회 때문에 유체가 비결정적 | 처리 순서에 따라 같은 틱의 수용량이 달라질 여지는 있다. 동일 삽입 순서의 반복 실행이 무작위라는 뜻은 아니다. 설치 순서 독립성이 필요한 규칙이라면 틱 시작의 수용량도 함께 확정해야 한다. [배관](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L231) |
| 큰 클래스·많은 참조·생성자 인자·ShipmentTrip 분기 | 검토 단서다. 조립부와 전체 저장 조정자의 많은 참조는 맡은 일과 부합한다. ShipmentTrip의 수거·운반·정산·복원 계약 차이를 없애며 분기 수만 줄이면 안 된다. 독립 상태/규칙이 확인된 부분만 추출한다. |
| 고정 formula ID·home·기본 품목·8개 업무·가방 4 | 문자열 또는 switch가 있다는 이유만으로 위반은 아니다. 고정 역할 계약/구버전 fixture와 콘텐츠 확장점 구분이 필요하다. 신규 업무나 가방 콘텐츠마다 공통 로직을 고쳐야 하는 실제 요구가 있으면 해당 연결을 정의/정책으로 옮긴다. [전투 공식 연결](../../Assets/Scripts/World/Composition/WorldWeaponCombat.cs#L27) |
| CharacterOrders Pending→Suspended revision | 이미 준비 불가였던 draft에 새 지시를 넣고 다시 Advance하면 draft 상태 변화 없이 order만 Suspended가 될 수 있다. 새 지시 직후 조회를 revision으로 캐시하는 소비자에는 갱신 계약 공백이므로 좁은 보강 근거가 있다. [변경](../../Assets/Scripts/World/CharacterOrders/DirectedOrders.cs#L234) |
| HarvestDefinition 생성자·ConstructionSite public mutator | 실제 채집 등록에서 정의를 검증하고, 활성 현장은 internal 목록과 snapshot으로 제공한다. 생성자 조기 검증 제안은 가능하나 현재 규칙 우회나 활성 현장 누출로 단정할 수 없다. [등록 검증](../../Assets/Scripts/World/Construction/GroundResourceField.cs#L128) |
| ShapeAt/Next 범위 검사 | 잘못된 인자에 더 명확한 예외를 주는 P3 제안은 타당하다. 실제 호출자는 검증된 rotation/medium과 0~3 loop를 사용한다. 현재 플레이 오류 근거는 부족하다. |
| FortressSiteSO null, 성공률 NaN, 가족 조회 null | 손상된 저작 데이터·외부 잘못된 인자에서 진단을 보강할 후보다. 유효 카탈로그/주민 입력의 현행 실패와 구분한다. 새 방어 계층을 모든 getter에 일괄 추가하지 않는다. |
| double 필드의 Range/Min 사용 | double이라는 이유만으로 오사용이 되지 않는다. Unity 6.3 MinDrawer의 UITK 경로에는 DoubleField가 명시되어 있다. Range는 float slider의 입력 정밀도 문제를 따로 판단한다. 검사 속성 추가도 runtime 검증을 대체하지 못한다. [Unity 구현](https://github.com/Unity-Technologies/UnityCsReference/blob/6000.3/Editor/Mono/Inspector/Core/ScriptAttributeGUI/Implementations/PropertyDrawers.cs#L112) |
| Tactics의 중복 engagement 조회·Unarmed 불일치 | 두 번째 조회는 실제 공격 직후 상대가 쓰러졌는지 확인하는 데 필요하다. 무기를 쓴 뒤 소모/파손으로 보유 상태가 달라질 수 있어 전후 결과를 무조건 같은 값으로 캐시하면 안 된다. 불일치가 현재 잘못된 공격을 일으킨다는 재현 근거 없이 버그로 확정하지 않는다. [실행 순서](../../Assets/Scripts/World/Tactics/TacticalActions.cs#L115) |
| WorldMap Dijkstra·순수 모듈의 noEngineReferences·SO 검사 속성 | 낮은 비용/저작 편의/컴파일 제한에 대한 선택 사항이다. 현재 입력 크기나 실제 잘못된 저작 사례를 보고 우선순위를 정한다. |

## 채택할 순서

1. **상태/저장/전투의 구체 실패부터 수정:** S01, S02/S03, S04의 무기 수명, S05, S08, S09 신생아 롤백, S10 배치 숨김·답사 버튼. S07의 상태 보존과 S06의 허용 가드는 관련 계약 검사로 좁게 보강한다.
2. **명확한 권한 누출만 닫기:** B01/B02와 B06의 정산·전투 실행 포트. 필요한 도메인 명령·저작/테스트 접근은 유지한다.
3. **대표 부하에서 확인된 구간의 반복 비용 제거:** snapshot 불필요 배열, ID 중첩 검색, LOS 선평가, 공급 캐시 무효화, UI 반복 문자열 등. 관련 수정을 한 배치로 묶고 동작·예약·복원과 실제 CPU를 함께 비교한다.
4. **측정 뒤 큰 구조 선택:** 공간 인덱스, 경로 풀링, LRU, QA/Authoring 분리, 전체 Restore 이중화는 자동 채택하지 않는다. 위의 오탐·계약 훼손 위험을 정리한 뒤 필요한 부분만 적용한다.

30분 장기 측정은 메모리 누적을 조사할 때 의미가 있다. 이번의 모든 국소 수정에 의무로 붙일 근거는 없다. 본 문서는 검토 결과이며, 게임 기능 수정이나 새로운 실행 검증을 완료했다는 보고가 아니다.
