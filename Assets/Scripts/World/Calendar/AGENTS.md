# DungeonStory.World.Calendar

WorldCalendar가 월드의 달력 경과 시간을 소유한다. 하루 길이·계절 순서/일수·일조와 외기 주기는 불변 CalendarDefinition에서 읽는다. 배속은 호출자가 전달한 게임 초에 이미 반영되며 실제 시계나 별도 Update를 사용하지 않는다.

Composition만 Advance를 호출하고 UI/다른 모듈에는 CalendarReading 값만 전달한다. 계절 전이는 경과 시간에서 계산하며 인구·시설을 순회하지 않는다. 실내 열 전달·조명 전파·주민 수면 판정은 각 소유자에게 남긴다.

저장에는 정의와 누적 게임 초만 보존한다. 날짜·시각·기온·밝기는 재계산한다. v90 이전 저장은 달력이 없으므로 기존 고정 환경으로 이어지며 임의 날짜를 추측하지 않는다. 잘못된 새 체크포인트는 복원 전에 거절한다.

CalendarReading.DaylightHours는 현재 계절 사이를 보간한 일조 시간을 읽기 전용으로 전달한다. Presentation이 태양·달 궤도를 표시할 때 사용하며 새로운 시간 상태나 저장 필드를 만들지 않는다.
