# 같은 캐릭터와 시설이 서로 다른 규칙을 쓰는 곳

2026-11-23 새 World 작업 트리 기준. 직전 감사 10건을 반영한 뒤, 같은 행동을 하는 두 호출자를 짝지어 조사했다. 본거지 주민·원정 주민·요새 경비·고객·침략병의 보행·욕구·섭취·피격·기록과, 식탁·연구대·가공기·주방·교도 작업장의 경로 선택·가동 조건을 추적했다. 아래 반례는 현재 소스에서 도출한 입력이다. 이번 조사는 정적 검토이며 Unity 재현 횟수나 발생 빈도를 뜻하지 않는다.

![같은 행동에서 갈라지는 세 호출 경로](diagrams/world-character-facility-parity-20261123.png)

## 8개 항목의 수정 결과

| 범위 | 현재 코드에서 규칙을 맡는 곳 |
|---|---|
| 1. 보행 | Actors의 `WorldActor.Walking`이 부위 손상·쓰러짐·자율성을 반영한다. 주민·경비·원정대는 이 값을 각자 이동하는 지형과 경로에 적용한다. |
| 2–3. 욕구와 수면 | Residents가 욕구 시간을 진행한다. 본거지와 원정은 각자 맡은 인원의 실제 활동을 전달한다. 경비가 침상에서 쉬는 동안에는 작업 소모를 적용하지 않는다. |
| 4. 섭취 활동 | Residents가 같은 품목에 맞는 섭취 활동을 평가한다. 병상·방문자의 긴급한 섭취는 욕구 긴급도를 따르고, 동점은 활동 ID로 결정한다. |
| 5. 식당 정산 | Shops는 주문에 선택한 섭취 활동을 보관한다. 실제 섭취에 성공해야 매출을 확정한다. 준비된 음식의 섭취가 실패하면 반환한다. 이미 배부른 손님도 먹을 수 있는 음식을 주문할 수 있다. |
| 6. 식탁 | Shops가 캐릭터별 실제 접근 경로 비용으로 식탁을 비교한다. 경로를 계획한 쪽이 위험한 장소와 접근 권한도 검사한다. |
| 7. 장소 기록 | 성문을 연 대원의 일지에는 요새 ID와 레버 셀을 함께 저장한다. 출발과 귀환은 본거지 좌표로 기록한다. |
| 8. 연구대 | Industry가 현재 전력 공급을 반영한 가용 작업률을 반환한다. Research는 실제로 적립한 연구량만 숙련 기여로 보낸다. |

## 수정 전 감사에서 확인한 경로

| 항목 | 같은 입력으로 비교하면 | 규칙을 맡길 곳과 확인할 반례 |
|---|---|---|
| **1. 본거지·공성의 보행** | 본거지 주민은 이동 자율성과 신체 보행값을 쓰고, 같은 전장의 수비병도 신체 보행값을 받는다. 원정대는 쓰러짐을 따로 검사한 뒤 부상자는 0.8, 그 외에는 1을 이동 누적 시간에 곱한다. 다리 손상이 다른 두 부상자의 보행 차이가 원정에서 사라진다. [주민 이동](../../Assets/Scripts/World/Construction/WorkerNavigation.cs#L78) · [경비 이동](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L220) · [원정 이동](../../Assets/Scripts/World/Expeditions/SiegeMember.cs#L44) | Actors가 유효 보행 능력을 제공하고 각 장소는 지형·명령·경로만 적용한다. 같은 주민의 출정 전후 보행값과 개문·철수 이동을 비교한다. |
| **2. 원정 중 허기·피로** | 출정하면 주민을 욕구 갱신 목록에서 빼고 원정 명단에 넣는다. 공성에서 이동하고 싸워도 원정대에 욕구 시간을 전달하는 경로가 없다. 맞은편 요새 경비는 현장에서 욕구 시간이 흐른다. [출정 전환](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L189) · [주민 욕구 틱](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L393) · [경비 욕구 틱](../../Assets/Scripts/World/Composition/FortressCharacters.cs#L42) | Residents가 욕구 시간을 소유하고 현재 장소에서 경과 시간과 실제 활동을 전달한다. 출정·저장·귀환을 걸쳐 한 구간에 한 번만 진행되는지 본다. |
| **3. 수면 중 작업 소모** | 경비는 의식이 있으면 수면 중에도 작업 중으로 계산한다. 본거지 주민은 실제 작업 배정과 일시정지 여부를 본다. 수면 회복은 공유하지만 작업 시 추가 소모가 있는 욕구는 서로 다르게 변한다. [경비 입력](../../Assets/Scripts/World/Composition/FortressCharacters.cs#L42) · [침대에서 회복](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L156) · [주민 입력](../../Assets/Scripts/World/Residents/ResidentRoutine.cs#L215) · [감소율](../../Assets/Scripts/World/Residents/ResidentNeeds.cs#L117) | 행동 실행자가 현재 활동을 보고하고 Residents가 감소율을 적용한다. 같은 초기 욕구와 회복량에서 실제 수면 구간을 비교한다. |
| **4. 같은 음식을 고른 이유와 실제 효과** | 방문자에게 지금 필요한 품목인지 물을 때는 해당 욕구가 급한 활동을 찾는다. 실제 섭취할 때는 급한지를 빼고 배열 처음부터 다시 찾는다. 한 품목이 두 활동에 맞고 두 번째 욕구만 부족하면 두 번째 때문에 먹고 첫 번째 효과를 적용할 수 있다. 병상 간병은 같은 품목에 맞는 활동 중 긴급도를 비교한다. [선택과 섭취](../../Assets/Scripts/World/Residents/ResidentRoleDecisions.cs#L25) · [첫 일치 반환](../../Assets/Scripts/World/Residents/ResidentRoleDecisions.cs#L70) · [간병 선택](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L246) | Residents가 선택한 섭취 활동을 완료 시점까지 식별하고 완료 시 가용성을 다시 확인한다. 두 활동의 SO 등록 순서를 뒤집어 결과를 비교한다. |
| **5. 식당 식사와 구입품 섭취의 실패 처리** | 구입한 음식을 먹는 경로는 섭취 성공 뒤에만 소지품에서 지운다. 식당 경로는 같은 섭취 명령의 반환값을 버리고 음식 구매와 매출을 확정한다. 메뉴 정의는 결과 품목에 맞는 섭취 활동까지 요구하지 않는다. 그런 메뉴는 손님이 식사를 마쳐도 욕구 효과 없이 판매 완료될 수 있다. [구입품 섭취](../../Assets/Scripts/World/Shops/ShopSystem.cs#L582) · [식당 정산](../../Assets/Scripts/World/Shops/RestaurantService.cs#L547) · [메뉴 검증](../../Assets/Scripts/World/Content/Facilities/DiningMenuSO.cs#L21) | Shops는 결제를, Residents는 섭취 결과를 소유한다. 욕구 효과 없는 메뉴가 허용되는지 명시하고, 먹을 수 없는 메뉴와 효과 없이 먹는 메뉴를 구별한다. |
| **6. 같은 식당의 식탁 거리** | 고객은 식탁까지 실제 경로 비용을 비교한다. 주민은 맨해튼 거리로 정렬한 뒤 도달 가능 여부만 본다. 같은 가격·같은 메뉴에서 벽 너머 가까운 식탁까지 12걸음, 같은 복도의 다른 식탁까지 5걸음이면 주민이 더 먼 길을 택할 수 있다. [공통 예약 함수 안의 두 기준](../../Assets/Scripts/World/Shops/RestaurantService.cs#L381) · [주민이 경로 비용을 버리는 호출](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L872) · [비용을 제공하는 계약](../../Assets/Scripts/World/Residents/ResidentWorkContracts.cs#L45) | 이동 조건은 캐릭터별로 두고 식탁 선택에 해당 캐릭터의 실제 경로 비용을 준다. 맨해튼 거리는 비싼 경로 조회를 줄이는 하한으로 활용할 수 있다. |
| **7. 현장 사건의 장소 기록** | 원정대가 레버에서 성문을 열 때 일지에는 문자열만 전달한다. 기록자는 본거지 작업자의 좌표를 사용하고 요새 ID를 받지 않는다. 같은 요새에서 경비가 식사할 때는 요새 ID와 현장 좌표가 전달된다. [개문 사건](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs#L305) · [원정 기록](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L76) · [경비 식사](../../Assets/Scripts/World/Composition/FortressCharacters.cs#L68) | 발생 장소를 아는 Expeditions가 요새 ID와 실제 셀을 넘기고, Residents는 기존 일지 형식에 기록한다. 출발·개문·귀환 세 사건의 위치를 대조한다. |
| **8. 무전력 연구대** | 전력 소비와 연구 기능을 함께 등록할 수 있다. 가공기·교도 작업장은 공급 전력이 0이면 멈춘다. 연구대는 월드에 등록할 때 고정 작업률만 넘겨 연구자가 도착하면 정전 중에도 연구량을 더한다. [연구대 등록](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L286) · [월드 연결](../../Assets/Scripts/World/Composition/GridWorld.cs#L241) · [연구량 적립](../../Assets/Scripts/World/Research/ResearchSimulation.cs#L120) · [가공기](../../Assets/Scripts/World/Industry/FacilityNode.cs#L529) · [교도 작업장](../../Assets/Scripts/World/Industry/FacilityNode.cs#L397) | Industry가 해당 틱의 가용 작업량을 제공하고 Research는 실제 기여량만 적립한다. 무전력형 연구대, 전력형 연구대의 정전·복전을 같은 연구 과제로 비교한다. |

## 침략병의 피격과 포획

침략병도 주민과 같은 부위 손상·의식·보행 판정을 쓴다. 쓰러진 사람은 전장에 남고 포탑은 다른 표적을 찾는다. 포획하면 같은 신체를 감옥으로 옮긴다. v58 이전 저장의 HP는 구버전 호환에만 사용한다. [피격과 전리품 처리](../../Assets/Scripts/World/Defense/DefenseSystem.cs) · [신체 판정](../../Assets/Scripts/World/Actors/BodyPhysiologyRule.cs) · [포획](../../Assets/Scripts/World/Admissions/WorldAdmissions.cs)

## 장소별 진행 규칙

- **원정 중 자연 회복.** 출정 및 원격 경비 등록 시 본거지 회복 목록에서 빠진다. 같은 상처가 귀환·영입 후에는 다시 회복 대상으로 들어간다. 현 지침에 명시된 정책이다. 활성 요새에서도 자연 회복을 허용한다면 본거지 가스·병상 처리와 분리해 해당 장소에서 신체 시간을 진행해야 한다. [기존 정책](../../Assets/Scripts/World/Actors/AGENTS.md#L19) · [출정·귀환](../../Assets/Scripts/World/Actors/ActorPopulation.cs#L323) · [원격 경비와 영입](../../Assets/Scripts/World/Actors/ActorPopulation.Remote.cs#L30) · [생리 갱신](../../Assets/Scripts/World/Actors/ResidentBodySystem.cs#L155)

## 수정 전 Inspector에서 막혔던 조합 3곳

| 조합 | 현재 경계 | 확장할 때 보존할 사항 |
|---|---|---|
| 전력 소비 + 주방 | 주방과 전력 수요를 함께 정의하면 등록 단계에서 거절한다. [시설 정의](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L219) | 전기 조리대를 추가할 때 주문·뷔페에 같은 가용 작업량을 전달하고 정전 중 배치와 재료 예약을 유지한다. |
| 유체 재료 + 식당 메뉴 | 가공기는 유체를 소비할 수 있다. 같은 레시피를 메뉴로 컴파일하면 유체 사용을 거절한다. 병에 든 물처럼 수량형 아이템을 쓰는 경우와 다르다. [메뉴](../../Assets/Scripts/World/Content/Facilities/DiningMenuSO.cs#L22) · [가공](../../Assets/Scripts/World/Industry/FacilityNode.cs#L543) | 배관 물을 쓰는 요리를 허용할 때 배치 예약·취소·복원까지 물과 재료의 보존을 맞춘다. |
| 교도 작업 + 가동 중 배출 | 수감자가 실제 제작하는 경로가 따로 있다. 교도 작업만 있는 시설에 가동 중 열·연기를 붙이면 일반 가공·주방 기능 검사를 통과하지 못한다. [배출 조건](../../Assets/Scripts/World/Industry/FacilityDefinition.cs#L212) · [작업 진행](../../Assets/Scripts/World/Industry/FacilityNode.cs#L397) | 작업 시간을 실제로 수락한 생산자가 가동량을 보고한다. 대기 중과 정전 중은 0으로 유지한다. |

## 범위와 판단

직전 Unity 검사 15개는 당시 작성한 조건을 검증했다. 새로 확인한 쟁점은 복수 섭취 태그, 출정 전후 동일 인물, 우회 식탁, 전력형 연구대처럼 그 검사에 없던 조건이다. 새 어셈블리를 추가할 필요가 확인된 항목은 없다. 현재 경계에 실제 보행값·활동·경로 비용·가동량·장소처럼 잃어버린 정보를 전달하는 작업부터 할 수 있다.


## 후속 수정과 Unity 재현

아래 검사는 시설·주민·방문·원정의 공개 명령을 호출해 새 World를 진행한다. 물품·물과 침대의 점유는 실제 소유 모듈에서 확인했다. Unity Play에서 이번에 추가한 검사 16건과 기존 회귀 15건을 모두 통과했다.

| 변경 | 재현 결과 |
|---|---|
| 가공과 입고 예약 | 광석 1개를 주괴 2개로 바꾸는 무인 설비의 마지막 칸을 운반자가 예약했다. 연속·주문 모드 모두 기다렸고 예약을 취소하자 주괴가 정확히 2개 생겼다. |
| 수감자 욕구 | 포획한 동일 인물의 허기가 대기 중에도 줄었다. 노역 중에는 실제 작업한 시간만 작업 부하를 더했고 중간 저장 후에도 같은 계산이 이어졌다. |
| 역할 행동 | 장소가 실행할 수 있는 동작을 제시하면 역할 SO가 고른다. 고객은 접근 가능한 침대를 예약하고 도착한 뒤 잠을 잔다. 이동 중·수면 중 저장, 좌석 이중 예약 거절, 대피 시 해제를 검사했다. |
| 보행 | 주민·고객·침략병·호송은 한 걸음의 시간 예산과 경계 유효성을 같은 코드로 계산한다. 속도 0, 부분 이동, 도착 뒤 남은 시간, 새로 막힌 경계를 확인했다. 문 접근 권한·호송·도착 효과는 각 실행기가 맡는다. |
| 수면 선택 | 두 수면 활동의 긴급도 여유와 점수를 다르게 설정했다. 등록 순서를 뒤집어도 본거지 주민과 요새 경비는 모두 점수가 높은 활동을 선택했다. |
| 전기 주방 | 전력 수요가 설정된 뷔페는 전기가 없으면 조리가 진행되지 않는다. 연료 공급 뒤 진행 중 저장을 복원해 완성 접시 1개를 확인했다. 주문형 주방도 같은 공급률을 사용한다. |
| 배관수 메뉴 | 물만 쓰는 메뉴와 고체·물을 함께 쓰는 메뉴를 각각 검사했다. 예약된 물은 다른 출고가 사용할 수 없고 취소하면 반환되며 복원 뒤 완성 시 한 번만 소비된다. |
| 노역 열·가스 | 같은 작업장 SO에 열과 연기를 연결했다. 현장이 실제로 수락한 노역에만 두 출력이 반응했고 대기 시간은 배출로 누적되지 않았다. |

[공개 계약 실행 결과](../../Artifacts/QA/SharedGameplayRules/play03/parity.txt)

### QHD 방어 부하 비교

주민 100명·침략병 200명, 격리 데스크톱의 오프스크린 카메라에서 측정했다. 전체 프레임과 첫 게임 시간 180초의 단일 작업 틱을 각각 비교한다. 이전 값은 직전 빌드에서 같은 시나리오로 수집한 기록이다.

| 배속 | 프레임 p99 | 작업 틱 p99 | 수정 후 6.94ms 초과 프레임 |
|---|---:|---:|---:|
| 3배속 | 0.9635 → 0.9762ms | 1.1721 → 1.0087ms | 4 / 171,123 |
| 4배속 | 1.1113 → 1.1432ms | 0.7152 → 0.7556ms | 0 / 120,125 |
