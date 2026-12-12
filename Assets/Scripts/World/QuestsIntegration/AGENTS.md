# DungeonStory.World.Quests.Integration

퀘스트 SO와 기존 게임 결과·조회·명령의 연결을 소유한다. SO는 불변 작성 자료이며 구독·누적 입력은 월드별 QuestCampaign에 둔다. Quests가 단계·기한·보상 지급 상태를 소유하고 Facilities가 방 구성과 실물 배치를 판정한다. 기존 도메인은 이 모듈이나 Quests를 참조하지 않는다.

생산·건설·답사·납품 알림은 확정된 수량만 전달한다. 구독은 현재 목표 수명에 맞춰 해제하고 사건에서 다른 게임 명령을 실행하지 않는다. 보상은 소유자의 원자적 명령에 위임하며 UI에는 Commands/Query만 전달한다. 조립용 실행 핸들은 프레임 진행·체크포인트·정의 연결에만 사용한다.

조건은 주민 존재·실제 연구 완료·퀘스트 완료·재고·방 구성을 각각 소유자의 조회로 판정한다. 논리 그룹은 컴파일 중 활성 경로로 순환 참조를 거절한다. HoldConditionObjectiveSO의 Required는 게임 시간(초)이며 조건이 풀리면 누적 시간을 초기화한다. 시간 만료는 ScheduleEvaluation으로 예약하고 조건 변경은 기존 월드 revision의 RequestAllEvaluations로 알린다. 유지 시간의 저장 값은 Quests가 소유하고 바인딩 런타임은 복원 훅으로 그 값을 이어받는다.

QuestDefinitionSO는 QuestTargetSlotSO 관계를 등록하고 목표·조건·보상은 해당 슬롯을 선택한다. 슬롯은 key·label·ownerKind를 정의하며 미등록 관계와 다른 종류의 소유자 선택은 컴파일 때 거절한다. 공통 scoped factory가 기존 실행기에 해당 인스턴스를 TargetKey로 전달한다. 기본 target 슬롯과 이전 단일 대상 제안 API는 호환되며, 명시적 슬롯 제안은 서로 다른 시설·계약·거점·보상 창고를 따로 지정한다. UI는 슬롯의 종류별 실제 읽기 목록을 사용한다.
