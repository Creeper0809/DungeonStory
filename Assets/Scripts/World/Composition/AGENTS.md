# DungeonStory.World.Composition

WorldSurfaceIce는 기존 SurfacePrecipitationSimulation의 실제 피복률을 세 역할의 강제 이동에 결합한다. 냉기 상태 적용 사건의 FreezeSurface 반응은 같은 표면 소유자에게 물량을 이관하며, 지면 결빙을 캐릭터 상태로 대체하지 않는다. SurfacePrecipitationSO의 재질별 결빙 설정과 SavedNaturalEnvironment의 명시적 phase schema를 함께 유지한다.

WorldCombatReactions는 실제 WeaponOutcome·이동·착지·신체 주기 사건을 Combat의 반응기에 전달한다. 신체 상태/피해/마나, Environment의 출력, Fire의 가연물 점화, 역할별 이동 권위에 연결하며 두 번째 상태 원장을 만들지 않는다. WorldCombatLighting은 살아 있는 침공자의 실제 장착 광원을 기존 환경 입력에 합친다. 광량 전파는 LightingField가 맡는다.

검증용 초기 장비/개별 물품 생성 호출은 Verification.Player의 공개 bootstrap 확장 메서드가 실제 소유자의 내부 생성 명령에 연결한다. GridWorld에 검증 전용 public 메서드를 두지 않는다. 제한된 friend는 이 bootstrap 어셈블리에만 주며 공개 계약 테스트에 직접 부여하지 않는다. 일반 게임 시작의 기존 ReceiveStartingEquipment와 물품·장비의 상태/예약/저장 권위는 유지한다.

WorldLiquidSO는 등록 품목 참조와 상대 밀도를 불변 액체 정의로 컴파일한다. LocalTerrainProfileSO는 등록할 액체 목록과 호수의 실제 품목을 연결하고, 취수 출력 품목·취수할 액체·강수 액체는 각각 명시한다. 물량·종류·오염과 층 교환은 Liquids, 탱크·배관의 재고와 예약은 Inventory/Facilities 소유다. 초기 품목을 자연 환경보다 먼저 등록하며, 생성·복원에서 실제 재료 참조와 등록 품목을 검증한다.

LocalWorldFactory는 카탈로그가 등록한 시설만 사용한다. GridDefinitionSO의 내장 식탁 배열이나 코드 기본 시설/채집원을 추가하지 않는다. 기존 Demo/Sandbox에서 누락된 콘텐츠는 명시적인 일회성 Editor 작성기로 SO 에셋에 등록하며 런타임 생성·복원에 작성기를 호출하지 않는다.

WorldPersonalFurnishings는 잠자리 배정이 바뀌거나 게임 시간 5초가 지나면 빈 개인 소품 자리를 확인한다. 주민이 원하는 물건 중 다른 수요를 제외한 물량만 시설에 요청한다. 침대 변경은 기존 소품 요청과 출발지를 다음 침대로 넘기고, 해제는 기존 설치 예약만 정리한다. 설치된 시점에만 실제 주민의 개인 활동 기록을 남긴다. 저장 복원 때 주민별 배정과 기존 부착 요청을 사용한다.

Cultivation은 시설 생명주기·기존 station duty·캐릭터 작업률/숙련·완료 일지와 연결한다. 주민 행동 뒤 재배 작업을 한 번 진행하고, 환경 채널은 CultivationConditions로 읽는다. UI에는 Crops의 계획 명령/불변 조회만 제공한다. 성장·농작업·신선도 규칙을 조립부에 추가하지 않는다.

`WorldContentCatalogSO`와 `GridWorld`가 월드 인스턴스를 만들고 도메인 간 계약을 연결한다. `GridWorld.Tick`이 실행 순서를 정한다.
WorldContacts는 현재 본거지·생성된 요새·실제 전장 위치와 같은 여행 무리를 Epidemiology에 전달한다. 역할 목록을 중복 합산하지 않으며 remote 신체의 기본 좌표나 월드맵 육각 좌표를 실내 좌표로 사용하지 않는다. 투입된 전장 위치를 우선하고 여행 무리는 지속 근접 접촉 그룹으로 표현한다. 개인의 감염·면역 판정은 Actors에 남기고, 체크포인트 직전에 아직 적용하지 않은 접촉 시간을 한 번 정리한다.
새 게임의 선택적 initialCells는 초기 셀 배치를 Grid 생성자에 전달하는 입력이다. Grid가 크기·종류를 검증하고 복사해 소유하며, 조립부나 SO에서 플레이 중 셀 상태를 덮어쓰지 않는다.

SpaceAccess의 굴착 포트는 Grid 명령과 현재 인물 위치를 연결한다. 위 칸의 인물이 자연 암반에 의지해 서 있으면 제거를 보류하고, 완료 직전에도 검사한다. 굴착량·작업 예약·산출은 Workforce, 공간과 환경 갱신은 Grid에 남는다.

WorldStockStorage는 아이템 보존 정의를 등록하고 실제 방/소유자 위치/외기 온도를 Inventory의 읽기 전용 IStockClimate에 연결한다. 음식 수량·나이·출고 예약은 Inventory에 둔다. 본거지 생성/복원 콜백을 연결하며, v77 로드 중 누락된 lot 메타데이터를 fresh 생성으로 바꾸지 않는다. 게임 시간은 월드 작업 단계에서 한 번만 전달한다.

새 기능은 규칙과 상태를 소유하는 모듈에 둔다. 서로 다른 모듈을 연결하는 어댑터는 내부에 둔다. 예를 들어 `CustodyAccess`는 감옥 조회와 호송 인력 예약을 연결한다. 호송 완료를 누구에게 어떻게 기록할지는 Custody가 정한다.
`EquipmentSupplyRoutes`는 시설의 기존 운반 권한·입고 가능 여부와 주민의 접근 비용만 장비 모듈에 연결한다. 정책·교체·반환 의도와 실물 예약은 여기서 소유하지 않는다. 반환 후보와 실제 접근 실행은 같은 시설 운반 권한을 따른다.
`GridWorld`는 습격 예고를 상점과 상단에 전달하고, 운반 인계 결과를 교역 정산과 주민 일지에 연결한다.
원정은 요새 SO를 컴파일하고 거점 근무·신체·일지와 원정대 명단을 연결한다. 성문 및 점령 판정은 Expeditions가 소유한다.

ExpeditionRoster의 IExpeditionPacks는 기존 Workforce의 실제 여행 가방만 연결한다. 상자 개방·수거 의도는 Expeditions에, 무게·예약·실물 이송은 Inventory와 원래 가방 소유자에게 남긴다.

FortressCharacters는 원정의 경비 요청을 같은 캐릭터 신체·욕구·생포 명령으로 연결한다. WorldAdmissions가 귀환 시 원격 인물의 이관과 Custody의 감옥 예약을 조정한다. 요새 재고와 순찰 목적지는 Expeditions에, 역할 선택과 섭취 효과는 Residents에 있다.

실제 새 게임은 WorldContentCatalogSO.CreateNewGame에서 WorldMapGenerationSO의 지형·목표 관계를 컴파일하고 시드로 만든 지도를 원정 정의와 함께 조립한다. CreateWorld는 복원/독립 도메인 조립과 기존 고정 원정의 경로다. 생성 상태와 RNG를 SO에 보관하지 않는다.

정보 SO는 방법·출처 프로필·시작 단서를 조립한다. 출처 어댑터는 각 소유자의 공개 조회를 사용하며 실제 출병계획을 변경하지 않는다. 정보 원장과 탐문 상태는 Intelligence/Intelligence.Work에 둔다.

공통 Travel/Encounters/Battlefields를 조립하고 여행 → 조우 → 원정/여행 욕구 → 평지 전장 순서로 실행한다. FieldCharacters는 기존 몸·욕구·역할 API에 연결하는 어댑터이며 FieldEncounterAction은 조우 작업 ID를 실제 전장 명령으로 바꾼다. 전장 규칙과 가변 진행은 Battlefields가 소유한다.

원정 보급은 ExpeditionProvisions가 기존 출하·가방·낙하 명령에 연결한다. JourneyCareCharacters는 같은 Residents의 섭취/수면과 Medicine의 시술을 기존 인물에 적용한다. 로직과 재고는 각 소유자에게 남긴다. GridWorld가 공개하는 IExpeditionOutfitting/IJourneyCare에는 플레이 명령과 조회만 두며 Configure/틱/체크포인트 핸들은 비공개다.

주변국 고객 여정은 PatronJourneys의 실행 핸들을 비공개로 조립하고 UI에 IPatronTraffic 조회만 제공한다. 틱 시작의 원격 대기 욕구→상점 욕구/퇴장→여행 이동/여행 욕구→입장/귀향 전환 순서로 같은 시간의 욕구를 한 번만 진행한다.

장비 조립은 실물 원장·신체 조회/보호·주민 실행·일지·저장 핸들을 연결한다. 초기 지급/호환/착용 규칙은 EquipmentRuntime에 맡긴다. ResidentEquipmentAccess에는 출처 위치 조회 함수와 기존 이동/적재 계약만 주입한다.

WorldContentCatalogSO의 personalPossessionsCapacity와 recruitedWorkerCapacity는 새 개인 소지품·영입 작업 가방의 생성 기본값이다. GridWorld.InventoryDefaults가 초기 생성과 복원 후보의 정의 복사에 연결하고 기존 StockInventory 생성 명령을 사용한다. 실제 생성된 가방 용량은 기존 저장 DTO가 보존하며 콘텐츠 기본값 변경으로 다시 맞추지 않는다. 직접 C# 조립의 기본값 8/4는 유지한다.

WorldWeaponCombat은 Combat의 전투 요청을 기존 신체·장비·탄약 원장·전장 이동·일지 소유자에 연결한다. 탄창이나 판정식을 이 어댑터에 복제하지 않는다. 무기 시계는 월드 작업 틱에서 한 번 진행한 뒤 각 전장이 실제 교전 상대를 전달한다.

WorldDirectedOrders는 작업 제공자를 등록하고 완료 알림을 연결한다. 제작·조리·운반·착용의 예약/진행 규칙은 각 소유자에게 남긴다. 공개 UI에는 수동 지시의 Command/Query 포트만 주고 실행·저장 핸들은 보관한다.

HomeTacticalSpace는 Tactics를 기존 주민 제어 이동·Defense 위치/이동·무기/신체 소유자에 연결한다. 내용 카탈로그 SO의 전술 설정을 컴파일하며 실제 발사/타격 결과로 침입자의 반격 의도를 전달한다.

FireExposureField는 Fire의 현재 노출을 환경의 파생 채널로 제공한다. 별도 화염 격자나 저장 상태를 소유하지 않는다. 화염 노출은 공통 Actors 신체에 연결하고, BodyCoolingResponse는 실제 소화 성공 뒤 같은 칸의 화상 냉각만 전달한다. 물 소비와 소화·신체 규칙은 각 소유자에게 남긴다. 카탈로그의 기본 이동 정책은 작업자 생성 전에 한 번 연결한다.

화염 채널 revision은 Fire.ExposureRevision으로 전달한다. 연료/표시 변경을 환경 변경으로 확대하지 않으며, 조립부가 경로 캐시나 정책별 revision을 소유하지 않는다.

캠페인은 기존 월드 작업 틱에 조립한다. CampaignProgress/Notifications에는 제한된 조회/알림 확인 포트만 노출하고 원정 제압·준비량·수비대 명단은 복제하지 않는다. 계획 거절의 변경된 이유만 진단 로그로 전달한다. 새 게임 콘텐츠의 campaignScenario 연결과 이전 저장의 전략 상태 유무를 구분한다.

CampaignRecoveryAccess는 현재 본거지의 노동 가능 연령 주민의 실제 보행/의식·구조 상태와 시설별 잃은 내구 비율만 투영한다. 난이도 임계값·회복 기한·다음 인원 선택은 Campaign에 둔다. 전투 HP나 포탑 탄약을 이 어댑터에 만들지 않는다.

FortRecruitmentArmory는 거점 무기 컨테이너 등록과 기존 ItemInstances 예약/이송, Actors/Residents 인물 등록, Equipment 실제 착용을 연결한다. 훈련 시간·징집 여력·보충 인원 판단은 Expeditions가 맡는다. 완성할 때 기존 무기 ID를 넘기며 신규 무기를 재생성하지 않는다.

FortSupplyTransport는 기존 ItemInstances의 실물 출고/목적지 공간 예약을 JourneyPopulation·Travel의 실제 호송 인물에 연결한다. 화물은 기존 ID를 이송하며 도착 완료 또는 포획 때 예약을 정리한다. 보급 주기·차단·생산량은 소유하지 않는다. 편성/훈련의 장비 소지 용량과 여행 정의의 호송 용량을 기존 StockInventory에 전달하며 무기 무게와 신체 적재 배율을 우회하지 않는다.

퀘스트는 QuestCampaign을 조립하고 기존 소유자의 완료 사실을 전달한다. 보상은 재고·기분·연구 소유자의 명령으로 반영하며 월드 조립부에 별도 진행 원장을 두지 않는다. 함정 효과는 WorldTrapEffects가 공통 신체 피해·환경 배출·Fire의 실제 점화 명령에 연결한다.

WorldCustoms는 Customs의 좁은 계약을 방 구성·공통 신체/섭취·식품 예약·고객 이동·방문 호감·기록 소유자에 연결한다. Custody의 실제 식사 완료 사건을 관람 완료 판정에 전달한다. 문화 조건·진행·보상 설정은 Customs의 SO와 실행 객체가 소유한다.

새 게임의 CreateRegion/선택 Home은 WorldMap 판정에 맡긴다. StartingSettlement는 공개 전 후보 월드에 방·시설·재고·주민 생성 명령을 순서대로 연결한다. 시작 후보·잠금은 GameStart가 소유하고 신체·숙련·특성 계산은 기존 소유자에 둔다.

캐릭터 표시명은 Actors의 조회를 전달한다. 카탈로그 이름 풀은 생성 전에 주입하고, 방문 출신 표시명은 CampaignAuthoring의 방문 경로 → 거점 관계를 읽는다. UI 번역용 ID 분기를 만들지 않는다.

Calendar는 독립 달력 정의와 경과 시간을 소유한다. GridWorld는 같은 게임 delta를 Calendar와 기존 시뮬레이션에 전달하고, ReadEnvironmentInputs에서 기온·일조만 투영한다. 출처/외부 가스는 보존하며 쓰기 권한은 노출하지 않는다. WorldCalendarSO는 새 게임 정의를 컴파일한다. 달력의 전체 기온 범위를 환경 채널 범위에 맞춰 생성/복원 전에 검증한다.

WeatherProfileSO는 새 게임 시드로 Environment의 WeatherPattern을 구성한다. Composition은 달력의 분/기온을 날씨 조회에 전달하고 빛 배율을 기존 외기 입력에 투영한다. Residents에는 현재 시간(달력 미사용은 -1)을 생성자 주입하며 시간표 규칙을 조립부에 두지 않는다.

NaturalEnvironmentSetup은 생성 결과를 복사해 보관하는 불변 입력이다. WorldContentCatalogSO가 환경 채널·행동 정의를 검증하기 전에 LiquidSimulation과 ResourceSiteSystem을 한 번 연결한다. 환경 실행기가 흐름을 진행하며, 조립부는 공급원 배출·시설 가용성 갱신의 순서와 이동/가스/신체의 공통 수심 조회 주입만 맡는다. 읽기 전용 액체 뷰는 이송 권위로 캐스팅할 수 없다. 복원은 저장한 지형·물량을 사용하고 생성기를 다시 실행하지 않는다.

NaturalIntakeAccess는 자연 환경 초기화 뒤 한 번 바인딩하는 주민 섭취 포트다. 바인딩 전에는 자연 섭취를 제공하지 않는다. 실제 물가 판정과 원자적 취수는 Liquids.NaturalIntakeSource에, 섭취 효과는 주민 실행기에 남긴다.

강수는 SurfacePrecipitationSO를 불변 정의로 컴파일해 Liquids의 표면 물량 소유자에 전달한다. 조립부는 날씨·시간·셀 온도 조회만 연결하며 적설·융해 수량을 계산하지 않는다. 자연수 음용은 등록된 원수 아이템에 연결하고 공통 섭취 결과를 Actors의 섭취 노출 명령으로 전달한다.

NaturalWaterSupplies는 자연수 수거 핸들을 공통 운반 포트로 연결한다. 물가 유효성과 미수거 물량은 Liquids, 창고 목표와 입고 예약은 Facilities, 가방은 Inventory에 남긴다. 어댑터는 물량 사본이나 별도 진행/저장 원장을 만들지 않는다.

월드 카탈로그의 기본/적대 종족을 Actors 정의와 신규 인물 생성 입력으로 연결한다. 방문, 신규 습격 여행, 요새 수비대/충원에는 같은 origin 팩터리를 주입하며 기존 인물의 역할 이관에서는 종족을 다시 정하지 않는다. 복원 후보에도 동일 정의와 생성 정책을 연결한다.

StationOrderSource는 기존 제작 큐에서 재개 가능한 미완성 작업물과 담당자/레시피 일치 여부를 읽어 수동 지시 보류를 연결한다. 대체 활동 완료 여부는 Residents에 묻고, 작업물이나 복귀 위치를 별도로 보관하지 않는다.

StationOrderSource는 실제로 시작한 작업 식별자를 CharacterOrders에 전달하고 재개는 Residents의 공통 계약으로 요청한다. 새 지시는 같은 시설의 이전 자동 보류 작업에 결합하지 않는다. v99의 식별자 없는 제작 보류 지시만 유일한 미완성 배치에서 복구하며, 모호하거나 소멸한 경우 지시 실패를 명시하고 다른 업무와 물품은 유지한다.


GridWorld.WorkStepDurationSeconds는 Presentation이 작업 틱 사이를 보간할 때 사용하는 읽기 전용 시간 간격이다. 틱 실행 주기와 상태 권위는 GridWorld에 유지한다.

WorldSwimming은 실제 이동 소유자의 신체·하중 적용 정책과 Navigation 수면 조회를 연결한다. TryReadSwimming 결과를 신체 호흡, 침수 대피, 표시가 함께 사용한다. 물놀이 접근은 기존 경로 탐색으로 물가와 사용 가능한 마른 출구를 찾으며 액체 물량이나 주민 보상을 변경하지 않는다.

WorldPrimitiveCare는 주민의 간이 위생 행동을 기존 자연수 인출과 액체 오염 명령에 연결한다. FoodPickupAccess는 기존 바닥 재고 GroundPickup과 창고 PickupReservation을 한 끼 소비에 연결하고 중단 시 해제한다. 시설 접근은 기존 Workforce의 작업 접근점을 사용한다. 욕구·기분·행동 시간·감염 규칙은 Residents/신체 소유자에 두며 어댑터는 보상을 소유하지 않는다.
`GridWorld.AdvanceFrame`은 렌더 프레임의 경과 시간을 보관하고 호출당 작업 경계를 최대 한 번 진행한다. 남은 시간은 월드 인스턴스가 소유하며 다음 프레임으로 넘긴다. 0초 입력은 누적 시간도 정지한다. 오프라인 `Tick`의 전체 시간 진행 계약은 유지한다. PendingFrameSeconds는 저장하지 않는 이전 프로세스의 벽시계 입력이며, 복원은 실제 적용된 게임 상태부터 재개한다.
BreakdownWorldAccess의 식량 후보는 수량·품목·운반 여력을 거른 뒤 기존 ResidentWork의 시설 접근 비용으로 함께 평가한다. 일반 공급원과 별도 식당 재고를 중복 없이 포함하고, 시설은 실제 PickupReservation으로 수거한다. 최저비용·동률 순서와 시설 우선/바닥 후순위, 수집 후 가방·바닥의 물량 권위는 유지한다.

ResearchMaterials는 기존 IActivitySupplies와 PickupReservation으로 최초 연구 표본 목록을 함께 제출한다. 다른 운반 예약을 제외하고 모든 품목의 모든 공급원 수량을 예약한 다음 소비하며 하나라도 부족하면 전체 예약을 해제한다. 공급 포트는 Workforce 조립 이후 첫 사용에 생성한다. 연구와 재배는 현재 ResearchLedger의 지식 조회로 연결해 저장 복원 후 원장을 교체해도 새 상태를 읽는다.

SpaceAccess는 시설 미리보기·착공에 allowResourceClearance를 전달해 자연 자원 위 건설 예약을 허용한다. Grid 점유·지지·경계 검사는 유지한다. 완성품 초기 설치와 적치장은 GroundResourceField의 자원 점유 조회로 미채취 자원이 있으면 거절한다. 선행 벌목 수요와 취소·시공 대기는 Construction 모듈이 소유한다. 저장 복원의 원본 배치는 재작성하지 않는다. 기존 ProjectCompleted 사건의 Build 완료는 주민 경험 기록으로 전달한다.

GridWorld는 주민/고객의 실제 이동 구간과 침입자 위치를 DoorPassages에 전달하고 기존 TryChangeBoundary 명령을 연결한다. 닫힘 판정은 Grid 모듈, 고객 문 접근 권한은 Shops의 이동 정책이 소유한다.

TrySetDoorAdmission은 실제 문 존재와 새로 지정하는 주민의 현재 이동 정책을 확인한 뒤 기존 TryChangeBoundary로 변경한다. 방문 노동자는 지정 주민 목록 대상이 아니다. 기존 목록의 출타 인원 ID는 다른 항목을 바꿀 때 보존한다. 물리 개폐와 출입 권한은 분리한다.

AdvanceFrame은 작업 경계가 없는 프레임에서 주민 선택을 약 0.4ms의 소프트 예산으로 이어간다. 한 주민의 선택은 원자적으로 끝내며 다음 권위 작업 틱 전에 남은 선택을 완료해 게임 시간의 결정 부채를 누적하지 않는다. 직접 Tick은 동기 선택, 0초 정지는 선택도 정지한다. 측정에는 분산 처리와 경계 마감 처리를 모두 포함한다.

WorldExploration은 현지 정착민·의식·수면·출타를 기존 소유자에게 확인해 LocalExploration 관찰자로 연결한다. 관찰은 현재 논리 위치에서 갱신하고 카메라와 연동하지 않는다. Survey는 주민 활동 수명을 재사용하며 요청 소유권은 Exploration에 둔다. 일반 업무/조사/긴급 통행은 같은 Navigation에 읽기 계약으로 제공한다. 기억용 시설/수심은 관찰 중인 셀에 한해 조회한다.

WorldSurveyWork는 조사자가 실제 문 앞에 도착한 뒤 기존 이동 정책의 개폐/출입 권한을 다시 확인하고 DoorPassages.TryOpen으로 문을 연다. 알려진 문만 상호작용하며 변경된 Grid 시야에서 안쪽을 관측한다.

탐험 발견 사건의 실제 관찰자와 관찰 셀은 기존 주민 경험 기록에 한 번 전달한다. 발견 기록 원장과 알림 처리 상태는 Exploration이 소유하며 복원 시 사건을 재발행하지 않는다. 일반 작업 접근과 생존 귀환의 목적지 제한은 Navigation 계약으로 구분한다.

2026-12-08: WorldExploration은 환경 조도 또는 Grid revision 변경 때 실제 빛 필드를 Exploration.UpdateIllumination에 전달한다. 화면 공개는 주민 위치와 독립적이며 주민 관찰은 조사·발견 귀속에 사용한다. 개인 관찰자가 없는 발견은 알림만 남기고 개인 기록을 만들지 않는다.

TryCopyCharacterMovementPath는 Workforce·Shops·Defense의 남은 이동 경로 조회를 연결한다. 호출자 버퍼에 불변 TraversalStep 값을 복사하고 경로 탐색이나 이동을 실행하지 않는다.

SettlementReadinessAccess는 현재 본거지 등록 주민, 기존 sleep 활동의 완공 실내 서비스 좌석, 실제 meal 활동이 허용하는 사용 가능 식품 단위와 착용 중 사용 가능한 무기만 Campaign에 전달한다. 재고는 SupplySnapshots·본거지 주민 가방·바닥의 서로 다른 실물 소유자를 합산한다. 예약된 가용 식품도 보유량에 포함하며 경로별 접근성·영양량·탄약 준비 완료를 뜻하지 않는다. 첫 습격 조건·주기·판정 상태는 Campaign이 소유한다. enableRaidPacing=false는 Pacing만 제외하고 독립된 FirstRaid 정책을 보존한다.

SpaceAccess는 신규 시설 미리보기와 배치에서 footprint 전체의 동적 수심을 확인한다. 일반 시설은 기존 ITraversalMedium.WadingDepthPercent(5%) 이상을 거절하고, SO의 allowsWaterPlacement가 명시된 시설만 이 수심 검사를 생략한다. 작은 표면 젖음과 시설 셀 아래 물은 허용하며 지지·정적 지형 검사는 유지한다. 기존 시설 침수와 저장 복원은 재판정하지 않는다.

경계 시공 완료 직전 SpaceAccess는 바닥/지붕이 현재 주민·고객·침입자의 신체 중간을 가르는지 실제 이동 정책 높이로 검사한다. 점유 중이면 커밋을 거절하고 기존 시공 작업/자재를 유지한다.

LocalWorldFactory는 불변 입력으로 생성 치수 검증·지역 셀·자연 물/자원 초기 입력·최초 외기를 조립한다. 카메라/외형/Tilemap/씬을 참조하지 않는다. GridDefinitionSO는 기존 직렬화 필드와 외형 참조를 보존하며 생성 명령을 이 팩토리에 전달한다. LocalTerrainProfileSO는 원본 GUID/namespace를 유지해 이 어셈블리로 이동했고, 생성 설정에서만 사용한다. 복원 경로에서 지형 생성기를 다시 실행하지 않는다.

종족 생성의 기본값은 ActorPopulation의 명시된 기본 종족이다. 작성 콘텐츠의 적대 인물은 Invader/주둔/징집/호송 SO가 선택한 등록 종족을 origin으로 전달한다. 전역 hostileSpecies는 런타임에서 사용하지 않으며 기존 에셋 이관용 숨김 입력으로만 남긴다. 저장된 실제 신체의 종족·외형을 생산자 설정으로 덮어쓰지 않는다.

LocalTerrainProfileSO는 자원 배치 규칙 목록과 별도 호수 액체를 작성한다. LocalWorldFactory가 실제 품목 SO 등록을 검증하고 규칙이 공유한 자원 정의는 한 번만 조립한다. LocalGenerationSettings의 자원 빈도는 규칙 키에 연결하며 기존 저장 지형을 재생성하지 않는다. 숨긴 과거 spring/ore 필드는 전용 Editor 이관 입력만 맡는다.

WorldContentCatalogSO.CreateWorld는 로컬 시설·주민·환경 시뮬레이션만 조립한다. CreateRegionalWorld는 실제 작성된 지도와 seed/home을 검증해 지도·원정·공통 Travel과 해당 지도에 바인딩한 정보 정의를 한 번 연결한다. 정보 SO가 없으면 빈 수단과 전체 공개 지도를 사용한다. CreateNewGame은 이 지역 조립에 날씨/강수·고객 방문·캠페인 일정을 더한다. 시험을 위해 지역 지도를 임의 합성하거나 모든 로컬 fixture에 플레이 일정을 활성화하지 않는다. 원정 정의와 외형 조회는 worldMapGeneration의 동일 WorldSiteSO 참조가 권위이며 숨긴 expeditionForts는 Editor 이관 입력으로만 남긴다. 전장 외형은 실제 거점 ID를 찾은 후 선택된 Battlefield 템플릿에서 읽는다. 거점 소유 진영·상단 출발 허용은 지역 생성과 저장 복원에서도 등록된 Travel 정의·실제 지도와 대조한다.

WorldBoundaryCombat은 Construction의 경계 HP 명령과 DoorPassages의 실제 개문을 Defense 포트로 연결한다. 손상 원장이나 이동 알고리즘을 이 어댑터에 두지 않는다. 개인 소지품·영입 가방 기본량은 카탈로그가 최초 조립하고, 복원 candidate에도 같은 불변 기본값을 전달한다. 이미 생성된 실제 가방 용량은 기존 저장을 따른다.

WorldDungeonAccess는 외부 통로→던전석 작업 접근의 파생 판정만 소유한다. 실제 등록된 기본 이동 규격을 사용하고 닫힌 문은 권한을 바꾸지 않은 채 가상 개구부로 조회한다. 던전석이 없으면 이 조건을 적용하지 않고, 여러 개면 하나라도 연결될 때 영업을 유지한다. 경계 모양/배치/지형/링크 변경에 재계산하며 개폐·권한만 바뀌면 같은 구조 판정을 유지한다. 상태를 저장하지 않는다. 신규 접객만 같은 조회로 제어하고 이미 방문 중인 인물·물품·귀향과 던전석 재고에는 쓰지 않는다. 현재 던전석 고유 생산·버프 소비자는 없어 별도 가변 enabled 상태를 만들지 않는다.

고체 경계를 실제 커밋할 때는 주민·고객·침입자의 현재 몸과 시작한 한 이동 간선의 범위를 공통 BoundaryCoord 판정으로 확인한다. 몸을 덮으면 Occupied로 거절하며 건설 예약·완료 진척·실물 자재를 되돌리거나 좌표를 옮기지 않는다. 임시 점유는 계획 예약을 금지하는 근거로 쓰지 않는다. 작업 지시 방식(ExternalDispatch)은 현장 부재의 근거가 아니다. 작업자 이동 정책 조회가 원정·포로 부재를 걸러내고 전장 배치는 전장 모듈에 묻는다. 주민 AI나 수동 지시를 받는 현장 인원도 동일하게 검사한다.

WeatherEventSO의 typed gas 참조는 실제 카탈로그 등록 SO인지 검사한다. Composition은 Weather의 실효 기온·빛과 최대 농도×강도를 외기 입력에 연결한다. 기존 외기와 같은 채널은 더 큰 농도를 사용하며 질량을 중복 배출하지 않는다. ReadEnvironmentInputs는 원본 입력 참조와 달력 분으로 재사용한다. 날씨 정의·관계는 저장으로 복원하고 미등록 가스·범위 밖 기온을 후보 월드 공개 전에 거절한다. LocalWorldFactory는 작성된 기본 기후를 받고 달력이 있으면 생성 반환 입력도 같은 날씨/달력 조회로 정규화한다. 기존 저장의 방 온도를 기본 기후로 다시 초기화하지 않는다.

ResearchMaterialDelivery는 연구 준비를 시설의 소유자별 비축 수요로 연결한다. 기존 운반원이 실제 입고하고, 제출은 현장 재고에서 전 품목 예약 후 함께 소비한다. 전역 창고를 즉시 소비하는 기존 ResearchMaterials와 명시적으로 구분한다.

건물 승급은 등록된 FacilityDefinition.SupportsStageUpgrade와 실제 시설의 기능·연구 태그를 ResearchSimulation에 전달한다. 전용 명령과 단계·대기열·진행·제출·완료의 권위는 ResearchLedger에 두며, 조립부에 승급 상태를 복제하지 않는다. 등록 정의는 연구 구성과 복원 시 확인하고, 실제 작업 가능 여부는 기존 연구대 조회를 사용한다. 제출 뒤 일시적으로 작동하지 않는 대상도 저장의 인스턴스 연결은 유지하며, 다시 작업할 수 있을 때 같은 건물에서 재개한다.

위생 접촉·음식 노출과 장비 불편은 각 소유자의 공개 명령/조회에 연결한다. WorldFoodSafety는 실제 가공 입력 취급과 섭취 결과를 Residents/Actors에 전달하며 노출량을 다시 소유하지 않는다. WorldEquipmentComfort는 착용 장비의 SO 부담을 기존 성능·로컬 환경 조회에 적용하고 원격 인물에 본거지 온도를 적용하지 않는다.

WorldStockExposure는 SO의 품목별 노출률과 실제 시설/바닥 재고에서 가스·지표 오염 입력을 만든다. 수량을 복제하거나 소비하지 않는다. 시설별 containment 배율을 적용하고 같은 공급 재고를 다시 합산하지 않는다. 시설 재고는 경량 FacilityStockView와 StockContentsRevision으로 읽고 야외 IsStockpile 공급원과 바닥도 포함한다. 시설의 공급 등록분은 중복 계산하지 않는다. 프레임별 실제 노출량은 작업 간격에 묶어 가스 배치/셀별 오염으로 전달하며 미적용 입력은 기존 환경 저장 정책대로 저장하지 않는다. 출력 거절 수는 진단 조회에 남긴다.

WorldSiegeWorks는 개인 실물 원장의 실제 counted 수량/예약과 사용 가능한 장착·휴대 도구를 공사 포트에 연결한다. 원본 원장에 없는 출정 자재를 생성하지 않는다. 판자 완공은 기존 경계 변경, 등반은 기존 실제 link, 굴착은 GroundResourceField의 원래 노드·수율·부분 진척·바닥 산출물을 사용한다. 외부 굴착의 worksite 예약은 SiegeWorks 저장에서 재구성하며 주민 일감과 분리한다. ConfigureInvaders 뒤 연결하고 등록 경계/자원 작성 후 ValidateSiegeDefinitions를 검사한다.

WorldHostileCapture는 Defense 포획 명령을 기존 주민 운반/신체/실물 소유자와 Admissions에 연결한다. 표적은 실제 아군 주민·현재 위치·신체/소지품/장전탄의 실제 질량으로 선택하며 가짜 무력화나 좌표 변경을 수행하지 않는다. capturedResidentTravel은 카탈로그에 등록된 아군 비플레이어 여행 SO를 참조하고 포획 기능이 있는 병종에는 필수다. 복원은 body를 한 번만 구성한 뒤 지역/원격 역할과 실제 captive journey의 일치를 검사한다.

TryRemoveTraversalLink는 실제 제거 성공 직후 세 이동 소유자의 DetachRemovedTraversalLink를 호출한다. 다음 틱의 경로 재검사나 즉시 저장보다 먼저 해당 링크를 타는 몸을 실제 연속 위치에서 강제 이동으로 인계한다. 제거 실패는 소유자 상태를 바꾸지 않는다.

SiegeRecoveryOrderSource는 기존 수동 지시와 주민 전술 이동을 Construction의 회수 명령에 연결한다. 실제 작업면 도착 뒤부터 노동을 전달하고 같은 틱의 이동 시간을 작업에 다시 쓰지 않는다. 중단 시 회수 예약을 해제하며 현장 진척은 Construction이 유지한다. 완료 산출물은 원래 GroundProduction과 운반 경로를 따른다. 실제 링크 제거는 회수 원장의 기존 구조물 이력을 무효화한다.

WorldSiegeWorks의 회수 명령은 실제 지역 주민·독립 신체·현재 위치/이동 정책과 등록된 침공 공사 정의를 검사한다. 주민은 적이 남긴 임시 구조물을 회수할 수 있지만 외부/방문/운반/쓰러진 몸을 위치 입력으로 사용하지 않는다. 경계 변경과 링크 제거 통지는 완성 공사의 회수 출처를 무효화한다. 주민 우클릭의 source와 이동/진행은 WorldSiegeRecoveryOrders의 기존 CharacterOrders/Tactical 실행에 연결한다.

FoodPickupAccess.TrySwitchPickup은 원래 GroundPickup/PickupReservation을 보관한 상태에서 대체 예약을 생성한다. 성공 때 원래 예약을 해제하고 거절·예외 때 임시 예약을 해제한 뒤 원래 핸들을 복구한다. 물품 수량은 각 재고 소유자에게 유지한다.

데모에 한해 GridWorld가 시작 던전석과 목표 시대를 연결한다. 복원 직후와 각 작업 틱 끝에 핵 체력과 연구 완료 단계를 읽고, 파괴를 우선해 결과를 한 번 정한다. 이후 틱과 플레이 명령, 저장 캡처를 막는다.

자율 침공은 Campaign에 완료된 손님 왕복 수·실제 경로 소요 시간·가용 보급품 조회를 연결한다. 현장 정찰 이벤트와 생존 대원의 주둔 복귀를 구분해 전달한다.
