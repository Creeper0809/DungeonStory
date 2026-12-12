# DungeonStory.World.Presentation

이 폴더는 `.asmref`로 [DungeonStory.World.Presentation 어셈블리](../Presentation/AGENTS.md)에 속한다. 수정할 때 링크된 모듈 지침을 따른다.

LocalTerrainProfileSO의 생성 프로필·물/자원 정의 컴파일은 Composition으로 이동했다. GridDefinitionSO는 기존 직렬화 필드/외형 참조를 유지하고 생성 입력을 LocalWorldFactory에 전달한다. Authoring namespace와 기존 MonoScript GUID는 보존한다.
