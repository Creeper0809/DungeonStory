# DungeonStory.World.Runes.Authoring

[기질 회로 설계](../../../../../docs/dev/world-rune-circuit-design.md)에 따라 기질·문양·실물 재료·각인 정책·시작 지급 목록을 작성하고 불변 RuneCatalog로 컴파일한다. SO에 보유 목록, 누적 스택, 쿨다운, 인스턴스나 난수 상태를 저장하지 않는다. 월드별 상태와 명령은 Runes의 RuneWorkshopLedger가 맡는다.

조립부가 등록된 아이템·태그·환경 채널을 확인하는 resolver를 전달한다. 재료의 질량과 원래 태그는 WorldItemSO에서 읽는다. 전투 상태와 반응은 CombatReactionCatalogSO에서 확인하고 미리보기 힌트만 만든다. 반응의 실제 판정과 피해는 Combat이 소유한다.

문양 슬롯은 배열 인덱스로 참조한다. 부모가 -1인 슬롯이 루트이며 같은 부모의 자식은 배열의 위에서 아래 순서다. 시작 지급 목록은 같은 정의를 여러 번 참조할 수 있다. 데모 팩토리는 명시적으로 선택할 때만 사용한다.
