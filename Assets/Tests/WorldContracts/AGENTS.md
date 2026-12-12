# DungeonStory.World.Contracts.Tests

새 월드 모듈의 공개 API를 통해 실제 호출자가 겪는 성공·거절·취소·복원 동작을 NUnit으로 검증한다.

예를 들어 주문 취소 후 다음 품목과 재고 수량을 공개 조회로 확인한다. 테스트용 setter, 리플렉션이나 `InternalsVisibleTo`로 내부 상태를 조작하지 않는다.
