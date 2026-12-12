# DungeonStory.World.FacilityNetworks

`FacilityNetworkLayout`과 `FacilityConnections`가 회전한 포트의 위치·방향·매체를 대조해 전선·벨트·배관의 연결을 구하고 전력망을 갱신한다.

새 설비의 포트는 배치 정의로 표현한다. 연결된 벨트에서 어떤 품목을 배출할지, 탱크에서 얼마를 꺼낼지는 Facilities가 처리한다.

요청 전력은 FacilityNetworkNode.RequestedDemand로 읽고 정격 Network.Demand는 유지한다. 요청량은 0부터 정격까지이며 변경한 소유자는 MarkPowerChanged로 기존 회로의 재배분을 요청한다.
