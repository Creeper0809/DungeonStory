# 데모 UI 화면 모음

2026-12-19 갱신 · [화면 스타일](#화면-스타일) · [배치 확인](#배치-확인)

[플레이 화면](#플레이-화면) · [명령](#명령) · [시간 조작](#시간-조작) · [재고](#재고와-즐겨찾기) · [필터](#대상-필터) · [다중 선택](#다중-선택) · [미리보기](#드래그-미리보기) · [업무·건설](#업무와-건설) · [장비·교역](#장비와-교역-게임-메뉴)

[시설](#시설-인스펙터) · [주민](#주민-인스펙터) · [자원](#자원-인스펙터) · [연구](#연구와-던전석) · [사냥·낚시](#사냥과-낚시) · [미니맵](#미니맵) · [거점 지도](#거점-지도) · [위험 알림](#위험-알림) · [시작과 종료](#시작과-종료)

[세부 패널](#세부-패널) · [명령과 대상 필터](#명령과-대상-필터) · [사냥과 낚시터](#사냥과-낚시터) · [아이콘](#32색-아이콘-적용-현황)

## 플레이 화면

12월 19일 저녁에 적용한 **Warm Slate & Brass** 디자인으로 다시 촬영했다. 사냥 동작을 보여 주는 GIF 두 편은 이전 촬영분이다.

![새 게임을 시작한 직후의 전체 화면](demo-ui-20261218/stock-start.png)

### 화면 스타일

짙은 회색 패널 가장자리에 황동색 리벳을 넣었다. 선택한 탭은 갈색 바탕과 금색 글자로 구분한다. 던전석 체력과 주민 기분은 녹색 막대, 연구 진척은 금색 막대로 표시한다.

[주민 장비](demo-ui-20261218/inspector-equipment.png) · [시설 생산](demo-ui-20261218/inspector-production.png) · [건설 목록](demo-ui-20261218/hud-build.png) · [연구 대기열](demo-ui-20261218/14-studying.png) · [전체 재고](demo-ui-20261218/stock-141.png)

### 명령

명령은 10개다. 하단의 **명령**을 다시 누르거나 우클릭 또는 Esc로 [명령창을 닫는다](demo-ui-20261218/hud-orders-dismissed.png). 땅을 눌러도 계속 지정할 수 있다.

**명령 10개**

![명령 화면 – 명령 10개](demo-ui-20261218/hud-orders.png)

**도움말**

![명령 화면 – 도움말](demo-ui-20261218/hud-tooltip.png)

**깔때기**

![명령 화면 – 깔때기](demo-ui-20261218/hud-funnel-hover.png)

### 시간 조작

오른쪽 아래 패널의 첫 줄에는 날짜와 시각, 둘째 줄에는 날씨와 온도가 나온다. 날짜와 날씨 아이콘은 왼쪽, 시각과 온도는 오른쪽에 맞췄다. 패널 오른쪽 끝은 하단 **메뉴** 버튼과 일치한다.

아랫줄 버튼은 왼쪽부터 일시 정지, 1배속, 3배속, 4배속이다. 선택한 버튼은 갈색으로 강조하고 마우스를 올리면 패널 위에 배속이 뜬다. [연구창을 열면](demo-ui-20261218/research-first.png) 시간 패널 전체가 위로 이동한다.

**3배속 선택**

![시간 조작 – 3배속과 툴팁](demo-ui-20261218/hud-time-speed3.png)

### 상시 HUD

상단 주민 카드에는 초상화와 이름, 기분 막대가 보인다. 왼쪽 위 던전석에 마우스를 올리면 목표와 다음 연구·재료가 표시된다.

**해상도별 HUD**

같은 게임을 일시정지한 채 해상도만 바꿨다. 던전석은 같은 32×32 원화를 HD에서 18픽셀, FHD에서 27픽셀, QHD에서 36픽셀로 표시한다.

![던전석과 재고, 미니맵, 시간 조작부의 실제 픽셀 크기 비교](demo-ui-20261218/hud-native-sizes.png)

[HD 전체 화면](demo-ui-20261218/stock-start.png) · [FHD 전체 화면](demo-ui-20261218/hud-fhd.png) · [QHD 전체 화면](demo-ui-20261218/hud-qhd.png) · [같은 크기로 확대한 아이콘 비교](demo-ui-20261218/hud-same-art.png)

**던전석 도움말**

![상시 HUD 화면 – 던전석 도움말](demo-ui-20261218/hud-core-tip.png)

### 재고와 즐겨찾기

새 게임에서는 배급식과 식수를 고정한다. 핀을 누르면 해당 품목이 분류 목록과 즐겨찾기 사이를 이동한다. 고정된 품목은 수량이 0이 되어도 남는다. 즐겨찾기의 순서와 펼쳐 둔 분류는 저장 후에도 유지된다.

아래 비교의 첫 화면은 새 게임에서 촬영했다. 두 번째와 세 번째는 검증용 야적장과 던전석에 총 141종을 넣은 뒤 같은 게임에서 촬영했다.

![기본 지급품, 141종 보관, 원자재를 펼친 상태의 HUD 비교](demo-ui-20261218/stock-compare.png)

왼쪽 **전체 재고**를 누르면 보관한 물품을 검색하고 분류별로 볼 수 있다. 검색어를 입력한 동안만 창 제목 옆에 결과 수가 표시된다. 열 제목을 누르면 이름과 사용 가능량, 예약량, 부패량, 보관량으로 정렬한다. **미보유 포함**을 켜면 아직 없는 품목도 미리 고정할 수 있다. 주민이 착용하거나 들고 있는 물건은 보관량에서 제외한다.

![전체 재고에서 사용 가능한 수량순으로 141종 정렬](demo-ui-20261218/stock-141.png)

[장비 80종을 끝까지 내린 화면](demo-ui-20261218/stock-gear.png) · [‘철’ 검색 결과 10건](demo-ui-20261218/stock-search.png)

### 대상 필터

깔때기를 좌클릭한다. 필터를 적용하면 금색으로 바뀐다.

**필터 열기**

![대상 필터 화면 – 필터 열기](demo-ui-20261218/hud-filter-left-click.png)

**선택 상태**

![대상 필터 화면 – 선택 상태](demo-ui-20261218/hud-filter-selected.png)

**채집 필터를 적용하고 창을 닫은 상태**

![대상 필터 화면 – 선택한 명령과 적용된 필터](demo-ui-20261218/hud-filter-dismissed.png)

**돌**

![대상 필터 화면 – 돌](demo-ui-20261218/hud-filter-stone.png)

### 다중 선택

명령창을 닫고 땅 위를 드래그하면 범위 안에 보이는 대상을 함께 선택한다. Shift를 누른 채 클릭하거나 드래그하면 기존 선택에 추가한다. 우클릭이나 Esc로 선택을 해제한다.

![드래그 범위와 선택할 대상](demo-ui-20261218/multi-drag.png)

마우스를 놓으면 왼쪽 인스펙터에 선택한 대상이 종류별로 한 줄씩 뜬다. 수가 많은 순으로 정렬하고, 수가 같으면 이름순으로 표시한다. 오른쪽 타일의 숫자는 해당 행동을 적용할 수 있는 대상 수다. 아래 화면에서 산토끼와 숲사슴은 한 마리씩 따로 보이고, 사냥 타일에는 두 마리가 합쳐져 표시된다.

![종류별 선택 수와 행동 패널](demo-ui-20261218/multi-actions.png)

‘벌목’을 누르면 나무 두 그루에만 지시가 들어간다. 같은 선택을 유지한 채 사냥을 추가하거나 ‘지시 취소’로 이미 지정한 작업을 취소할 수 있다.

![벌목 두 건을 지정한 직후](demo-ui-20261218/multi-ordered.png)

건물은 여러 칸에 걸쳐도 한 번만 센다. 던전석은 철거 대상에서 빠진다. 주민은 함께 징집하거나 징집을 해제할 수 있다.

![건물과 주민을 함께 선택한 모습](demo-ui-20261218/multi-building.png)

여덟 줄이 넘으면 인스펙터 안에서 스크롤한다. 새로 선택하면 맨 위부터 보인다.

![넓은 범위를 선택한 인스펙터](demo-ui-20261218/multi-list.png)

### 드래그 미리보기

채집·벌목·굴착·사냥 명령에서 커서를 올리면 지정할 수 있는 칸의 네 모서리가 밝아진다. 드래그한 범위에 새로 지정할 대상이 둘 이상이면 품목별 예상 획득량을 합산한다. 시야 밖 굴착 계획은 칸 수만 센다.

**사냥 대상에 마우스를 올린 상태**

![물고기 한 마리의 선택 표시](demo-ui-20261218/hud-hover-fish.png)

**채집**

![드래그 미리보기 화면 – 채집](demo-ui-20261218/hud-preview-gather.png)

**돌**

![드래그 미리보기 화면 – 돌](demo-ui-20261218/hud-preview-stone.png)

**사냥**

![드래그 미리보기 화면 – 사냥](demo-ui-20261218/hud-preview-hunt.png)

**물고기**

![드래그 미리보기 화면 – 물고기](demo-ui-20261218/hud-preview-fish.png)

**벌목**

![나무 여러 그루의 예상 목재](demo-ui-20261218/hud-logging.png)

**굴착**

![밝혀진 지형 두 칸의 예상 획득량](demo-ui-20261218/hud-preview-dig.png)

### 시설 인스펙터

시설에 따라 재고·생산·판매 탭이 인스펙터 왼쪽 위에 나란히 놓인다. 탭을 누르면 상세 정보가 위로 펼쳐진다. 같은 탭을 다시 누르거나 Esc로 접는다. 탭을 바꿔도 기본 정보와 오른쪽 행동 버튼은 같은 자리에 남는다.

**내구도와 수리**

일반 시설은 이름 아래에 현재 내구도와 최대치를 표시한다. 손상된 가공기를 선택하고 철거 옆 수리 버튼을 누르면 주민에게 수리 작업을 맡길 수 있다. 수리 설정을 펼치면 자동 수리와 건설 업무 내 우선순위를 정할 수 있다. [수리 요청 화면](demo-ui-20261218/inspector-processor-repair.png)에서 작업을 취소해도 손상은 남는다.

![가공기 내구도와 수리 버튼](demo-ui-20261218/inspector-processor-damaged.png)

**던전석**

[기본 화면](demo-ui-20261218/research-core.png)에는 레벨과 체력이 보인다. 재고 탭을 누르면 그 위에 보관 품목과 수량이 펼쳐진다. 긴 목록은 위쪽에서 따로 스크롤한다.

![던전석 재고와 업그레이드](demo-ui-20261218/inspector-core-stock.png)

**석재절단기**

재고 탭 옆의 생산 탭에서 생산품과 수량을 정하고 주문을 추가하거나 취소한다.

![석재절단기 생산](demo-ui-20261218/inspector-production.png)

**전력과 유체**

[가공기](demo-ui-20261218/inspector-processor-fluid.png)는 필요 전력과 공급률, 저장량을 기본 정보에 표시한다. [생산 탭을 펼쳐도](demo-ui-20261218/inspector-processor-production.png) 이 수치를 계속 볼 수 있다. 구역등과 식수통은 탭 없이 상태를 바로 보여준다.

![구역등 전력](demo-ui-20261218/inspector-power.png)

![식수통 유체 저장량](demo-ui-20261218/inspector-fluid.png)

**진열대**

판매 탭에서 판매품과 목표 수량을 설정한다.

![진열대 판매 설정](demo-ui-20261218/inspector-sales.png)

### 주민 인스펙터

주민을 선택하면 이름 아래에 현재 행동, 나이, 종족, 소속이 한 줄씩 표시된다. 이름 오른쪽의 **i**를 누르면 성별과 성장 단계, 휴대 무게, 소지품을 확인할 수 있다. **정보** 탭에서는 특성과 해당 주민의 출신 정보를 볼 수 있다.

![주민 정보와 징집 명령](demo-ui-20261218/inspector-resident.png)

현재 행동은 작업 대상과 진행 단계에 따라 바뀐다. 나무를 지정하면 한 주민이 [벌목하러 이동하는 모습](demo-ui-20261218/inspector-resident-moving.png)과 [나무 앞에서 벌목하는 모습](demo-ui-20261218/inspector-resident-logging.png)을 같은 창에서 확인할 수 있다.

![주민 상세 정보](demo-ui-20261218/inspector-profile.png)

상세창과 여섯 탭은 기본창 위에 한 번에 하나씩 열린다. 내용에 맞춰 위로 펼쳐지며 탭을 바꿔도 기본 정보와 징집 버튼은 제자리에 남는다. 열린 탭이나 **i**를 다시 누르거나 우클릭하면 상세창이 접힌다. Esc를 누르면 상세창부터 접히고 한 번 더 누르면 기본창이 닫힌다.

[정보](demo-ui-20261218/inspector-info.png) · [욕구](demo-ui-20261218/inspector-needs.png) · [건강](demo-ui-20261218/inspector-health.png) · [장비](demo-ui-20261218/inspector-equipment.png) · [관계](demo-ui-20261218/inspector-social.png) · [기록](demo-ui-20261218/inspector-journal.png)

**욕구** 탭 왼쪽에는 각 욕구의 충족률이, 오른쪽에는 현재 기분과 사유별 점수가 표시된다. 초록색은 기분을 올리는 점수, 붉은색은 기분을 낮추는 점수다. 새 게임에서는 욕구와 기분 내역이 스크롤 없이 한눈에 보인다.

![주민 욕구와 기분 내역](demo-ui-20261218/inspector-needs.png)

**건강** 탭에서 인체 모형을 누르면 오른쪽에 선택한 부위의 상태와 부상 목록이 나온다. **의료**를 열고 위에서 시술을 고르면 가능한 부위가 모형과 목록에 청록색으로 표시된다. 모형이나 부위 버튼을 눌러 선택하면 금색 테두리가 생긴다. **처치 요청**을 눌러야 요청이 접수된다.

[검은 힘줄 이식](demo-ui-20261218/inspector-medical.png)은 건강한 팔에도 요청할 수 있다. [왼쪽 폐 적출](demo-ui-20261218/inspector-medical-organ.png)을 고르면 평소 보이지 않는 정상 폐가 나타난다. 부위 선택란에서 다른 내부 장기의 상태도 확인할 수 있다.

![주민 건강 탭](demo-ui-20261218/inspector-health.png)

**장비** 탭에는 착용 부위와 장비 목록이 나란히 나온다. 한 페이지에 장비 다섯 개가 표시된다. 부위를 누르면 그 장비가 있는 페이지가 열린다. [염색](demo-ui-20261218/inspector-equipment-end.png)을 누르면 목록 자리에 색상표가 나온다.

![주민 장비 탭](demo-ui-20261218/inspector-equipment.png)

**관계** 탭에서 잠자리를 배정하고 다른 주민과의 관계를 조회할 수 있다. 침대에 소품을 둘 자리가 여러 곳이면 화살표로 자리를 바꾼다.

**기록** 탭은 최근 기록과 소문을 나란히 보여준다. 내용이 길어지면 각 열에서 따로 페이지를 넘길 수 있다.

![주민 기록 탭](demo-ui-20261218/inspector-journal.png)

### 자원 인스펙터

자원, 주민, 시설을 하나씩 고르거나 여러 대상을 드래그해도 기본 인스펙터 크기와 위치는 같다. 오른쪽 위에는 주민을 선택하면 **i**, 자원이나 시설을 선택하면 닫기 버튼이 뜬다. 물고기를 선택하고 오른쪽의 활 모양 **사냥**을 누르면 같은 자리에 **사냥 취소**가 뜬다.

**채집**

![이끼 돌 인스펙터](demo-ui-20261218/inspector-stone.png)

**벌목**

![나무 인스펙터](demo-ui-20261218/inspector-log.png)

**굴착**

![지형 인스펙터](demo-ui-20261218/inspector-excavate.png)

**사냥**

![물고기 인스펙터](demo-ui-20261218/inspector-fish.png)

**사냥 취소**

![사냥 취소 타일](demo-ui-20261218/inspector-fish-cancel.png)

**수량 지정**

돌이나 나무는 기본으로 남은 수량을 전부 지정한다. 일부만 지정하려면 ‘수량 지정’을 펼쳐 개수를 입력하고 오른쪽 행동 타일을 누른다. 남은 수량이 있으면 작업과 취소 타일이 나란히 보인다.

![돌 6개 중 2개를 지정한 화면](demo-ui-20261218/inspector-partial.png)

### 업무와 건설

하단의 **업무**에서 시간표를, **건설**에서 시설 목록을 연다.

**시간표**

![업무·건설 화면 – 시간표](demo-ui-20261218/hud-schedule.png)

**시간 도움말**

![업무·건설 화면 – 시간 도움말](demo-ui-20261218/hud-hour.png)

**건설 목록**

왼쪽에서 분류를 고르면 하단에 지금 지을 수 있는 시설이 표시된다. 전체 목록은 생산·생활 시설부터 보여 준다. 마우스 휠로 다음 줄을 볼 수 있다.

![건설 목록과 선택한 시설의 재료](demo-ui-20261218/hud-build.png)

**배치 미리보기와 회전**

시설을 고른 뒤 지형 위로 마우스를 옮긴다. 초록색이면 클릭해 착공할 수 있다. [빨간색으로 표시되는 위치](demo-ui-20261218/placement-blocked.png)는 클릭해도 현장이 생기지 않는다. 마우스가 건설창 위에 있으면 미리보기가 사라진다.

![지면에 놓을 수 있는 석재절단기](demo-ui-20261218/placement-allowed.png)

`R`을 누르면 오른쪽 → 위 → 왼쪽 → 아래 순으로 90도씩 회전한다. 완공 때처럼 시설 그림은 세워 두고 외곽선과 화살표로 점유 범위와 방향을 표시한다. [석재절단기](demo-ui-20261218/placement-rotated.png)는 정사각형이라 방향만 바뀐다. 침대는 [위를 향할 때 2×3칸](demo-ui-20261218/placement-bed-up.png), [왼쪽을 향할 때 3×2칸](demo-ui-20261218/placement-bed-left.png)을 차지한다.

**재질 선택과 시설 상세정보**

선택한 시설 칸 오른쪽 위의 재료 아이콘으로 [재질을 빠르게 바꾸거나](demo-ui-20261218/material-quick-menu.png), 배치 중에 Shift를 누른 채 휠을 돌린다. 같은 월드에서는 시설별로 마지막에 고른 재질을 기억한다.

왼쪽 시설명이나 정보 버튼을 누르면 이름 바로 아래에 시설 용도나 제작법이 나오고, 그 아래에 내구도·작업량·가연성이 표시된다. 재료 옆 삼각형을 누르면 [재질별 수치 비교표](demo-ui-20261218/material-comparison.png)가 열린다. Esc나 우클릭으로 비교표, 상세정보, 건설창 순서로 닫는다.

작업량에 마우스를 올리면 [기본 작업 속도로 한 명이 일할 때 걸리는 시간](demo-ui-20261218/material-work-hint.png)이 뜬다. 실제 시공 속도는 주민의 능력과 숙련도에 따라 달라진다.

석재절단기의 고정 부품은 돌 4개다. [목재](demo-ui-20261218/material-wood.png)를 고르면 목재 6개와 돌 4개가 필요하다. [돌](demo-ui-20261218/material-merged.png)을 고르면 구조재 6개에 고정 부품 4개를 합쳐 돌 10개로 표시한다.

![석재절단기 상세정보와 철괴 6개, 돌 4개](demo-ui-20261218/material-machine.png)

[돌 침대 선택](demo-ui-20261218/material-bed.png) 후 [착공한 현장](demo-ui-20261218/material-site.png)을 보면 선택한 재질과 아직 도착하지 않은 자재가 표시된다. [시공 대기 중인 자리](demo-ui-20261218/material-plans.png)는 옅은 빗금과 밝은 모서리로 표시한다. [나무가 있는 자리](demo-ui-20261218/material-plan-close.png)에는 자동으로 벌목 지시가 내려가고 나무 위에 빗금이 보인다.

[시공이 시작되면](demo-ui-20261218/material-work-progress.png) 빗금이 사라지고 공사 틀이 올라간다. 현장 인스펙터에는 완료한 작업량과 필요한 전체 작업량이 표시된다. 아래는 주민이 지은 침대 세 개다. 왼쪽부터 목재, 돌, 철괴 순이다.

![목재와 돌, 철괴로 지은 침대](demo-ui-20261218/material-finished.png)

### 장비와 교역, 게임 메뉴

하단 왼쪽에는 장비와 교역, 오른쪽에는 구획과 메뉴가 있다.

**장비**

![장비·교역·메뉴 화면 – 장비](demo-ui-20261218/hud-equipment.png)

**교역**

![장비·교역·메뉴 화면 – 교역](demo-ui-20261218/hud-trade.png)

**구획**

![구획 도구를 펼친 화면](demo-ui-20261218/hud-zone.png)

**게임 메뉴**

![장비·교역·메뉴 화면 – 게임 메뉴](demo-ui-20261218/hud-menu.png)

### 사냥과 낚시

야생 물고기는 사냥으로 지정한다. 낚시터는 건설 → 생산에 있다.

**물고기 필터**

![사냥·낚시 화면 – 물고기 필터](demo-ui-20261218/hud-filter-fish.png)

**낚시터**

![사냥·낚시 화면 – 낚시터](demo-ui-20261218/fishing-panel.png)

**사슴 사냥 · GIF**

![사냥·낚시 화면 – 사슴 사냥 · GIF](demo-ui-20261218/deer-preview.gif)

**물고기 사냥 · GIF**

![사냥·낚시 화면 – 물고기 사냥 · GIF](demo-ui-20261218/fish-preview.gif)

### 미니맵

미니맵은 카메라를 따라간다. 왼쪽 위 네 모서리 버튼으로 거점 지도를 열고, 오른쪽 아래 −와 +로 미니맵 배율을 조절한다. 미니맵 안의 지형을 눌러도 카메라는 이동하지 않는다.

**기본 상태**

![미니맵 화면 – 기본 상태](demo-ui-20261218/map-mini.png)

미니맵 버튼은 어두운 반투명 바탕에 아이보리색 기호를 쓴다. 마우스를 올리면 바탕이 밝아지고 기호와 테두리가 금색으로 바뀌며 도움말이 뜬다.

[거점 지도](demo-ui-20261218/map-mini-open-hover.png) · [접기](demo-ui-20261218/map-mini-fold-hover.png) · [펼치기](demo-ui-20261218/map-mini-expand-hover.png) · [축소](demo-ui-20261218/map-mini-minus.png) · [확대](demo-ui-20261218/map-mini-hint.png)

**접은 상태**

오른쪽 위 화살표를 누르면 지도 열기와 펼치기만 남는다. 주민 피격과 침공 알림은 그대로 표시된다.

![미니맵을 접은 직후의 화면](demo-ui-20261218/map-mini-folded.png)

[미니맵을 접은 상태에서 주민이 피격됐을 때](demo-ui-20261218/map-mini-alert-folded.png)

**화면 밖에서 주민이 피격됐을 때**

![미니맵 화면 – 화면 밖에서 주민이 피격됐을 때](demo-ui-20261218/map-edge.png)

### 거점 지도

M으로 연다. 지도를 끌어 살펴보고 목적지를 클릭해 카메라를 옮긴다. 하단 월드맵은 지역과 원정을 다룬다.

**전체 지도**

![거점 지도 화면 – 전체 지도](demo-ui-20261218/map-full.png)

**확대**

![거점 지도 화면 – 확대](demo-ui-20261218/map-zoom.png)

**광석 표시 버튼에 마우스를 올렸을 때**

![거점 지도의 광석 표시 버튼과 도움말](demo-ui-20261218/map-hover.png)

**도움말**

![거점 지도 화면 – 도움말](demo-ui-20261218/map-help.png)

**지도에서 목적지를 클릭한 뒤**

![거점 지도 화면 – 지도에서 목적지를 클릭한 뒤](demo-ui-20261218/map-jump.png)

### 위험 알림

침공 상황과 피격된 주민을 확인한다.

**침공**

![위험 알림 화면 – 침공](demo-ui-20261218/map-invasion.png)

**주민 피격**

![위험 알림 화면 – 주민 피격](demo-ui-20261218/map-hit.png)

**위험 표시**

![위험 알림 화면 – 위험 표시](demo-ui-20261218/map-danger.png)

## 시작과 종료

새 게임부터 데모 완주까지 각 화면을 정리했다. 시설 운영, 연구, 업그레이드와 완주 화면은 진행 단계별로 저장해 둔 검증용 거점을 현재 버전에서 불러와 촬영했다.

### 새 게임

**타이틀**

![새 게임 화면 – 타이틀](demo-ui-20261218/01-title.png)

**세계 생성**

![새 게임 화면 – 세계 생성](demo-ui-20261218/02-seed.png)

**정착지 선택**

![새 게임 화면 – 정착지 선택](demo-ui-20261218/03-map.png)

**주민 구성 · 수인 3명**

![새 게임 화면 – 주민 구성](demo-ui-20261218/04-crew.png)

**정착 직후**

![새 게임 화면 – 정착 직후](demo-ui-20261218/05-start.png)

### 시설 운영

**석재절단기**

![시설 운영 화면 – 석재절단기](demo-ui-20261218/demo-stonecutter.png)

**생산 중단 사유**

![시설 운영 화면 – 생산 중단 사유](demo-ui-20261218/demo-production-blocked.png)

**토양 재배대에서 햇빛 곡물이 자라는 모습**

촬영용 거점에 재배대와 씨앗, 원수를 준비하고 주민이 파종한 뒤 재배대를 선택했다.

![시설 운영 화면 – 재배](demo-ui-20261218/17-farm.png)

**공용 식탁의 사용 인원과 재고 탭**

![시설 운영 화면 – 식탁](demo-ui-20261218/20-table.png)

### 연구와 던전석

**첫 연구 안내**

새 게임에서는 하단의 **연구** 글자가 금색으로 바뀌고 3초마다 두 번씩 튄다. 일시 정지 중에도 움직인다. 연구 탭을 처음 열면 안내가 끝난다.

![첫 연구를 안내하는 하단 연구 탭](demo-ui-20261218/first-research.gif)

**연구 트리**

하단의 연구 탭에서 과제를 선택하면 왼쪽에 선행 조건과 해금 항목이 보인다. 위쪽 던전석 레벨을 누르면 다음 레벨 과제도 미리 볼 수 있다.

![거처와 비축 연구와 해금 시설](demo-ui-20261218/research-first.png)

[다음 레벨의 연구와 필요 시설](demo-ui-20261218/research-locked.png) · [연구 전 건설 목록](demo-ui-20261218/research-building.png) · [연구 후 목록에 나타난 석재절단기](demo-ui-20261218/hud-build.png)

**예약 관리**

오른쪽 목록에서 과제를 고르고 화살표로 순서를 바꾸거나 예약을 취소한다. 이미 작업한 진척은 취소 후에도 남는다. 열려 있는 연구 탭을 다시 누르거나 우클릭 또는 Esc로 닫는다.

![잿불과 경작을 진행하는 동안 두 과제가 대기하는 화면](demo-ui-20261218/research-queue.png)

**던전석 업그레이드**

업그레이드 연구는 연구 탭에서 예약한다. 연구를 마치고 재료를 마련하면 던전석을 선택해 업그레이드를 시작한다.

![던전석 선택 시 표시되는 업그레이드 명령](demo-ui-20261218/research-core.png)

[Lv.2 업그레이드 조건](demo-ui-20261218/09-upgrade.png) · [선행 연구가 남은 상태](demo-ui-20261218/research-prereq.png) · [업그레이드 연구 예약](demo-ui-20261218/research-goal.png) · [던전석 Lv.2](demo-ui-20261218/research-level2.png) · [마지막 업그레이드 확인](demo-ui-20261218/10-confirm.png)

![연구와 재료 조건을 충족한 업그레이드 확인 화면](demo-ui-20261218/research-ready.png)

### 저장과 복귀

**저장**

![저장과 복귀 화면 – 저장](demo-ui-20261218/demo-run-saved.png)

**저장 선택**

![저장과 복귀 화면 – 저장 선택](demo-ui-20261218/demo-run-save-selection.png)

**불러오기 확인**

![저장과 복귀 화면 – 불러오기 확인](demo-ui-20261218/demo-run-load-confirm.png)

**재시작 확인**

![저장과 복귀 화면 – 재시작 확인](demo-ui-20261218/demo-run-restart-confirm.png)

### 패배

검증용 저장본에서 던전석 체력을 1과 0으로 설정해 위기 표시와 파괴 연출을 각각 촬영했다.

**던전석 위기**

![패배 화면 – 던전석 위기](demo-ui-20261218/demo-core-critical.png)

**파괴 연출**

![패배 화면 – 파괴 연출](demo-ui-20261218/fracture-060.png)

**패배 결과와 선택지**

![패배 결과와 다시 시작, 저장 불러오기, 타이틀로 버튼](demo-ui-20261218/demo-run-defeat-restored.png)

**다시 시작**

![패배 화면 – 다시 시작](demo-ui-20261218/demo-run-defeat-restarted.png)

### 데모 완주

**두 번째 업그레이드로 Lv.3 도달**

![데모 완주 화면 – 두 번째 업그레이드로 Lv.3 도달](demo-ui-20261218/demo-run-victory.png)

[시작 화면 구성](../../Assets/Scripts/World/Presentation/DemoFrontEnd.uxml) · [승패와 기존 저장 보호 규칙](demo-run-outcome-design.md)

## 배치 확인

아래 수치는 1280×720 기준 UI 좌표다.

| 화면 | 현재 배치 |
|---|---|
| [명령창](demo-ui-20261218/hud-orders.png) | 표시된 버튼과 그룹 간격에 맞춰 창 너비가 바뀐다. 배속 패널 앞에 남은 공간이 부족할 때만 다음 줄로 넘어간다. HD·FHD·QHD에서 기본 명령 10개는 한 줄에 표시된다. |
| [시간 조작](#시간-조작) | 패널 안쪽 여백은 8픽셀, 줄과 버튼 사이는 4픽셀이다. HD·FHD·QHD에서 하단 메뉴와 오른쪽 끝이 맞고 연구창과 겹치지 않는다. |
| [주민](demo-ui-20261218/inspector-equipment.png) · [시설](demo-ui-20261218/inspector-production.png) | 기본창 너비는 360픽셀, 탭 영역과 상세창 너비는 362픽셀이다. |

## 세부 패널

아래 링크는 각 화면을 구성하는 소스다. [전체 레이아웃](../../Assets/Scripts/World/Presentation/GridSandbox.uxml)에서 패널 이름과 배치를 찾을 수 있다. 개발용 편집기와 진단 화면은 제외했다.

[패널·버튼·막대 원화](../../Assets/Art/UI/SlateBrass/) · [공통 스타일](../../Assets/Scripts/World/Presentation/GridSandbox.uss) · [플레이 HUD](../../Assets/Scripts/World/Presentation/GridPlayHud.uss) · [시작 화면](../../Assets/Scripts/World/Presentation/DemoFrontEnd.uss) · [데모 진행과 결말](../../Assets/Scripts/World/Presentation/Resources/DemoRun.uss) · [던전석 업그레이드](../../Assets/Scripts/World/Presentation/Resources/FacilityUpgrade.uss) · [정보 패널](../../Assets/Scripts/World/Presentation/Resources/GridInformationPanel.uss) · [주민 지시 메뉴](../../Assets/Scripts/World/Presentation/Resources/CharacterOrderMenu.uss)

| 분류 | 화면별 구현 |
| --- | --- |
| 게임 진행 | [시작·저장·게임 메뉴](../../Assets/Scripts/World/Presentation/DemoGameEntry.cs) · [하단 도구·구획](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs) · [주민 탭](../../Assets/Scripts/World/Presentation/GridInspectionTabs.cs) · [시설·주민 상세창 배치](../../Assets/Scripts/World/Presentation/GridInspectorExpansion.cs) |
| HUD·조작 | [상시 정보](../../Assets/Scripts/World/Presentation/GridColonyHud.cs) · [던전석](../../Assets/Scripts/World/Presentation/DemoObjectiveHud.cs) · [명령창](../../Assets/Scripts/World/Presentation/GridWorkOrders.cs) · [거점 지도](../../Assets/Scripts/World/Presentation/LocalMapHud.cs) · [사건 알림](../../Assets/Scripts/World/Presentation/GridEventNotifications.cs) · [침공](../../Assets/Scripts/World/Presentation/GridFirstRaidNotification.cs) |
| 주민 | [건강·특성·기록·소문](../../Assets/Scripts/World/Presentation/GridCharacterInspector.cs) · [업무·시간표](../../Assets/Scripts/World/Presentation/GridWorkBoard.cs) · [우클릭 지시](../../Assets/Scripts/World/Presentation/GridCharacterOrderMenu.cs) · [잠자리·가족](../../Assets/Scripts/World/Presentation/GridResidentSleepPanel.cs) · [의료](../../Assets/Scripts/World/Presentation/GridMedicalPanel.cs) · [포획·수감·회유](../../Assets/Scripts/World/Presentation/GridMembershipPanel.cs) |
| 장비 | [착용·재장전](../../Assets/Scripts/World/Presentation/GridEquipmentPanel.cs) · [장비 정책](../../Assets/Scripts/World/Presentation/GridEquipmentPolicyPanel.cs) · [염색](../../Assets/Scripts/World/Presentation/GridCharacterDyePanel.cs) |
| 건설·생산 | [건설 목록](../../Assets/Scripts/World/Presentation/GridBuildPalette.cs) · [시설 선택·영업·물류·채취](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs) · [업그레이드](../../Assets/Scripts/World/Presentation/GridFacilityUpgrade.cs) · [연구](../../Assets/Scripts/World/Presentation/GridResearchPanel.cs) · [연구 트리](../../Assets/Scripts/World/Presentation/GridResearchTree.cs) · [생산 주문](../../Assets/Scripts/World/Presentation/GridProductionPanel.cs) · [재배](../../Assets/Scripts/World/Presentation/GridCultivationPanel.cs) · [식탁](../../Assets/Scripts/World/Presentation/GridDiningPanel.cs) |
| 시설 관리 | [문](../../Assets/Scripts/World/Presentation/GridDoorPanel.cs) · [냉방](../../Assets/Scripts/World/Presentation/GridCoolingPanel.cs) · [배수](../../Assets/Scripts/World/Presentation/GridDrainagePanel.cs) · [장식](../../Assets/Scripts/World/Presentation/GridFurnishingPanel.cs) · [함정 조절](../../Assets/Scripts/World/Presentation/GridTrapTuningPanel.cs) · [정비](../../Assets/Scripts/World/Presentation/GridMaintenancePanel.cs) |
| 월드맵·교역 | [지역·원정](../../Assets/Scripts/World/Presentation/GridCampaignPanel.cs) · [교역·상단](../../Assets/Scripts/World/Presentation/GridCaravanPanel.cs) · [여행 보급품](../../Assets/Scripts/World/Presentation/GridJourneySuppliesPanel.cs) · [조우](../../Assets/Scripts/World/Presentation/GridEncounterPanel.cs) · [정보](../../Assets/Scripts/World/Presentation/GridInformationPanel.cs) · [의뢰](../../Assets/Scripts/World/Presentation/GridQuestPanel.cs) |

## 명령과 대상 필터

| 명령 | 지정할 대상 |
| --- | --- |
| 채집 | 풀·갈대, 열매, 약초, 버섯, 동굴 버섯, 곡식, 꿀, 돌(바윗덩이 포함), 암반 핵 파편, 기존 저장에 남은 광석 노두 |
| 벌목 | 나무, 쓰러진 나무 |
| 개간 | 묘목, 그루터기, 덤불 |
| 굴착 | 일반 지형, 광석, 시야 밖 굴착 계획 |
| 사냥 | 사슴, 토끼, 멧돼지, 물고기 |
| 조사 | 미탐험 지역, 야영지, 작은 굴, 폐허 |
| 작업 구역 | 탐험한 칸의 작업 허용 또는 보류 |
| 우선 작업 | 주민을 선택한 뒤 기존 작업을 클릭 |
| 철거 | 시설을 클릭 |
| 지시 취소 | 자원 채취, 사냥, 굴착, 건설·정비, 조사 요청 |

하단 ‘명령’을 누르면 명령창이 열린다. 명령 그림을 좌클릭하면 작업을 지정할 수 있다. 빈 땅을 좌클릭해도 명령창은 열린 채로 남는다. 명령에 마우스를 올리면 설명과 조작법이 보인다.

필터는 깔때기를 좌클릭해 연다. 기본은 은회색이고 마우스를 올리면 흰색, 필터를 적용하면 금색으로 바뀐다. 처음에는 모든 대상을 포함한다. ‘전체’로 선택을 해제한 뒤 원하는 대상만 고를 수 있다. 작업 구역에서는 허용과 보류 중 하나를 고른다. 보류를 고르면 명령 이름도 ‘작업 보류’로 바뀐다.

우클릭과 Esc는 열린 필터부터 닫고 다음 입력에 명령창을 닫는다. 필터는 창 바깥을 누르거나 닫기 버튼으로도 닫힌다. 명령창은 하단 ‘명령’을 다시 눌러도 닫힌다. 창을 닫아도 필터 선택은 유지된다. 범위를 드래그하다 우클릭하면 해당 범위에 새 작업이 생기지 않는다.

드래그하는 동안 금색 모서리가 표시된 칸을 집계한다. 이미 지시한 수량과 지금 채취할 수 없는 대상은 제외한다. 시야 밖 굴착 계획은 칸 수만 표시한다. 조사 요청을 취소할 때는 드래그 범위에 걸친 요청 전체가 취소된다.

[명령별 대상 목록](../../Assets/Scripts/World/Presentation/Resources/WorkOrderGroups.txt)은 한 줄에 명령 키, 채취 그룹 또는 개별 자원 ID, 표시 이름을 적는다. 개별 자원을 따로 등록하면 같은 채취 그룹에서도 필터를 분리할 수 있다. 채집 필터는 목록 순서대로 보이며 새 그룹은 기본적으로 채집에 포함한다. 채집에서 ‘돌’을 고르면 작은 돌과 바윗덩이의 석재 수량을 합산한다. 지형에 박힌 광석은 굴착으로 지정한다.

### 사냥과 낚시터

- **사냥**에서 동물을 클릭하거나 범위를 드래그한다. 같은 칸의 식물은 채집으로 따로 지정한다. 한 마리만 가리키거나 선택 범위에 한 마리만 들어오면 모서리만 표시한다. 두 마리 이상이면 얻을 수 있는 품목별 최대 수량을 표시한다. 지정한 동물은 계속 움직이고, 사냥에 실패하면 예상량을 얻지 못할 수 있다.
- 사슴·토끼·멧돼지는 단궁과 화살을 쓴다. 물고기만 잡으려면 깔때기에서 물고기만 고른다. 주민은 물가의 마른 땅에서 줄작살을 던진다. 장비가 부족하면 동물을 선택해 필요한 작업대를 확인한다.
- **건설 → 생산 → 낚시터**에서 물가의 마른 땅에 시설을 짓는다. 야생 물고기가 보이지 않는 물에서도 조업할 수 있다.

[사냥 지정과 범위 판정](../../Assets/Scripts/World/Presentation/GridOrderSelection.cs) · [야생동물과 사냥 규칙](world-wildlife-and-hunting.md)

## 32색 아이콘 적용 현황

- [공용 팔레트](../../Assets/Art/Characters/Aseprite/shared/Palettes/base32.png)의 32색과 투명 배경으로 [아이콘 157칸](../../Assets/Scripts/World/Presentation/Resources/HudIcons.png)을 그렸다. 시트 크기는 512×320픽셀이다. 한 칸은 32×32픽셀이며 한 줄에 16개씩 배치했다. 명령 10종과 시간 조작 4종은 전용 그림을 쓰고 깔때기는 기본·가리킴·적용 상태에 맞춰 바뀐다. [아이콘 목록](../../Assets/Scripts/World/Presentation/Resources/HudIconKeys.txt)의 한 줄이 시트의 한 칸이다. 왼쪽 위에서 오른쪽으로 읽고 한 줄이 끝나면 다음 줄로 내려간다.
- [재고 아이콘 시트](../../Assets/Scripts/World/Presentation/Resources/StockIcons.png)는 같은 32색으로 그린 조작·분류 아이콘 14개와 물품 그림 42개를 담는다. [재고 아이콘 키](../../Assets/Scripts/World/Presentation/Resources/StockIconKeys.txt)와 공용 키를 함께 사용한다. [재고 분류표](../../Assets/Scripts/World/Presentation/Resources/StockCategories.txt)는 품목별 분류와 초기 즐겨찾기를 정한다.
- [아이콘 가져오기](../../Assets/Scripts/World/Editor/HudIconSheetImporter.cs) 단계에서 각 32×32 칸 안에 공용 팔레트의 가장 어두운 색으로 두 픽셀 두께의 외곽선을 만든다. 원본 PNG는 보존한다. 모든 해상도에서 같은 칸을 읽고, 1280×720 기준 최소 16픽셀로 표시한다. 아이콘을 절반으로 줄일 때도 선이 이어지도록 픽셀 경계에서 어느 쪽을 읽을지 고정했다.
- [HudIcons](../../Assets/Scripts/World/Presentation/HudIcons.cs)가 그림을 찾는다. 같은 그림을 쓰는 품목은 목록의 해당 줄에 `item/품목ID`를, 채취 명령은 `order/작업그룹`을 붙인다. 전용 그림이 없는 품목에는 분류별 그림이나 상자를, 새 채취 그룹에는 낫을 표시하며 이름을 함께 쓴다.
- 하단 왼쪽에는 업무·건설·명령·연구·월드맵·장비·의뢰·교역을 글자로 표시한다. 오른쪽 구획과 메뉴도 글자로 표시한다. 명령창은 그림과 짧은 이름을 함께 쓴다. 건설 목록에는 지금 지을 수 있는 시설만 그림과 이름으로 표시한다. 재고·던전석·주민·날씨·지도·경보와 시간표·장비·연구·생산·교역 등에도 그림을 적용했다. 취소나 확정으로 상태가 바뀌는 동작은 대상을 확인할 수 있게 했다.
- 주민 카드에는 초상화, 이름, 기분 막대만 남겼다. 던전석에는 레벨과 체력을 표시하고 마우스를 올리면 완주 목표와 다음 연구·재료를 보여 준다. 미니맵의 거점 지도, 접기·펼치기, 축소·확대 버튼은 아이보리색 선으로 그렸다. 반투명 버튼에 마우스를 올리면 기호와 테두리가 금색으로 바뀐다.
- [거점 지도와 HUD 검증](../../Assets/Scripts/World/Verification/Editor/GridSandboxVerification.LocalMap.cs)에서 새 게임의 하단 메뉴 글자와 아이콘 배치, 원화의 32×32 영역과 포인트 필터, 명령 그림 구분, 필터 입력, 실제 배속 전환과 달력 위 도움말, 건설·시간표·교역의 버튼 폭, 지도 동작과 피격·침공 알림을 검사한다. 기본 명령 10개 중 8개에 대상 필터가 있다.

## 초기 검토안

<details>
<summary>개편 전 아이콘 제안 보기 · 명령 17개, 하단 메뉴 아이콘 전환안, 주민 수 표시 등</summary>

첫 묶음은 **명령창의 반복 그림 교체 → 하단 메뉴 9개 → 재고와 경보** 순서로 권한다. 같은 그림을 보고도 다른 행동을 구별해야 하는 곳부터 고친다. 아래 우선순위는 화면 개선 순서다.

### P0 · 명령창과 상시 HUD

#### 1. 명령창

개편 전 데모 화면에는 첫 줄 13개와 둘째 줄 앞 4개, 총 17개 명령에 같은 곡괭이 그림이 붙어 있었다. [GridWorkOrders](../../Assets/Scripts/World/Presentation/GridWorkOrders.cs)는 채취 종류와 굴착에 같은 그림을 지정했다. 등장하는 명령의 수는 월드와 콘텐츠에 따라 달라진다.

| 당시 명령 | 권장 그림 | 화면에 남길 글자 |
|---|---|---|
| 벌목 · 묘목 베기 · 그루터기 제거 | 도끼와 나무 · 작은 싹과 도끼 · 뿌리째 뽑힌 그루터기 | 세 명령은 짧은 이름 병기 |
| 풀·잎 채취 · 덤불 제거 · 약초 캐기 · 곡식 베기 | 풀잎 묶음 · 가위와 덤불 · 잎과 뿌리 · 낫과 이삭 | 제거와 채취를 구별할 이름 |
| 열매 따기 · 꿀 채취 | 열매 송이 · 벌집 | 그림만 표시 |
| 버섯 따기 · 동굴 버섯 채취 | 갓버섯 · 바위 밑 발광 버섯 | 두 종류의 이름 |
| 돌 채취 · 암반 핵 파편 채취 · 굴착 | 돌무더기 · 빛나는 파편 · 지층에 꽂힌 곡괭이 | 파편 이름과 굴착 |
| 낚시 · 사냥 · 흔적 조사 | 낚싯바늘과 물고기 · 활 · 발자국과 돋보기 | 그림만 표시 |
| 조사 · 작업 허용 · 우선 작업 | 지형과 돋보기 · 체크 · 깃발과 별 | 우선 작업 |
| 채취 취소 · 작업 보류 · 현장 취소 | 채취 도구에 사선 · 일시 정지 · 공사 표지에 사선 | 적용 대상과 취소·보류 문구 |
| 철거 | 기존 철거 그림 유지 | 철거 |

명령창과 나무·광석 등을 선택했을 때의 실행 버튼에는 같은 그림을 쓴다. 새 채취 대상은 기존 작업 그룹에 맞춰 그림을 선택할 수 있게 한다. [공통 명령 타일](../../Assets/Scripts/World/Presentation/GridCommandTiles.cs)의 취소용 X와 창 닫기 X는 같은 줄에서 혼동되지 않게 한다.

#### 2. 하단 메뉴 9개

| 위치 | 당시 버튼 | 권장 그림 | 기본 표시 |
|---|---|---|---|
| 왼쪽 | 업무 | 체크가 들어간 작업표 | 그림만 |
| 왼쪽 | 건설 | 벽돌과 망치 | 그림만 |
| 왼쪽 | 명령 | 지시 깃발과 커서 | 그림만 |
| 왼쪽 | 월드맵 | 지구본 | 그림만. 거점 지도의 접힌 지도와 구별 |
| 왼쪽 | 장비 | 흉갑 | 그림만 |
| 왼쪽 | 의뢰 | 봉인한 두루마리 | 그림만 |
| 왼쪽 | 교역 | 저울 | 그림만. 펼침 상태 유지 |
| 오른쪽 | 구획 | 점선으로 둘러싼 격자 | 그림만. 활성화한 동안 테두리 강조 |
| 오른쪽 | 메뉴 | 가로줄 세 개 | 그림만. 펼친 메뉴 안의 항목명은 유지 |

[하단 메뉴 구성](../../Assets/Scripts/World/Presentation/GridSandbox.uxml)과 [플레이 중 추가되는 장비·의뢰 버튼](../../Assets/Scripts/World/Presentation/GridSandboxTools.cs)을 함께 확인했다. 일시 정지 기호와 1×·3×·4×는 그대로 둔다.

#### 3. 항상 보이는 정보와 경보

| 위치 | 아이콘화할 부분 | 계속 보여줄 정보 |
|---|---|---|
| 왼쪽 위 던전석 | 보라색 결정 · 체력은 하트 · 선행 연구는 책 | 레벨, 현재/최대 체력, 단계 목표와 다음 행동, 연구 진척 |
| 왼쪽 재고 | 분류별 접기와 즐겨찾기를 지원하고 141종에 그림을 연결 | HUD에는 사용 가능량을 표시한다. 보관·예약·부패 수량은 도움말과 전체 재고창에서 확인한다. |
| 상단 주민 명단 | ‘주민 3명’에서 ‘주민’을 사람 실루엣으로 교체 | 기존 초상화, 이름, 기분 막대와 인원수 |
| 오른쪽 아래 달력 | 맑음·비·눈 등 날씨는 해당 기상 그림, 온도는 온도계 | 날짜, 시각, 온도 수치와 단위 |
| 침공 · 피격 | 침공은 붉은 경고 삼각형, 주민 피격은 주황색 충격 표시 | 침공 인원, 피격자 이름, 접근·도착 단계 |
| 기타 알림 | 합류는 사람과 더하기, 응급 상황은 의료 가방, 통로 단절은 끊긴 길, 발견은 대상 그림 | 대상 이름, 사건 결과, 필요한 대응 |

근거는 [거점 HUD](../../Assets/Scripts/World/Presentation/GridColonyHud.cs), [던전석 목표](../../Assets/Scripts/World/Presentation/DemoObjectiveHud.cs), [사건 알림](../../Assets/Scripts/World/Presentation/GridEventNotifications.cs), [침공 동향](../../Assets/Scripts/World/Presentation/GridFirstRaidNotification.cs)이다.

### P1 · 건설, 시설, 주민 조작

| 화면 | 그림만 쓸 후보 | 그림과 글자를 함께 쓸 후보 |
|---|---|---|
| 공통 패널 | 닫기 X, 펼치기·접기 꺾쇠, 대상 전환은 겹친 카드와 화살표 | 같은 대상의 이름과 현재 선택 상태 |
| [건설 목록](../../Assets/Scripts/World/Presentation/GridBuildPalette.cs) | 시설 그림, 재료 아이콘, 상세정보 버튼, [배치 가능 색상과 방향 화살표](../../Assets/Scripts/World/Presentation/GridPlacementPreview.cs) | 시설명, 분류, 재료 수량, 제작법과 재질별 수치 |
| [시설 선택](../../Assets/Scripts/World/Presentation/GridFacilityPanel.cs) | 대상 전환, 개별 슬롯 전체 선택·해제 | 설치 요청·장식 해제·설치 취소, 배정과 해제. 기존 철거·업그레이드·수리·재건 타일은 유지 |
| [연구](../../Assets/Scripts/World/Presentation/GridResearchPanel.cs) | 앞당기기·뒤로 보내기는 대기열 순서 화살표 | 연구 예약·예약 취소, 과제명, 선행 조건과 소요량 |
| [생산](../../Assets/Scripts/World/Presentation/GridProductionPanel.cs) | 주문별 수량 조절, 해당 행만 지우는 취소 버튼 | 주문 추가, 현재 작업 취소, 작업 보류, 자동 보충 중지·재개. 생산품·재료·목표량 유지 |
| [업무와 시간표](../../Assets/Scripts/World/Presentation/GridWorkBoard.cs) | 자유·업무·여가·수면의 한 글자 칸을 열린 원·도구·음표·달로 교체. 전체 선택·해제는 체크 상자 | 범례, 작업 종류, 우선순위 숫자, 시간, 일괄 적용 대상 |
| [주민 우클릭](../../Assets/Scripts/World/Presentation/GridCharacterOrderMenu.cs) | 공통 닫기 | 이동·후퇴·공격·우선 운반·우선 제작·수거 후 착용에 방향·검·상자·도구·장비 그림 병기. 대상명과 횟수 유지. 기존 징집·지시 취소 타일은 유지 |
| [장비](../../Assets/Scripts/World/Presentation/GridEquipmentPanel.cs) | 슬롯별 방어구·무기 그림, 전체 선택·해제 | 착용·교체·벗기, 재장전·장전 중단·탄약 꺼내기, 적용할 주민과 장비명 |

### P2 · 결과를 확인해야 하는 패널

| 화면 | 붙일 그림 | 글자로 확인할 내용 |
|---|---|---|
| 의뢰·교역 | 두루마리, 보상 상자, 저울, 마차 | 수락·포기·보상 받기, 매입·납품, 수량·단가·총액, 상단 보내기 |
| 지역 월드맵·원정 | 본거지, 요새, 나침반, 보급품, 귀환 화살표 | 직접 지휘·자동 공략·답사, 출정·투입·철수, 목적지와 비용 |
| 재배·식탁·영업 | 씨앗, 식기, 가격표, 열린 문·닫힌 문 | 계획 적용, 현재 식물 제거, 보충 중지, 판매 중지, 손님 대피 |
| 의료·수감 | 의료 가방, 치료 도구, 수갑 | 주민·환자 이름, 처치 시작과 중단, 포획·호송·담당 해제 |
| 던전석 업그레이드 | 재료 그림, 잠금, 완료 체크 | 현재와 다음 레벨, 해금 시설, 보유·부족·입고 수량, 확정 버튼 |
| 게임 메뉴 | 저장, 불러오기, 재시작, 타이틀 이동 | 저장 대상, 덮어쓰기·저장 없이 나가기·다시 시작 등 선택 결과 |

### 적용할 때 확인할 점

- 그림만 있는 버튼은 마우스를 올리거나 키보드로 포커스를 옮겼을 때 이름과 실제 단축키를 표시한다. 사용할 수 없다면 이유를 함께 보여준다.
- 켜짐·꺼짐은 색과 함께 아래 띠나 체크로 구별한다. 색만 바뀌는 표시와 여러 기능에 반복되는 같은 그림은 피한다.
- 우선 확인할 장면은 명령창에서 벌목·사냥·굴착 찾기, 두 지도의 버튼 구별, 재고 부족과 피격 알림 읽기다. 새 게임과 주민·시설이 늘어난 저장본에서 모두 확인한다.

검토 범위는 당시 데모 플레이 캡처와 소스였다. 명령창, 나무 선택, 건설 목록, 연구, 던전석 업그레이드, 식탁, 평상시와 침공 HUD는 화면을 대조했다. 나머지 세부 패널은 코드로 확인했다. 타이틀·시작 설정, 샌드박스용 편집 도구와 개발자 진단 버튼은 제외했다.

</details>
