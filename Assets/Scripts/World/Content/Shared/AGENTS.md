# DungeonStory.World.ContentDefinitions

WorldSymbolProfileSO의 attachmentSprite/attachmentPixelsPerCell은 설치 소품의 원화와 도트 밀도다. 좌표·정렬·표시 깊이와 개인/시설 소유 범위는 FacilityFurnishingSO의 슬롯이 정의하며, 표시기가 품목 태그로 종류를 추론하지 않는다. WorldHarvestSourceSO.DisplayName은 채집원 선택의 표시명만 제공한다.

WeaponMaterialSO는 장비와 함정이 공유하는 불변 소재 정의다. Combat의 같은 소재 계수를 컴파일하며 실물 소유·장착·피해 실행은 보관하지 않는다.

`WorldItemSO`, `WorldTagSO`, `EnvironmentChannelSO` 등 여러 모듈이 함께 참조하는 콘텐츠 정의와 안정 ID 규칙을 둔다.

`PerishabilityProfileSO`는 식품과 개별 생체 재료의 기준 보존 시간과 온도별 노화율을 불변 Inventory 정의로 컴파일한다. 실제 보존 잔량·물량·예약은 보관하지 않는다. 콘텐츠 관계와 월드별 정의 재사용은 조립부가 연결한다.

시설 레시피는 Facilities, 건설 단계는 Construction.Authoring처럼 한 기능에서만 쓰는 정의는 소유 모듈에 둔다. 설치 후 달라지는 재고나 환경값은 해당 인스턴스가 관리한다.

`WorldSiteArtSO`와 `WorldSymbolProfileSO`는 여러 작성 모듈이 참조하는 불변 외형 자료다. 셀 비율에 따른 계단 그림 범위도 팔레트에서 계산하고, 실제 그리기와 소품 겹침 검사가 같은 계산을 사용한다. 런타임 렌더러와 캐시는 Presentation이 소유한다.
WorldSymbolProfileSO의 groundSprite와 groundHeight는 자연 자원 지면 표시의 그림과 셀 기준 높이다. 미지정 프로필은 기존 기호를 유지하며, 아이템 운반·벨트 기호는 기존 shape/color/accent를 사용한다.

WorldSiteArtSO의 비·눈 외형은 색·안개 높이·바람·낙하 속도·입자 크기와 강수량을 정의한다. 강수 강도에 따른 눈폭풍 전환점·강설 배수·풍속·돌풍 세기/주기·안개 농도/높이 배수도 이 불변 정의에 둔다. 보통 눈과 눈폭풍은 같은 입자 크기를 사용한다. 강수 발생·기온 판정과 표시 시각/차단 캐시는 소유하지 않는다.

PrecipitationAppearance.ParticleCellWidth는 그리드 한 칸 기준의 기본 폭이다(기본 비0.012/눈0.02). 화면 해상도별 크기와 가시성 보정은 Presentation이 계산한다.

눈폭풍의 입자 선명도와 짧은 잔상 시간도 같은 외형 정의에 둔다. 잔상은 입자 본체 크기를 바꾸지 않으며, 표시와 벽 차단은 Presentation이 함께 처리한다.

WorldSiteArtSO의 landscapeSurfaceRow는 논리 셀 기준 표시용 지표 행이다(기본 0). 지형·통행·굴착 상태를 변경하지 않으며 Presentation에서 하늘·외곽 지표 배치에 사용한다.
TraversalProfileSO는 자연턱 허용과 최소 보행값을 불변 이동 정책으로 조립한다. 현재 신체·가방 상태나 이동 진행률을 SO에 저장하지 않는다.


WorldSiteArtSO는 원화 픽셀 밀도·문 개폐 스프라이트·지형 변형과 배경 시차를 정의한다. WorldSymbolProfileSO는 자원 나무의 줄기·수관 쌍과 밀도를 정의한다. 표시 시각·타일 캐시·흔들림 진행은 Presentation이 소유하며 정의에 실행 상태를 넣지 않는다.


WorldSiteArtSO.floorWalkDepthPixels는 바닥 상면 뒤 경계에서 발을 놓을 선까지의 원화 픽셀 깊이다. 실제 바닥 유무와 좌표 보간은 Presentation이 판단하며 SO에는 인물 위치/이동 상태를 저장하지 않는다.

WorldSiteArtSO.surfaceDepthPixels는 실내외 공통 상면 깊이로, 원화의 잔디·바닥 면과 일치시킨다. floorWalkDepthPixels는 그 면 안의 보행선이며 상면 깊이를 넘지 않는다. 벽 밑면/문턱의 표시는 Presentation이 맡고 논리 좌표는 변경하지 않는다.

WorldSiteArtSO의 unlitSurfaceTint/interiorLightTint/wallpaperLightScale은 표시용 어둠·실내 색·벽지 명암이다. 실제 밝기와 차광은 기존 환경 조회를 사용하며 SO에는 현재 조명이나 광원을 저장하지 않는다.

WorldSiteArtSO의 AtmosphereAppearance는 햇빛·달빛 색과 농도, 광선 기울기·간격·폭, 잎 무늬, 먼지 밀도·농도·속도를 정의한다. 실제 차광과 메시·표시 시각은 Presentation이 소유한다. 다른 장소의 분위기는 같은 정의로 작성하며 날씨 발생이나 조명 시뮬레이션에 쓰기 권한을 갖지 않는다.
irregularity는 광선 간격·폭·농도의 변동 정도다. 0은 같은 간격/폭이며 높이면 빈 구간과 가는 빛·굵은 빛이 섞인다. 패턴은 월드 좌표로 고정하고 실행 중 무작위 상태를 SO에 쓰지 않는다.

WorldSiteArtSO.Water는 얕은 물/깊은 물 색, 낮밤 반짝임, 깊이 명암 범위, 파문 수명·빗방울/발걸음 크기를 불변 WaterAppearance로 정의한다. 실제 수심/수면과 빗방울/보행 접촉은 Presentation이 소유 모듈의 조회를 읽어 표시하며 SO에 현재 물량이나 연출 시간을 저장하지 않는다.

WorldSiteArtSO.SurfaceLighting은 달빛·실내 가장자리 빛의 색/강도와 금속 반짝임 강도·주기를 불변 설정으로 소유한다. 실제 밝기·소재마스크·시계·텍스처는 Presentation이 관리한다.

SurfaceLightingAppearance는 낮 햇빛·대비·금속 HDR 발광·Bloom 강도를, AtmosphereAppearance는 원경 안개 혼합과 채도를 정의한다. 현재 낮밤과 날씨·카메라 후처리 상태는 Presentation이 관리한다.

WorldSiteArtSO.earthShadeDepth는 흙 단면이 지표에서 어두워지는 표시 깊이다. 지표 높이와 표시 텍스처는 Presentation이 관리하며 지형·광량·굴착 상태는 SO에 저장하지 않는다.

AtmosphereAppearance의 sunShadowOpacity/moonShadowOpacity는 표시용 그림자 농도다. 시간 광원의 각도에 상한을 걸지 않는다. slope는 달력이 비활성인 월드의 고정 방향에만 사용한다. 실제 날짜·일조 길이는 Calendar, 차단 투영은 Presentation이 소유한다.

WorldSiteArtSO.SurfaceDetails는 젖음 건조·수위 흔적·통행 흔적 회복 시간과 발자국 수명/색을 불변 외형 정의로 둔다. 실제 물량/강수/보행과 표시 이력은 소유하지 않는다.

WorldSymbolProfileSO.Bucket과 cargoUnitsAtFull은 운반물 형태와 가득 찬 모습을 표시할 기준 수량이다. 실제 운반량·물량·용량은 소유하지 않는다. Presentation이 가방 원본 수량으로 수면/광석 더미 높이를 표시한다.

WorldSymbolProfileSO.carriedSprites는 적은 양부터 가득 찬 양까지의 운반 외형이다. cargoUnitsAtFull로 그림만 선택하며 실제 용량/물량을 변경하지 않는다. 미지정 콘텐츠는 기존 기호를 유지한다.

LedgeMotionSO는 Inspector AnimationCurve와 높이·시간 배율을 불변 LedgeMotionDefinition으로 컴파일한다. 상태를 소유하거나 이동을 진행하지 않는다. WorldContentCatalogSO가 연결하고 복원은 원래 월드의 불변 정의를 재사용한다.

WorldSiteArtSO.subsurfaceBackdropTint와 WaterAppearance.refractionPixels/wavePixels/waveSpeed/causticStrength는 저지대 배경 색조·정수 픽셀 굴절·수면 흔들림·수중 빛 무늬를 정의한다. 실제 물량이나 높이를 변경하는 설정이 아니다.

WorldSiteArtSO의 meadowProps/bankProps/sceneryDensity는 건조 지표와 물가의 장식 원화·밀도를 정의한다. 자원/물량/충돌/저장 상태를 소유하지 않는다.

WorldSiteArtSO의 backdropTrees/relief/hillSpan/treeSpacing/treeDensity는 시드 외곽 배경의 불변 원화·수치다. 저장된 지역 시드와 지표 조회에서 Presentation이 표시용 높이표/나무 배치를 재구성한다. 정의가 게임 지형·자원·카메라 상태를 소유하지 않는다.

LocalExplorationProfileSO는 빛 채널 정의, 관측 반경, 광량 기준과 최초 지상 관측의 작업 허용 정책을 불변 ExplorationDefinition으로 컴파일한다. 개인 시야·탐험 이력·조사 요청은 SO에 저장하지 않는다.

UndergroundSceneryProfileSO는 건조·습윤 이끼, 자갈, 드문 천장 광물의 원화·픽셀 밀도·밀도·색을 소유하고 WorldSiteArtSO가 참조한다. 실제 지형·현재 수심·시야·자원 수량은 저장하지 않는다.

WorldSiteArtSO.darknessEdgeCells/darknessClearLight는 표시 전이폭과 완전 노출 조도다. 실제 공개 임계값은 LocalExplorationProfileSO가 소유한다.

UndergroundSceneryProfileSO의 walls/floors는 연속 암벽 패턴과 보행면 원화 타일이며 장식 배열과 같은 native 픽셀 밀도를 쓴다. 자연 지형·채굴·물량 상태는 기존 소유자가 유지한다.

WorldSiteArtSO.slopedStair와 slopedStairFootPixels는 1×1 경사 조각의 원화와 발 기준점이다. 통행·지지는 Navigation이 소유한다.

WorldSiteArtSO.StairLandingBounds는 실제 TraversalLink.OpeningWidth를 받아 양쪽 landing의 같은 정수 시작열과 폭을 계산한다. 기존 네 인자 호출은 기본 폭3을 유지하며, 원화 크롭·반복과 캐시는 Presentation이 소유한다.

StairwaySO는 새 계단 링크의 개구 폭·비용·양방향 여부와 표시명을 작성한다. 링크가 생성되면 값은 불변 TraversalLink에 복사되며 내비게이션과 표현이 같은 폭을 읽는다. 링크 저장은 실제 폭을 보존하고 원화·선택 UI는 이 정의에 상태를 쓰지 않는다.

CombatManaBlockEffectSO와 CombatIgnitionEffectSO는 각각 기존 신체의 마나 사용 차단 시간과 Fire의 실제 가연물 점화 노출량을 작성한다. 실행 전 소유자 preflight를 거치며 가연물 없는 위치를 가짜 불/환경값으로 대신하지 않는다.

ForcedMotionProfileSO.impulseToVelocity는 X=질량/저항을 반영한 충격량(cell/s), Y=초기 속도 변화(cell/s)를 작성한다. (0,0)에서 시작하는 비감소 곡선을 65개 불변 샘플로 컴파일하고 마지막 샘플의 기울기를 범위 밖에도 적용한다. 기본 직선은 기존 선형 결과를 유지하며 AnimationCurve를 런타임 정의에 보관하지 않는다. 마찰은 현재 작성된 profile 값이며 신체의 냉기 상태를 지면 얼음으로 간주하지 않는다.

ForcedMotionProfileSO.waterCushionHeightPerDepth는 실제 이어진 액체 수심 한 cell당 차감할 낙하 높이(cell/cell)다. waterVelocityRetention은 착수 직후 속도와 잠긴 동안 종단 속도에 적용하는 비율이다. 실제 수심/수면을 복제하거나 냉기 상태를 물·얼음으로 대체하지 않는다. 피해 상한과 신체 기준은 기존 낙하 계약을 유지한다.
