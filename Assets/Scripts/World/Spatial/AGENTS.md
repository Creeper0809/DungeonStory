# DungeonStory.World.Grid

`WorldGridSimulation`과 `Grid`가 셀·경계·배치·방과 환경 변화를 관리한다. `Environment`와 `Navigation` 폴더도 이 어셈블리에 속하며 환경 전이와 경로 탐색을 각각 맡는다.

CellData.IsNaturalTerrain은 자연 암반과 자연 공동의 흙 배경을 구분하는 원본 셀 속성이다. 자연 암반은 Blocked, 자연 공동은 Interior이며 IsExcavated는 실제 굴착 이력으로 따로 유지한다. 생성기·표시는 셀 배열을 직접 변경하지 않고 Grid가 초기 입력을 복사해 소유한다. 요새의 일반 Blocked 외곽에 자연 지형 표시를 소급 적용하지 않는다.

방을 나누는 벽과 통과 가능한 경로는 여기서 판단한다. 어느 방의 계산대를 이용할지, 무엇을 배달할지는 Shops와 작업 제공자가 정한다.

CellBoundary.ConnectsServices는 SO로 작성한 중문의 서비스 연결 속성이다. RoomMap.AreServiceConnected는 별도 DSU 조회로 연결된 방을 묻고 원래 RoomId·열·가스·빛 경계를 합치지 않는다. 연결 속성 revision과 방 분류 revision에서만 캐시를 재구성하며 문 개폐·권한 변경만으로 재구성하지 않는다. 개폐/권한 명령은 이 속성을 보존하고 경계 값 비교는 Admission의 의미와 서비스 속성까지 포함한다.

굴착의 Blocked→Interior 변경은 WorldGridSimulation이 셀·보행 revision과 방·열·가스·조명 연결을 함께 갱신한다. GridChange.Cells는 읽기 전용 변경 값이며 셀 setter를 공개하지 않는다. 자연 암반은 위 칸의 지지가 되며 시설 지지를 제거하는 굴착은 바닥이 먼저 마련되어야 한다. WorkArea의 제외 작업면은 경로 선택과 도착 검사를 함께 제한한다.

TraversalProgress는 한 걸음의 유효성·소요 시간과 남은 이동 시간 계산을 공유한다. 경로 재탐색, 문 접근 권한, 도착 효과는 이동 주체가 처리한다.

환경 조정자는 가스 정의·종류·활성 셀 조회를 `IGasFieldReader`로 요청한다. `GasField`가 이 조회와 가스 상태를 소유하며, 가스 조회 기능이 없는 모듈은 가스 종류로 취급하지 않는다.

WorkplaceApproach는 시설과 재배 슬롯 등 작업 제공자가 공유하는 불변 접근 주소·revision·위치·영역 계약이며 Grid가 소유한다.

IThermalEnvironment는 실제 흡열·배열을 한 명령으로 처리하는 제한된 포트다. RoomTemperatureSystem이 현재 방 분류·부피·대상 온도·배열 여유를 재검사한 뒤 두 방의 열량을 함께 변경한다. 같은 방의 양쪽 접촉이나 실외 흡입은 거절하고, 실외 배열은 기존 외기 경계를 따른다.

NavigationRoutes는 불변 방향성 경로 트리다. TryGetCost는 한 목적지의 도달 여부와 비용 값만 반환하며, 전체 경로를 만들기 전 후보를 비교하는 데 사용한다. 원본 트리·배열은 공개하지 않는다.

경로 스냅샷의 도달 비트맵·비용·이전 단계 배열은 스냅샷이 소유한다. 탐색용 재사용 버퍼와 공유하거나 외부에 공개하지 않는다. 셀 번호 기반 통로 인덱스는 NavigationService가 링크 추가·제거 때 함께 갱신한다. 공간 수정 후 이전 스냅샷의 내용은 유지하되 기존 revision 판정으로 사용 가능 여부를 확인한다. 이 인덱스들은 저장 대상이 아니다.

IEnvironmentDerivedModule은 다른 권위 상태를 현재 조회하는 환경 채널이다. 별도 체크포인트·누적 버퍼를 만들지 않으며 환경 저장/복원 개수에서 제외한다. 화염의 실제 상태는 Fire가 소유한다.

NavigationService는 경로의 월드·불변 정책·통행 지형·링크·관련 환경 채널 revision을 함께 판정한다. IsPathCurrent와 GetTraversalRevision만 외부 실행자에게 제공하며 내부 유효성 토큰과 채널 벡터를 노출하지 않는다. MapRoutes에서 늦게 만드는 경로도 탐색 당시 토큰을 공유한다. 경로 캐시는 기존 4096단계 한도를 유지하고 정책 추적은 약한 키로 수명을 제한한다. 경로/토큰은 저장하지 않으며 실제 채널 변화는 보수적으로 무효화한다. 무관 채널은 조건에 넣지 않는다.

CanReceiveEmission은 실제 채널 소유자의 배출 수락 여부를 묻는 조회다. 함정 등 순간 출력은 기존 Emissions.Deposit으로 누적하고 열·가스 전이는 기존 환경 틱에서 처리한다.

WeatherPattern은 불변 날씨 정의·시드와 절대 달력 분/외기 온도로 강수 종류·강도·빛 배율을 조회한다. 별도 시계나 가변 RNG를 만들지 않는다. 날씨 표현은 Presentation, 시간 진행은 Calendar가 맡는다.

WorkArea.WithUpperSideApproaches는 단일 셀 작업 영역에 위 대각 작업면 두 곳을 추가하는 불변 옵션이다. 두 직교 경계를 기존 Navigation.CanInteractAcross로 순서대로 검사하여 중간 셀의 실제 점유 가능 여부와 벽·바닥 차단을 함께 따른다. 이동 링크나 대각 이동 규칙은 추가하지 않는다.
낮은 턱은 링크 없는 한 칸 대각 보행으로 Navigation이 검사한다. 양끝 지지·상단 빈 공간·두 모서리 경계·문 권한을 만족해야 하며 직선 수직 점프와 두 칸 낙하는 허용하지 않는다. ForMobility는 보행 능력으로 자연턱 허용만 제한하는 불변 정책을 재사용하며 실제 신체/가방 상태는 호출자가 제공한다. PositionLift는 논리 도착을 바꾸지 않는 공통 표시 보간이다.


WorldGridSimulation.BindFluidMedium은 Navigation과 GasField에 같은 수심 조회 소유자를 한 번 연결한다. GasField는 수심 .99 이상인 셀의 기존 농도를 유지하고 기체 이동·자연 감쇠·신규 배출을 중지한다. 배수하면 기존 농도에서 확산·감쇠를 재개하며 방 분류는 바꾸지 않는다. 동결 비트와 기체 이웃 인덱스는 저장하지 않고 수심 revision으로 재구성한다. 물이 있는 좌표의 읽기 전용 뷰와 직전 침수 셀만 검사하여, 배수로 목록에서 사라진 셀도 해제하며 마른 지도 전체를 순회하지 않는다.

WorkArea.AtStandingCell은 작업 제공자가 검증한 작업면 하나로 후보와 도착 판정을 함께 제한한다. 기존 상호작용 경계/대각 검사는 유지한다.
취수용 upper reach는 시작 작업면의 실제 보행 가능 여부를 유지하며, 중간 공중 셀은 빈 공간·두 경계 통과만 확인한다. 기존 채굴의 중간 지지 요구는 기본값으로 유지한다.

문 차광은 CellBoundary.LightTransmission에서 공유한다. 열린 문 .55, 닫힌 문 .025이며 값 변화가 BoundaryImpact.Light를 발생시켜 LightingField의 연결과 revision을 갱신한다. 표시에서 게임 밝기와 다른 투과량을 계산하지 않는다.

LightingField는 ICellFieldReader로 패딩을 제외한 현재 밝기 배열의 읽기 전용 span을 제공한다. EnvironmentQuery.TryGetCellValues의 즉시 읽기 계약을 따르며 별도 복사·저장·게시 상태를 추가하지 않는다.

지지된 얕은 물가도 자연 턱 양방향 보행을 허용한다. 깊은 물 진입·상단 공중 수심·경계 차단과 보행 능력 제한은 유지한다. PositionLift는 양방향에 같은 포물선을 적용하며 시간/도착 권위를 변경하지 않는다.

LedgeMotionDefinition은 SO에서 컴파일한 불변 높이 곡선/시간 배율이다. NavigationService가 월드 조립 때 한 번 연결하고 생성한 TraversalStep이 공유한다. 역방향 경로와 경로 추정 하한도 이 이동 비용을 사용한다. 기존 무설정 Grid 생성은 내장 기본 곡선을 사용하며 잘못된 작성 곡선은 거절한다.

수영은 Navigation의 공통 TraversalKind.Swim으로 처리한다. 호흡 공간이 있는 최상단 수면만 점유하며, 한 칸 높이 차의 물가 진입·이탈도 같은 경계와 정책을 검사한다. 수중 하단 셀을 보행 경로로 사용하지 않는다. 신체·하중에 따른 ForMobility는 수영 가능 여부도 제한한다. 잠김 비율은 불변 이동 정책과 SavedTraversalPolicy가 보존한다.

동적 수심의 5% 미만은 표면 젖음으로 일반 보행 비용을 유지한다. 5% 이상부터 기존 얕은 물 비용을 적용한다. 물량·오염과 수영 판정은 보존하며 ITraversalMedium.WadingDepthPercent를 넘나들면 경로 revision을 갱신한다.

목적지 전용 조회는 기존 Search를 공유하고 결과 경로 목록을 만들지 않는다. 단일 목적지 비용 조회는 실패를 포함한 기존 bounded 경로 캐시를 재사용한다. 캐시 미스에서는 PathResult를 만들 수 있다. 다중 후보는 NavigationRoutes.TryGetCost로 비교한 뒤 선택된 경로를 구한다. 실제 경로 요청의 순서·접근 조건은 유지한다.

통행 높이는 불변 TraversalPolicy.StandingHeightCells(기본2)가 소유한다. 경로와 실제 이동은 머리 공간·전 높이의 수직 경계를 공유 검사한다. 계단 개구부는 NavigationService가 링크로부터 재구성하며 별도 저장하지 않는다. 구조 바닥의 전면 보행 지지는 유지하고 계단이 가로지르는 뒤쪽 개구부로만 층간 통과한다. 상부 닫힌 문은 발 높이 개방 명령의 범위 밖이므로 거절한다.

단일 발 높이 문은 CellBoundary.DoorOpeningHeightCells=2의 보행 개구부를 소유한다. 문 바로 위 벽 한 칸은 방·환경 분리 원본으로 유지하며 보행과 로컬 탐험 관찰에서 이 개구부로 처리한다. 이는 기존 196px 문 그림과 64px/cell, 24px 바닥 깊이로 표현되는 2.6875칸 시각 개구부 안에 들어가는 정수 높이다. 문 권한·닫힘/열기 명령은 하단 경계 하나가 소유하고 렌더 문을 추가하지 않는다. 3칸 신장, 낮은 천장, 문 위 별도 닫힌 문과 자연 턱 이동은 기존 높이 검사를 유지한다.

계단의 바닥 뒤쪽 개구부 폭은 TraversalLink.StairWidthCells=3을 공유한다. 링크 제거/복원 시 다시 계산하며 전면 보행 지지와 환경 경계는 유지한다.

DoorPassages는 Grid 경계의 열림 상태에서 닫힘 대기시간만 재구성한다. 실제 변경은 주입된 공간 명령으로 처리하고, 진행 중인 통과/문 위치의 인원은 닫힘을 보류한다. 지연은 저장하지 않고 열린 경계를 복원해 다시 시작한다.

DoorAdmission은 문 경계가 소유하는 불변 출입 규칙(모두/주민/지정주민/금지)이다. UI 허용 목록은 복사·정렬하며 개폐로 사라지지 않는다. 기존 RequiredAccess와 함께 TraversalPolicy.CanPass에서 판정하고 변경은 Grid TraversalRevision을 올려 기존 경로도 재검사한다.

WorldEntrance는 지역 외부 방문의 좌우 경계·전 신장 통과·기존 정책 경로를 판정한다. 내부 힌트를 외곽 도착 셀로 해석하며 도달 가능한 외곽이 없으면 거절한다. 외곽 닫힌 문은 실제로 열리기 전까지 막힌다. 맵 밖 두 칸 접근의 남은 거리와 보행 시간 계산을 공유하고 방문/습격 소유권은 갖지 않는다.

ITraversalCellAccess는 로컬 지식 소유자가 제공하는 읽기 전용 통행 제한이다. NavigationService는 주민 ID가 있는 정책의 목적지·상호작용 대상·중간 간선·실제 이동과 경로 유효성에 같은 포트와 revision을 적용한다. Survey는 알려진 셀의 통행이며 요청 범위는 호출자의 avoiding 조건이 제한한다. 철회 구역 안의 주민은 알려진 셀을 거쳐 작업 허용 구역으로 나갈 수 있고 허용 구역에서 금지 구역으로 재진입하지 않는다. Emergency도 실제 지형·신체·문·환경 검사를 유지한다. 경로 트리는 퇴출 중간 셀과 일반 작업 목적지 자격을 구분한 스냅샷을 소유한다.

CanObserveCell은 열린 하단 문이 소유한 DoorOpeningHeightCells 범위의 상단 Wall도 시야 개구부로 처리한다. 닫힌 문·일반 벽·바닥은 차단하며 전투 HasLineOfSight 계약은 유지한다.

CareReturn은 생존 자가관리 귀환에 알려진 중간 셀을 허용하되 목적지·작업면·상호작용 대상에는 GeneralWork 허가를 요구한다. 경로 검색·거리 트리·실제 이동은 같은 불변 scope를 사용하며, 작업 허용 포켓을 경유해도 귀환을 끊지 않는다.

WorkArea.WithBodyHeightSideApproaches는 단일 셀 굴착에 선택하는 접근 옵션이다. GetStandCount(policy)/Stand(index,policy)는 StandingHeightCells에서 옆쪽 발 위치를 만들고 실제 작업자의 전신 점유와 손 높이의 기존 경계 통과를 함께 검사한다. 기본 시설/작물의 StandCount와 접근 범위는 유지한다.

LightingField는 시간에 따른 광량 확산을 하지 않는다. 통로/차광 경계 변경 시 기존 거리·투과·감쇠식의 정상 상태를 내부 반복으로 계산한 후 한 번 게시한다. 광원 변경은 첫 Accumulate에서, 낮/밤 외광 변화는 기존 1초 간격에서 갱신한다. 광원 목록 비교는 빛 채널만 하며 가스/열 입력 변경은 재계산하지 않는다. 계산 수렴 허용 오차는 밝기 100 중 0.001 미만이고 파생 조명은 기존 lighting-v1-rebuild 저장 계약을 유지한다.
연속된 지형 변경은 다음 조명 조회/revision 조회/환경 입력까지 모아 한 번 계산한다. 조회 시에는 변경된 최종 밝기가 보이므로 경과 시간이나 후속 틱을 기다리지 않는다.

Walk 종류 TraversalLink는 가로1·세로1의 경사 계단이다. 기존 Stairs의 층간 개구부와 분리하며 정책 Walk/신체 보행속도·전높이 통과 검사를 공유한다. 연결 경사면의 상단 지지는 NavigationService가 아래에서 위 순서와 지형/링크 revision으로 재구성한다. 경사 조각이 있는 두 셀 사이에는 자연 점프를 선택하지 않는다. 저장은 기존 링크 원본만 보존한다.

지지가 사라져 이전 수면의 공중 셀에 남은 출발점은 바로 아래 점유 가능한 셀로 한 칸 하강한 뒤 이동한다. Navigation의 경로·역방향 비용·실행 검사가 같은 IsFall 단계를 쓰고 0.5초 가속 보간으로 표시한다. 바닥/지붕을 통과하거나 공중으로 오르는 경로는 허용하지 않는다. 기존 깊은 물에 잠긴 지상 출발의 탈출 규칙은 유지한다.

RoomInfo.IsEnclosed는 방 연결 탐색에서 실제 월드 가장자리로 열려 있는지 판정한다. 지상 Exterior 원본을 유지한 채 건설한 거처도 폐쇄 공간으로 조회할 수 있다. IsExterior의 기존 환경 의미는 유지하며, 두 조회는 같은 경계 변경/revision에서 재구성하고 저장하지 않는다.

가스 종은 조립부에서 전달한 정의 목록만 등록하며 0종도 허용한다. 연기·유독 가스의 암묵 주입은 없다. 농도·확산·감쇠·공기질·체크포인트는 동일한 등록 목록을 사용한다.

BoundaryProfile은 등록 경계 정의의 안정 ID·개구 높이·개폐 상태별 방/열/기체/액체/빛 물성을 담는 불변 입력이다. CellBoundary는 현재 종류와 출입 권한, 같은 Profile 참조를 보존한다. 기존 직접 생성자는 기존 물성을 쓰는 소스 호환 경로이며, SO로 완공한 경계는 선택 정의의 Profile을 사용한다. 문 개구의 이동과 관찰은 동일 OpeningHeight를 읽는다. Grid의 관찰 탐색 상한은 실제 적용한 문높이에서 재구성하며 저장하지 않는다.

파괴된 문의 일반 Open 프로필은 원래 정의 ID와 OpeningHeight만 이어받고 통과 권한·문 개폐·서비스 연결은 갖지 않는다. 원래 문과 권한은 Construction의 재건 의도가 보존한다. 이동·관찰·상부 벽 표시가 같은 개구 높이를 사용하며, 저장은 원래 등록 정의와 현재 Open 상태에서 프로필을 재구성한다.

날씨 ID와 출력은 등록 WeatherEventDefinition 및 가중 선택 목록이 소유한다. WeatherKind는 물리 강수 분류만 나타내며 강수 없는 선택 이벤트도 환경 출력을 낼 수 있다. cycle별 선택은 독립 해시 채널로 결정하고 진행 캐시를 저장하지 않는다. EnvironmentStepInputs의 외기 변경은 기존 고정 열원 목록을 공유하고 외부 가스 입력을 복사 검증한다.

수평 개폐 경계는 기존 ClosedDoor/OpenDoor 상태와 BoundaryProfile.Axis=Horizontal로 작성한다. 닫힘은 지지, 열림은 지지 제거이며 실제 개폐 원본은 Grid에만 둔다. 수평 개구는 양쪽 셀의 암반·지지 제공/차단 시설을 검사하고, 닫힘의 신체 점유는 호출자가 제공하는 공통 경계 점유 조회로 거절한다. 일반 보행 출입 metadata와 DoorPassages 자동 닫힘은 수직문에만 적용한다. 프로필 ID와 기존 종류가 축·개폐 복원의 원본이다.

EnvironmentSimulation의 CanConsumeGas/TryConsumeGas는 등록 기체의 공개 농도만 동기 소비한다. GasField는 활성 셀·채널 revision·인접 준비 밴드를 갱신하고 이미 누적된 미공개 입력을 보존한다. 파생 공기질/광량은 기체 자원으로 소비할 수 없다.

EnvironmentSimulation.InitializeLighting은 새 지형을 만들 때 첫 탐사 기억보다 먼저 검증된 기후 입력으로 조명의 초기 전파를 계산한다. 기존 조명 해석기를 사용하고 환경 시계와 다른 채널은 진행하지 않는다. 조명 입력을 이미 받은 뒤의 재초기화는 거절한다.
