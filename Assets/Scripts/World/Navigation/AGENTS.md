# DungeonStory.World.Grid

ForcedMotionProfile의 iceFrictionMultiplier는 실제 표면빙 피복률에 따른 강제 이동 감속 비율이다. 세 이동 소유자가 초기 결합한 읽기 전용 surface query를 ForcedMotionState.Advance에 전달한다. 결빙/해빙 원장은 Liquids가 소유하며 일반 보행 정책·경로 비용은 이 계약으로 바꾸지 않는다.

이 폴더는 `.asmref`로 [DungeonStory.World.Grid 어셈블리](../Spatial/AGENTS.md)에 속한다. 수정할 때 링크된 모듈 지침을 따른다.

WorkArea.ForBoundary는 벽·문·바닥·지붕의 시공 면을 위한 불변 접근 영역이다. 수직 경계 양쪽과 수평 경계 위·아래에서 StandingHeightCells 안에 닿는 발 위치를 열거하며, 후보와 도착 검사는 같은 규칙과 Navigation.CanOccupy의 전신·중간 경계 차단을 따른다. 목표 경계 자체를 건너가지 않고 가까운 면에서 작업하며 제외·지정 작업면 제한을 보존한다. 기존 셀·굴착 작업 영역의 후보는 유지한다.

수평 건설 경계는 완성 후에도 몸이 들어가는 발 위치만 허용한다. 경계 위/신체 높이만큼 아래와 위쪽 양옆에서 작업하며, 몸통을 가르는 중간 높이는 거절한다. 양옆 접근은 기존 CanReachAcross로 옆벽 차단을 확인한다.

TryPlanBoundaryPassage는 읽기 전용 IBoundaryPassagePlan으로 평지 수평 보행의 막힌 수직 경계만 가상 개방해 접근을 계획한다. 셀 점유·지지·천장·환경·통행 구역과 실제 신체 높이 검사는 유지하며, 하단 개구부 밖의 상부 장애물도 각각 허가와 비용이 필요하다. 추가 비용은 centisecond이고 음수 비용이나 Open이 아닌 대체 경계는 잘못된 계획 입력으로 거절한다.

BoundaryPassageRoute.Approach는 첫 장애물 직전까지 실제 통행 가능한 일반 경로다. 가상 간선은 검색 버퍼에만 보관하며 일반 경로 캐시나 역방향 검색에 넣지 않는다. 선택된 경로에 장애물이 없거나 목적지에 도달할 수 없으면 TryPlanBoundaryPassage는 false를 반환한다. 정상 경로 우선·문·벽 단계 선택, 실제 피해와 공격 시간은 호출자와 경계 상태 소유자가 처리한다. 외부 접근 가능성 조회도 같은 계획 계약을 사용하며 실제 문 권한을 바꾸지 않는다.

TryPlanEntrance는 실제 외곽 셀의 점유·환경·구역 자격을 확인한 뒤 수평 통과 계획과 같은 몸높이 helper로 첫 장애물과 추가 비용만 조회한다. 정상 진입이면 장애물은 null이고 비용은 0이다. 조회 중 세계 변경과 검색 재진입은 거절한다.

WorldEntrance.CanEnter/TryResolve는 개문 능력·권한·신체 높이가 맞는 닫힌 문도 읽기 전용으로 허용한다. 실제 입장 직전 TryEnter가 주입된 개문 명령을 호출하고 현재 열린 상태와 통행 조건을 재검사한다. 닫힌 문의 opener 누락·명령 거절·권한 상실은 false이며 입장으로 처리하지 않는다. 외부 접근 진행은 기존 StartOffset/Advance가 소유한다.

TraversalLink.OpeningWidth는 층간 계단의 개구 폭이며 기본 3, 양수만 허용한다. 시작열은 각 층 중심열에서 (폭-1)/2를 뺀 정수이고 정확히 폭만큼 열거한다. 기존 가장자리 링크는 유지하며 맵 밖 개구열만 생략한다. StairWidthCells는 이전 호출자의 기본 폭 상수로 보존한다.

Navigation.MapRoutes의 비용 상한 overload는 상한 미만의 실제 최단 경로만 담는 조회다. 없는 목적지는 상한 밖일 수도 있다. 기존 전체 조회는 유지한다. 작업 후보 비교는 기존 최선 비용을 전달하며 더 넓은 비용 범위가 필요하면 조회를 다시 만든다. 경로·점유·위험·권한과 원본 순서 동률 판정은 유지한다.

ForcedMotionState는 Grid의 충격·중력 적분과 진행 값 계약이다. 상태 인스턴스와 SavedForcedMotion은 역할별 이동 소유자가 보관하며 Grid는 신체 높이·열린 실제 경계·지지/수면만 조회한다. 강제 통과는 출입 권한·AI 구역 제한을 적용하지 않고 닫힌 경계를 통과하거나 문을 열지 않는다. ForcedMotionProfile은 작성된 중력·마찰·낙하 피해 문턱/상한의 불변 입력이며 피해 명령은 소유자 콜백으로 전달한다.

CanPlanStairLink는 제안 링크의 개구부만 신체 높이/계단 통과 검사에 전달하는 읽기 전용 계획 조회다. 등록 링크·stairOpenings·revision을 바꾸지 않으며 양끝 지지·환경과 기존 계단 전신/벽 sweep을 확인한다. 실제 링크 등록/시공은 기존 소유자 명령이 맡는다.

ForcedMotionProfile.VelocityChange는 충격량(kg·cell/s)을 실제 kg과 제어 저항으로 나눈 값(cell/s)을 작성된 속도 변화(cell/s)로 변환한다. 균일 샘플은 복사해 보관하고 구간을 선형 보간하며 마지막 샘플 이후에는 마지막 기울기를 연장한다. 기존 직접 생성 계약의 미지정 곡선은 항등 변환이다. 정상 보행에는 적용하지 않는다.

TryReadPlannedWalkCost/TryReadPlannedStairCost는 제안 시공을 통과하는 실제 이동비용을 기존 신체·경계·환경 규칙으로 조회한다. TryPlanTerrainPassage는 같은 경로 검색기에 ITerrainPassagePlan의 합법 굴착 셀과 작업비용을 전달하며, 첫 실제 작업면의 접근 경로와 전체 통로 비용/필요 셀만 반환한다. 미굴착 가상 경로는 실행 경로로 등록하지 않는다.

충격·운반 해제·링크 상실의 foot anchor는 round(X)/floor(Y)를 공유한다. 실제 X/Y를 유지한 채 역할 소유자가 같은 anchor로 논리 위치를 인계해 자연턱 중간의 저장/착지가 출발 층으로 되감기지 않게 한다. 분수 Y는 추가 머리 셀과 경계를 포함해 신체 통과를 검사한다. 물착수는 기존 ITraversalMedium의 실제 수면과 이어진 수심을 읽고 SO의 완충 높이·속도 잔류율을 적용한다. waterLandingApplied는 같은 낙하 episode의 후속 침강/바닥 도달 및 복원에서 피해를 재적용하지 않도록 저장한다. 수영 가능자는 기존 수면 점유 anchor에서 정상 이동으로 돌아가며, 수영 불가/쓰러진 몸의 침강과 기존 잠김 노출은 유지한다.
