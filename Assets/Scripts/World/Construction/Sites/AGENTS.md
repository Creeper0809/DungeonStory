# DungeonStory.World.Construction

`BuildSpecification`은 착공 조건과 단계별 소요량을 정의하고, `ConstructionSite`는 현장에 예약·납품한 자재와 시공 진척을 관리한다. `GroundStock`은 바닥 더미를 표현한다.

작업자 배정과 이동은 상위 폴더의 Workforce, 인스펙터에서 작성하는 건설 조건·단계는 Construction.Authoring에 둔다.

건설 현장과 시설 보충은 같은 `IWorkDeliveryDestination`으로 도착 시 받을 수 있는 양과 인계를 처리한다. 시공은 납품이 끝난 건설 현장의 별도 행동이다.

IWorkStockSource는 출고 위치·불변 재고 조회와 목적별 픽업 예약 계약이다. 바닥 더미는 정상 납품과 폐기의 용도별 예약을 같은 실물 재고에서 발급하며, 건설 현장은 폐기 용도의 예약만 발급한다. 물량·부패 판정과 예약의 권위는 Inventory, 어떤 일감을 맡고 어디로 이동할지는 Workforce에 남긴다.

IWorkSupplyDirectory는 품목별 추가 공급 후보와 저장된 공급원 ID의 해석을 제공한다. 자연수 같은 공급원도 IWorkStockSource로 연결하며, 이 계약 모듈에 취수량·수심·운반 실행 규칙을 넣지 않는다. 물량 예약은 실제 공급원 소유 모듈이 검증한다.

현장은 작업 진척과 남은 정상 자재의 관계를 검증한다. 부패물을 회수한 미완성 단계나 부패물과 대체 자재의 혼재를 복원할 수 있어야 한다. 외래 품목·남은 소비량보다 많은 정상 자재는 거절한다. 완료/취소된 현장의 빈 저장소는 빌더·입고 약속·실물 예약을 정리한 뒤에만 종료한다. 빈 바닥 더미도 수거 완료 뒤 수명 관리에서 회수한다.

ConstructionSite의 Specification은 작업 종류별 실제 소요량과 단계를 소유하고 원래 시설 Definition을 변경하지 않는다. 수리는 공유 불변 규격을 최초 손상 비율로 파생하며 단계별 자재 수량은 올림한다. 재건의 준비 단계는 원래 작성한 단계 ID와 충돌하지 않는다. Build/Repair/Rebuild/Demolish의 진척·소비·납품·회수 불변식은 같은 코드로 검증한다. 일반 착공만 공간을 새로 예약하며 시설 내구 변경이나 실제 철거는 이 모듈에서 수행하지 않는다.

GroundStock의 수량 Drop은 신규 수확물 생성에 쓴다. 가방·교역·취소 보급품의 Drop에는 기존 StockReservation을 전달해 나이·부패 상태를 이송한다. 잘못된 수량과 거절된 이송은 원본 예약을 유지하며 새 빈 더미를 남기지 않는다. 보관 환경 연결은 조립부가 생성 콜백으로 제공한다.

GroundStock.Production은 다품목 산출물의 공간을 같은 StockExchange로 예약한다. 수량이 없는 예약 저장소는 내부 pending에 두고 공개 더미·저장 목록에 넣지 않는다. 기존 더미가 비어도 입고 예약이 남으면 저장소를 유지하며, 완료 후 다시 공개한다. 모든 출력의 수량을 확정한 뒤 한 번 알리고 부분 예약 실패·취소는 전체 공간을 돌려준다. 새 빈 저장소는 명시적인 빈 food 메타데이터로 연결하며, 복원할 실제 재고의 누락 메타데이터 검사를 완화하지 않는다.

단일 셀 현장은 기존 WorkArea의 위 대각 접근을 공유한다. 주민이 지지된 이웃 윗칸에서 두 경계 너머로 손이 닿으면 자재 납품·시공을 할 수 있다. 벽·막힌 수평 경계는 계속 거절하고 다칸 현장은 기존 둘레 접근을 유지한다.

IConstructionBlueprint는 시설과 경계의 불변 ID·규격·형상을 제공한다. 현장은 선택적 WorkArea를 받아 경계의 작업면도 같은 납품·노동 경로로 처리한다. 경계 자체의 점유와 완공 명령은 Workforce가 소유한다.

GroundResourcePile.Area는 바닥 물품의 몸 높이 작업 접근을 소유한다. 예약·경로·실제 수거·저장 후 재개가 같은 영역을 사용하고, 편승 수거는 네 방향과 몸 높이 안의 양옆 후보만 조회한다.

BoundaryConstructionDefinition은 같은 안정 ID의 BoundaryProfile을 참조한다. 문 높이·투과 규칙은 Grid의 불변 프로필이 소유하고 자재·단계는 기존 BuildSpecification이 소유한다.

BoundaryConstructionDefinition.Axis는 Profile.Axis를 사용한다. 같은 문 종류를 수직 통행문과 수평 지지 개폐 경계로 작성할 수 있으며 실제 상태와 지지는 Grid가 소유한다.

ConstructionSite.TryDeliver(StockReservation,...)는 예약한 같은 실물을 현장 재고로 옮긴다. ISpatialConstructionBlueprint는 완공 후 별도 공간 소유자의 커밋을 기다리는 실제 공사에만 사용하며 100% 진척 저장을 허용한다. 복원과 커밋 재시도는 자재를 다시 소비하지 않는다.

DeliveryWorkOffer.UnfilledFraction은 재보충 소유자가 현재 현물·입고 예약·수용 여유를 반영해 제공하는 미충족 비율이다. 운반자는 비율이 높은 요청부터, 동률이면 실제 왕복 비용으로 선택한다. 별도 예약/우선순위 저장 원장을 만들지 않는다.
