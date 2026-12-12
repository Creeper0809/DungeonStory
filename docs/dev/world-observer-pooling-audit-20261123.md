# 새 월드의 옵저버·풀링·반복 비용 감사

2026-11-23 · 현재 작업 트리 · 새 월드

**22개 검토 지점**을 찾았다. 알림·명령 경계 4곳, Unity 오브젝트 재사용 후보 2곳, 조회 범위·작업 버퍼·메모리 수명 등 16곳이다. 한 지점은 실제 C# 실행으로 실패를 재현했다. 나머지는 호출 경로에서 확인한 설계 및 측정 후보다. 이전 [규칙 변경 감사 27건](world-rule-change-impact-audit-20261123.md)은 다른 질문을 다루므로 두 숫자를 합산하지 않는다.

**먼저 다룰 순서**는 재고 이동의 결과와 알림 실패를 구분하는 O01, 요새마다 보유하는 전체 월드 세 개의 메모리를 재는 B05, 공성 중 본거지 표시 비용을 재는 B16이다. 방어 틱에서는 B07의 표적 검사 횟수를 먼저 기록한다. 풀을 바로 넣어야 한다는 측정 결과가 나온 곳은 아직 없다.

## 실제로 재현한 재고 이동

현재 Inventory 어셈블리의 순수 C# 소스 7개를 컴파일하고 공개 API로 목재를 옮겼다. 매번 출발 창고에 3개, 도착 창고에 0개를 뒀다. 예외는 테스트 구독자가 의도적으로 던졌다.

| 조건 | 이동 뒤 출발 / 도착 | 호출 결과 | 전달된 통지 |
|---|---|---|---|
| 정상적으로 2개 이동 | 1 / 2 | 성공 | 양쪽 ContentsChanged, 이어 양쪽 Changed |
| 첫 ContentsChanged 구독자가 예외 발생 | 1 / 2 | 예외 | 출발 창고의 첫 통지만 전달 |
| 재고보다 많은 4개 요청 | 3 / 0 | 거절 | 0건 |

호출자가 예외를 이동 실패로 해석하면 이미 끝난 이동을 다시 시도할 수 있다. 시설 표시와 운송 쪽도 재고 변화를 구독하므로, 재고 소유자가 보장할 상태와 독립 소비자의 실패를 나눠야 한다. 현행 설치된 구독자가 플레이 도중 예외를 던졌다는 증거는 없다. 이 검사는 Unity 밖에서 실행했다. [실행 결과 JSON](../../Artifacts/QA/SharedRulesFollowup/inventory-observer-probe.json)

## 옵저버를 쓸 곳과 명령으로 남길 곳 · 4곳

| 항목 | 실제 호출 경로에서 보인 동작 | 바꿀 곳과 확인 조건 |
|---|---|---|
| **O01 재고 이동 통지** | 두 재고 수량을 바꾼 뒤 네 통지를 순서대로 호출한다. 첫 구독자가 예외를 던지면 이동은 끝났는데 호출자는 예외를 받고 뒤 통지는 누락된다. 아래에서 재현했다. [재고 이동](../../Assets/Scripts/World/Inventory/StockInventory.cs#L214) · [운송 구독자](../../Assets/Scripts/World/Industry/MaterialTransport.cs#L50) · [기존 재진입·오류 처리 예](../../Assets/Scripts/World/Construction/SettlementPlacements.cs#L83) | 후속 구독자 중 재고·운송 일관성에 필수인 처리부터 식별한다. 필수 처리는 명령 결과에 포함하고, 독립 통지는 실패를 기록하며 뒤 구독자에게도 전달한다. 재진입 시 순서와 이중 출고를 검사한다. |
| **O02 상단 인도와 대금 정산** | 화물을 소비하고 주문을 갱신한 뒤 인도 알림으로 대금을 정산한다. 그 뒤 별도 알림으로 주민 인도 기록을 남긴다. 정산은 거래 성립에 필수다. [인도 통지](../../Assets/Scripts/World/Construction/OutboundShipments.cs#L96) · [화물 소비](../../Assets/Scripts/World/Construction/OutboundShipments.cs#L222) · [정산](../../Assets/Scripts/World/Trade/CaravanMarket.cs#L134) | 정산 성공을 인도 절차 안에서 확인하고, 완료 사실을 로그·향후 업적에 알린다. 4개 인도 직후 저장·철수해도 정확히 4개분만 지급되는지, 기록 구독자 실패 시 재지급되는지 본다. 실제 플레이에서 대금 유실은 확인되지 않았다. |
| **O03 시설 설치·철거 통지** | 시설을 등록하는 도중 무기를 방어 모듈에, 창고를 운반 쪽에 알린다. 구독자는 단순 관람자가 아니며 통지 시점마다 완성된 시설 상태가 다르다. [설치](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L295) · [철거](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L361) · [조립](../../Assets/Scripts/World/Composition/GridWorld.cs#L301) | 필수 등록과 선택적 설치 완료 통지의 시점을 구분한다. 방어 겸 창고를 설치·철거·복원하며 방어 등록, 공급처, 연결망이 각각 한 번 반영되는지 본다. 복원 중 건설 완료 로그 재발행도 확인한다. |
| **O04 연구·조리·진료 완료의 추가 소비자** | 현재 월드 조립부가 완료 콜백을 연결한다. 수확·납품에는 이미 주민 기록을 붙이는 경로가 있다. 업적이나 소문이 늘면 각 호출자가 기록 소비자를 더 알게 될 수 있다. [콜백 조립](../../Assets/Scripts/World/Composition/GridWorld.cs#L242) · [기존 통지](../../Assets/Scripts/World/Composition/GridWorld.cs#L290) · [기록 소비](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L51) | 두 번째 소비자가 생기는 완료 사실에 한해 해당 모듈이 타입 있는 통지를 제공한다. 경험치나 결제처럼 완료의 일부인 변경은 원래 명령 안에 둔다. 복원 직후 완료 로그 중복을 검사한다. |

옵저버는 이미 끝난 일을 여러 소비자가 독립적으로 받아볼 때 결합도를 줄인다. 대금 정산이나 시설의 필수 등록을 단순 방송에 맡기면 성공의 의미가 구독 순서에 달린다. 월드에 귀속된 기존 이벤트와 구독 해제를 우선 사용한다. 새 전역 이벤트 버스나 틱마다 모든 엔티티가 발행하는 이벤트는 이 네 사례에 필요하지 않다.

## Unity 오브젝트 재사용 · 조건부 2곳

| 항목 | 실제 호출 경로에서 보인 동작 | 바꿀 곳과 확인 조건 |
|---|---|---|
| **P01 문 렌더러의 배치·제거 반복** | 문 개폐는 기존 SpriteRenderer를 사용한다. 배치나 겹침 상태가 바뀌어 Tilemap과 개별 렌더러 사이를 전환할 때 생성·파괴가 생긴다. [문 갱신](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs#L337) · [렌더러 수명](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs#L524) | 배치 편집을 반복하며 생성 건수와 메인 스레드 시간을 잰다. 비용이 크면 뷰 내부에 작은 상한을 두고 재사용한다. 반납 시 부모·정렬·좌우 반전·변환·스프라이트를 초기화한다. |
| **P02 가스 오버레이 타일 수명** | 비활성화나 맵 크기 변경 시 타일·메시·텍스처를 해제하고 다시 필요할 때 만든다. 같은 크기에서 표시 채널만 바꾸면 기존 타일을 쓴다. [생성](../../Assets/Scripts/World/Presentation/GridGasOverlay.cs#L79) · [해제](../../Assets/Scripts/World/Presentation/GridGasOverlay.cs#L111) · [타일 자원](../../Assets/Scripts/World/Presentation/GridGasOverlay.cs#L174) | 실제 조작에서 비활성화·재생성이 반복되는지부터 센다. 반복 사용 시 같은 뷰와 크기에 한해 제한적으로 보관하고 최고 네이티브 메모리를 비교한다. 채널 전환만 일어나는 경우는 현행 유지. |

## 버퍼·탐색·화면 갱신·상주 메모리 · 16곳

| 항목 | 실제 호출 경로에서 보인 동작 | 바꿀 곳과 확인 조건 |
|---|---|---|
| **B01 의료 물자 운반 후보** | 구조·간병 자재를 구할 때 공급처와 접근 칸을 짝지은 목록 두 개를 매번 만든다. 부족해서 배정에 실패하는 경우도 목록을 만든다. [공급처 열거](../../Assets/Scripts/World/MedicalCare/CareSupplyTrip.cs#L42) · [구조](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs#L192) · [간병](../../Assets/Scripts/World/MedicalCare/BedsideNursing.cs#L40) | 의료 일감 선택 호출이 끝날 때 비울 수 있는 두 작업 버퍼를 재사용한다. 재진입 여부를 확인하고, 예약된 운반·물량은 버퍼 밖에 둔다. 자재 충분/부족 조건에서 시도 수와 할당 바이트를 잰다. |
| **B02 세 곳 이상 경유지 비교** | 양방향 탐색에 이미 서비스의 탐색 공간을 쓰지만, 후보가 셋 이상이면 비용 배열·집합을 새로 만든다. 같은 출발·경유·도착 비교에 반복된다. [경유지 비용](../../Assets/Scripts/World/Navigation/NavigationService.cs#L142) · [외부로 나가는 경로](../../Assets/Scripts/World/Navigation/NavigationService.cs#L187) | 탐색 한 건이 독점하는 후보 버퍼를 재사용할 수 있는지 확인한다. 단방향 길·같은 비용·도달 불가에서 선정 결과와 검색 횟수를 비교한다. 호출자에게 돌려준 경로는 보관 수명이 다르다. |
| **B03 식사 주문 시 조리사 탐색** | 주문자가 테이블 경로와 가능한 조리사를 찾는 함수를 넘긴다. 조리사 검사 시 주민 목록을 순회한다. [주문 한 건의 경로](../../Assets/Scripts/World/Residents/ResidentSystem.cs#L868) | 주방 수·실패 주문 수에 따라 검사한 주민 수와 콜백 할당을 잰다. 반복이 크면 같은 판단에서 허용 업무로 후보를 좁히고 실제 예약 직전에 다시 검사한다. 고정 배정·휴식·환자는 기존 판정을 따른다. |
| **B04 시설 환경 발생원 재조합** | 캐시가 맞으면 같은 결과를 쓴다. 출력이 바뀌면 모든 시설을 훑고, 양의 출력이 있을 때 외부 발생원을 목록에 복사한 뒤 결과를 고정한다. [전력·가공 후 조합](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L543) · [캐시 및 복사](../../Assets/Scripts/World/Industry/FacilityEnvironmentInputs.cs#L13) · [입력 소유](../../Assets/Scripts/World/Environment/EnvironmentModels.cs#L90) | 발생 기능이 있는 시설과 변경된 출력만 추적하고 조립 중인 목록을 재사용한다. 이미 공개된 입력은 그대로 보존한다. 수동 발생원, 정전, 열·가스 동시 출력에서 결과와 재조합 횟수를 확인한다. |
| **B05 요새별 전체 시뮬레이션 보유** | 요새 배치가 문 닫힘·열림 검사용 월드를 두 개 보유한다. 원정 지도가 요새별로 실제 월드를 하나 더 만든다. 세 객체 모두 방·온도·가스·조명·경로 서비스를 만든다. [검사용 두 월드](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L101) · [요새별 생성](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs#L57) · [실제 월드](../../Assets/Scripts/World/Expeditions/FortBattlefield.cs#L220) · [월드 하나의 구성](../../Assets/Scripts/World/Spatial/WorldGridSimulation.cs#L44) | 검사용 지형과 경로 질의만 가볍게 보유할 수 있는지 검토한다. 실제 문의 열림 상태는 요새마다 독립시킨다. 요새 수를 늘려 월드 생성 시간·상주 메모리·최초 진입 지연을 비교하고 일방향 길과 다중 성문의 접근 결과도 대조한다. |
| **B06 떠난 요새의 수비병 표시 정보** | 이전에 구성한 비활성 주둔지도 틱마다 수비병을 진행하고 모든 표시값을 다시 채운다. 공개 Guards는 현재 주둔지의 뷰를 돌려준다. 목록 자체는 재사용한다. [원격 주둔지 틱](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs#L226) · [표시 조회](../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs#L24) · [뷰 재작성](../../Assets/Scripts/World/Expeditions/FortGarrison.cs#L108) | 수비병의 신체·욕구·순찰은 계속 진행하고 표시 목록만 실제 소비 시점에 갱신한다. 지난 요새를 다시 방문하거나 저장 후 복원한 첫 화면과 상태가 일치하는지 본다. |
| **B07 포탑 표적·광역 피격 탐색** | 발사 가능한 포탑이 표적을 구할 때 침략병 목록을 순회한다. 범위 효과에서는 착탄 위치별로 추가 후보 검사가 있을 수 있다. 후보가 없는 포탑도 다음 틱에 다시 검사할 수 있다. [발동](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L403) · [표적·탄착](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L432) | 포탑 수와 적 배치를 바꿔 표적 검사 횟수·피해 처리 시간을 잰다. 밀집도가 높아 이득이 있으면 방·셀별 후보를 쓴다. 실제 좌표, 동점 ID, 진입 당 발동·광역 중첩의 원래 판정을 비교한다. |
| **B08 시설 표시의 갱신 범위** | 재고·좌석이나 상점 상태가 바뀌면 전체 표시기를 읽을 수 있다. 가동 revision도 시설 틱마다 갱신한다. 내용이 하나 달라져도 묶인 메시를 다시 채우는 경로가 있다. [가동 틱](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L553) · [조회와 메시 갱신](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L379) | 눈에 보이는 상태가 달라진 시설 ID를 한 프레임에 합친다. 시설 하나·대부분이 바뀌는 경우를 모두 비교해 묶음 렌더링 이득을 보존한다. 손에 든 상품과 벨트 보간도 확인한다. |
| **B09 열린 시설 상세 패널** | 패널의 닫힘 검사와 주기 제한은 이미 있다. 열린 의료·조리·제작 세부 화면은 품목·환자·진행 문구를 다시 만들거나 후보를 조회한다. [열림·주기 제한](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs#L1133) · [의료](../../Assets/Scripts/World/Presentation/GridMedicalPanel.cs#L40) · [식당](../../Assets/Scripts/World/Presentation/GridDiningPanel.cs#L78) · [제작](../../Assets/Scripts/World/Presentation/GridProductionPanel.cs#L154) | 선택된 시설의 목록·고정 설명과 계속 변하는 진행 표시를 구분한다. 열기/닫기와 환자·주문 변동을 섞어 텍스트 할당 및 최신성 비교. 실제 명령 시 자격을 다시 검사한다. |
| **B10 원정 명단 UI** | 열린 원정 패널은 주기적으로 명단을 다시 읽고 행을 갱신한다. 버튼은 이미 재사용한다. [주기](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs#L143) · [명단](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs#L534) · [기존 업무표](../../Assets/Scripts/World/Presentation/GridWorkBoard.cs#L86) | 같은 행 값에 UI 쓰기를 반복하는지 측정하고 바뀐 값만 설정한다. 100명 명단이 실제 화면을 넘어갈 때 보이는 행만 그리는 방법과 비교한다. 선택·스크롤·부상 상태 갱신을 확인한다. |
| **B11 선택한 칸의 환경 설명** | 다른 곳에서 환경 revision이 바뀌어도 선택한 한 칸의 방·채널을 조회하고 설명 문자열을 새로 만든다. [선택한 칸 갱신](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs#L571) | 선택 셀·방·실제 표시 정밀도의 값이 같으면 문자열 생성을 건너뛴다. 멀리 있는 가스 발생원과 선택한 방의 벽 철거를 각각 확인한다. |
| **B12 국소 가스 변화의 표시** | 채널 revision이 바뀌면 오버레이의 모든 타일을 방문하고 셀 표시값을 비교한다. 바뀐 타일만 업로드하는 최적화는 이미 있다. [타일 순회](../../Assets/Scripts/World/Presentation/GridGasOverlay.cs#L92) · [셀 비교·업로드](../../Assets/Scripts/World/Presentation/GridGasOverlay.cs#L187) | 일부 방에서만 확산할 때 검사 셀 수·업로드 수를 따로 잰다. 이득이 있으면 변화한 구역만 전달하되 값이 0이 된 마지막 셀과 맵 전체가 바뀌는 경우도 갱신한다. |
| **B13 사건 목격자와 소문** | 목격자가 필요한 소문을 만들 때 주민 목록을 읽고 거리·시야를 판정한다. 사건이 드물면 기존 순회의 유지 비용이 작다. [목격자 선택](../../Assets/Scripts/World/Residents/ResidentObservations.cs#L100) | 사건 하나에서 실제로 검사한 주민 수와 시야 검사를 센다. 여러 주제에서 동일 범위를 반복할 때만 후보 공유나 공간 조회를 검토한다. 벽 너머 목격과 직접 당사자 규칙을 보존한다. |
| **B14 출고 주문 저장** | 저장 시 열린 주문마다 운반 중인 전체 화물 목록을 다시 순회한다. 주문 수와 화물 수의 곱만큼 비교한다. [저장 루프](../../Assets/Scripts/World/Construction/OutboundShipments.cs#L103) | 저장 한 번에 실은 화물을 주문별로 한 번 분류한다. 주문·화물 수에 따른 저장 시간과 할당을 재고, 일부 납품 후 저장·취소한 경우의 물량을 비교한다. |
| **B15 대화 풍선 위치** | 풍선 인스턴스는 이미 동시 표시 수만큼 재사용한다. 말하는 동안 LateUpdate에서 머리 위치를 화면으로 옮긴다. [대화 풍선 표시](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs#L582) | 멈춰 있는 두 주민의 풍선에서 실제로 같은 화면 속성을 반복 설정하는지 확인한다. 이득이 있을 때만 마지막 화면 좌표를 비교한다. 카메라 이동·확대와 다음 화자의 머리 위치가 즉시 반영돼야 한다. |
| **B16 월드맵·공성 중 본거지 표시 CPU** | 월드맵에서는 월드 카메라를 끄고, 공성에서는 카메라 레이어를 요새로 제한한다. 본거지 GridFacilityView.LateUpdate는 월드 데이터 유무로 진입하며 두 전환에 맞춘 중단 조건이 없다. [카메라 비활성화](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs#L244) · [공성 레이어](../../Assets/Scripts/World/Presentation/GridFortressScene.cs#L68) · [본거지 표시 진입](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L259) | 본거지·월드맵·공성에서 이 컴포넌트의 CPU와 메시 업로드를 각각 잰다. 잔여 비용이 있으면 본거지 표시만 건너뛰고 복귀 첫 화면에 최신 revision을 그린다. 본거지 게임 틱은 계속 진행한다. |

## 현행 구현을 유지할 근거

- 방어 연출은 일제 사격과 착탄 위치 목록을 비워 재사용한다. 피해 한 건마다 투사체 GameObject를 생성하는 구조가 아니다. 탐색 비용은 B07로 따로 다룬다. [사격 처리](../../Assets/Scripts/World/Defense/DefenseSystem.cs#L452) · [방어 메시](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L433)
- 주민·시설은 동적 메시와 작업 버퍼를 재사용한다. 요새 인물도 수비병 ID나 필요한 대원 수에 맞춰 표시를 재사용한다. 월드 전체 또는 캐릭터 도메인 객체를 풀링하면 상처·예약·구독의 수명이 섞인다. [메시 버퍼](../../Assets/Scripts/World/Presentation/GridFacilityView.cs#L1180) · [요새 인물](../../Assets/Scripts/World/Presentation/ExpeditionFigures.cs#L105)
- 재고 스냅샷과 외부에 반환된 이동 경로는 이후 호출자도 읽는다. 이 객체를 다음 작업에서 덮어쓰면 이미 전달한 값이 변한다. 내부의 짧은 계산 버퍼와 구분한다. [재고 스냅샷](../../Assets/Scripts/World/Inventory/InventorySnapshot.cs#L72) · [경로 반환](../../Assets/Scripts/World/Navigation/NavigationService.cs#L187)
- 신체 자율성 변화는 이미 주민 쪽에 직접 통지하고, 구조 요청에는 별도 대기 처리가 있다. 가구·아이 돌봄에는 변경 번호를 보고 같은 계산을 건너뛰는 곳이 있다. 단순 비교를 새 이벤트로 치환하는 이득은 확인되지 않았다. [자율성 구독](../../Assets/Scripts/World/Composition/GridWorld.cs#L279) · [구조 대기](../../Assets/Scripts/World/MedicalCare/ResidentRescue.cs#L82) · [가구](../../Assets/Scripts/World/Residents/ResidentHouseholdRest.cs#L108) · [아이 돌봄](../../Assets/Scripts/World/MedicalCare/ResidentChildCare.cs#L44)
- 닫힌 시설 패널도 단골 제안 수는 읽지만 해당 조회는 기존 읽기 전용 목록의 Count다. 매 프레임 명단을 새로 만드는 경로로 집계하지 않았다. [패널](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs#L1126) · [목록 보관](../../Assets/Scripts/World/Shops/Patronage.cs#L126)

## 기존 측정이 말해 주는 범위

기존 Windows QHD Player 기록에서 같은 180 게임초 구간의 프레임 p99는 3배속 **0.9381ms**, 4배속 **1.1459ms**였다. 작업 비교 구간의 단일 월드 틱 p99는 각각 **1.2401ms**, **0.7931ms**다. 전체 실행의 시설 뷰 CPU p99는 **0.1615ms / 0.1877ms**였다. 월드 카메라는 오프스크린이고 프레임 제한은 해제돼 있다. 이 기록은 공성 화면 전환이나 예외 구독자를 따로 측정하지 않았다. 위 비용을 이번 후보의 원인이나 개선량으로 배분할 수 없다. [Player 원본](../../Artifacts/QA/SharedRulesFollowup/after/grid-rendered-profile.json)

후속 측정에서는 같은 배치·시드·표시 조건에서 필요한 변수 하나를 바꾼다. B05는 요새 수에 따른 상주 메모리와 첫 진입 시간, B16은 화면별 표시 CPU와 업로드, B07은 표적 미발견/밀집 시 검사 횟수와 틱 p99, B01~02는 간병 요청당 할당과 방문 노드 수를 본다. 100명·침공 200명 비교에는 3·4배속의 작업 완료량과 피해 판정도 함께 둔다. P01~02는 반복 생성이 드물거나 재사용 때문에 상주 메모리가 더 커지면 변경을 보류한다.

## 조사 범위와 집계 방법

새 월드 C# 445개 파일을 29개 asmdef에 배정하고 4개 asmref의 실제 소유자를 따랐다. Editor 55개를 제외한 390개 중 일반 Windows Mono Player 조건에서 타입 선언이 남은 파일은 364개다. 나머지 26개에는 QA 등 조건부 타입이 포함된다. 이 수는 스캔 범위이므로 SO·정의·enum도 포함한다. **순수 게임 클래스 수와는 다른 수치다.** 이전 구현 old는 제외했다.

아래 다섯 열은 각각 통지·구독, Unity 객체나 UI 요소 생성·해제, 명시적 컬렉션·배열·ToArray, revision·dirty, 반복문을 찾은 **파일 수**다. 한 파일은 여러 열에 들어간다. 패턴이 있다는 사실만으로 결함이나 매 틱 할당으로 세지 않았다. 생성 위치에서 소유자·수명·해제와 기존 재사용 경로를, 구독 위치에서 발행자·소비자·실패 순서를 추적해 본문에 남겼다. 암시적 생성·클로저·엔진 내부 할당 전체를 이 표에서 셀 수는 없다. 횟수나 비용이 불명확한 항목에는 이를 확인할 조건을 달았다.

| 소유 어셈블리 (접두어 생략) | 전체 C# | 일반 Player | 통지 | Unity 객체·UI | 컬렉션 | 변경 감지 | 반복문 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Actors | 25 | 25 | 6 | 0 | 17 | 7 | 19 |
| Admissions | 2 | 2 | 0 | 0 | 1 | 0 | 1 |
| Composition | 12 | 12 | 1 | 0 | 3 | 2 | 5 |
| Construction | 4 | 4 | 0 | 0 | 3 | 0 | 2 |
| Construction.Authoring | 5 | 5 | 0 | 0 | 1 | 0 | 1 |
| ContentDefinitions | 12 | 12 | 0 | 0 | 2 | 0 | 3 |
| Custody | 3 | 3 | 0 | 0 | 2 | 3 | 2 |
| Defense | 8 | 7 | 1 | 0 | 2 | 4 | 3 |
| Defense.Authoring | 17 | 17 | 0 | 0 | 0 | 0 | 0 |
| Editor | 55 | 0 | 0 | 0 | 0 | 0 | 0 |
| Expeditions | 8 | 8 | 0 | 0 | 4 | 4 | 4 |
| Facilities | 41 | 41 | 6 | 0 | 16 | 6 | 18 |
| FacilityNetworks | 3 | 3 | 0 | 0 | 3 | 1 | 2 |
| Grid | 30 | 29 | 0 | 0 | 16 | 10 | 19 |
| Hauling | 3 | 3 | 0 | 0 | 1 | 0 | 2 |
| Inventory | 7 | 7 | 2 | 0 | 4 | 2 | 6 |
| MedicalCare | 8 | 8 | 0 | 0 | 5 | 2 | 6 |
| Medicine | 11 | 11 | 0 | 0 | 0 | 2 | 1 |
| Persistence | 2 | 2 | 1 | 0 | 1 | 0 | 1 |
| Presentation | 53 | 29 | 1 | 13 | 17 | 15 | 26 |
| Production | 3 | 3 | 0 | 0 | 1 | 0 | 1 |
| Relationships | 3 | 3 | 0 | 0 | 2 | 0 | 3 |
| Research | 4 | 4 | 1 | 0 | 3 | 1 | 4 |
| Research.Authoring | 2 | 2 | 0 | 0 | 1 | 0 | 1 |
| Residents | 88 | 88 | 9 | 0 | 23 | 5 | 30 |
| SaveFiles | 2 | 2 | 0 | 0 | 1 | 0 | 1 |
| Shops | 13 | 13 | 3 | 0 | 5 | 5 | 9 |
| Trade | 4 | 4 | 0 | 0 | 3 | 0 | 3 |
| Workforce | 17 | 17 | 7 | 0 | 7 | 5 | 10 |
| **합계** | 445 | 364 | 38 | 13 | 144 | 74 | 183 |
