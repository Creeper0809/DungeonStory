# DungeonStory.World.Facilities

FacilityBlueprintSO.showInBuildMenu는 신규 건설 목록의 표시 정의만 소유한다. 숨겨도 정의 등록·기존 시설·저장 복원은 유지하며 UI는 Composition의 건설용 표시 조회를 사용한다. 기존 시설명 조회나 제작 기능을 표시 여부로 제거하지 않는다.

이 폴더는 `.asmref`로 [DungeonStory.World.Facilities 어셈블리](../../Industry/AGENTS.md)에 속한다. 수정할 때 링크된 모듈 지침을 따른다.

`FacilityProductionPlanSO`는 같은 시설에 등록한 레시피의 자동 보충 시작·목표 수량과 재고 집계 범위를 작성한다. 레시피를 자동으로 추가하지 않으며 계획의 가변 상태와 예약은 기존 Production 실행 경로가 관리한다.


FacilityExtractionSO가 해당 지점과 생산 레시피를 함께 참조한다. 같은 레시피를 시설 기능 목록에 별도로 중복 등록하지 않는다. 펌프는 FacilityLiquidTransferSO, 침수 허용과 재개 수심은 FacilityImmersionConditionSO로 조립한다.

ResourceSiteDefinitionSO는 이 어셈블리의 작성 정의이며 네임스페이스는 ResourceSites를 사용한다. ResourceSites 실행 어셈블리는 Grid만 참조하고 콘텐츠 SO에 의존하지 않는다.

FacilityBlueprintSO.allowsWaterPlacement는 신규 배치 시 동적 수면 점유를 허용하는 불변 정의다. 기본값은 false이며 침수 내성과 별개다. 정적 DeepWater 지형, 지지·점유·자원 검사는 그대로 적용한다.

Facilities에서 Editor 에셋 작성기가 실제 생성하는 FacilityEmissionTrigger, FacilityPrisonSO/CoreSO/TurretSO/DurabilitySO/SprinklerSO는 불변 콘텐츠 작성 계약으로 공개한다. 직렬화 필드는 private, Apply와 가변 FacilityNode/재고 실행은 internal을 유지한다. 에셋 도구에 runtime 구현 friend를 다시 주지 않는다.

FacilityInteractionSO.interactionKey는 시설 안에서 상호작용을 식별하는 필수 안정 키다. 종류와 기능 배열 순서를 바꿔도 유지하며, 빈 값·공백·콜론은 컴파일에서 거절한다. 기존 직접 C# 생성자의 null 키는 종류 이름을 사용하는 명시적 호환 경로이며 SO의 누락 키를 자동으로 채우지 않는다.

FacilityDiningSO는 식사 기능의 명시적 선택을 FacilityFeatures.DiningService로 전달한다. Blueprint가 이를 불변 FacilityDefinition으로 컴파일하며, 같은 시설에 Dining SO를 중복 연결하면 거절한다. 재고·좌석 예약·주문 진행은 기존 실행 소유자에 유지한다.

FacilityKitchenSO.preparesFood는 현장 조리 여부를 선택한다. false인 배식대는 양수 servingTargets와 완성 음식 재고·좌석을 사용하고 조리 원료 예약·조리 작업은 제공하지 않는다. 메뉴가 참조하는 레시피는 완성 품목·식사·가격·연구 관계에 재사용한다. 조리대의 일반 제작 레시피와 보충 계획은 같은 기존 제작 기능으로 별도 조립한다.

FacilityRecipeSO.OrderKey는 실제 계획 조립자가 타입이 맞는 레시피 참조를 안정된 주문 키로 변환하는 읽기 전용 계약이다. 레시피 입력·진척·예약에 대한 쓰기 권한은 열지 않는다.

카탈로그에서 켠 FacilityDurabilityDefaults는 공사 단계 전체의 자재별 수량과 방어·생산·보관 등 시설 기능에서 기본 최대 내구도를 계산한다. 개별 FacilityDurabilitySO와 던전석 체력이 우선한다. 혼합 자재의 연소 설정은 카탈로그 순서상 첫 번째 가연 자재를 쓰며 시설의 명시적 연소 설정을 유지한다.
