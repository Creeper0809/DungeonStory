# DungeonStory.World.SaveFiles

`GridSandboxSaveFile`은 저장 파일을 읽고 쓰며, `GridWorldPersistence`는 일반 저장과 씬 재로드를 위한 월드 생성·복원 진입점을 제공한다.

월드 체크포인트의 복원 순서와 버전은 Persistence에 둔다. 파일을 읽은 뒤에는 각 도메인의 복원 결과를 호출자에게 전달한다.
