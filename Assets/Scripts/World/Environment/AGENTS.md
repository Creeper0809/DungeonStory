# DungeonStory.World.Grid

이 폴더는 `.asmref`로 [DungeonStory.World.Grid 어셈블리](../Spatial/AGENTS.md)에 속한다. 수정할 때 링크된 모듈 지침을 따른다.

실내 열원은 `RoomHeatSources`가 입력 셀을 방에 연결해 누적한다. 방이 갈라지거나 합쳐지면 열원 연결을 다시 구한다. 방 온도와 아직 반영하지 않은 열량은 `RoomTemperatureSystem`이 방 부피에 맞춰 함께 재분배한다.
