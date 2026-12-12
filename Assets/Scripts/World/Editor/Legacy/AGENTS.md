# 고정 콘텐츠 작성·명시 이관 도구

이 폴더는 현재 Demo/Sandbox와 지정된 원본 아트·종족·시설·연구의 작성·보정·이관 명령을 소유한다. 폐기 예정 런타임인 Assets/Scripts/old와 구분한다. World.Editor 어셈블리의 지침을 따르며 별도 asmdef를 만들지 않는다.

기존 namespace·메뉴 경로·스크립트 GUID와 실제 입력 검증을 보존한다. 고정 콘텐츠 표는 해당 명령의 입력 범위이며 게임 공통 규칙으로 옮기지 않는다. 사용자가 작성한 참조와 값은 각 명령의 명시된 보존/충돌 거절 계약을 따른다. 생성·업데이트는 사용자가 선택한 해당 명령에서만 수행한다.

새 콘텐츠는 SO Inspector와 WorldContentWindow/Library에서 작성한다. 범용 선택 에셋 편집기·manifest importer·NativePixelAtlasImporter는 상위 Editor에 둔다. 실제로 공통인 가져오기와 ID 보존은 공통 importer로 위임하고 콘텐츠 이름·crop·관계 매핑은 작성기에 남긴다.

원정 관련 Campaign/CapitalSupply/FirstRaid/Travel 및 혼합 DemoScene 작성기는 사용자 동결 지시에 따라 이번 이동에서 제외했다. 원정 기능·전용 UI·저장 확장이나 실제 삭제를 이 정리로 시작하지 않는다.

LegacyWeaponParameterAuthoring은 Assets/Settings/World의 실제 무기·탄약 SO에 새 작성 필드를 Unity 직렬화로 명시 저장한다. 저장 전에 전체 대상을 컴파일해 값과 관계를 검사하며 이미 작성된 수치·ID·관계를 보존하고 미저장 에셋은 거절한다. Migrate Weapon Parameters 메뉴는 재적용 시 파일 내용이 바뀌지 않는지도 확인한다. WorldWeaponAssetSetup은 기존 원본 생성 시 같은 이전 기본값을 명시 작성한다. 원정·혼합 작성기는 수정하지 않는다.

LegacyWeaponHandlingAuthoring은 같은 실제 WeaponSpecSO 전체를 먼저 컴파일하고 미저장 입력을 거절한 뒤 누락된 minimumWeaponHoldSeconds와 weaponSwitchAdvantage 기본값을 Unity 직렬화로 저장한다. 이미 작성된 값과 참조는 대입 없이 보존하며 두 필드가 모두 명시된 에셋은 다시 저장하지 않는다. WorldWeaponAssetSetup의 원본 작성도 두 값을 명시한다. 전환 소요 시간 필드는 추가하지 않는다.

LegacyServiceDoorAuthoring은 Demo/Sandbox의 실제 카탈로그를 타입으로 찾고 등록된 기존 ClosedDoor 정의를 복제해 중문을 추가한다. 전체 입력과 출력 경로를 먼저 검사하며 건설 단계·자재·기술 참조, 기존 값과 GUID, 미저장 변경을 보존한다. 기존 중문은 관계와 값을 확인하고 재적용 시 쓰지 않는다. 게시 ID 추가는 기존 Append New Published Identities 명령으로 별도 수행한다.

LegacyBreakdownFollowupAuthoring은 Assets/Settings/World의 실제 ResidentDistressSO와 등록된 붕괴 정의를 찾아 이전 followup Kind를 같은 목록의 명시 SO 참조로 이관한다. 전체 입력의 미저장 변경, 모호하거나 없는 대상, 공유 원본의 서로 다른 후속 요구, 미등록 참조를 저장 전에 거절한다. 이미 작성한 SO 참조는 보존하고 이전 Kind 필드는 None으로 비운다. 재적용은 쓰기 없이 끝나며 원본 ResidentBreakdownAuthoring도 양쪽 카탈로그 에피소드 생성 후 같은 참조를 작성한다. Kind 매핑은 이 명시적 Editor 이관에만 사용한다.

LegacyBoundaryPhysicsAuthoring은 Assets/Settings/World의 실제 BoundaryConstructionSO 전체의 typed 건설 단계·자재·기술과 기존 물성 참조를 선검사한다. 누락된 physics에만 종류별 공유 기본 BoundaryPhysicsSO를 연결하며 기존 사용자 물성·정의 값·단계·GUID와 미저장 변경을 보존한다. 공유 기본값 경로의 값 충돌은 거절하고 재적용은 저장 없이 끝낸다. 물성 기본값의 종류 매핑은 이 명시적 Editor 이관에만 둔다.

LegacyBoundaryDurabilityAuthoring은 실제 월드 카탈로그에 등록된 경계 정의의 physics·건설 단계·자재·기술과 미저장 변경을 모두 선검사한다. hitPoints가 직렬화되지 않은 정의만 초기값 100을 명시 저장하며 이미 작성된 사용자 값과 모든 참조를 보존한다. 재적용은 저장 없이 끝내고 실제 내구도·수리 상태는 작성하지 않는다.

CombatCompositionAuthoring.InstallDemo는 Demo 전용 전투 상태·반응·강제 이동·실제 장비의 impactTag·고유 변형 무기·기초 함정·실제 Capital 징집 편성을 Editor SerializedObject로 작성한다. 공유 장비/정책/캠페인은 Demo 전용 복제와 참조 재연결로 보존한다. 기존 작성 에셋은 재사용하고 미저장 변경·다른 사용자 카탈로그 참조는 거절하며 전역 SaveAssets를 호출하지 않는다. 추가 반응 예시는 기본 반응 목록에 넣지 않는다. 실제 증기 채널이 없는 Demo에서는 증기 출력을 만들지 않는다. 이 명령은 플레이·저장 파일·실물 수량을 변경하거나 정화병 실행기를 합성하지 않는다.

정화 편성은 실제 방화·유지광원·마나차단·비살상 기절 무기를 갖는 고유 품목과 Capital의 신규 징집 프로그램/유한 초기 인원을 연결한다. 공유 Capital의 기존 프로필 값/인원은 보존하고 새 관계만 추가하므로 Sandbox 새 게임에도 정화 무기/인원이 추가된다. 이를 컴파일하는 Sandbox 품목/장비/태그 등록도 함께 추가한다. 기존 저장에 재고나 인물을 지급하지 않는다. 현지 주민의 적 포획·운반·Travel 이관은 현재 공개 포트가 없어 비살상 무력화와 구별한다.

CombatSiegeAuthoring.InstallDemoSiege는 별도 Demo 판자 바닥 정의·판자/목제 사다리/암반 굴착 전략을 작성하고 실제 formation-2 침공자에 정책을 연결한다. 기존 Demo 바닥과 원본 자원 정의는 보존하며 재실행 시 생성된 정의와 사용자 설정을 덮어쓰지 않는다. 이 명령은 재료 수량을 지급하지 않는다.

CombatTrapdoorAuthoring.InstallDemoRearm은 기존 Demo boundary actuator의 restoreOnRearm을 명시 작성하고 boundary:combat-trapdoor 수평 개폐 경계를 카탈로그에 등록한다. 원래 stone-floor의 단계/자재/내구를 복제하며 원본과 사용자 커스텀 정의는 덮어쓰지 않는다.

CombatRaidSupplyAuthoring.InstallDemoSupplies는 기존 Demo 공병의 실제 Wood 품목을 RaiderSupplySO로 연결하고 Capital economy의 없는 초기 Wood 항목만 추가한다. 기본 작성량은 공병 휴대 목표12개/출발지 초기24개이며 기존 작성 수치는 보존한다. 실제 생성은 신규게임의 원래 depot 입력에서만 일어나고 저장·실행 중 재고를 보충하지 않는다.

CombatShieldAuthoring.InstallDemoShields는 실제 방패 실물·장착 기능·유한 초기 방패병2명/공병1명과 공성 편성 관계를 추가한다. 기존 편성 항목은 보존하고 실제 징집 프로필/무기와 연결한다. CombatEquipmentArtAuthoring은 신규 무기의 기존 착용 표면을 연결하고 방패 픽셀·재질 정의를 별도로 작성한다. 시각 연결은 실제 화면 검증과 구분한다.

CombatHostileCaptureAuthoring.InstallDemo는 기존 비살상 포획병 SO에 실제 운반 기능을 연결하고 본거지 진영의 비플레이어 captive 여행 정의를 등록한다. 원작성기의 .04HP 포획 피해만 명시적으로 20 raw HP로 이관하며 커스텀 수치·미저장 변경은 보존한다. 작성기는 Unity 편집 창에서 명시 호출하며 런타임/복원에서는 실행하지 않는다.

CombatSiegeRecoveryAuthoring.InstallDemoRecovery는 실제 Demo 판자·등반의 시공 재료 참조에서 기본 회수 정의를 작성한다. 기존 사용자 회수 목록과 미저장 에셋은 보존하며, 게임 원장·수량을 수정하지 않는다.
