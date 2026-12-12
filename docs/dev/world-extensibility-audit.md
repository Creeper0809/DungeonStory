# 현행 World에서 다음 콘텐츠를 막는 설계 제약

2026-11-19 기준. 새 월드의 시설·건설·운반·이동·환경과 관련 씬 작성·저장 경로를 읽고, 각 제한을 기획 또는 기존 에셋의 두 번째 사례와 대조했다. 번호는 서로 다른 **설계 결정**을 센다. 한 결정을 여러 파일에서 반복한 경우는 한 항목으로 묶었다. 기존 게임의 에셋·기획은 이식할 사례의 근거이며 새 월드에서 그 콘텐츠가 이미 실행된다는 의미는 아니다.

가장 먼저 다룰 경계는 **시설 정의 등록, 회전한 점유·작업 위치, 조건부 환경 출력, 레시피, 전력 공급**이다. 예를 들어 원료를 쓰는 가스 발생기 하나만 이식해도 등록·생산·전력·환경 출력이 함께 걸린다. 아래의 ‘수정 경계’는 구현 제안이다. 이번 조사는 소스·에셋·기획을 대조했으며 런타임과 성능을 새로 측정하지 않았다.

## 재검 후 바꾼 설계

아래 1~20번은 수정 전 조사 기록이다. 현재 구현은 다음과 같다. 새 시설은 월드 카탈로그의 시설 목록에 등록한다. 설계도에서 물품·공정·환경 채널 에셋을 참조하고 필요한 기능을 조립한다. 같은 철광석 정의를 여러 레시피에서 쓰면서 레시피마다 수량을 다르게 지정할 수 있다. 저장 파일은 시설 인스턴스 ID와 정의 ID를 따로 보존한다. [월드 카탈로그](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs) · [시설 설계도](../../Assets/Scripts/World/Content/Facilities/FacilityBlueprintSO.cs)

| 원래 항목 | 바뀐 동작과 적용 범위 |
|---|---|
| 1·2 시설 등록과 점유 | 3×1 식탁과 2×1 제련소를 같은 경로로 설치한다. 설계도의 점유 좌표를 회전해 단자 연결·자재 인계·작업 위치·저장 복원에 쓴다. |
| 3·4 환경 출력과 가공 | 레시피가 물품별 투입량·산출량과 소요 시간을 정한다. 가공 중인 제련소는 열과 금속 흄을 낸다. 환경 기능마다 기준 셀과 발동 조건을 고를 수 있고, 반경의 의미는 채널이 정한다. 가스 확산은 가스 모듈이 담당한다. |
| 5·6 전력과 목적지 수요 | 연료 발전기는 남은 연소 시간을 보존한다. 전력이 부족하면 높은 우선순위부터 배분하고 동순위에서는 수요 비율을 따른다. 배출기는 목적지와 경로를 설정하고, 비축 목표와 운송 중인 물량은 목적지별로 계산한다. |
| 7·8 재고와 분류 | 시설별로 입고 허용 품목과 주민 반출 여부를 정한다. 좌석 기능은 별도로 붙인다. 물품의 태그를 식사·벨트 분류에서 공유한다. |
| 9 배관 | 한 구간에는 한 유체 종류를 유지한다. 같은 유체라도 출처·수질이 다르면 별도 물량으로 순서를 보존한다. 입구에서 거절한 물량은 관에 남는다. [유체 재고](../../Assets/Scripts/World/Inventory/FluidStock.cs) |
| 10·11 채취와 운반 | 채취 에셋이 산출물·작업 시간·묶음 크기를 정한다. 주민의 추가 수거·배정·예약은 남은 무게 안에서 이뤄진다. 이전 저장에 이미 실린 짐은 보존한다. |
| 12 개체 물품 | 개별 추적하는 장검을 수량 전용 재고·제작·예약·저장에 넣으면 거절한다. 새 월드에서 장검 한 자루를 지정해 운반하고 취소 시 같은 장검을 돌려주는 경로는 미구현이다. 이식 시 기존 물품 원장의 개체 ID·부품·소유권을 이어야 한다. |
| 13~15 이동 | 주민마다 이동 프로필이 있다. 일반 문도 접근 권한을 요구할 수 있으며, 경로 찾기와 실제 한 걸음 실행이 같은 접근 조건과 환경 위험 한계를 검사한다. |
| 16·17 착공과 공정 | 미리보기와 착공이 같은 배치·단자 조건을 쓴다. 배선 작업등은 인접 전력 단자를 요구한다. 석재 기초를 먼저 시공하고, 다음 공정에서 주괴와 전기 설치 자격을 요구한다. 반입한 자재 중 현재 공정에 쓰인 양만 소비한다. [공정 정의](../../Assets/Scripts/World/Content/Construction/ConstructionStageSO.cs) |
| 18 외부 AI의 공사 배정 | 외부 배정자가 주민과 현장을 지정할 수 있으며, 운반 예약·실제 이동·시공·취소는 건설 모듈이 처리한다. 샌드박스에서 수동 배정·짐 반납·자율 배정 복귀를 호출한다. 새 World의 주민 일과는 같은 건설 작업자에게 시공·운반을 맡기고 식사·짝놀이도 선택한다. [주민 일과와 소유권](world-resident-routines.md) |
| 19·20 외기와 새 가스 | 외부 대기는 가스 채널별 농도를 제공한다. 열린 경계에서 농도 차에 따라 교환한다. 씬의 발생원·오버레이 목록은 등록된 채널을 읽으므로 제련소의 금속 흄도 같은 도구로 고를 수 있다. |

시설을 등록하는 공개 경로는 카탈로그의 월드 생성이다. 단일 설계도가 실행 중인 월드에 직접 들어가는 테스트용 등록 메서드는 제거했다. 다른 에셋을 같은 문자열 ID로 대체해도 카탈로그에 지정한 참조가 다르면 월드 생성을 거절한다.

새 콘텐츠를 추가할 때 기존 기능으로 표현할 수 있으면 Inspector에서 조립한다. 새로운 작동 원리를 도입할 때는 해당 원리를 소유한 모듈에 기능을 구현한 뒤 SO에서 참조한다. 예를 들어 현재 배관 규칙은 물의 산지와 수질을 구별한다. 서로 다른 유체를 반응시켜 새 물질로 바꾸는 화학 공정에는 별도의 반응 규칙이 필요하다.

### Unity 검증 결과

Unity 6000.3.28f1에서 공유 에셋 48개를 씬에 연결했다. Editor 공개 API 검사에서 레시피의 수동 출고, 전력 우선순위와 연료 소진, 음용수 입고 거절, 두 배출기가 납품하는 창고의 수요, 공정과 작업 예약의 저장·복원이 통과했다. Play에서는 배치·채취·가스 선택 메뉴와 실제 저장·불러오기 경로를 확인했다. 배포 등록에서는 기존 기록 3,551개가 모두 유지되고 신규 에셋 48개와 콘텐츠 ID 필드 30개만 추가됐다.

격리 Windows Player에서 QHD 출력(2560×1440, 렌더 스케일 100%)과 URP 오프스크린 렌더 타깃을 사용했다. 샌드박스 패널이 차지하는 영역을 제외한 일반 월드 카메라 뷰포트는 2560×867이다. 3배속과 4배속 모두 주민 100명이 이동해 현장 160곳을 완공했다. 8개 기존 생산 라인이 가동되는 동안 제련소는 각 실행에서 주괴 5개와 슬래그 5개를 완성하고 금속 흄을 배출했다.

| 배속 | 실제 배속 | 측정 프레임 | 평균 FPS | 프레임 p99 | 최대 프레임 | 6.94ms 초과 | 그리드 CPU p99 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 3× | 3.001× | 109,893 | 3,200 | 0.633ms | 10.107ms | 11 | 0.124ms |
| 4× | 4.001× | 77,085 | 3,022 | 0.819ms | 9.959ms | 15 | 0.202ms |

Player 측정 뒤 테스트 전용 공개 등록 메서드를 닫았다. 이 마지막 변경은 카탈로그 생성과 등록 거절을 Editor에서 재검했다. 표의 수치는 변경 직전 Player 측정값이다.

3배속에서 건설 처리 최댓값은 7.447ms였다. 한 번의 측정으로 해당 지연의 원인을 특정할 수 없다. 이 측정은 공사·생산·문 개폐·벽 변경·가스 확산의 동시 부하를 다룬다. 모니터 표시 간격과 침공 200명·생활 AI·사건이 겹치는 최종 게임 부하는 측정 범위 밖이다.

## 먼저 손볼 공통 구조

### 1. 시설 정의와 씬 등록

추가 식탁은 에셋으로 등록되지만 새 난방기나 발전기 변형은 같은 경로로 등록할 수 없다. 시설을 나열하는 UI는 이미 등록 목록을 읽는다.

**수정 경계** · 식탁에 묶인 등록을 시설 정의 등록으로 바꾸고, 설치한 기능만 조립한다. 같은 정의를 신규 월드와 복원에 사용한다.

구현 근거 · [GridDefinitionSO.cs 23행](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L23) · [FacilitySystem.cs 103행](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L103)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 13행](../../docs/handbook/03-world-building-facilities-environment.md#L13)

### 2. 시설 면적·단자·작업 위치

기존 대형 연회식탁은 3×1이다. 그리드는 다칸을 받지만 시설은 (0,0) 한 칸만 만들고, 완공 시설 복원도 한 칸을 요구한다. 주민은 원점 주변에서 인계·시공 자리를 찾는다.

**수정 경계** · 회전한 점유 모양과 단자·인계·작업 위치를 같은 정의에서 얻는다. 긴 식탁 양끝에서 시공하고 돌려 설치한 뒤 복원하는 사례로 확인한다.

구현 근거 · [FacilityDefinition.cs 43행](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L43) · [FacilitySystem.cs 94행](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L94) · [WorkerNavigation.cs 23행](../../Assets/Scripts/World/Construction/WorkerNavigation.cs#L23) · [FacilityCheckpoint.cs 79행](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L79)

기획·콘텐츠 근거 · [D06_대형연회식탁.asset 61행](../../Assets/Resources/SO/Building/Modular/D06_대형연회식탁.asset#L61)

### 3. 시설의 조건부·복합 환경 출력

전력률에 단일 채널의 세기를 곱해 원점에 낸다. 연료가 떨어진 전동 발생기, 가공 중에만 열과 연기를 내는 제련소, 반경이 다른 전등을 구분하기 어렵다. 환경 시뮬레이션이 생산 단계보다 먼저 진행된다.

**수정 경계** · 효과별 채널·위치·범위를 정의하고, 해당 시간에 실제로 처리한 작업량과 소비한 자원에서 출력을 결정한다. 확산 계산은 환경 모듈에 둔다.

구현 근거 · [FacilityEnvironmentInputs.cs 12행](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs#L12) · [GridWorld.cs 148행](../../Assets/Scripts/World/Composition/GridWorld.cs#L148) · [FacilityConnections.cs 142행](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs#L142)

기획·콘텐츠 근거 · [facility-systems.md 148행](../../docs/architecture/facility-systems.md#L148)

### 4. 생산 레시피와 입출력

생산기는 진행도 1마다 유체 1개를 소비해 제품 1개를 만든다. 멧돼지 스튜의 재료 세 종류, 완제품 2개, 물 소비와 폐수 배출을 이 계약에 넣을 수 없다.

**수정 경계** · 조리대와 제련소가 같은 생산 명령으로 레시피별 투입·작업량·산출을 처리하도록 한다. 재료 부족과 출구 포화에서 자재 소유권을 보존한다.

구현 근거 · [FacilityNode.cs 147행](../../Assets/Scripts/World/Industry/FacilityNode.cs#L147) · [MaterialTransport.cs 145행](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L145) · [FacilityCheckpoint.cs 82행](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L82)

기획·콘텐츠 근거 · [part-001.md 33행](../../docs/content-db/types/production-facilities/production-recipe/part-001.md#L33)

### 5. 발전량과 소비 우선순위

전선이 바뀌면 정의의 고정 발전량과 수요를 합산하고 같은 회로의 시설에 동일한 비율을 준다. 연료가 떨어진 발전기, 축전지 방전, 정전 중 병원 우선 공급은 연결 상태만으로 결정할 수 없다.

**수정 경계** · 회로 연결은 재사용하고 실제 공급 가능량·축전 상태와 소비 우선순위는 전력 소유자가 반영한다.

구현 근거 · [FacilityConnections.cs 143행](../../Assets/Scripts/World/FacilityNetworks/FacilityConnections.cs#L143) · [FacilityDefinition.cs 70행](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L70)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 115행](../../docs/handbook/03-world-building-facilities-environment.md#L115) · [03-world-building-facilities-environment.md 254행](../../docs/handbook/03-world-building-facilities-environment.md#L254) · [facility-systems.md 140행](../../docs/architecture/facility-systems.md#L140)

## 물류·서비스를 늘릴 때

### 6. 자동 배출기의 수요 소유자

목표 재고는 목적지 대신 각 배출기에 저장되고, 수요 목적지는 Storage 역할로 제한된다. 같은 창고에 연결된 두 배출기에 서로 다른 목표를 주거나, 생산기가 직접 재료를 요청하면 소비자가 정한 하나의 목표를 표현할 수 없다.

**수정 경계** · 소비처가 품목별 부족량을 제공하고 배출기는 속도와 공급원만 관리한다. 운송 중 물량을 차감하는 기존 집계는 재사용한다.

구현 근거 · [FacilitySystem.cs 199행](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L199) · [MaterialTransport.cs 202행](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L202) · [FacilityNode.cs 158행](../../Assets/Scripts/World/Industry/FacilityNode.cs#L158)

기획·콘텐츠 근거 · [facility-systems.md 120행](../../docs/architecture/facility-systems.md#L120)

### 7. 창고 입고 조건과 공급처 자격

시설 창고에는 공통 용량만 전달된다. 다른 저장소용 단일 품목 제한은 있지만 시설별 허용 품목을 설정할 수 없다. 주민에게 공급할 창고인지도 ‘Storage이고 좌석이 0개’로 결정한다. 식량 전용 창고와 좌석이 딸린 보급 시설을 독립적으로 정의하기 어렵다.

**수정 경계** · 입고 허용 규칙과 주민에게 물자를 인계할 수 있는 자격을 별도로 정의한다. 주민 배송과 벨트 하역이 같은 입고 판정을 사용해야 한다.

구현 근거 · [FacilitySystem.cs 124행](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L124) · [FacilitySystem.cs 137행](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L137) · [InventorySnapshot.cs 42행](../../Assets/Scripts/World/Inventory/InventorySnapshot.cs#L42)

기획·콘텐츠 근거 · [facility-systems.md 136행](../../docs/architecture/facility-systems.md#L136)

### 8. 품목 태그와 식탁 이용

임의 품목 ID를 운반할 수 있지만 분류 태그 표는 meal·ore·crate 세 품목뿐이다. 새 식량은 식탁에 있어도 먹지 못하며 같은 태그를 쓰는 벨트 필터에서도 빠진다.

**수정 경계** · 품목 정의가 태그와 식용 여부를 제공한다. 분류기와 식탁이 각자 필요한 판정을 사용하고, 보존 배급식과 비식용 식초를 함께 확인한다.

구현 근거 · [FacilityItems.cs 8행](../../Assets/Scripts/World/Industry/FacilityItems.cs#L8) · [FacilitySeating.cs 39행](../../Assets/Scripts/World/Industry/FacilitySeating.cs#L39) · [MaterialTransport.cs 227행](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L227)

기획·콘텐츠 근거 · [whole-game-balance-baseline.md 204행](../../docs/game-design/whole-game-balance-baseline.md#L204)

### 9. 유체의 품질·출처와 인계

관과 탱크가 보존하는 값은 유체 종류와 정수 수량이다. 같은 종류의 물이 서로 다른 출처·오염 상태로 들어오면 인계 뒤 수술용으로 쓸 수 있는지 판단할 정보가 없다.

**수정 경계** · 용도 판정에 필요한 품질 정보와 합류 규칙을 유체 소유자에 둔다. 정수 최소 단위나 배치 단위로 소량 사용량을 표현할 수 있는지도 레시피와 함께 정한다.

구현 근거 · [FacilityNode.cs 123행](../../Assets/Scripts/World/Industry/FacilityNode.cs#L123) · [FacilityNode.cs 139행](../../Assets/Scripts/World/Industry/FacilityNode.cs#L139) · [FacilityCheckpoint.cs 82행](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L82)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 123행](../../docs/handbook/03-world-building-facilities-environment.md#L123)

### 10. 채취 가능한 자원

바닥에 있는 임의 물품은 회수할 수 있지만 자원 노드는 wood·stone만 허용한다. 기존 야외 풀·짚 채취는 한 번에 짚 4개가 나오는 정의가 있어도 노드를 등록할 수 없어 채취와 작업 복원까지 이어지지 않는다.

**수정 경계** · 자원 정의에서 산출 품목을 받아 노드 생성과 복원에 같은 판정을 쓴다. 이미 작동하는 바닥 수거와 운반 예약은 유지한다.

구현 근거 · [GroundResourceField.cs 130행](../../Assets/Scripts/World/Construction/GroundResourceField.cs#L130) · [ConstructionCheckpoint.cs 116행](../../Assets/Scripts/World/Construction/ConstructionCheckpoint.cs#L116)

기획·콘텐츠 근거 · [야외 풀·짚 채취 원본 60행](../../Assets/Resources/SO/Economy/Recipes/source_grass.asset#L60)

### 11. 주민의 운반 용량

품목 수량 합계가 가방의 용량을 소모한다. 같은 수량의 철광석과 납광석이 다른 무게를 갖는 기획을 담을 수 없고, 이 가정이 여러 현장에 나눠 줄 양의 계산에도 들어간다.

**수정 경계** · 수량 보존과 무게 한도를 분리한다. 가방이 품목별로 더 들 수 있는 수량을 계산해 계획·예약·실제 수령에서 같이 사용한다.

구현 근거 · [GroundHauling.cs 33행](../../Assets/Scripts/World/Construction/GroundHauling.cs#L33) · [ConstructionWorkforce.cs 193행](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L193) · [StockInventory.cs 147행](../../Assets/Scripts/World/Inventory/StockInventory.cs#L147)

기획·콘텐츠 근거 · [운반 중량 계획 278행](../../docs_final/game-design/v27-physical-mass-and-hauling-recalibration-plan.md#L278) · [철광석·납광석의 품목별 중량 283행](../../docs_final/game-design/content-plans/items/resource-item-role-contract.csv#L283)

### 12. 같은 품목의 서로 다른 현물

재고와 저장 레코드는 품목 ID와 합계 수량을 보존한다. 같은 품목이지만 부품·상태가 다른 두 개체 중, 상점 보충이 취소됐을 때 맡겼던 바로 그 개체를 반납할 수 없다.

**수정 경계** · 목재처럼 합산 가능한 재고는 그대로 쓰고, 개체 보존이 필요한 물건을 운반할 때는 기존 현물 ID와 소유 위치를 인계한다.

구현 근거 · [StockInventory.cs 27행](../../Assets/Scripts/World/Inventory/StockInventory.cs#L27) · [FacilityCheckpoint.cs 19행](../../Assets/Scripts/World/Industry/FacilityCheckpoint.cs#L19)

기획·콘텐츠 근거 · [v27-physical-mass-and-hauling-recalibration-plan.md 3688행](../../docs_final/game-design/v27-physical-mass-and-hauling-recalibration-plan.md#L3688)

## 주민과 공간을 연결할 때

### 13. 실제 작업자의 이동 능력

길찾기는 이동자별 정책을 받지만 공사 주민은 모두 기본 정책으로 생성·복원된다. 문을 못 여는 주민과 수영 가능한 주민에게 다른 경로를 배정할 수 없다.

**수정 경계** · 주민 소유의 정책을 작업 경로에 전달하고 복원 때 같은 주민에게 다시 연결한다. 이동 가능 여부를 작업 AI에 복사할 필요는 없다.

구현 근거 · [WorkerNavigation.cs 11행](../../Assets/Scripts/World/Construction/WorkerNavigation.cs#L11) · [ConstructionWorkforce.cs 547행](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L547)

기획·콘텐츠 근거 · [grid-redesign.md 152행](../../docs/architecture/grid-redesign.md#L152)

### 14. 일반 문의 개인·집단 접근권

명시적 이동 링크에는 접근 마스크가 있지만 일반 닫힌 문은 문을 열 수 있는지만 본다. 이미 열린 직원 전용 문에서도 손님을 거절할 기준이 없다.

**수정 경계** · 물리적으로 열렸는지와 누가 지나갈 수 있는지를 구분한다. 경로 탐색과 실제 통과가 같은 접근 판정을 사용한다.

구현 근거 · [TraversalRules.cs 49행](../../Assets/Scripts/World/Navigation/TraversalRules.cs#L49) · [CellBoundary.cs 41행](../../Assets/Scripts/World/Spatial/CellBoundary.cs#L41) · [GridWorldPersistence.cs 94행](../../Assets/Scripts/World/SaveFiles/GridWorldPersistence.cs#L94)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 82행](../../docs/handbook/03-world-building-facilities-environment.md#L82)

### 15. 환경 위험에 따른 통행 금지

환경에 따라 경로 비용을 더할 수 있지만 유일한 길이 치명 온도인 경우 아동의 통과 자체를 거절하는 환경 규칙은 없다. 성인의 위험 회피와 아동의 진입 금지를 같은 비용으로 표현하면 둘의 행동을 구분하지 못한다.

**수정 경계** · 이동자별 비용과 진입 가능 여부를 구분하고 실제 다음 칸에 들어갈 때도 금지 조건을 확인한다.

구현 근거 · [TraversalCostBand.cs 32행](../../Assets/Scripts/World/Navigation/TraversalCostBand.cs#L32) · [TraversalRules.cs 43행](../../Assets/Scripts/World/Navigation/TraversalRules.cs#L43)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 84행](../../docs/handbook/03-world-building-facilities-environment.md#L84)

### 16. 설치 조건이 볼 수 있는 정보

추가 설치 조건 목록은 있지만 각 조건에 전달되는 값은 원점과 밀폐 여부뿐이다. 연구 해금이나 설비 연결이 필요한 설치를 그 조건의 입력만으로 판정할 수 없다. 자체 격자 점유·지지 검사는 별도로 존재한다.

**수정 경계** · 설치 규칙에 필요한 읽기 전용 사실을 해당 소유자에게 요청한다. 미리보기와 실제 착공에서 같은 판정을 쓴다.

구현 근거 · [BuildSpecification.cs 48행](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs#L48) · [BuildSpecification.cs 50행](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs#L50) · [ConstructionSystem.cs 45행](../../Assets/Scripts/World/Construction/ConstructionSystem.cs#L45)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 13행](../../docs/handbook/03-world-building-facilities-environment.md#L13) · [facility-systems.md 126행](../../docs/architecture/facility-systems.md#L126)

### 17. 공사 공정과 시공 자격

현장은 총 작업 시간 하나를 누적하고 모든 자재를 같은 진행률에 비례해 소비한다. 골조에 석재를 먼저 쓰고 설비 연결은 숙련자가 마무리하는 공정은 한 진행률로 구별할 수 없다.

**수정 경계** · 일반 식탁은 단일 공정으로 두고, 공정이 나뉘는 현장은 단계별 투입 자재·작업 자격·완료 상태를 현장이 소유한다.

구현 근거 · [BuildSpecification.cs 90행](../../Assets/Scripts/World/Construction/Sites/BuildSpecification.cs#L90) · [ConstructionSite.cs 127행](../../Assets/Scripts/World/Construction/Sites/ConstructionSite.cs#L127)

기획·콘텐츠 근거 · [03-world-building-facilities-environment.md 57행](../../docs/handbook/03-world-building-facilities-environment.md#L57)

### 18. 공사 작업을 일반 주민 AI에 연결하는 경계

작업자는 공사·채취·수거 단계 중 하나를 직접 고르고 실행·복원한다. 이 작업자에게 연구 업무까지 맡기려면 건설 코드와 건설 저장 형식에 연구 단계를 넣게 된다. 공사 전용 실행기로만 쓰는 동안은 정상이다.

**수정 경계** · 일반 AI가 맡을 일을 고르고, 건설은 건설 작업의 배정·실행·재개만 소유하도록 연결한다. 연구·접대의 상태는 각 업무가 소유한다.

구현 근거 · [ConstructionWorkforce.cs 8행](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L8) · [ConstructionWorkforce.cs 120행](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L120) · [ConstructionWorkforce.cs 441행](../../Assets/Scripts/World/Construction/ConstructionWorkforce.cs#L441) · [ConstructionCheckpoint.cs 42행](../../Assets/Scripts/World/Construction/ConstructionCheckpoint.cs#L42)

기획·콘텐츠 근거 · [04-work-orders-and-labor.md 20행](../../docs_final/architecture/systems/04-work-orders-and-labor.md#L20)

## 환경 콘텐츠를 늘릴 때

### 19. 외부 대기의 가스 농도

맵 밖을 농도 0으로 간주하므로 바깥으로 빠져나가는 가스는 다루지만, 포자비나 외부 연무가 열린 경계를 통해 안으로 유입되는 상황은 표현할 수 없다.

**수정 경계** · 환경 입력이 외기의 채널별 농도를 제공하고 열린 경계에서 농도 차로 교환하도록 한다. 밀폐 시 유입 차단도 같은 규칙으로 확인한다.

구현 근거 · [EnvironmentModels.cs 41행](../../Assets/Scripts/World/Environment/EnvironmentModels.cs#L41) · [GasField.cs 185행](../../Assets/Scripts/World/Environment/GasField.cs#L185)

기획·콘텐츠 근거 · [systemic-content-event-catalog.md 156행](../../docs/game-design/systemic-content-event-catalog.md#L156) · [systemic-content-event-catalog.md 171행](../../docs/game-design/systemic-content-event-catalog.md#L171)

### 20. 새 가스를 씬에서 작성·조작하는 경로

코어와 저장은 추가 가스 정의를 받지만 기본 씬 생성은 그 목록을 전달하지 않는다. 일반 샌드박스 도구도 연기·독성가스를 개별 선택한다. 세 번째 가스를 같은 방식으로 작성하고 지속 발생시키고 선택하는 흐름이 끊긴다.

**수정 경계** · 씬이 가스 정의를 공급하고, 샌드박스의 선택·발생 도구는 등록 채널 중 해당 동작을 지원하는 항목을 열거한다.

구현 근거 · [GridWorld.cs 49행](../../Assets/Scripts/World/Composition/GridWorld.cs#L49) · [GridWorldBehaviour.cs 147행](../../Assets/Scripts/World/Presentation/GridWorldBehaviour.cs#L147) · [GridSandboxTools.cs 238행](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs#L238)

기획·콘텐츠 근거 · [grid-redesign.md 163행](../../docs/architecture/grid-redesign.md#L163)

## 이미 지원하거나 규칙으로 유지할 부분

- 시설의 1칸 제한은 시설 정의와 복원에 있다. 그리드 자체의 다칸 점유는 이미 지원한다. [Footprint](../../Assets/Scripts/World/Spatial/PlacementModels.cs)
- 추가 환경 모듈의 등록·복원, 같은 칸에 겹친 서로 다른 생산자의 출력, 종류별 가스 반감기는 이미 지원한다. 과거 감사에서 수정된 항목을 이번 건수에 다시 넣지 않았다. [기존 점검과 후속 수정](grid-extension-review.md) · [환경 계약](../../Assets/Scripts/World/Environment/EnvironmentModels.cs)
- 벨트와 파이프의 지정 출구가 막히면 기다리는 것, 한 파이프 구간에 다른 유체를 섞지 않는 것은 현재 물류 규칙이다. 이번 유체 항목은 품질과 출처가 필요한 소비처에 한정한다. [분류기 기획](../architecture/facility-systems.md#분류기와-횡스크롤-연출)
- 예약된 물량의 이중 할당 방지, 인근 현장에 나눠 주기, 창고행 바닥 물품 묶음 수거는 구현돼 있다. 무게와 개체 상태가 필요한 경우에도 이 예약 규칙은 유지한다. [운반 설계](../architecture/facility-systems.md#가까운-건설-현장에-자재-나눠주기)
- 방문객 접대나 전투 전체가 아직 새 월드에 이식되지 않았다는 이유로 건수를 늘리지 않았다. 예컨대 좌석 예약은 이미 주민·방문객이 같은 배우 ID 계약을 쓸 수 있다. [자리 예약](../../Assets/Scripts/World/Industry/FacilitySeating.cs)
