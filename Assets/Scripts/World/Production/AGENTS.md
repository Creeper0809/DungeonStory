# DungeonStory.World.Production

`ProductionOrder`는 주문 목표량과 현재 배치의 진행 수량·아이템 교환 예약을 관리한다. `ProductionQueue`는 주문 순서를 관리한다. 제련과 뷔페가 같은 배치 시작·완료·취소 규칙을 쓴다.

`ProductionRefillPlan`은 품목과 무관한 보충 시작량·목표량·중지·보충 중 상태를 관리한다. Facilities의 제작과 Shops의 뷔페가 이 규칙을 공유한다. 실제 재고와 예약·수동 주문의 예정 변동은 소유 모듈이 `ProductionSupply`로 전달한다. 보충 목표를 배치 주문의 목표로 중복 보관하지 않는다.

아이템과 출력 공간은 Inventory가 확보한다. 전력·탱크·작업자 출석과 제작할 레시피는 Facilities, 메뉴와 판매·진열 범위는 Shops가 맡는다.

배치 입력의 부패는 Inventory 예약의 Expired 상태로 관찰한다. 실행 소유자는 InputsExpired를 확인해 기존 Cancel/StopBatch 절차로 배치와 작업자 진행을 정리한다. 목표·기완료 수량은 유지하고, 취소된 배치의 산출물이나 완료 로그를 지급하지 않는다.

IProductionBatchSource는 아이템 외의 소유 자원까지 함께 예약하는 생산자의 입력 경계다. ProductionOrder는 같은 IStockOperation의 완료/해제를 사용하며 자원 종류·신체 생성·훈련 시간은 알지 않는다. 기존 IProductionRecipe 경로도 같은 명령을 사용한다.

ProductionQueue는 주문별 완료량·미완성 배치 예약·정확한 진척을 보유한다. 우선순위와 실행 슬롯은 독립이며 실행 가능한 주문을 선택해도 우선순위를 바꾸지 않는다. 주문별 선택적 담당 ID는 큐 메타데이터이며 실제 주민 자격·가용성·이동은 이 모듈에서 판단하지 않는다. 공개 큐의 StoredProgress는 보관 중 배치만 표시하며 활성 진척은 Progress로 읽는다. 주문 식별자는 해당 큐 생명주기 안에서 유일하다.

주문 ID high-water mark와 활성 주문 ID는 체크포인트에 보존한다. RestoreIdentities는 중복·범위 오류를 변경 전에 거절하며 이후 새 주문은 취소된 ID를 재사용하지 않는다.

