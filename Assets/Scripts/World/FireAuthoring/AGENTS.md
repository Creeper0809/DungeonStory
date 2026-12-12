# DungeonStory.World.Fire.Authoring

`CombustionProfileSO`는 안정 ID와 연료·점화·연소·열·연기·소화 계수 및 접촉 피해율·연소 지속 시간의 불변 작성 정의를 소유한다. `Compile()`은 공유 ID 규칙과 Fire의 정의 생성자로 검증한 `FireMaterialDefinition`을 반환한다.

현재 연료·불 세기·점화 누적·예약·RNG 상태는 SO에 보관하지 않는다. 연소 실행과 저장은 Fire가, 실제 물 소비와 업무 예약은 각 소유 모듈이 맡는다.

CombustionProfileSO는 EnvironmentChannelSO의 타입 참조로 방출 가스를 지정한다. 양수 배출에는 가스 정의가 필요하고, 시설 조립 시 해당 월드 카탈로그에 등록된 동일 SO인지 검증한다. 가스 런타임 생성이나 상태는 소유하지 않는다.
