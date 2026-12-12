# 새 월드에서 공유할 수 있는 규칙

아래 그림과 표는 수정 전 조사 기록이다. 표에서 찾은 일곱 규칙의 구현과 Unity 검증 결과는 아래에 정리했다.

![7개 후보의 호출자와 공유할 규칙](diagrams/world-shared-rule-candidates-20261123.png)

| 순서 | 실제 호출 경로 | 함께 관리할 규칙 | 각 호출자에 남길 책임과 확인 사례 |
|---|---|---|---|
| 1. 조리 진행량 | [뷔페 배치](../../Assets/Scripts/World/Shops/RestaurantService.cs#L497) · [식사 주문](../../Assets/Scripts/World/Shops/RestaurantService.cs#L649) | 두 경로 모두 남은 조리량을 속도로 나눠 이번 틱에서 쓸 시간을 구하고, 가동 시간을 보고한 뒤 완료 오차를 적용한다. Shops 내부 한 메서드에서 계산할 수 있다. | 뷔페는 진열 수량을 늘리고 주문식 주방은 해당 손님의 접시를 준비한다. 부분 전력에서 완성까지 0.2초 남았을 때 1초 틱이 와도 실제 사용 시간만 보고해야 한다. |
| 2. 전력에 따른 작업률 | [연구](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L48) · [주방](../../Assets/Scripts/World/Industry/ShopFacilityAccess.cs#L53) · [노역](../../Assets/Scripts/World/Industry/FacilityNode.cs#L403) · [가공](../../Assets/Scripts/World/Industry/FacilityNode.cs#L536) | 네 곳에 전력 수요 0이면 배율 1, 그 밖에는 현재 공급률이라는 계산이 있다. 같은 시설 인스턴스의 내부 조회로 모을 수 있다. | 각 작업의 기본 속도와 작업자 숙련은 해당 작업이 정한다. 충분한 전력이 있어야 발사하는 [포탑](../../Assets/Scripts/World/Industry/FacilityNode.cs#L100)은 별도 발동 조건을 유지한다. |
| 3. 상품별 결제 자격 | [계산대 선택](../../Assets/Scripts/World/Shops/ShopSystem.cs#L463) · [결제 확정](../../Assets/Scripts/World/Shops/ShopSystem.cs#L495) | 반품 전용이 아니고 상품을 집은 곳과 계산대가 지금 같은 방인지 장바구니 한 줄 단위로 검사한다. 두 경로가 같은 내부 판정을 호출할 수 있다. | 계산대 검색은 결제 가능한 상품이 하나라도 있으면 된다. 결제 시점에는 벽 변경을 반영해 각 줄을 다시 확인하고 실제 판매분만 정산해야 한다. |
| 4. 재고 교환의 실물 반영 | [예약 소비](../../Assets/Scripts/World/Inventory/StockInventory.cs#L115) · [즉시 교환](../../Assets/Scripts/World/Inventory/StockInventory.cs#L173) | 같은 재고에서 입력을 빼고 출력을 넣은 뒤 한 번 알리는 절차다. 기존 StockInventory 안에서 배치 수를 받아 반영한다. | 티켓·액체 예약의 확정, 예약 성장 공간의 해제는 예약 경로에 남긴다. 즉시 교환의 복수 배치 수량과 오버플로 검사를 유지한다. 같은 레시피 1회 및 여러 배치가 대표 검사다. |
| 5. 작업장 선점과 주민 업무 복원 대조 | [제작 설비](../../Assets/Scripts/World/Industry/ProductionStationWork.cs#L83) · [연구대](../../Assets/Scripts/World/Research/ResearchSimulation.cs#L131) | 시설의 작업자 집합과 저장된 주민 업무를 양방향으로 비교한다. 고아 선점, 선점 없는 주민 업무, 다른 시설과 중복인 주민을 어디서 검증하는지 먼저 고정한다. | 연구 경로에는 disabled 주민 거절이 있고 제작의 이 메서드에는 같은 조건이 없다. 다른 복원 단계에서 거절되는지도 확인한 뒤 대조 절차만 공유한다. 프로젝트·제작 배치 복원은 각각 소유한다. |
| 6. 목격 가능 거리와 시선 | [소문 목격자](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L112) · [배우자의 현장 목격](../../Assets/Scripts/World/Residents/ResidentRomanticIncidents.cs#L85) | 두 좌표가 사건의 맨해튼 반경 안이고 시선이 통하는지 판정한다. 좌표 차이는 한쪽만 빼기 전에 long으로 승격한다. | 소문은 주위 사람을 찾고 배우자는 특정 인물의 각성·수면·같은 방 조건까지 본다. 벽이 있는 경계 칸과 반경 끝 칸에서 좌표 판정만 비교한다. |
| 7. 요새의 인접 칸 통행 검사 | [배치 정의](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L139) · [실제 전장](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L233) | 양끝이 바닥인지 확인하고 동일한 Walker 정책으로 같은 경계 이동을 검사한다. 이미 Navigation이 핵심 판정을 맡으므로 작은 내부 함수면 충분하다. | 정의 조회는 요청한 성문 상태의 지형을 사용한다. 실제 전장은 해당 요새의 현재 지형을 사용한다. 열린 문과 닫힌 문에서 두 호출자가 각각 올바른 지형을 선택해야 한다. |

**별도로 확인할 운영 조건.** [뷔페 조리 일감 선택](../../Assets/Scripts/World/Shops/ShopStaffing.cs#L106)은 재료와 배치 상태를 보고, [실제 조리 틱](../../Assets/Scripts/World/Shops/RestaurantService.cs#L502)은 공급률이 0이면 멈춘다. 전기가 끊긴 주방과 작동 가능한 주방을 한 조리사가 맡는 상황에서 신규 배정과 이미 진행 중인 예약 유지를 나눠 검증할 가치가 있다. 실제 주문 정체는 이번 조사에서 확인하지 않았다.

위 일곱 곳은 새 어셈블리 없이 접근할 수 있는 후보다. 복원 대조를 합치려면 먼저 기존 의존 방향을 지킬 공통 위치가 있는지 확인한다. 이번 목록의 효과는 같은 규칙을 수정할 위치가 줄어드는 데 있다. 클래스 수 감소나 속도 향상은 측정하지 않았다.

## 구현과 검증

| 공유한 규칙 | 코드 소유자 | 호출자에게 남긴 결정 |
|---|---|---|
| 조리 시간과 실제 가동 시간 | [RestaurantService.AdvanceCooking](../../Assets/Scripts/World/Shops/RestaurantService.cs#L520) | 뷔페는 완성품을 진열하고 주문식 주방은 손님에게 전달한다. |
| 전력 공급에 따른 작업률 | [FacilityNode.WorkPowerFraction](../../Assets/Scripts/World/Industry/FacilityNode.cs#L100) | 제작·연구·주방·노역은 공급률을 적용하고 포탑은 완전 공급 여부를 검사한다. |
| 상품 한 줄의 결제 자격 | [ShopSystem.CanSettleLine](../../Assets/Scripts/World/Shops/ShopSystem.cs#L463) | 계산대를 고를 때와 실제 결제 시점에 각각 현재 방 경계를 확인한다. |
| 재고 교환 | [StockInventory.ApplyExchange](../../Assets/Scripts/World/Inventory/StockInventory.cs#L162) | 예약 소비는 티켓을 정산한 뒤 실물을 교환한다. 즉시 교환은 같은 코드에 배치 수를 전달한다. |
| 작업장 선점 복원 | [SavedResident.ValidateStationAssignments](../../Assets/Scripts/World/Residents/ResidentPersistence.cs#L36) | 제작·연구는 각자 복원한 선점자와 다른 업무 선점 여부를 전달한다. |
| 사건 목격 범위와 시야 | [CanWitnessPosition](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L125) | 배우자 목격은 깨어 있는지와 같은 방인지 추가로 검사한다. |
| 요새 인접 칸 통행 | [FortLayout.CanStep](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L142) | 배치 조회는 지정한 성문 상태의 지형을, 실제 전장은 현재 지형을 넘긴다. |

Unity Play에서 공개 계약 41건이 통과했다. 조리사 한 명과 전기 주방 두 곳을 사용한 검사에서는 정전된 주방의 재료 예약을 유지하면서 다른 주방의 주문을 처리했다. 저장 복원과 전력 복구 후 멈췄던 주방의 완성 접시는 1개, 진행 중 수량은 0개였다. 음식과 물은 각각 1개만 소비했다.

### 전후 성능

주민 100명과 침략병 200명을 둔 동일 QHD 오프스크린 Player 시나리오를 비교했다. 각 빌드·배속당 1회이며 작업 틱은 같은 시뮬레이션 180초의 1,800틱을 집계했다.

| 배속 | 프레임 p99 전 → 후 | 작업 틱 p99 전 → 후 | 6.94ms 초과 프레임 전 → 후 |
|---|---|---|---|
| 3배속 | 0.9762 → 1.0253ms | 1.0087 → 1.1806ms | 4 → 5 |
| 4배속 | 1.1432 → 1.2015ms | 0.7556 → 0.7392ms | 0 → 0 |

두 배속 모두 현장 162곳을 완공했고 물자 보존 검사가 통과했다. 3배속 작업 틱은 1ms 목표를 초과했다. 변경 전후 Player의 새 월드 게임 어셈블리는 각 28개, 직접 작성한 클래스는 각 603개다.
