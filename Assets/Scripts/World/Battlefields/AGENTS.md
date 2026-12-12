# DungeonStory.World.Battlefields

전장 배치의 불변 지형 정의와 실제 전장 그리드를 소유한다. 요새와 평지 전장은 같은 BattlefieldMap의 경로·시야·이동 비용을 사용한다. 성문 작업량, 점령 목표, 여행과 출정·귀환 규칙은 각 임무 소유자에게 남긴다.

BattlefieldLayout은 셀·경계·이동 링크·보행 가능 칸·엄폐 칸을 복사해 읽기 전용으로 제공한다. BattlefieldMap은 WorldGridSimulation과 NavigationService를 내부에 보관하고 조회용 Grid와 좁은 문 개방 명령만 공개한다. 지형 정의와 가변 문 상태를 혼합하지 않는다.

전장의 인물은 원래 ActorId를 사용하며 몸·욕구·역할 행동의 권위는 Actors와 Residents에 둔다. 지형 계층에 신체 복제, 임무별 공격 분기, 저장 DTO나 성문·점령 목표를 추가하지 않는다.

FieldBattleDefinition과 BattlefieldSimulation은 평지 교전의 배치·철수·공격 진행을 소유한다. IBattlefieldCharacters로 원래 신체·욕구·역할 판정을 호출하며 별도 HP를 저장하지 않는다. BattlefieldWalker와 Tactics의 StrikeCadence는 요새의 대원·초소도 함께 사용한다. 화면에는 IBattlefieldQuery의 읽기 전용 조회만 전달하고 Configure/Advance/Restore는 조립·저장 담당만 받는다.

종료된 전장의 지형 정의 연결은 개인 일지의 장소 검증을 위해 보존한다. active session이 종료돼도 장소 ID를 다른 지형으로 재사용하지 않는다. 저장 복원 시 로그 장소는 Battlefields가 등록된 전장 정의의 보행 칸인지 확인하고, 전체 전장 저장도 검증한 뒤 적용한다.

무기 장착자는 ICharacterArmament에서 같은 캐릭터의 공격 간격·부위 피해·사거리를 읽고 현재 그리드의 시야를 검사한다. 장비가 없는 인물은 기존 전장 기본 공격을 유지한다. 실제 상처와 보호구 효과는 원래 신체 명령에서 확정한다.

전장의 무장 인물은 주입된 ICharacterWeaponUse로 같은 탄약/명중/신체 피해 절차를 실행한다. 위치·LOS·표적 선택·밀기/당기기는 이 전장이 소유한다. 기존 비무장 공격 규칙은 별도 정상 경로로 유지한다.

개인 무기는 Tactics의 EngagementExecutor/EngagementPosition을 사용하며 사격 가능한 거리 구간과 선택한 사격 위치를 공유한다. 위치의 실제 경로·완료는 기존 BattlefieldWalker가 처리한다.

플레이어 조회는 BattlefieldSimulation.Query의 비공개 IBattlefieldQuery 객체로 전달한다. 조회 객체를 실제 실행·저장 소유자로 형변환할 수 없어야 한다.

평지 교전의 사격 위치도 TryReadEngagementWeapon으로 준비할 정의를 조회한다. 실제 착용 상태와 교체 진척을 전장에 복제하지 않는다.
