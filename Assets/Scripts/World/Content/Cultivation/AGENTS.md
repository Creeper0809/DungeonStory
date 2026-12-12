# DungeonStory.World.Cultivation.Authoring

작물·생장 규칙·재배 슬롯 SO를 불변 Cultivation 정의로 컴파일한다. 품목·환경 채널·작업 공식은 조립부의 타입별 resolver로 확인하며, 사이트는 등록된 시설과 카탈로그 작물만 참조한다. 슬롯 위치는 시설 footprint 안에 있어야 한다.

생장·수분·작업·예약·실물 재고는 런타임 소유자에 둔다. 이 어셈블리는 Runtime Cultivation과 Facilities를 참조하며 이들로부터 역참조하지 않는다.

채널·수분 규칙 SO는 성장 배율, 추가 수분 소모, 손상/회복 중 결과를 고른다. 음수는 손상 회복에서만 허용한다. 같은 규칙으로 온도·빛·가스 등 등록 채널을 연결하며 콘텐츠 ID 분기를 추가하지 않는다. Inspector 값은 Plot의 현재 상태를 직접 바꾸지 않는다.

작물의 requiredResearch는 ResearchProjectSO를 직접 참조하며 조립부에서 연구 카탈로그 등록을 확인한다. 런타임에는 안정 키와 표시명만 전달한다. Cultivation.Authoring → Research.Authoring 단방향 의존이며 재배 런타임은 연구 구현에 의존하지 않는다.

작물 SO의 waterItem은 운반 가능한 관수 물품이며 pipeWater는 배관 유체다. pipeWater 미지정인 기존 에셋은 waterItem을 배관 유체로도 사용한다. 새 원수 콘텐츠는 두 참조를 명시한다.
