# DungeonStory.World.Research.Authoring

연구 카탈로그와 프로젝트 SO는 선행 연구, 해금할 시설·생산 레시피, 연구 속도 공식의 정의를 소유한다. 플레이 중 대기열과 연구 진척은 Research 모듈이 관리한다. 시설에 할당된 레시피와 카탈로그에 등록된 프로젝트만 해금 대상으로 참조한다.

samples는 품목 SO와 필요 수량으로 최초 등록에 필요한 표본 0..N개를 정의한다. 빈 목록은 표본 없는 연구다. 등록된 품목 resolver와 ResearchDefinition이 참조·수량·중복을 검증하며 제출 상태·소비는 런타임 소유다. 건설 저작의 재료 타입을 참조하지 않고 ResearchMaterialRequirement로 컴파일한다. 숨긴 sample/sampleCount는 Editor 일회성 이관 입력이며 sample 참조가 남아 있으면 런타임 컴파일을 거절한다.

ResearchStageSO/ResearchProgressionSO는 단계의 순서·진입 연구·소속 연구를 연결한다. 단계 진입 연구는 직전 단계에서 수행할 수 있어야 하며 순환·중복 소속·끊긴 참조를 거절한다. 연구의 stationTags와 materialSubmission은 연구대 역할·현장 제출 정책이며 특정 시설 ID를 해석하지 않는다.

stationTags는 조립부에서 전달한 등록 태그 resolver로 해석하며, 태그가 있는 연구에 resolver가 없거나 참조가 카탈로그에 없으면 컴파일을 거절한다.
