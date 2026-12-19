# DungeonStory.World.Campaign.Authoring

FortressSiteSO의 상자는 위치·개방 시간·품목 SO·실제 장식 연결만 정의한다. 중복 ID/위치/장식과 미등록 품목, 장식과 상호작용 셀의 불일치를 컴파일 때 거절한다. 현재 개방 여부와 내용물은 SO에 쓰지 않는다.

TravelPartySO의 생존 돌봄이 없을 때 개인 가방 용량은 capacityWithoutCare로 정한다. 돌봄 프로필이 있으면 해당 프로필의 용량을 같은 여행 정의에 컴파일한다. 현재 가방·소지품·신체 운반 능력은 이 SO에 보관하지 않는다.

진영, 여행 프로필·부대, 교역 상단, 육각 지도 생성, 지형, 원정 요새와 성문의 ScriptableObject 작성 및 관계 검증을 소유한다. 기존 에셋의 GUID와 `DungeonStory.World.Content` 네임스페이스를 유지한다.

SO는 불변 콘텐츠 입력만 보관한다. 실행 중 지도, 원정대, 요새 재고와 교역 상태는 WorldMap, Expeditions, Trade가 소유한다. Composition은 이 모듈의 `CampaignContentCompiler`를 통해 작성 데이터를 검증하고 불변 정의를 받아 월드를 조립한다. 이 모듈은 Composition을 참조하지 않는다.

개별 SO의 `Compile`은 internal로 유지한다. 외부 작성 모듈에서 필요한 안정 ID와 Presentation의 요새 외형 조회만 공개한다. 콘텐츠 관계는 타입이 맞는 SO 참조로 작성하고, 컴파일할 때 등록 여부와 관계의 유효성을 검사한다. 컴파일 실패 시 런타임 상태를 생성하거나 변경하지 않는다.

새 지도 생성 규칙이나 콘텐츠를 추가할 때는 기존 에셋의 직렬화 필드와 참조를 보존하고, 실행 규칙은 해당 런타임 소유 모듈에 둔다.
WorldMapGenerationSO는 반경형/직사각형 범위와 크기를 불변 HexRegionArea로 컴파일한다. 기존 에셋은 반경형을 유지하며 데모의 직사각형 설정은 별도 DemoWorldMap 에셋에 둔다.

여행 부대는 `CampaignFactionSO`와 `TravelProfileSO`를 직접 참조한다. `CompileTravelParties`는 부대 ID 중복, 필수 관계 누락, 서로 다른 SO가 공유하는 진영·프로필 ID를 거절한다. 여러 부대가 같은 진영·프로필 SO를 참조하는 것은 허용하며, 컴파일된 프로필도 공유한다. 여행의 구성원·위치·점유는 Travel이 소유하고 SO에 저장하지 않는다.

조우 조건·시야·선택 행동·규칙·부대 정책과 방향별 진영 관계의 SO 작성은 이 모듈이 소유한다. CompileEncounters는 필수 관계와 중복 ID를 검사하고 읽기 전용 EncounterConfiguration을 만든다. 같은 규칙·행동 SO의 공유를 허용하고 다른 SO의 동일 ID는 거절한다. ExternalEncounterActionSO는 안정 ID를 조립부 resolver에 전달하며, 누락되거나 다른 ID를 반환하면 실패한다. 조우 실행 상태와 선택·점유는 Encounters가 소유한다.

들어오는 습격·상단 경로는 IncomingRouteSO의 여행 부대·출발 요새 참조로 작성한다. 상단 경로는 상단 정의·실제 인원 수·장비 정의를 함께 컴파일하며 중복 상단 경로와 장비 ID를 거절한다. 전체 여행·장소 카탈로그 소속 검사는 조립부가 담당하고, 경로 SO는 실행 상태를 저장하지 않는다.

여정 돌봄은 여행 부대가 선택하는 `JourneyCareProfileSO`로 작성한다. 물품과 선택적 의료 시술은 각각 `WorldItemSO`, `SurgerySO`를 참조하고 인당 준비 수량·자동 야영·확인 주기·개인 수용량·휴식 효율을 정의한다. `CompileJourneyCare`는 프로필 공유를 허용하되 부대 ID별로 불변 `JourneyCareDefinition`을 만들고 중복 부대 ID와 잘못된 수량·설정을 거절한다. 물품 등록 검사는 전달된 resolver가 맡고, 의료 시술 등록과 물품 대응 검사는 조립부가 담당한다. 실행 중 물품·야영·휴식·치료 상태는 JourneyCare 및 각 상태 소유 모듈에 두며 SO를 변경하지 않는다.

WorldSiteSO는 거점의 ID·이름·선택적 국가·소유 진영과 공격 대상/상단 출발/방문객 출신지 허용을 정의한다. 국가 진영과 소유 진영은 서로 다를 수 있다. 지도 placements는 모든 거점을 같은 타입 참조로 등록하고, settlementPlacements는 한정된 Editor 이관 입력으로만 남겨 실행 시 빈 목록을 요구한다. 공격 목표와 캠페인 공략 조건에는 실제 전장 템플릿이 필요하다. FortressSiteSO는 자신의 전장을 사용하고 WorldSettlementSO는 선택적 템플릿을 공유할 수 있다. 컴파일한 FortDefinition의 ID·이름·소유 진영은 실제 거점에서 가져오며 템플릿 ID로 등록하지 않는다. 주둔·재고·성문 등 가변 상태는 거점별 실행 인스턴스가 소유한다.

WorldCountrySO·PatronRouteSO는 국가/거점/출신/여행 부대의 관계와 방문 간격·인원·지갑·수용 대기 정책을 조립한다. 상단은 AllowsCaravanOrigin, 방문객은 AllowsPatronHome을 확인하며 공격 여부로 허용을 추론하지 않는다. 국가가 있는 방문 출신은 등록된 국가 진영을 사용하고, 국가가 없는 거점에 국가나 소유 진영을 합성하지 않는다. 실제 여정은 PatronJourneys, 접대는 Shops가 소유한다. 기존5거점/2지도는 LegacyWorldSiteAuthoring의 명시 범위에서만 이관하며 기존 참조·거리·배치 순서와 명시 capability 값을 보존한다.

CampaignScenarioSO는 기존 생성 지도와 출발지/지원/목표 SO를 연결한다. RaidSourceSO는 기존 RaidRouteSO/침략병/임무의 관계와 준비·발급·입장 설정을 컴파일한다. GarrisonProfileSO는 초소와 편성 인원·종족·장비 관계를 소유한다. 실행 중 준비·차수·명단·신체는 SO에 보관하지 않는다. Compiler는 등록된 지도/요새/부대/침략병/임무와 관계를 검사한다.

Scenario의 선택적 RaidPacingSO는 회복 부담의 임계값·감축 비율·간격·유예/재사용 기한·동시 위협 비율을 불변 정의로 컴파일한다. RaidSourceSO의 retainedGuards는 해당 출발지에서 남길 인원이다. 승리/패배·주민 몸·현재 가용 병력과 유예 진행을 SO에 쓰지 않는다.

FortRecruitmentProfileSO는 요새의 초소·등록된 무기·시작 무기량/징집여력·훈련 식량/시간·목표 주둔 수를 불변 FortRecruitmentDefinition으로 컴파일하며 현재 재고·예약·훈련 진행은 Expeditions가 소유한다.

신규 수비 인물의 종족은 GarrisonProfileSO의 편성 항목과 FortRecruitmentProfileSO가 CharacterSpeciesSO로 직접 선택한다. FortSupplyRouteSO는 새 호송 인물의 escortSpecies를 선택한다. FortressSiteSO.guardSpecies는 컴파일된 편성 항목이 없고 실제 경비가 있는 기존 입구별 생성에만 사용한다. 빈 편성 프로필도 이 조건을 따른다. Compiler는 전달된 종족 resolver로 동일 SO의 카탈로그 등록을 확인하고 안정 ID만 실행 정의에 전달한다. 기존 인물의 출정·역할 이관·복원에는 생성 종족을 다시 적용하지 않는다. CharacterSpeciesSO 참조를 위해 작성 어셈블리가 Residents를 참조하며, 실행 모듈에서 SO나 이 작성 어셈블리를 역참조하지 않는다.

요새의 추가 징집 프로필과 주둔/출정 편성은 FortRecruitmentProfileSO의 안정 ID를 참조한다. 기존 단일 프로필의 비어 있는 ID만 default로 해석하며 중복 프로필은 거절한다. FortEconomyProfileSO는 용량과 안정 ID별 생산의 입력/산출 WorldItemSO·수량·시간·목표 및 선택적 징집여력 산출 관계를 불변 정의로 컴파일한다. 현재 생산 진행·물품·징집여력·보급 운송은 SO에 보관하지 않는다.

FortSupplyRouteSO는 출발 요새의 경로 목록에서 목적지 요새·여행 부대·실물 품목·수량·간격을 관계로 작성한다. GarrisonProfileSO와 FortRecruitmentProfileSO의 equipmentCapacity는 실제 개인 실물 소지 한도이며 신체 적재 배율을 별도로 적용한다. 기본 생산과 외부 보급의 차이는 콘텐츠 조합으로 정한다.

방문 출신 표시명은 PatronRouteSO의 출신 정의와 거점 참조를 통해 조회한다. 거점 이름을 UI나 출신 ID 변환표에 복제하지 않는다.

FirstRaidSO는 준비 조건과 첫 습격의 시간·수량 제한을 불변 정의로 컴파일한다. CampaignScenarioSO의 선택적 참조로 연결하며 실제 준비 상태와 첫 계획 ID는 Campaign에 둔다.

성문 목록은 0개 이상이며 각 성문 사용 입구는 정확한 FortGateSO를 참조한다. 빈 목록에서 기본 성문을 합성하지 않는다. 이전 Demo/Sandbox 요새3개의 암묵 main 성문은 LegacyFortGateAuthoring의 범위를 한정한 일회성 Editor 이관으로 명시한다. 실행 중에는 이관기나 콘텐츠 경로를 참조하지 않는다.

주둔 인원이 있는 요새는 ownerFaction을 명시한다. 카탈로그는 CampaignContentCompiler.ResolveFaction으로 실제 등록 여행 진영 SO의 동일 참조를 검증한다. 종족/적대 표시에서 소유 진영을 추론하지 않는다. 기존 세 요새의 빈 소유 진영은 LegacyFortOwnerAuthoring의 일회성 범위에서 원래 습격 경로가 선택한 진영 SO를 연결한다.

RaidRosterSO는 병종 SO·정확한 인원·선택적 징집 프로필의 가변 목록을 작성한다. RaidStageSO는 편성과 등록된 실제 함락 거점·첫 습격 완료·최소 경계도 조건을 연결하며 RaidSourceSO의 순서로 우선순위를 정한다. CampaignAwarenessSO는 상한·실제 귀환 보고의 증가량·초당 감쇠를 정의하고 Scenario가 선택한다. 경계도 조건에 맞는 원장이 없으면 조립을 거절한다. 종류명·단계 번호로 실행 분기하지 않는다.

RaiderSupplySO는 등록된 InvaderBlueprintSO·수량 WorldItemSO·인당 휴대 목표량을 작성하고 RaidSourceSO.supplies에서 불변 계획에 전달한다. CompileCampaign의 knownItem resolver로 실제 카탈로그 등록을 확인한다. FortEconomyProfileSO.initialStock은 원래 출발지의 유한 신규게임 재고를 작성한다.

AutonomousRaidSO는 등록된 ScoutRaidObjectiveSO와 탐색·소문·정보 수명·판단 간격·귀환 유예·주도성의 불변 정책을 작성한다. 선택적 sourceRosters는 해당 CampaignScenarioSO에 등록된 RaidSourceSO와 RaidRosterSO의 관계이며 중복·외부 출발지·누락 참조를 거절한다. 컴파일할 때만 출발지 기본 편성을 대체하고 공유 RaidSourceSO·단계 편성·과거 발급 계획은 변경하지 않는다. 실제 탐색·판단·정보·편성 축소와 저장은 Campaign의 책임이다.
