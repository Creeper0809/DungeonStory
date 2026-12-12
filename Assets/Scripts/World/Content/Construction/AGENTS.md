# DungeonStory.World.Construction.Authoring

`BuildConditionSO`와 `ConstructionStageSO` 등으로 배치 조건, 단계별 자재·기술, 채집 자원 정의를 작성한다.

SO는 여러 현장이 공유하는 설정이다. 납품된 자재와 현장 진척은 Construction이 설치 건별로 보관한다.

WorldHarvestSourceSO의 GenerationGroup은 초기 생성 밀도를 선택하는 불변 분류다. 나무/기타 자원 분류는 표시 원화에서 런타임 추론하지 않는다. 실제 노드·수량·채집 예약은 기존 Ground 모듈이 소유한다.

BoundaryConstructionSO는 벽·바닥·지붕·문의 단계별 건설 정의를 컴파일한다. 실제 자재 납품·진척·경계 변경은 Construction이 소유하며 빈 단계 목록은 거절한다. Editor의 EnsureBoundaryConstructionContent는 각 카탈로그에 등록된 자재를 사용해 누락된 기본 정의만 생성하고 기존 에셋 값과 GUID를 보존한다.

BoundaryConstructionSO의 connectsServices는 ClosedDoor 중문의 서비스 연결을 정의한다. 건설 단계·자재·기술은 기존 typed SO 관계로 작성하며, 방 분리와 환경 경계는 유지한다. 런타임 서비스 연결 판정은 Spatial/Construction의 계약을 따른다.

BoundaryConstructionSO는 필수 BoundaryPhysicsSO 참조로 닫힘/열림의 방 분리·공기·액체·열·빛 물성과 문 개구 높이를 작성한다. 물성은 경계 정의 ID를 가진 불변 Spatial.BoundaryProfile로 컴파일하며 실제 개폐·완공·복원 상태는 SO에 보관하지 않는다.

BoundaryConstructionSO의 hitPoints는 유한한 1 이상의 최대 내구도이며 BoundaryConstructionDefinition에 전달한다. 현재 내구도·파괴·수리 상태는 Construction이 소유하고 BoundaryPhysicsSO에는 내구도를 넣지 않는다.

BoundaryConstructionSO.doorAxis는 문의 수직/수평 배치 능력을 불변 BoundaryProfile.Axis로 컴파일한다. 수평문에는 일반 보행 접근 권한·서비스 연결을 작성하지 않으며 발동 권한은 실제 호출자가 맡는다.
