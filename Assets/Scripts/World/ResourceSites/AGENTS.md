# DungeonStory.World.ResourceSites

ResourceSiteSystem은 지점의 안정 ID·위치·불변 정의·소수 단위 잔여와 가동 위상을 소유한다. 추출된 재고나 생산 큐를 보유하지 않는다. Facilities가 같은 논리 단계의 활성 추출 요청을 한 번 모아 Allocate에 전달하며, ResourceSites는 지점별 유한 처리량을 비례 배분한다. 사용하지 않은 처리량은 적립하지 않는다.

Composition은 공급원 배출과 다른 모듈의 실행 순서만 조정한다. EmitSources는 수신자가 수락한 물만 생성하며 정의된 국소 수심을 넘지 않는다. Capture/Restore는 지점·소수 잔여·위상을 보존하고 전체 후보를 검증한 뒤 교체한다. 생산 진행·예약·완성 재고는 기존 Production/Inventory 소유자에 남긴다.

PumpOnlyLiquid 지점은 자동 배출하지 않으며 기존 Allocate의 지점별 처리량만 제공한다. EmitsLiquid와 동시에 설정할 수 없다. 펌프의 전력·탱크 용량·소수 잔여는 Facilities가 소유한다. 기존 자동 배출 정의를 담은 저장은 원래 정의대로 복원한다.
