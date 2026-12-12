# DungeonStory.World.Hauling

`HaulPlanner`는 함께 들를 후보의 경로 이득을 판단하고, `HaulBooking`은 작업자 한 명의 출고·납품 예약을 묶어 관리한다.

건설·시설 보충·병상 배달은 각자 목적지와 필요량을 제공한다. 공통 운반 규칙은 여기서 바꾸고, `PickupReservation`은 공급처가 발급한 `StockReservation`으로 예약한 물품만 수거한다.

HaulLine.Use로 정상 운반과 폐기 운반을 구분한다. 같은 운반 묶음에 서로 다른 용도를 추가하지 않는다. 실제 수거 전 IsUsable을 검사하고 만료한 픽업은 전체 목적지 약속과 함께 취소한다. 취소와 수거 실패가 가방 실물을 삭제하거나 신선하게 재생성해서는 안 된다.

`SupplyPickupAccess`는 창고 재고 조회·픽업 예약·운반자 입고를 연결한다. `PickupReservation`을 발급하는 이 경계는 Hauling에 두고, 수량과 출고 예약의 상태 권위는 Inventory의 `StockInventory`에 유지한다.

`ReservedIndividualDelivery`는 상위 작업이 확보한 특정 실물 예약을 빌려 같은 `HaulBooking` 수거 절차를 실행한다. 임시 운반자 점유 해제와 상위 지시 취소를 구분한다. 상위 지시가 실물/목적지 예약을 소유하며 실제 해제 실패는 숨기지 않는다. 품목명+수량으로 같은 종류의 실물을 바꿔 집지 않는다.

SupplyPickupAccess.AcceptsLooseStorage는 일반 바닥 수거·잔여짐 보관의 목적지 자격이다. 실제 입고 가능량·예약·명시적 반납은 기존 명령으로 판단하며, 출고 가능한 작업용 재고도 바닥 보관소로 취급하지 않을 수 있다.

IActivitySupplies는 업무 공급자에 출고·실제 가방 수거·1회분 예약 권한만 전달한다. 가방 원본은 노출하지 않으며 수거와 소비의 권위는 기존 Inventory에 남긴다.

PickupReservation은 StockReservation 또는 유한 자연 자원 소유자가 발급한 IHaulPickup을 감싼다. 자원의 물량/수거 규칙을 HaulBooking에 복제하지 않으며 기존 출고+입고 예약, 무효 픽업 취소와 가방 이송 절차를 공유한다.
IActivitySupplies.TrySelectSource는 접근 가능한 공급처 후보의 읽기 전용 선택 계약이다. 품목 자격은 호출자가 제공한 후보에, 접근·정책·비용은 Workforce에, 실제 예약·수거는 원래 공급처와 가방에 남긴다.

SupplyPickupAccess의 선택적 출고 판정은 시설 소유자의 허가 조회다. 출고 불가 시 후보 수량과 신규 pickup 예약을 모두 거절하고, 이미 운반 중인 가방·예약을 취소하거나 두 번째 재고를 만들지 않는다. 원시 변소의 80% 기준과 출고 래치는 Facilities에 둔다.

SelectRoute의 LowestCostPerUnit은 실제로 예약할 수 있는 수량으로 전체 수거·납품 비용을 나눠 비교한다. LowestCost와 FirstReachable의 기존 계약은 유지한다. 경로 공급자는 더 큰 짐을 운반할 후보를 앞선 소량 후보의 절대 비용만으로 잘라내지 않는다.
