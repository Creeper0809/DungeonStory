# DungeonStory.World.Defense.Authoring

`DefenseSensorSO`, `DefenseAttackSO`, `RaidObjectiveSO` 등으로 감시 범위·발동 조건·공격 대상·침공 목표를 조립한다.

같은 기능의 범위나 효과 값이 다른 방어시설은 에셋으로 만든다. 침공별 진행 상태와 재진입 때의 발동 판정은 Defense에 둔다.

ScoutRaidObjectiveSO는 실제 현지 진입 뒤 수행할 정찰 관측 시간을 기존 RaidObjectiveSO의 windup으로 작성한다. 핵이 있는 본거지를 대상으로 선택하지만 핵 피해와 물품 출고를 수행하지 않는다. 실제 외곽 진입·관측·철수·중복 사건 방지는 Defense가 소유하며, SO에 관측 결과나 보고 상태를 저장하지 않는다.

`TrapFrameSO`는 가변 슬롯·질량/출력 예산·재무장 시간·허용 정책·충전물 목록을 불변 `TrapFrameDefinition`으로 컴파일한다. `TrapPayloadSO`는 실제 `WorldItemSO`의 질량·개별 실물 여부와 공유 `WeaponMaterialSO`를 참조하며 소비·회수·재사용 정책과 효과를 조립한다. `TrapEffectSO`의 타격·열·채널·상태 구현은 해당 실행 전략을 선택한다. 직접 대상 상태는 Combat의 허용된 `AmmunitionEffects`를 사용한다.

SO에는 선택된 인물·재고·무장·쿨다운을 저장하지 않는다. `DefenseAreaSO`·`DefenseTriggerSO`·`DefenseTargetSO`는 기존 정책을 재사용하며 자격은 `DefenseEligibilitySO`로 분리한다. 실제 인물의 적대/통과 허가 사실은 소유자가 제공한다.

`TrapIgnitionEffectSO`는 셀의 등록된 가연성 대상에 전달할 점화 노출량만 정의한다. 점화 임계값·남은 연료·열과 연기는 Fire가 소유하며, 발동 전 노출 가능한 대상이 없으면 공급 물량을 확정하지 않는다.

InvaderBlueprintSO.siege는 SiegePlanPolicySO의 typed 공사 전략을 연결한다. SiegePlankSO는 기존 BoundaryConstructionSO의 바닥 프로필/내구를, SiegeExcavationSO는 등록 자원 정의를 참조한다. 장비/재료는 WorldItemSO로 작성하고 SO에서 출정 물량을 생성하지 않는다. 실제 지급은 출발지의 기존 실물 정책이 맡는다. Defense.Authoring은 이 typed 관계를 위해 Construction/Construction.Authoring을 참조한다.

InvaderEnvironmentSourceSO는 실제 등록 환경 채널·강도·반경·필수 착용 품목을 작성한다. InvaderBlueprintSO는 이 불변 목록을 컴파일하며 환경 채널 resolver를 받는다. 실제 착용/생존/현지 역할과 광원 수명은 Defense의 파생 source 조회와 기존 Environment 입력이 결정한다.

TrapBoundaryEffectSO.restoreOnRearm은 고정 기계 효과의 재무장 복귀를 작성한다. 설치 origin+offset을 사용하며 선택된 표적 위치에 다른 개구를 만들지 않는다. 개구/복귀의 성공 여부와 몸 점유는 기존 경계 명령을 따른다.

HostileCaptureSO는 병종에 선택하는 포획 기능으로 탐색 범위(cell)와 실제 운반 허용 질량(kg)을 작성한다. 무력화는 같은 병종의 실제 무기/공통 전투 효과를 사용하며 순간 포획·별도 피해 공식을 두지 않는다.

SiegePlanPolicySO.failureActions는 실패 후 실행 순서다. 현재 원거리 교전이 불가능할 때 뒤의 대기/철수를 선택하며, 목록은 반드시 대기 또는 철수로 끝나야 한다. SO에는 실패 메시지나 시도 상태를 저장하지 않는다.

공성 정책의 acceptExternalSupplies는 같은 출정대 배송을 받는 공사, supplyOtherSites는 동료 현장에 개인 실물을 배송하는 역할을 작성한다. 둘은 독립이며 actions가 비어 있는 공급 전용 병종도 허용한다. 실제 가용 보급·같은 출정 그룹·경로와 예약은 런타임 소유자가 검사한다.

SiegeActionSO의 recoveryMaterials/recoverySecondsPerCell은 선택적인 임시 구조물 회수 정의다. 각 회수 항목은 같은 시공 재료의 단위 수량을 초과할 수 없고, 빈 목록은 회수 미지원이다. 판자와 등반에서 사용하며 굴착에 회수 입력이 있으면 거절한다.
