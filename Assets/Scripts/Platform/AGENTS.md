# DungeonStory.Platform

`DesktopFramePacing`이 Windows Player의 실행 옵션과 모니터 주사율에 맞춰 프레임 제한을 적용한다.

QA가 직접 프레임 한도를 선택하는 동안의 Suspend는 내부 검증 명령이며 Verification.Player에만 연결한다. 일반 Player 공개 API나 게임 시뮬레이션 조건으로 노출하지 않는다.

운영체제·디스플레이와 연동할 코드를 여기에 둔다. 월드의 배속과 시뮬레이션 틱은 Presentation과 Composition에서 연결한다.
