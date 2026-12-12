# 새 월드에서 콘텐츠 조립이 막히는 곳

2026-11-23 작업 트리 기준. 새 World의 코드와 SO 작성·등록·실행·저장 경로를 대조했다. 아래 열 가지는 구체적 입력과 소유 코드를 확인한 항목이다. 전체 클래스의 모든 조합을 실행한 전수 판정은 아니다. 폐기 예정인 old는 제외했다. 게임 코드를 변경하거나 Unity를 실행하지 않았다.

![조리 중 환경 출력과 메뉴 연구 해금의 현재 호출 경로](diagrams/world-abstraction-review-20261123.png)

## 기존 기능을 재사용할 때 드러나는 제약

### 1. 주방의 가동 중 환경 출력

제련소의 열·연기는 실제 가공량을 따른다. 같은 발생원을 주방에 붙이면 Operating은 일반 Recipe를 요구하고, 주방은 그 Recipe를 금지한다. 조리 진행률은 Shops에 있다.

열과 가스를 내는 기능은 유지하고, 시설이 선택한 작업의 실제 가동 비율을 입력으로 연결한다. 주문이 대기 중이거나 재료가 떨어졌을 때는 열이 나지 않아야 한다.

[FacilityDefinition L183](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L183) · [FacilityDefinition L192](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L192) · [FacilityEnvironmentInputs L23](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs#L23) · [RestaurantService L490](../../Assets/Scripts/World/Shops/RestaurantService.cs#L490)

### 2. 주방 메뉴의 연구 해금

연구 SO는 시설과 레시피를 고르지만 시설의 직접 기능 목록에서만 레시피를 찾는다. 주방은 메뉴 SO를 통해 같은 레시피를 간접 참조한다. 현재 구조로는 기존 주방에 연구 완료 후 열리는 두 번째 요리를 설정할 수 없다.

시설이 제공하는 레시피를 직접 가공과 메뉴 양쪽에서 조회하고, 주문·뷔페 계획이 같은 연구 허용 여부를 묻게 한다. 연구 소유권은 Research에 둔다.

[ResearchProjectSO L35](../../Assets/Scripts/World/Content/Research/ResearchProjectSO.cs#L35) · [FacilityBlueprintSO L31](../../Assets/Scripts/World/Content/Facilities/FacilityBlueprintSO.cs#L31) · [DiningMenuSO L16](../../Assets/Scripts/World/Content/Facilities/DiningMenuSO.cs#L16) · [FacilityNode L474](../../Assets/Scripts/World/Industry/FacilityNode.cs#L474) · [RestaurantService L210](../../Assets/Scripts/World/Shops/RestaurantService.cs#L210)

### 3. 요새의 복수 순찰

입구와 경비는 여러 개지만 요새 SO의 순찰 시작·끝은 한 쌍이다. 시작 칸에 맞는 경비에게 순찰을 배정하며 두 번째 경비가 같은 조건을 만족하면 거절한다. 진행 인덱스와 방향도 요새당 하나만 저장한다.

초소가 순찰 경로 정의를 참조하게 하고 이동 진행과 복귀 위치를 경비별로 보관한다. 경로 탐색과 신체 상태는 기존 코드를 쓴다.

[FortressSiteSO L70](../../Assets/Scripts/World/Composition/FortressSiteSO.cs#L70) · [FortGarrison L64](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L64) · [FortGarrison L183](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L183) · [FortGarrison L253](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L253)

### 4. 역할별 행동 선택과 실행

역할 SO는 정해진 행동의 우선순위를 바꾼다. Rest는 이미 존재하지만 요새 경비의 실행 가능 목록에는 Patrol과 Eat만 들어가고, 선택 결과도 그 둘만 번역한다. 경비 트리 맨 앞에 Rest를 넣어도 경비가 잠자러 가지 않는다.

장소에서 제공하는 행동 실행기와 가용 조건을 묶어 역할에 연결한다. 경비에게 수면을 허용할 때 침대·위치·중단 처리는 해당 장소의 주인이 맡는다.

[CharacterRoleTreeSO L10](../../Assets/Scripts/World/Residents/Content/CharacterRoleTreeSO.cs#L10) · [CharacterRoleTree L7](../../Assets/Scripts/World/Actors/CharacterRoleTree.cs#L7) · [FortressCharacters L45](../../Assets/Scripts/World/Composition/FortressCharacters.cs#L45) · [FortGarrison L110](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L110)

### 5. 새 품목·유체의 화면 표시

채취 동작과 무게는 데이터화돼 있지만 화면은 자원 노드, 바닥 더미, 손짐, 벨트, 배관에서 각각 ID나 태그로 모양과 색을 고른다. 새 유체는 기본 물 색으로 나온다.

표현 모듈에서 품목·채취원 정의와 표시 자료를 연결한다. 손·바닥·벨트의 크기와 위치는 각 뷰가 정하고 동일 품목의 식별 색이나 스프라이트는 공유한다.

[WorldHarvestSourceSO L15](../../Assets/Scripts/World/Content/Construction/WorldHarvestSourceSO.cs#L15) · [GridFacilityView L471](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L471) · [GridFacilityView L493](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L493) · [GridFacilityView L667](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L667) · [GridFacilityView L1028](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L1028) · [GridFacilityView L1052](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L1052)

### 6. 계단 그림과 소품 배치의 점유 범위

요새 소품 검사는 계단 입구를 고정 3×3 직사각형으로 본다. 공용 지형 렌더러는 계단 원본을 절반으로 나누고 원본 픽셀과 셀 크기로 실제 그릴 폭·높이를 계산한다. 에셋 크기나 셀 비율을 바꿀 때 두 계산이 어긋날 수 있다.

그림 기준점과 점유 범위를 한 정의에서 제공해 배치 검사와 그리기 양쪽이 사용하게 한다. 이동 가능한 칸은 계속 Navigation이 관리한다.

[FortressSiteSO.Decorations L71](../../Assets/Scripts/World/Composition/FortressSiteSO.Decorations.cs#L71) · [FortressSiteSO.Decorations L76](../../Assets/Scripts/World/Composition/FortressSiteSO.Decorations.cs#L76) · [DungeonTerrainView L417](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs#L417) · [DungeonTerrainView L430](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs#L430)

## 해당 콘텐츠를 채택할 때 풀 제약

### 7. 한 시설의 여러 서비스

설계도는 기능 배열을 받지만 시설 상호작용은 단일 슬롯에 들어가며 같은 종류의 SO를 두 번 연결하면 거절한다. 노드도 진열대·계산대·주방·식탁 중 한 개의 상점 역할을 만든다. 기존 식탁에 진열 판매를 함께 붙이는 식의 조합은 표현할 수 없다. 뷔페의 기존 좌석 기능은 별도로 지원한다.

복합 서비스를 게임에서 허용할 때 서비스별 정의·상태를 두고 기존 좌석·재고 소유권을 공유한다. 서비스마다 독립 어셈블리를 만들 필요는 없다.

[FacilityInteractionSO L21](../../Assets/Scripts/World/Content/Facilities/FacilityInteractionSO.cs#L21) · [FacilityFeatureSO L34](../../Assets/Scripts/World/Content/Facilities/FacilityFeatureSO.cs#L34) · [FacilityNode L281](../../Assets/Scripts/World/Industry/FacilityNode.cs#L281)

### 8. 여러 성문과 개별 개방 상태

진입로는 배열이지만 성문 안·밖, 레버, 점령 지점은 요새마다 한 세트다. 경로 조회는 열림/닫힘 한 값으로 두 지형 중 하나를 고른다. 동문을 열고 서문은 닫아 둔 상태를 SO로 작성할 수 없다.

복수 성문 요새가 필요해질 때 입구·장치가 해당 성문 정의를 참조하고, 열린 상태는 성문 인스턴스별로 보존한다.

[FortressSiteSO L70](../../Assets/Scripts/World/Composition/FortressSiteSO.cs#L70) · [FortBattlefield L63](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L63) · [FortBattlefield L132](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L132)

### 9. 습격 목표의 계속·철수 결정

목표가 실제 타격과 약탈은 수행한다. 이후 공통 실행기는 타격하지 않았거나 핵이 파괴됐으면 철수한다. 약탈은 타격하지 않았다는 결과를 통해 종료된다. 같은 목표를 다음 창고에서 이어가는 경우까지 표현하려면 공통 실행기를 고쳐야 한다.

효과 결과와 다음 행동(계속·재탐색·철수)을 구분한다. 현재 핵 파괴와 한 차례 약탈만 쓸 동안에는 현 동작을 유지할 수 있다.

[RaidObjectiveDefinition L25](../../Assets/Scripts/World/Defense/RaidObjectiveDefinition.cs#L25) · [RaidObjectiveDefinition L81](../../Assets/Scripts/World/Defense/RaidObjectiveDefinition.cs#L81) · [DefenseRaidMissions L161](../../Assets/Scripts/World/Defense/DefenseRaidMissions.cs#L161)

### 10. 던전별 외형 팔레트 선택

본거지와 요새는 이미 같은 지형 렌더러를 쓴다. 다만 렌더러와 원정 인물 표시는 이름이 고정된 DungeonSiteArt 리소스를 읽는다. 기존 아트를 통째로 교체할 수 있지만 두 던전의 벽지 테마를 서로 다르게 고를 입력은 없다.

장소별 외형이 필요할 때 동일한 지형 뷰에 팔레트 참조를 넘긴다. 공성용 그리드·뷰를 따로 만들 이유는 없다.

[GridView L84](../../Assets/Scripts/World/Presentation/GridView.cs#L84) · [GridFortressScene L52](../../Assets/Scripts/World/Presentation/GridFortressScene.cs#L52) · [DungeonTerrainView L36](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs#L36) · [DungeonSiteArt L53](../../Assets/Scripts/World/Presentation/DungeonSiteArt.cs#L53) · [ExpeditionFigures L26](../../Assets/Scripts/World/Presentation/ExpeditionFigures.cs#L26)

## 이미 공유하는 기능과 별도 미구현

제련과 뷔페는 배치 수량·예약·완료에 같은 ProductionOrder를 쓴다. 건설과 보충의 운반 예약은 HaulBooking을 쓴다. 새 가스 종류도 기존 확산 계수를 가진 SO로 등록할 수 있다. 이 셋을 다시 통합할 대상으로 세지 않았다. [제작 큐](../../Assets/Scripts/World/Production/ProductionQueue.cs) · [뷔페 주문](../../Assets/Scripts/World/Shops/RestaurantService.cs#L82) · [운반 예약](../../Assets/Scripts/World/Hauling/HaulBooking.cs) · [가스 정의 등록](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs#L90)

장검 한 자루처럼 개체 ID가 있는 물품은 SO에 구분이 있지만 수량형 창고·제작 경로가 명시적으로 거절한다. 동일 물품 추적은 별도 게임 기능이므로 위 열 건에 포함하지 않았다. [물품 정의](../../Assets/Scripts/World/Content/Shared/WorldItemSO.cs#L7) · [시설 등록 검사](../../Assets/Scripts/World/Industry/FacilityCatalog.cs#L68)

## 이번 구현에서 달라진 작성 방법

![도메인별 콘텐츠 설정과 실행 소유자](diagrams/world-content-composition.png)

| 조사 항목 | Inspector에서 설정하는 것 | 런타임 권한 |
|---|---|---|
| 1 · 조리 열과 가스 | 주방 기능에 가동 중 환경 출력 추가 | Shops가 실제로 진행한 조리 시간을 전달하고 Industry가 환경 시간 구간에 배분한다. 방의 온도와 가스 농도는 Environment가 계산한다. |
| 2 · 메뉴 연구 | 연구 프로젝트에서 시설이 제공하는 메뉴의 레시피 참조 | Research가 해금 여부를 소유한다. 가격·계획·신규 주문에서 같은 허용 여부를 확인하고 이미 예약한 배치는 복원한다. |
| 3 · 여러 순찰 | 요새의 초소에 해당 입구·순찰점·시야·이동 및 대기 시간 지정 | 경비마다 이동 방향, 순찰점과 시계를 보관한다. 기존 첫 요새의 순찰 정의도 읽는다. |
| 4 · 경비 수면 | 초소에 침대를 두고 역할 트리에 수면 우선순위 지정 | 침대 도착 시 기존 수면 활동의 회복량을 적용하고 완료하면 중단한 초소로 복귀한다. |
| 5 · 품목·유체·채취원 | 외형 프로필에서 모양·색 선택 | 화면은 프로필을 조회하고 손·땅·벨트 등 표시 위치의 크기와 배치를 정한다. |
| 6 · 계단과 소품 | 장소 팔레트의 계단 타일과 소품 좌표 설정 | 표시와 배치 검사가 같은 계단 픽셀 범위와 셀 비율을 쓴다. |
| 7 · 복합 서비스 | 한 시설의 기능 배열에 진열·계산, 또는 진열·식사 좌석 구성 | 역할별 주소로 예약과 진행을 구별하고 시설의 실제 재고와 좌석을 사용한다. |
| 8 · 여러 성문 | 성문 SO마다 문 경계와 레버 위치를 지정하고 입구에서 해당 성문 선택 | 전장의 실제 문 경계가 열리며, 완전 개방 여부와 작업량은 요새·문 ID로 복원한다. |
| 9 · 연속 약탈 | 창고 약탈 SO에서 다른 창고 방문 옵션과 운반 한도 지정 | 실제 출고 후 남은 한도와 도달 가능한 경로로 다음 목적지를 고른다. 미지정 시 한 번 약탈하고 철수한다. |
| 10 · 장소 외형 | 본거지와 요새 SO에서 각자 팔레트 선택 | 공통 지형 렌더러에 선택한 팔레트를 넘긴다. 기존 본거지와 첫 요새에는 기존 팔레트를 연결했다. |

### Unity에서 확인한 경계

Unity 6000.3.28f1에서 새 월드 PlayMode 공개 계약 검사 15개가 통과했다. 다음은 테스트의 실제 조건이다.

- 진열·계산 복합시설에서 결제 도중, 진열·식사 복합시설에서 주문·좌석 이용 도중 복원했다. 거래와 식사가 각각 완료됐다.
- 조리 배출은 지붕과 양쪽 벽으로 둘러싼 방에서 관측했다. 재료가 없는 동안 온도가 유지되고 조리 중에는 상승했으며, 취소 후 남은 환경 틱을 처리한 뒤에는 추가 상승이 없었다. 첫 시험에서는 맵에 천장과 외벽이 없어 방이 실외로 분류됐고, 실외 온도는 외기 온도로 고정됐다.
- 별도 순찰 시계 두 개를 복원하고 손상된 순찰 인덱스를 거절했다. 침대 있는 경비는 도착 후 욕구를 회복하고 순찰로 복귀했다. 침대 없는 경비에게는 회복을 적용하지 않았다.
- 서문 작업 도중, 서문이 열린 직후 각각 복원했다. 동문은 닫힌 상태였고 동문 투입은 거절됐으며 서문 투입은 가능했다.
- 약탈대가 첫 창고에서 목재 1개를 가져간 직후 복원했다. 두 번째 창고에서 1개를 더 가져가 총 2개가 반출됐다. 두 번째 창고에는 4개가 남았다.
- 새 품목·채취원 ID에 같은 외형을 연결하고, 다른 크기의 계단 그림과 직사각형 셀에서 소품이 가장자리에 닿는 경우 및 실제 겹침을 구별했다. 기존 나무·석재·물 프로필과 잘못된 팔레트의 거절도 확인했다.

[PlayMode 개별 결과](../../Artifacts/QA/ContentComposition/play04/content-composition.txt)

### 동일 부하의 전후 측정

주민 100명·침략병 200명, QHD 2560×1440 오프스크린 Player. 같은 PC에서 변경 후와 직전 빌드를 각각 한 번씩 실행했다. 프레임 p99는 전체 측정 구간, 작업 틱 p99는 첫 180 게임초 중 작업이 발생한 프레임의 월드 틱 CPU다.

| 조건 | 전체 프레임 p99 | 작업 틱 p99 | 6.94ms 초과 프레임 수 |
|---|---:|---:|---:|
| 3배속 | 1.110 → 1.020 ms | 1.217 → 1.346 ms | 4 → 4 |
| 4배속 | 1.161 → 1.222 ms | 0.746 → 0.814 ms | 1 → 0 |

양쪽에서 현장 162곳, 자재 1,848개, 사격 200회, 명중 280회가 일치했다. 3배속 작업 틱은 전후 모두 1ms를 넘었다. 두 조건에서 늘어난 작업 틱 비용은 단일 전후 측정으로 특정 변경에 귀속하기 어렵다. 새 복합 콘텐츠의 기능 검사와 방어 부하 측정은 별도 실행이다.

[전후 비교 원본](../../Artifacts/QA/ContentComposition/comparison.json)

