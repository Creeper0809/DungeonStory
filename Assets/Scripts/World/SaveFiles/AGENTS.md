# DungeonStory.World.SaveFiles

`GridSandboxSaveFile`은 저장 파일을 읽고 쓰며, `GridWorldPersistence`는 일반 저장과 씬 재로드를 위한 월드 생성·복원 진입점을 제공한다.

월드 체크포인트의 복원 순서와 버전은 Persistence에 둔다. 파일을 읽은 뒤에는 각 도메인의 복원 결과를 호출자에게 전달한다.

DemoSaveFile은 기존 데모 파일을 읽기 전용으로 열고, 별도 .run 파일에 시작 기록과 현재 체크포인트를 함께 보관한다. 덮어쓰기 전 직전 파일과 임시 파일을 호출자의 월드 복원 절차로 검증하고 정상본 한 개를 .bak에 남긴다.

GridSandboxSaveData의 hasStockDisplay가 있는 저장은 stockPins에 고정 순서대로 물품 ID를, expandedStockGroups에 펼친 분류 키를 저장한다. 이전 저장은 새 게임의 초기 표시를 적용하고, 직접 비운 즐겨찾기는 빈 상태로 복원한다. 실제 재고 수량은 월드에서 다시 읽는다.
