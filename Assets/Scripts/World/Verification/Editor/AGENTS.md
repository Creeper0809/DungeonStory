# DungeonStory.World.Verification.Editor

Editor 전용 실행 검증·프로파일 분석·fixture·내부 구현 테스트를 소유한다. 기존 DungeonStory.World.Editor namespace와 배치 진입점은 실제 실행 도구와 함께 유지한다. 에셋 작성/Inspector 도구는 World.Editor의 명령을 사용하며 이 모듈을 역참조하지 않는다.

Facilities·Workforce와 Editor 도구의 조건부 friend 권한은 이 어셈블리에서 필요한 내부 구현/화면 검사에 한정한다. World.Contracts.Tests 등 공개 계약 검사는 friend 권한 없이 유지한다. 검증 편의를 위해 도메인 public setter·가짜 결과·런타임 ID 예외를 추가하지 않는다.

GridSandboxVerification은 실제 Play와 연속 화면의 실행 진입점이다. WorldAuthoringVerification은 과거 에셋 생성+테스트 혼합 명령의 순서를 조정하고 작성 자체는 World.Editor에 남긴다. 격리 런처의 허용 진입점과 함께 변경한다.

메인 지정 Unity 담당자만 컴파일/import/Play를 실행한다. SOURCE_EDIT/UNITY_VERIFY를 겹치지 않는다. 도구·에셋/직렬화·테스트 지침은 루트와 World.Editor 가이드의 해당 책임 규칙을 따른다.

CombatCompositionPerformanceBuild는 선택한 실제 RaidRosterSO의 typed invader 참조와 수량을 읽어 QA 복사 씬의 불변 입력으로 컴파일한다. DUNGEONSTORY_QA_COMBAT_COMPOSITION=1과 명시 DUNGEONSTORY_QA_COMBAT_ROSTER가 필요하고 게임 콘텐츠 에셋은 변경하지 않는다.
