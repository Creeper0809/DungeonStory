# DungeonStory.World.Verification.Player

QA 정의로 빌드하는 Player 시나리오·연속 촬영·프레임/GC 보고를 소유한다. Editor에서는 작성·검증 도구가 같은 시나리오를 조립할 수 있다. 일반 Player에서는 이 어셈블리를 컴파일하지 않는다. 네임스페이스와 이동한 스크립트의 GUID는 기존 호출·씬 참조를 보존한다.

게임 상태·재고·작업·경로는 기존 소유자의 실제 명령으로 처리한다. Presentation의 GridFrameTelemetry는 선택적 계측 훅과 읽기 전용 카운터만 제공하며 이 어셈블리를 참조하지 않는다. 시나리오·부하·GC 보고와 OS 추적은 여기에 둔다. ms 판정과 별도 GC 진단의 조건을 섞지 않는다.

WorldEquipmentSetup은 기존 실제 초기 장비 수령과 개별 물품 생성을 연결하는 검증 bootstrap이다. Composition의 제한된 friend 권한은 이 연결에만 사용하고 공개 계약 테스트 어셈블리에는 friend를 주지 않는다. 테스트는 공개 bootstrap과 실제 공개 게임 명령을 호출한다. 출고 예약·착용·저장 로직을 복제하거나 상태를 덮어쓰지 않는다.

통제 전투 성능 입력은 실제 RaiderSupplySO의 품목·인당 수량을 입장 시 한 번 개인 가방에 초기화한다. 기존 개인 재고의 등록/질량/용량 검사를 유지하며 장전·사격 소비는 일반 게임 코드가 처리한다. 이 초기화는 출발지 운송 증거로 세지 않고 TSV에 구분한다. 출발지 유한 재고와 Travel 운송은 별도의 실제 월드 공개 검사·Play에서 확인한다.

현재 원정 전용 GridSiegeBenchmark는 사용자 지시에 따라 기존 위치·구현으로 동결한다. 원정 기능·전용 UI·저장을 이 정리 범위로 확장하지 않는다.

-gridCombatComposition는 명시적으로 빌드된 DemoCatalog/실제 RaidRosterSO 입력 snapshot을 기존 주민100·침공200 시나리오에 연결한다. 기존 운영·전투 수용조건과 프레임/GC 통계는 그대로 사용한다. 편성의 작성 수량을 반복해200명을 입장시키며 명시 월드 seed 미사용·편성 원본·실제 첫 이동을 배속별 TSV에 기록한다. scripts-only 빌드는 seed Player의 씬/편성 snapshot을 유지하므로 편성 변경은 전체 빌드가 필요하다. 통제 부하이며 Demo 성장/전체 전투 조합의 증거로 확대하지 않는다.
