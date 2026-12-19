# DungeonStory.World.Editor

루트에는 선택 SO를 편집하는 범용 Windows/Inspector와 manifest·atlas 공통 importer를 둔다. 고정 Demo/Sandbox/원본 콘텐츠를 작성·이관하는 명령과 그 전용 보조 작성기는 Legacy 폴더로 구분하며 같은 World.Editor 어셈블리를 사용한다. 기존 namespace·메뉴·GUID를 유지한다. 원정 관련 및 혼합 DemoScene 작성기는 사용자 동결 지시에 따라 이번 이동에서 제외했다.

CurrentSpeciesAuthoring은 명시적으로 준비한 CurrentSpecies manifest의 레이어·염색 데이터·템플릿 참조를 읽어 기존 외형 SO의 GUID/form을 보존하며 갱신한다. 새 종족은 기존 신체 계획·리그와 외형 계약을 조립해 두 월드 카탈로그에 등록한다. 실제 인물의 종족·염색·실물 장비나 저장 상태를 고치지 않는다. 준비한 현재 manifest가 있으면 이전 CurrentCharacterBody/SlimeSpecies 명령도 같은 importer를 사용해 옛 파일로 되돌리지 않는다. 원본은 별도 Aseprite export 도구가 복사한 뒤 읽기 전용으로 추출하며, 슬라임 원색은 흑백이고 material4 채널이 선택한 몸빛을 적용한다.

에디터에서 월드 콘텐츠 에셋을 구성하고 샌드박스 동작 검증과 측정용 Player 빌드를 실행한다. `GridSandboxVerification`은 Play 검증 진입점이다.

게임 규칙의 구현은 Player에서도 쓰는 도메인에 둔다. 검증은 그 규칙의 실제 명령을 호출하고 결과를 관찰한다.
TraitModuleStarterAssetSetup은 효과·조건 SO를 재사용하는 실제 특성을 작성하고 GridDefinition이 참조하는 카탈로그의 주민 일과에 등록한다. 기존 특성 값·연결과 시작 추첨 그룹은 보존한다. 런타임의 효과 계산·조건 평가·보유 상태·저장은 Residents/Actors에 유지한다.
WorldHealthSilhouetteAuthoring은 기본 사람형·곤충형 리그에 누락된 건강 윤곽을 에디터 API로 작성한다. 기존에 작성된 윤곽은 덮어쓰지 않는다. 실제 표시와 부위 연결은 리그 SO가 정의하며 이 작성 도구에 런타임 종족 판정을 두지 않는다.
HealthSilhouetteWindow는 리그의 건강 윤곽·부위 참조를 SerializedObject와 Unity Undo로 편집한다. HealthSilhouetteCanvas는 점 선택·드래그·삽입·삭제와 그림만 맡는다. 새 윤곽은 적용 전까지 임시로 두며 잘못된 윤곽/중복 부위는 에셋에 반영하지 않는다. 내부 장기 표시는 현재 BodySlot 부모 관계를 읽어 안내하고 신체 규칙이나 별도 상태를 만들지 않는다.
내부 장기 영역의 조건부 표시도 같은 리그의 internalOverlay로 편집한다. 기본 장기 윤곽 작성은 누락된 부위에만 추가하고 기존 윤곽/표시층 설정은 보존한다. 런타임에 장기 이름별 좌표 분기를 추가하지 않는다.

WorldContentWindow는 새 월드 SO의 검색·타입 분류·연결 인스펙터를 제공하고 WorldContentLibrary가 에셋 조회/생성/참조 연결을 맡는다. InspectorElement/SerializedObject의 직렬화와 Undo를 재사용하며 이 창에서 편집한 연결 에셋도 변경 저장에 포함한다. 복제는 안정 ID를 새로 발급하고 기존 참조는 공유한다. 생성물은 초안이며 카탈로그에 자동 등록하지 않는다. ID·참조 검사는 빈 ID, 같은 ID의 검토 후보, 끊어진 에셋 참조까지만 다룬다. 종족/시설 등의 소유 범위 및 게임 규칙은 기존 콘텐츠 컴파일러가 판정한다. 편집 편의를 위해 런타임 API나 Odin 의존성을 추가하지 않는다. WorldContentInvariantAuditor는 카탈로그 SO의 연구 DAG·전수 연구 순서 데드락·정수 그램 질량 보존·차익거래 순환·퀘스트 도달 가능성을 Editor 전용으로 검사하고 독립 HTML QA 리포트를 내보내며, WorldContentAutoAuditProcessor가 SO 저장 시 자동 검사를 호출한다.

DemoSceneAuthoring은 별도 DemoTitle/Demo 씬과 시작 설정을 작성한다. 기존 샌드박스·카탈로그를 수정하지 않는다. 활성 빌드 씬에 연결된 World 정의도 콘텐츠 게시 근거이며 미연결 초안을 일괄 등록하지 않는다. 시작 흐름 검증은 공개 계약과 실제 UI의 선택·재추첨·새 게임·이어하기·복원 실패 경로에 한정한다.

데모 자연 자원과 야외 영역은 시작 SO에 작성하고 이미 작성된 배치를 덮어쓰지 않는다. 기본 데모 식탁의 음식·식수 보충은 데모 전용 SO에 둔다. 공통 식탁이나 운반·욕구 규칙을 수정해 검증 조건을 맞추지 않는다.

WorldCalendarAuthoring은 데모에 없는 달력 SO만 생성/연결한다. 기존 사용자 달력은 덮어쓰지 않으며 샌드박스의 고정 외기 검증 설정은 유지한다. Calendar QA는 공개 저장 경로로 날짜를 옮긴 통제 화면과 실제 배속/일시정지를 구분한다.

WorldCalendarAuthoring은 데모에 없는 날씨 SO도 생성/연결한다. 기존 작성 값은 보존한다. WeatherSchedule 검증은 실제 QHD 카메라 target을 LateUpdate와 캡처 동안 동일하게 유지하며 실제 메시/실내 차단·UI 입력과 저장 경계를 확인한다.

Demo 지하 작성은 기존 지표 배치를 상대 위치 그대로 위로 이동하고 실제 Blocked 암반/광맥 셀을 추가한다. 지표 배경 높이는 Demo 전용 WorldSiteArtSO에 둔다. 기존 저장 파일의 좌표는 이 초기 콘텐츠 작성으로 변경하지 않는다.

NaturalTerrainAuthoring은 새 데모 생성 프로필·샘·광맥과 수심 채널을 Editor API로 작성하고 DemoGrid/DemoScenario에 연결한다. 기존 프로필과 정의 값은 보존하며 다른 참조가 연결돼 있으면 명시적으로 거절한다. 게임 실행 중 지형을 다시 생성하거나 기존 저장 좌표를 옮기지 않는다.

ImmersionContentAuthoring은 전달받은 Demo 카탈로그의 주민 일과를 별도 에셋으로 복제해 침수 대피를 연결한다. 해당 카탈로그가 사용하는 호흡 능력 보유 신체에만 기존 질병 정의 경로로 침수 호흡 규칙을 추가한다. Sandbox 일과는 교체하지 않으며, 액체 조회가 연결되지 않은 월드에서는 호흡 노출이 진행되지 않는다.

WaterCycleAuthoring은 Demo 전용 식수·강수 콘텐츠를 기존 레시피·보충 계획·연구·신체 질병 SO로 조립한다. 음용 행동을 복제할 때 해당 행동을 참조하는 Demo의 지속 욕구 대응도 함께 연결한다. 검증은 공개 계약, 실제 연구/제작/운반, 캡처용 통제 배치를 구분하고 결과에 입력 조건을 남긴다.

GridRenderedPlayerBuild는 성능용 GridSandbox를 내보낸다. scripts-only는 씬/직접 참조 콘텐츠가 동일한 검증된 seed에만 사용한다. Addressables의 별도 SBP 컴파일이 QA extraScriptingDefines를 덮어쓰는 경우, 변경 없는 번들 재사용을 명시한 QA 실행에 한해 해당 호출 동안 Addressables 자동 빌드 환경설정을 끄고 finally에서 원래 값/키 존재 여부를 복원한다. 일반 씬 에셋 재내보내기와 현재 소스 컴파일은 BuildPlayer 옵션대로 진행하며, 실패를 성공으로 기록하거나 이전 DLL을 현재 코드 실행으로 보고하지 않는다.

AsepriteCharacterAuthoring은 복사된 manifest와 PNG를 lossless PPU128 콘텐츠로 가져와 종족·팔레트·외형 SO를 연결한다. 원본 Aseprite 작업물은 수정하지 않는다. 알려진 초기 바인딩 보정은 사용자 지정 참조와 충돌하면 거절한다. CharacterAppearance 검증은 공개 저장/명령과 실제 합성/장비 UI를 관측하며 Player API에 테스트 접근 권한을 추가하지 않는다.

AuthoredCharacterRevisionImporter는 새 native에서 추출한 정지 아트의 PPU·기준점·표시층을 보존한 프리팹을 작성한다. 완성된 의상 조합과 몸을 별도 에셋으로 유지하며, 피팅이 없는 장비나 종족 신체·인구 생성 규칙을 아트 가져오기 과정에서 추측해 등록하지 않는다.

SlimeSpeciesAuthoring/SlimeBodyAuthoring은 기존 저장과 외형 검사용 종족·외형·신체 SO를 작성한다. 데모 시작 명단이나 지급품에 슬라임을 다시 등록하지 않는다. 유년기와 성년기는 같은 신체의 나이별 외형이며 실행 중 종족 분기는 추가하지 않는다. 원본 Aseprite 계약에서 몸빛 픽셀을 추출하고 피팅이 없는 장비는 시작 보급에 넣지 않는다.

CurrentCharacterBodyAuthoring은 기존 인간형 form의 안정 ID·종족별 머리/꼬리를 유지하며 최신 성별 몸과 완성된 의상 파츠를 SO에 연결한다. 상의/바지/신발은 실제 EquipmentDefinition으로 표시하고 기본 몸에 합치지 않는다. 새 보급은 새 게임에서만 지급하며 기존 저장에 추가 지급하지 않는다. 원본 native/PNG는 수정하지 않는다.

CharacterWetnessAuthoring은 기존 외형 SO에 젖음 정의와 옷별 비침을 연결한다. 브라와 팬티의 실제 연결은 UnderwearLayersAuthoring이 작성한다. 팬티 ID는 보존하고 브라 정의·착용층·재봉 제작법을 별도로 등록하며 원본 아트와 기존 저장에 추가 물품을 만들지 않는다. 기존 사용자 젖음 설정은 재실행 시 보존하며 원본 아트·장비 수량·저장을 수정하지 않는다. CharacterWetness 검증은 실제 비/지붕/명령 이동과 렌더 정점 및 실제 속옷 착탈 전후 합성 결과를 확인한다.

CarriedGoodsAuthoring은 캐릭터 base32로 작성된 운반 아틀라스를 Point/무압축 스프라이트로 가져와 기존 물품 외형 프로필에 연결한다. CarriedGoods 화면 검증은 실제 ground 작업 명령으로 줍기·운반·납품과 빈손 표시를 확인한다.

DiningLifeAuthoring은 완성된 슬라임 상의/바지/신발과 기존 속옷을 실제 기본 장비로 연결하고 몸 투명도·성체 부착점 나이·데모 식탁 2석을 SO에 작성한다. 원본 아트와 기존 저장 물품은 보존한다. DungeonOperating 촬영은 실제 건설·운반·식사·조리 명령을 사용하며 캡처용 입장/재료 입력은 보고서에 따로 적는다.

SlimeLiquidAuthoring은 기존 유년/성체 외형 SO의 액체 표시 값을 작성한다. 원본 그림·장비·신체 정의를 수정하지 않는다. LiquidMask 검증은 실제 합성에서 옷이 제외되고 일반 종족 마스크가 비는지 확인한다.

- SlimeSpeciesAuthoring.UpdateContactAppearance는 분리된 손 원본을 보존하고 성체 외형의 손 레이어 연결만 제거하며, 완성 의복의 접촉 물기를 설정한다. 신체 부위/작업 능력과 실제 보급 물품은 유지한다.

SewageAuthoring은 기존 간이 화장실을 보존하고 수세식 화장실·오수 처리기·처리수 출구를 Demo/Sandbox 카탈로그에 SO로 조립한다. 실제 급수5와 배변 오염8을 배관으로 전달하고, 처리기는 물에서 제거한 오염을 포집 버퍼에 보존한다. 실제 농도0의 물만 처리수 출구에 입고한다. 초기 배치는 별도 시나리오 작성자가 결정하며 기존 저장·배치를 바꾸지 않는다.

현재 SewageAuthoring의 정화는 전력 공급률을 적용한 물 1.25단위/초, 포집 오염 용량 32다. 목재 1개·포집 오염 8의 4초 생산 배치가 슬러지 1개를 만든다. 임의 농도의 물은 슬러지 한 개가 모이기 전에도 정화·방류하며 버퍼 잔량은 저장한다. 화장실·정화기·배출구 외형은 기존 toilet·water-purifier·drainage-outlet의 작성된 원화 관계를 재사용한다.

CultivarResearchAuthoring은 기존 곡물을 무씨앗 기본 작물로, 버섯을 상단 표본·연구 해금 품종으로 작성한다. 안정 품목 ID와 원화를 보존하고 새 연구·구매 제안만 추가한다. Sandbox/Demo 카탈로그가 공유하는 정의에 적용한다.

CultivationWaterAuthoring은 기존 작물의 운반 관수와 두 조리 레시피를 실제 자연 취수 물품 raw-water에 연결하고 재배대·주방의 수용 품목을 갱신한다. 배관 유체 PipeWater는 기존 water로 명시하며 기존 재고와 배치는 변경하지 않는다.

CropStageArtAuthoring은 곡물4단계 아틀라스를 Point/무압축64PPU로 가져와 기존 단계별 외형 프로필에 연결하고 재배대의 흙면/장식잎을 설정한다. 성장 시간·수분·수확량은 바꾸지 않는다.
`nCultivationWaterAuthoring의 기본 물 예산은 현재600초 하루에 소모0.3, 관수 요청 수분0.3으로 작성한다. 물품 연결과 같은 두 작물 SO에만 적용하며 실제 성장/수분/예약은 기존 재배 모듈이 소유한다.

ForestSceneryAuthoring은 native64 숲 아틀라스의 줄기/수관을 기존 나무 외형 변종으로 추가하고 지표 소품을 WorldSiteArtSO에 연결한다. 기존 원화와 저장 월드는 보존하며 surfaceLakeCount 누락값만 새게임 기본1로 마이그레이션한다.

WorldPropsAuthoring은 base32 소품 atlas와 WorldPropArtSO를 연결한다. Demo 등록 품목의 없는 운반 외형에 포장/무기 묶음 프로필을 지정하고, 기존 완성 그림을 보존한다. ground crop은 기존 sprite slice를 유지한 채 alpha 경계+2px로 작성한다. 수량/소유권/레시피는 수정하지 않는다.

BackdropLandscapeAuthoring은 native 팔레트의 미지정 backdropTrees에 기존 Tree symbol 원화를 연결한다. 기존 지정 원화와 수치 조정은 보존하고 게임 시드/지형을 작성하지 않는다.

UndergroundContentAuthoring.Install은 기존 식용 동굴 버섯 아이템과 보존·조리 경로를 재사용하는 야생 채집원과 군락 프로필을 Demo에 연결한다. 이미 작성된 산출/프로필 값은 덮어쓰지 않는다. 새 게임의 실제 건조·지지된 자연 공동 빈 셀에만 GroundResourceField 노드를 추가하고 기존 저장에 자원을 다시 지급하지 않는다.

UndergroundArtAuthoring은 명시 실행 시 native64 지하 원화 아틀라스를 Point/무압축으로 가져오고 Demo의 기존 UndergroundSceneryProfileSO에 타일·소품 참조를 연결한다. 게임 지형·저장·채굴 자원은 변경하지 않는다.

SlopedStairAuthoring은 기존 팔레트의 64PPU 경사 돌계단 PNG를 Point/무압축으로 가져와 미지정 SiteArt 슬롯에 연결한다. 기존 설정은 유지한다. 검증은 실제 굴착된 데모 저장에서 링크 설치 후 주민 이동 명령으로 왕복하며 지형·인물 위치를 강제로 교체하지 않는다.

TorchVfxAuthoring은 기존 횃불의 활동 표시를 선택적 FacilityFlameStyleSO에 연결한다. native64 아틀라스를 Point/무압축으로 가져오며 이미 지정한 외형 정의와 사용자 수치는 보존한다. 실제 광량/연료/설치는 변경하지 않는다.

TorchVfx 검증은 동일 정지 지상 화면의 후광 on/off 비교로 나무 삭제/어두워짐을 검사하고, 주민이 설치한 기존 지하 횃불 저장을 복원해 실제 불꽃·표면 조명과 pause를 촬영한다. 검증 화면용으로 환경 광량이나 시야를 강제 변경하지 않는다.

DungeonStoneStartAuthoring은 명시적 메뉴 또는 해당 QA 실행에서 새 게임 시나리오만 구성한다. 시작 주민 전원은 데모 카탈로그의 기본 종족인 수인과 공용 지급품을 사용한다. 기존 방어 핵심과 창고 기능·원화를 SO로 조립하며 저장 파일을 읽거나 수정하지 않는다.

FacilityGridAuthoring은 최신 시설 카탈로그의 native64 원화를 정수 캔버스로 가져오고 실제 Blueprint 점유 영역을 명세대로 작성한다. 불꽃/김은 설치 크기 산정에서 제외하며 상호작용의 원점 이동은 공유 참조 충돌을 사전 검사한다. 원본 픽셀·침대/작업물 상대 앵커·생산 규칙은 보존하고 기존 저장의 footprint 불일치 거절을 우회하지 않는다.

NativePixelAtlasImporter는 시설·환경·운반품·소품 atlas의 가져오기 설정과 이름별 Sprite ID 보존을 맡는다. Point·무압축·mipmap 없음·명시된 rect/pivot/PPU를 적용하며 원본 PNG는 수정하지 않는다. Import의 전체 교체와 preserveExistingSlices 병합을 구분하고, 운반품/소품 작성기는 기존 extra/ground 조각을 보존한다. UpsertSlices는 기존 importer 설정을 바꾸지 않고 범위·이름과 CreateAndDeleteSprite/EditSpriteRect/EditPivot/EditBorder 권한을 검사한 뒤 병합한다. 이름·파일 ID registry와 현재 rect ID가 다르면 거절한다. 콘텐츠 매핑·alpha crop·프로필 연결은 각 작성기에 남긴다. PixelEnvironmentAuthoring.Install은 최신 FacilityGrid manifest의 선택적 적용으로 위임한다. 오래된 PixelSet manifest로 카탈로그 전체를 다시 만들거나 terrain/tree/crop을 함께 초기화하지 않는다. 문·침대 커버·배경의 기존 전용 명령은 해당 필드와 아틀라스만 갱신한다.

Install Terrain Artwork는 기존 PixelSet terrain manifest로 지형·배경 팔레트와 나무·작물 원화 설정을 명시적으로 다시 작성하는 별도 메뉴다. RefreshContactShadowSettings는 PixelSet manifest에 있는 기존 시설만 갱신하고 이후 추가된 카탈로그 항목은 보존한다.

이 어셈블리는 에셋 작성·가져오기·Inspector 도구만 소유한다. 테스트/Play fixture/성능 진단은 ../Verification/Editor의 DungeonStory.World.Verification.Editor로 이동했다. 도구는 검증 또는 공개 계약 테스트 어셈블리를 참조하지 않는다. 에셋 작성 뒤 검증을 함께 실행하는 절차는 WorldAuthoringVerification이 조정한다.

VerificationAccess의 friend는 검증 어셈블리가 내부 Inspector UI를 관찰하도록 허용한다. 도메인 Facilities/Workforce 내부 권한은 이 도구 어셈블리에 없으며 검증에만 한정한다. 공개 계약 테스트는 friend 없이 유지한다.

Legacy/DungeonCoreResearchAuthoring은 Demo 던전석의 기초 연구 5종·철기 승급과 단계 SO, 핵 파편 채집/상단 공급을 명시적으로 작성한다. 공통 연구는 선행·해금을 보존하고 연구실 역할만 연결한다. 저장 파일과 원정 코드는 수정하지 않는다.

Legacy/PlumbedHygieneAuthoring은 배관식 세면대·샤워·변기의 supply/main reservoir, 세면통·재래식 변소, 80% 수거·밀폐 오물통과 퇴비 제작·파종 재료를 기존 기능 SO로 조립한다. 새 게임 연구 해금과 지정 원화 관계만 작성하며 저장 파일·수량·진행도를 수정하지 않는다.

LateDungeonPipeAuthoring은 기존 탱크·배관·레시피 SO로 분기관과 정수기의 배관 입력을 조립한다. 정수기의 기존 물품 투입 레시피 키는 보존하고 물4단위를 소비하는 별도 레시피를 연결한다. 실제 전력·유체 소비·생산 예약은 기존 Facilities/Production이 수행한다.
