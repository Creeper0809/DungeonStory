# old 기능의 새 월드 이식 현황

작성일: 2026-12-02

**전체 이식 완료가 아니다. 현재 old를 지워도 기능이 모두 보존된다고 판단할 수 없다.** 새 월드의 기본 운영 경로는 많이 연결됐지만, 구형에 실행·저장·UI까지 있던 독립 기능이 남아 있다.

## 조사 기준과 한계

- old 전체 C# 경로를 목록화하고 Models/Services/Content/Controllers/Views/Infrastructure 영역을 나눠 새 월드의 소유자·실제 호출·틱·저장·SO 종류와 대조했다. old 입력 4,194개 C#와 45개 asmdef에는 Editor·QA·정의·DTO가 포함된다. 게임 실행 클래스 수를 뜻하지 않는다.
- 모든 4,194개 파일의 모든 분기를 읽거나 Unity에서 구형/신형을 전수 재생한 검사는 아니다. 표의 범위는 기능 묶음별 실행 경로 대조이며, 세부 옵션·모든 콘텐츠 조합은 미확정으로 남긴다.
- 아래 비교 단위는 서로 같은 크기의 기능이 아니며 일부는 큰 기능의 하위 규칙이다. 행 개수로 게임 전체 이식률을 계산하지 않는다.
- 이번에는 게임 코드/에셋/old를 수정·삭제하지 않았으며 Unity 컴파일·플레이·성능 검사를 실행하지 않았다. 소스상 연결을 실행 PASS로 표기하지 않는다.
- 지식베이스 쿼리는 freshness 게이트가 장시간 끝나지 않아 이전 턴에서 중단했다. 원본 C#/SO/씬을 사용했고 현재 인덱스 freshness PASS나 재생성을 주장하지 않는다.

## 판정 읽는 법

| 표기 | 의미 |
|---|---|
| 핵심 대응 | 행에 적은 핵심 동작의 새 소유자와 호출/저장 연결을 확인. old 전체 옵션·콘텐츠 동등성 보장은 아님. |
| 부분 | 기본 기반은 있으나 old의 별도 규칙/콘텐츠/제품 경로가 빠졌거나 확인되지 않음. |
| 미발견 | old의 구체적 구현이 있으며, 새 월드 실행·정의·조립 경로에서 해당 동작의 대응을 찾지 못함. |
| 의도 변경 | 사용자 지시 또는 현행 명시 규칙으로 대체/제거됨. 자동 복원할 누락이 아님. |
| 보류 | 원본의 실제 활성 범위 또는 새 방식의 의미 대응/폐기 근거를 추가 확인해야 함. |

이번 대응표는 90행이다: 핵심 대응 34, 의도 변경 3, 미발견 19, 부분 27, 보류 7. 기능 전체 개수나 완료율로 해석하지 않는다.

## 수치 공식은 별도 전수 대조

- 구형 `Assets/Resources/SO/V27/CharacterPerformance/Formulas`의 안정 ID 107개가 새 `Assets/Settings/World`에 모두 존재한다. 초기 영양/운반/건설 3개는 SandboxContent 루트에 있으므로 Performance 하위 폴더 104개만 세면 누락으로 오인한다.
- 107개 모두의 `baseValue`, `domain`, `resultChannel`, 효과 대상, 작업 종류, 주·부숙련 또는 selector, 부숙련 비중, 신체 입력의 능력 ID·가중치·role·필수 임계값을 원본과 대조했다. 차이 0개. 구형 신체 ordinal은 이식기의 CapacityIds 매핑으로 새 안정 ID에 대응했다.
- DemoCatalog와 WorldCatalog 각각 107개 공식을 직접 참조한다. 모든 공식이 모든 행동에서 실제 소비되는지, 전 수치 입력의 계산 결과가 동일한지는 이 데이터 대조가 보장하지 않는다.
- 사용자 지시가 “공식을 모두 이식하고 현재 있는 행동에 먼저 적용”이었으므로 아직 없는 행동용 공식이 등록돼 있다는 이유로 그 행동까지 구현됐다고 세지 않는다.

## 기능별 대응표

### 인물·생활·의료

| 번호·기능 | 판정 | old 원본 | 새 월드 원본 | 확인한 경로와 남은 범위 |
|---|---|---|---|---|
| 1. 공통 행동 선택·식사·휴식·업무 | 핵심 대응 | [AI](<../../Assets/Scripts/old/Services/Character/AI>) | [ResidentRoutine](<../../Assets/Scripts/World/Residents/ResidentRoutine.cs>) | ResidentSystem 및 역할별 실행기를 GridWorld가 틱한다. 구형 BT 제품이나 클래스 구조 자체는 이식 대상이 아니다. |
| 2. 욕구·기분·긴급 자가관리·붕괴 | 핵심 대응 | [CharacterNeeds](<../../Assets/Scripts/old/Models/CharacterNeeds>) | [ResidentNeeds](<../../Assets/Scripts/World/Residents/ResidentNeeds.cs>) | ResidentMood/CharacterProfile/ResidentPersistence와 실제 행동 선택 연결. 구형 욕구 콘텐츠·계수 전체 일치까지는 미판정. |
| 3. 불만으로 자동 이탈·반란 | 의도 변경 | [StaffDiscontentRuntime](<../../Assets/Scripts/old/Services/Character/Work/StaffDiscontentRuntime.cs>) | [ResidentMood](<../../Assets/Scripts/World/Residents/ResidentMood.cs>) | 현행 긴급 자가관리 설계와 AGENTS에서 기분 저하만으로 자동 이탈·반란을 일으키지 않도록 규정한다. 재이식할 누락으로 세지 않는다. |
| 4. 숙련 경험과 신체 기반 성능 | 핵심 대응 | [CharacterPerformanceFormulaDefinitionSO](<../../Assets/Scripts/old/Services/Foundation/CharacterPerformanceFormulaDefinitionSO.cs>) | [CharacterPerformance](<../../Assets/Scripts/World/Actors/CharacterPerformance.cs>) | ActorPerformance/CharacterPractice가 계산·경험·저장을 소유한다. 107개 공식 데이터 전수 대조 결과는 앞 절에 별도 기록. |
| 5. 부위 신체·손상·회복·노화 | 핵심 대응 | [Medical](<../../Assets/Scripts/old/Models/Medical>) | [ResidentBody](<../../Assets/Scripts/World/Actors/ResidentBody.cs>) | 신체 틱·저장·보행/작업 성능 소비 연결. 구형 종족·질환·부위 콘텐츠 전부가 동일한 것은 확인하지 못했다. |
| 6. 기본 임신·분만·피임 | 핵심 대응 | [ReproductionDomain](<../../Assets/Scripts/old/Models/Species/Core/ReproductionDomain.cs>) | [BodyPregnancy](<../../Assets/Scripts/World/Actors/BodyPregnancy.cs>) | 공동 수면→임신 기회, 임신 진행·보행 부담, 분만 시술→주민/부모 등록과 저장 경로 존재. |
| 7. 커플 가족계획 토글 | 의도 변경 | [ReproductionDomain](<../../Assets/Scripts/old/Models/Species/Core/ReproductionDomain.cs>) | [MedicalEffect](<../../Assets/Scripts/World/Medicine/MedicalEffect.cs>) | 사용자가 토글을 빼고 한 명의 피임 시술로 임신 확률을 0으로 만들도록 요청했다. 토글 제거를 누락으로 보지 않는다. |
| 8. 유산·모체 사망 후 처리·응급 태아 적출 | 미발견 | [ReproductionDomain](<../../Assets/Scripts/old/Models/Species/Core/ReproductionDomain.cs>) | [BodyPregnancy](<../../Assets/Scripts/World/Actors/BodyPregnancy.cs>) | old AdvanceDay/NotifyCarrierDeath/EmergencyExtract와 대응하는 새 실행 효과를 찾지 못했다. 기본 분만과 구분한다. |
| 9. 부모 표현형·유전 특성·적성 상속·불임 치료 | 부분 | [ReproductionDomain](<../../Assets/Scripts/old/Models/Species/Core/ReproductionDomain.cs>) | [BodyPregnancy](<../../Assets/Scripts/World/Actors/BodyPregnancy.cs>) | 새 출산은 신생아를 생성하지만 old SelectPhenotype/SelectInheritedTraits/InheritAptitude 및 불임 치료의 전체 대응은 없다. |
| 10. 연애·결혼·가구·부모·육아 | 핵심 대응 | [KinshipDomain](<../../Assets/Scripts/old/Models/Species/Core/KinshipDomain.cs>) | [RelationshipLedger](<../../Assets/Scripts/World/Relationships/RelationshipLedger.cs>) | HouseholdRegistry/ResidentParentage와 실제 놀이·수면·출산·간병이 연결된다. 입양/묘비/다세대 혈통 UI는 별도 미판정. |
| 11. 사망 대상별 애도·장례·추모 | 미발견 | [GriefTraumaDomain](<../../Assets/Scripts/old/Models/Species/Core/GriefTraumaDomain.cs>) | [MoodImpressions](<../../Assets/Scripts/World/Residents/MoodImpressions.cs>) | 일반 기분 효과는 있으나 사망별 애도 원장·장례 완료·공동 추모 실행 경로를 찾지 못했다. |
| 12. 경력 직위·멘토/도제 배정 | 부분 | [CareerMentorshipService](<../../Assets/Scripts/old/Services/Character/CareerMentorshipService.cs>) | [CharacterPractice](<../../Assets/Scripts/World/Actors/CharacterPractice.cs>) | 숙련 성장·업무 우선순위는 존재. 구형 TryAssign과 같은 직위·멘토 배정/효과는 미발견. |
| 13. 노출·잠복·질병 진행·회복 | 핵심 대응 | [PopulationHealthRuntime](<../../Assets/Scripts/old/Services/Character/PopulationHealthRuntime.cs>) | [BodyIllness](<../../Assets/Scripts/World/Actors/BodyIllness.cs>) | 상처·가스·침수·섭취 노출이 신체 질병에 연결된다. 질병 기본 기능은 있다. |
| 14. 사람 간 전염·면역 원장·백신·유행병 대응 | 부분 | [PhysicalVaccinationRuntime](<../../Assets/Scripts/old/Services/Character/PhysicalVaccinationRuntime.cs>) | [BodyIllness](<../../Assets/Scripts/World/Actors/BodyIllness.cs>) | 개별 질병과 별개인 old Vaccinate/GetImmunity/GetContagious/GetEpidemics/ApplyFieldResponse 대응은 미발견. |
| 15. 구조·병상·간병·치료 재료 운반 | 핵심 대응 | [SurgeryLogisticsRuntime](<../../Assets/Scripts/old/Services/Medical/SurgeryLogisticsRuntime.cs>) | [MedicalSimulation](<../../Assets/Scripts/World/MedicalCare/MedicalSimulation.cs>) | MedicalOperations/BedsideNursing/CareSupplyTrip가 신체·재고·병상 명령과 저장에 연결된다. |
| 16. 기본 수술과 의수/보형물 | 부분 | [SurgicalProcedureEffectHandlers](<../../Assets/Scripts/old/Services/Medical/SurgicalProcedureEffectHandlers.cs>) | [MedicalEffect](<../../Assets/Scripts/World/Medicine/MedicalEffect.cs>) | 새 효과는 피임·분만·상처봉합·보형물 장착·드레싱 5종. 수술 경로는 존재하나 old 수술 종류 전체와 동등하지 않다. |
| 17. 장기 적출 실물·품질/보존·교체 회수·거부반응 | 미발견 | [SurgicalProcedureEffectHandlers](<../../Assets/Scripts/old/Services/Medical/SurgicalProcedureEffectHandlers.cs>) | [MedicalEffect](<../../Assets/Scripts/World/Medicine/MedicalEffect.cs>) | old 적출/이식/교체 트랜잭션·장기 실물·변이/감염 부담·동물 수술에 해당하는 새 효과·물품 경로를 찾지 못했다. |
| 18. 고객 호감·재방문·영입 | 핵심 대응 | [RegularCustomerRuntime](<../../Assets/Scripts/old/Services/Recruitment/RegularCustomerRuntime.cs>) | [WorldAdmissions](<../../Assets/Scripts/World/Admissions/WorldAdmissions.cs>) | 방문/구매 후 호감과 합류 제안, 실제 소속 전환·몸/욕구 보존 연결. 모든 구형 단골 단계/정책과 같다는 판정은 아니다. |
| 19. 용병 고용·일급 계약·이민 수용 정책 | 부분 | [RegularCustomerRuntime](<../../Assets/Scripts/old/Services/Recruitment/RegularCustomerRuntime.cs>) | [WorldAdmissions](<../../Assets/Scripts/World/Admissions/WorldAdmissions.cs>) | 고객 영입은 있지만 old TryHireMercenary 및 별도 수용 정책·일급 계약 대응은 미발견. |
| 20. 생포·호송·수감·급식·노역·회유·권속화 | 핵심 대응 | [CaptivityInteractionRuntime](<../../Assets/Scripts/old/Services/Captivity/CaptivityInteractionRuntime.cs>) | [Captivity](<../../Assets/Scripts/World/Custody/Captivity.cs>) | GridWorld→Custody/Admissions/정보 출처 연결 및 저장. 세부 포로 정책까지 같다는 판정은 아니다. |
| 21. 몸값·탈옥·보복·포로별 정책 편집 | 미발견 | [CaptivityRansomRuntime](<../../Assets/Scripts/old/Services/Captivity/CaptivityRansomRuntime.cs>) | [Captivity](<../../Assets/Scripts/World/Custody/Captivity.cs>) | 새 CaptiveAction은 Persuade/Intimidate/Convert. old Ransom/Escape/Retaliation/Policy 원장·명령의 대응은 미발견. |
| 22. 포로 공연·서커스·성과 해금 | 미발견 | [CircusRuntime](<../../Assets/Scripts/old/Services/Captivity/CircusRuntime.cs>) | — | old Tick/TrySchedule/AdvancePreparation/Capture 및 공연자 성과 실행이 있다. 새 식사 관람 풍습과는 다른 기능이다. |
| 23. 장비 착용·무기·갑옷·실물 탄약 | 핵심 대응 | [Combat](<../../Assets/Scripts/old/Services/Combat>) | [WeaponArsenal](<../../Assets/Scripts/World/Equipment/WeaponArsenal.cs>) | EquipmentRuntime와 같은 인물 신체·실물 원장에 연결. 구형 장비 서사 진화/생산 품질은 아래 별도 행. |
| 24. 개인 야망의 시작·진행·기한·실패·재도전 | 미발견 | [CharacterNarrativeRuntime](<../../Assets/Scripts/old/Services/Character/CharacterNarrativeRuntime.cs>) | [QuestCampaign](<../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs>) | old 일일 처리가 야망 만료·새 야망 선택·전환을 실행하고 CharacterNarrativeAggregate가 보존한다. 새 일반 퀘스트와 별개인 개인 야망의 진행/실패/재도전 상태·실행 대응은 미발견. |
| 25. 약물 복용 정책·내성·의존·금단·과다복용·해독 | 미발견 | [CharacterConsumablesSubstanceRuntime](<../../Assets/Scripts/old/Models/Survival/Core/CharacterConsumablesSubstanceRuntime.cs>), [AISubstanceUse](<../../Assets/Scripts/old/Services/Character/AI/Action/AISubstanceUse.cs>) | [BodyIngestion](<../../Assets/Scripts/World/Actors/BodyIngestion.cs>) | old 자동 복용 요청→AISubstanceUse→AbilityUseSubstance 및 금단/독성 성능 효과가 있다. 새 섭취 노출·식중독이 약물 정책과 의존 상태까지 대체하는 경로는 미발견. |
| 26. 후천 특성 발현·극한 능력·기억소거 인장 | 부분 | [CharacterAcquiredTraitManifestationRuntime](<../../Assets/Scripts/old/Services/Character/Core/CharacterAcquiredTraitManifestationRuntime.cs>), [MemoryErasureSealCommandService](<../../Assets/Scripts/old/Services/Character/Core/MemoryErasureSealCommandService.cs>) | [ResidentTraits](<../../Assets/Scripts/World/Residents/ResidentTraits.cs>) | 새 기본 특성 추첨·욕구/업무/연애 효과·ID 저장은 있다. old 사건 증거 기반 발현, 전투별 사용·후유증을 가진 극한 특성, 실물 인장 예약/운반/소비로 후천 특성을 제거하는 경로는 미발견. 기억소거는 대화 기록 삭제가 아니다. 극한 특성별 모든 소비자는 미대조. |
| 27. 출신·과거·연령대를 조합한 시작 프로필 | 부분 | [CharacterStartingProfileDomain](<../../Assets/Scripts/old/Models/Characters/CharacterStartingProfileDomain.cs>) | [CharacterOrigin](<../../Assets/Scripts/World/Actors/CharacterOrigin.cs>), [NewGameDraft](<../../Assets/Scripts/World/GameStart/NewGameDraft.cs>) | 새 초기 숙련·이름·후보 재추첨은 있다. old 출신/과거 정의의 숙련 보너스와 연령대·생물학적 나이·초기 노화 상태를 조합하는 시작 프로필 전체 대응은 미발견. 고객 출발 거점 ID와 구분한다. |
| 28. 배경 시작 효과·문화별 행동 편향·문화 동화 | 부분 | [CharacterNarrativeRuntime](<../../Assets/Scripts/old/Services/Character/CharacterNarrativeRuntime.cs>), [CharacterCultureGameplayRuntime](<../../Assets/Scripts/old/Services/Character/CharacterCultureGameplayRuntime.cs>) | [ResidentTraits](<../../Assets/Scripts/World/Residents/ResidentTraits.cs>) | old 배경 초기 효과·시설 효용 편향·서비스 사건 가중치·일별 문화 동화 상태가 있다. 새 특성/식사 풍습/기분은 있으나 해당 문화 관계와 동화의 전체 대응은 미발견. |

### 시설·생산·경제·환경

| 번호·기능 | 판정 | old 원본 | 새 월드 원본 | 확인한 경로와 남은 범위 |
|---|---|---|---|---|
| 29. 시설 배치·자재 운반·시공·철거·수리 | 핵심 대응 | [Buildings](<../../Assets/Scripts/old/Models/Buildings>) | [ConstructionSystem](<../../Assets/Scripts/World/Construction/ConstructionSystem.cs>) | FacilitySystem/FacilityMaintenance와 연결. 새 경계로 재구현됐으며 구형 시설 콘텐츠 전수 이식은 별도다. |
| 30. 창고·바닥 물품·혼합 운반·예약 | 핵심 대응 | [Items](<../../Assets/Scripts/old/Models/Items>) | [StockInventory](<../../Assets/Scripts/World/Inventory/StockInventory.cs>) | HaulBooking/작업자/실물 원장에 출고·입고·무게·취소·저장 경로가 있다. |
| 31. 식품 보존·냉각·부패·폐기물 처리 | 핵심 대응 | [SurvivalFoodSpoilageRuntime](<../../Assets/Scripts/old/Services/Survival/SurvivalFoodSpoilageRuntime.cs>), [WasteProcessingRuntime](<../../Assets/Scripts/old/Models/Economy/Content/WasteProcessingRuntime.cs>) | [WorldStockStorage](<../../Assets/Scripts/World/Composition/WorldStockStorage.cs>) | WorldStockStorage.Advance→StockLifecycle, StockInventory의 lot 수명 저장과 부패 판정, FacilityPreservationIssues/FacilityRestocking의 폐기 운반 경로가 있다. 모든 구형 보존 계수/처리 산출물의 일치는 미판정. |
| 32. 레시피 큐·목표량·무인/주민 제작·뷔페 보충 | 핵심 대응 | [ProductionBillRuntime](<../../Assets/Scripts/old/Models/Economy/Content/ProductionBillRuntime.cs>) | [ProductionQueue](<../../Assets/Scripts/World/Production/ProductionQueue.cs>) | FacilityProduction/ProductionRefillPlan의 공통 배치 예약과 완료/취소가 실제 틱에 연결된다. |
| 33. 제작 품질·최소 품질·실패 배치 산출 | 부분 | [ProductionAutomaticQualityRules](<../../Assets/Scripts/old/Models/Economy/Content/ProductionAutomaticQualityRules.cs>) | [ProductionQueue](<../../Assets/Scripts/World/Production/ProductionQueue.cs>) | old QualityTarget/RuinedBatch 실행 계약 존재. 새 일반 제작의 해당 품질 생성·실패품 경로는 미발견. 무기 품질값·유체 quality 라벨만으로 동등하다고 할 수 없다. |
| 34. 수동/동력보조/자동 모드·마모·고장·정비 | 부분 | [AutomationRuntime](<../../Assets/Scripts/old/Services/Infrastructure/Industrial/AutomationRuntime.cs>) | [FacilityMaintenance](<../../Assets/Scripts/World/Industry/FacilityMaintenance.cs>) | 새 무인 생산·전력·내구 수리는 있다. old SetMode/Maintain 및 마모·고장 원장의 대응은 미발견. |
| 35. 전력·배관·벨트·분류·배출 | 핵심 대응 | [Industrial](<../../Assets/Scripts/old/Services/Infrastructure/Industrial>) | [MaterialTransport](<../../Assets/Scripts/World/Industry/MaterialTransport.cs>) | FacilityConnections/transport strategy와 실제 물품·유체 이송/저장 연결. 구형 포트 옵션 전부는 미대조. |
| 36. 채집·굴착·취수·펌프·배수·침수 | 핵심 대응 | [WorldWaterRuntime](<../../Assets/Scripts/old/Services/Survival/WorldWaterRuntime.cs>) | [NaturalIntakeSource](<../../Assets/Scripts/World/Liquids/NaturalIntakeSource.cs>), [GroundResourceField](<../../Assets/Scripts/World/Construction/GroundResourceField.cs>) | Liquids/ResourceSites/FacilityNaturalResources의 실제 수거·예약·유한 물량·배수 제어·저장과 작업자의 채집 실행 경로 존재. 구형 채집/지형 종류 전체의 1:1 대응은 미판정. |
| 37. 원수 끓이기·정수·섭취 감염 | 핵심 대응 | [WorldWaterRuntime](<../../Assets/Scripts/old/Services/Survival/WorldWaterRuntime.cs>), [PopulationHealthRuntime](<../../Assets/Scripts/old/Services/Character/PopulationHealthRuntime.cs>) | [WaterCycle 콘텐츠](<../../Assets/Settings/World/WaterCycle>), [BodyIngestion](<../../Assets/Scripts/World/Actors/BodyIngestion.cs>) | 끓이기/정수 레시피·시설·수인성 질병 SO가 존재한다. 공통 생산과 성공한 섭취→TryExposeToIngestion→수량 기반 노출 확률·잠복 연결을 확인했다. 사람 간 전염/백신과 구분한다. |
| 38. 기본 재배·관수·생장·수확·고사 | 핵심 대응 | [CropPlotRuntime](<../../Assets/Scripts/old/Services/Economy/CropPlotRuntime.cs>) | [CultivationSimulation](<../../Assets/Scripts/World/Cultivation/CultivationSimulation.cs>) | 실제 주민 농작업·환경 성장 조건·수분·수확·재성장·저장 연결. |
| 39. 작물 유전체·씨앗 lot·돌연변이·해충/비옥도·인증씨앗 | 부분 | [CropEcologyDomain](<../../Assets/Scripts/old/Models/Economy/Content/CropEcologyDomain.cs>) | [CropDefinition](<../../Assets/Scripts/World/Cultivation/CropDefinition.cs>) | 기본 재배는 있지만 old genotype/phenotype/Sow/Mutate/SeedLot 상태와 대응되는 새 모델 미발견. 교배 기능 자체의 원본 호출은 이번에 확정하지 않았다. |
| 40. 야생동물·서식·먹이 습격·사냥·도축 | 미발견 | [WildlifeRuntime](<../../Assets/Scripts/old/Services/Wildlife/WildlifeRuntime.cs>) | — | old WildlifeRuntime ITickable 및 Hunt/Carcass/Behavior 실행과 등록이 있다. 새 World 개체·서식·사냥/도축 경로는 미발견. |
| 41. 동물 생포·사육·동료/운반 동물·축산 산출 | 미발견 | [AnimalHusbandryRuntime](<../../Assets/Scripts/old/Services/Economy/Husbandry/AnimalHusbandryRuntime.cs>) | — | old 동물 포획·급식·역할·축산 작업과 저장 연결 존재. 인물 Custody나 식물 Cultivation으로 이식 완료를 볼 수 없다. |
| 42. 시설 진화·사용 이력·세대·개조/재보정·포장 이전 | 미발견 | [FacilityInstanceEvolutionRuntime](<../../Assets/Scripts/old/Services/FacilityEvolution/FacilityInstanceEvolutionRuntime.cs>) | [FacilityMaintenance](<../../Assets/Scripts/World/Industry/FacilityMaintenance.cs>) | old RecordUsage/TryQueueCandidate/ApplyPendingWork 및 진화 UI 호출 존재. 새 수리·재건·가구 부착은 진화와 의미가 다르다. |
| 43. 복수 시설 합성·레벨 계승 | 미발견 | [FacilitySynthesisRuntime](<../../Assets/Scripts/old/Services/Synthesis/FacilitySynthesisRuntime.cs>) | [FacilityRecipeSO](<../../Assets/Scripts/World/Content/Facilities/FacilityRecipeSO.cs>) | old UI→TrySynthesizeSelected→CalculateInheritedLevel 경로 존재. 새 물품 제작 레시피는 시설 합성을 수행하지 않는다. |
| 44. 진화 촉매 획득·경제·이력 효과 | 보류 | [EvolutionCatalystDropRuntime](<../../Assets/Scripts/old/Services/Evolution/EvolutionCatalystDropRuntime.cs>) | — | old 실행 서비스가 있으나 모든 촉매 생산자/콘텐츠의 실제 호출을 끝까지 대조하지 못했다. 새 대응도 미확인. |
| 45. 연구자·연구 큐·선행 연구·시설/레시피 해금 | 핵심 대응 | [BlueprintResearchRuntime](<../../Assets/Scripts/old/Services/Infrastructure/BlueprintResearchRuntime.cs>) | [ResearchSimulation](<../../Assets/Scripts/World/Research/ResearchSimulation.cs>) | ResearchLedger와 시설 작업/주민/저장/공개 착공·제작 조건에 연결. |
| 46. 청사진 일일 상점·별 등급·구매·설치 키트 | 부분 | [FacilityShopSystem](<../../Assets/Scripts/old/Services/FacilityShop/FacilityShopSystem.cs>) | [CaravanMarket](<../../Assets/Scripts/World/Trade/CaravanMarket.cs>) | 상단 물품 거래·연구는 있다. old 일일 청사진 제안/구매/키트 인계의 별도 경로는 미발견. |
| 47. 금지 연구 도약·지식 잔재 처리 | 보류 | [KnowledgeResidueProcessingRuntime](<../../Assets/Scripts/old/Services/Infrastructure/KnowledgeResidueProcessingRuntime.cs>) | [ResearchLedger](<../../Assets/Scripts/World/Research/ResearchLedger.cs>) | old 특수 연구/잔재 트랜잭션은 별도 구현. 새 일반 해금과 동등한지 확정하지 못했다. |
| 48. 진열·계산·식당·뷔페·고객 구매·매출 | 핵심 대응 | [ServiceSessionRuntime](<../../Assets/Scripts/old/Services/ServiceRooms/ServiceSessionRuntime.cs>) | [ShopSystem](<../../Assets/Scripts/World/Shops/ShopSystem.cs>) | ShopMerchandise/RestaurantService/ShopSalesLedger와 실제 장바구니·결제·음식·좌석·저장 연결. |
| 49. 범용 서비스 방·허브 대체·광고·미충족 수요 | 부분 | [ServiceSessionRuntime](<../../Assets/Scripts/old/Services/ServiceRooms/ServiceSessionRuntime.cs>), [ServiceSessionContracts](<../../Assets/Scripts/old/Models/CoreSession/ServiceSessionContracts.cs>) | [ShopSystem](<../../Assets/Scripts/World/Shops/ShopSystem.cs>) | old SetAdvertisingEnabled/SetMode/TryBeginSession과 Dining/Retail/Lodging/Bathing/Medical, Direct/Managed/Automated 모드가 있다. 새 소매/식사 외에 숙박·목욕·의료를 서비스로 판매하는 경로까지 동등한지는 미확인. |
| 50. 일일 결산·급여·유지비·부채·체불·긴급자금 | 부분 | [OperatingDaySettlementDomain](<../../Assets/Scripts/old/Models/Operation/Core/OperatingDaySettlementDomain.cs>) | [ShopSalesLedger](<../../Assets/Scripts/World/Shops/ShopSalesLedger.cs>) | old 영업일 이벤트→실제 비용/정산/저장. 새 매출/상단 잔액은 존재하나 일별 비용·급여·부채·긴급대출 대응은 미발견. |
| 51. 수요 예측·보호 예산·위시리스트 자동 조달 | 부분 | [AutoProcurementRuntime](<../../Assets/Scripts/old/Services/Economy/Treasury/AutoProcurementRuntime.cs>) | [FacilityProductionPlans](<../../Assets/Scripts/World/Industry/FacilityProductionPlans.cs>) | 새 현물 목표 보충·수동 상단 구매는 존재. 예측 수요/일 예산/예비금/위시리스트 자동구매는 미발견. 동적 시장가격 자체의 누락은 확정하지 않는다. |
| 52. 지역 납품 계약·대형 프로젝트 | 보류 | [GrandProjectRuntime](<../../Assets/Scripts/old/Models/Economy/Content/GrandProjectRuntime.cs>) | [QuestCampaign](<../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs>) | old RegionalSupplyContract/GrandProject 실행·저장 존재. 새 Quest/출하 기반으로 같은 콘텐츠가 재작성됐는지 전수 매핑 미완료. |
| 53. 방 분리·합치기·가구/환경 조건 | 핵심 대응 | [Rooms](<../../Assets/Scripts/old/Models/Rooms>) | [RoomMap](<../../Assets/Scripts/World/Environment/RoomMap.cs>) | RoomTemperatureSystem/RoomArrangementQuery 및 현재 시설 배치 조건과 연결. |
| 54. 시간·계절·날씨·온도·가스·조명·강수/적설 | 핵심 대응 | [ClimateDomain](<../../Assets/Scripts/old/Models/CoreSession/ClimateDomain.cs>) | [WeatherPattern](<../../Assets/Scripts/World/Environment/WeatherPattern.cs>) | WorldCalendar→GridWorld 환경 입력/SurfacePrecipitation/표현·저장 연결. 구형 기후지대/전선 콘텐츠 전체 동일성은 미확정. |
| 55. 화재·전파·연기/열·시설 피해·소화·스프링클러 | 핵심 대응 | [EnvironmentalFireRuntime](<../../Assets/Scripts/old/Services/Infrastructure/Environment/EnvironmentalFireRuntime.cs>) | [FireSimulation](<../../Assets/Scripts/World/Fire/FireSimulation.cs>) | FireWork/시설 내구·물 예약·실제 신체 노출·저장에 연결. |
| 56. 외부 구역 사건·상단/정보원/도둑/부상 귀환/포식자 | 부분 | [ExteriorActivityRuntime](<../../Assets/Scripts/old/Services/Infrastructure/Exterior/ExteriorActivityRuntime.cs>) | [EncounterSimulation](<../../Assets/Scripts/World/Encounters/EncounterDirector.cs>) | Travel/Encounters/Trade/Admissions로 일부 대체. old 사건 종류별 완료/보상·포식자 대응 전부는 미확인. |

### 전투·월드·서사

| 번호·기능 | 판정 | old 원본 | 새 월드 원본 | 확인한 경로와 남은 범위 |
|---|---|---|---|---|
| 57. 습격 예고·순차 입장·대피·영업 재개 | 핵심 대응 | [InvasionDirectorRuntime](<../../Assets/Scripts/old/Services/Invasion/InvasionDirectorRuntime.cs>) | [DefenseSimulation](<../../Assets/Scripts/World/Defense/DefenseSimulation.cs>) | 실제 Defense/Travel/상점/고객 소유권·저장에 연결. |
| 58. 수정핵 파괴·약탈 외 침공 목적 | 부분 | [InvasionPrimitives](<../../Assets/Scripts/old/Models/Invasion/Core/InvasionPrimitives.cs>) | [RaidObjectiveDefinition](<../../Assets/Scripts/World/Defense/RaidObjectiveDefinition.cs>) | 새 Core/Plunder 목적은 존재. old 포로 구출·주인 암살·일반 시설 파괴 임무 대응은 미발견. |
| 59. 자동 방어 파견·교대·철수·최종 집결 정책 | 부분 | [DefenseResponsePolicyRuntime](<../../Assets/Scripts/old/Models/Invasion/Core/DefenseResponsePolicyRuntime.cs>) | [TacticalActions](<../../Assets/Scripts/World/Tactics/TacticalActions.cs>) | 수동 징집/교전은 존재. old 자동파견/체력기반 철수·복귀 정책 전체의 대응은 미확정. |
| 60. 포탑·함정·개인 교전 | 핵심 대응 | [DefenseEngagementRuntime](<../../Assets/Scripts/old/Services/Invasion/DefenseEngagementRuntime.cs>) | [DefenseEmplacementController](<../../Assets/Scripts/World/Defense/DefenseEmplacementController.cs>) | 공통 신체·장비·탄약·범위/트리거/대상 전략과 실제 틱 연결. |
| 61. 원정 이동·보급·귀환·인물/가방 보존 | 핵심 대응 | [OffenseTravelRuntime](<../../Assets/Scripts/old/Services/Offense/Strategic/OffenseTravelAndDecisionRuntime.cs>) | [ExpeditionMap](<../../Assets/Scripts/World/Expeditions/ExpeditionMap.cs>) | Travel/ExpeditionOutfitting/JourneyCare와 같은 인물·소지품을 이어서 사용한다. |
| 62. 카드/선택지 오펜스 | 의도 변경 | [OffenseDecisionRuntime](<../../Assets/Scripts/old/Services/Offense/Strategic/OffenseTravelAndDecisionRuntime.cs>) | [FortBattlefield](<../../Assets/Scripts/World/Expeditions/FortBattlefield.cs>) | 사용자가 본거지와 동일 그리드의 직접 지휘·자동 공성으로 대체하도록 요청했다. 구형 카드 화면 복원은 필요 조건이 아니다. |
| 63. 요새 경비·성문·잠입·전투·포로 | 핵심 대응 | [OffenseExpeditionRuntime](<../../Assets/Scripts/old/Services/Offense/OffenseExpeditionRuntime.cs>) | [FortGarrison](<../../Assets/Scripts/World/Expeditions/FortGarrison.cs>) | 실제 공통 신체/욕구, 근무·식사·수면·생포·호송 연결. |
| 64. 적 거점 보급·징집·침공 계획 | 핵심 대응 | [InvasionCampaignRuntime](<../../Assets/Scripts/old/Services/Invasion/InvasionCampaignRuntime.cs>) | [FortEconomy](<../../Assets/Scripts/World/Expeditions/FortEconomy.cs>) | FortRecruitment/FortSupplyRoute/CampaignSimulation이 실제 재고·인물·보급 차단을 처리한다. |
| 65. 주성 함락·캠페인 승리·계속 플레이 | 핵심 대응 | [DungeonRunFlowApplicationAdapter](<../../Assets/Scripts/old/Services/Run/DungeonRunFlowApplicationAdapter.cs>) | [CampaignProgress](<../../Assets/Scripts/World/Campaign/CampaignSimulation.cs>) | CampaignSimulation→목표 거점 상태→GridCampaignPanel 승리 확인/계속 플레이. completed/acknowledged/completedAt 저장 경로 존재. |
| 66. 진실 공개·보스 주기·주인 사망 런 종료 | 미발견 | [DungeonRunFlowApplicationAdapter](<../../Assets/Scripts/old/Services/Run/DungeonRunFlowApplicationAdapter.cs>) | [CampaignProgress](<../../Assets/Scripts/World/Campaign/CampaignSimulation.cs>) | 새 거점 목표 완료만으로 old TruthRevealed/OwnerRunEnded/보스 주기를 이식했다고 할 수 없다. |
| 67. 다중 엔딩·마일스톤·무한 위기 | 미발견 | [V20MilestoneRuntime](<../../Assets/Scripts/old/Services/Run/V20MilestoneRuntime.cs>) | [CampaignDefinition](<../../Assets/Scripts/World/Campaign/CampaignDefinition.cs>) | old Evaluate/AdvanceEndlessCycle/ComposeNextEndlessCrisis 대응 미발견. 현행 세계관에 유지할지는 기획 결정이 필요하다. |
| 68. 런간 메타 통화·강화 구매·레시피 계승 | 미발견 | [MetaProgressionModel](<../../Assets/Scripts/old/Models/Meta/Core/MetaProgressionModel.cs>) | — | old TryPurchaseUpgrade/PreserveRecipes 및 메타 저장/런타임 등록 존재. 새 World 통합 경로 미발견. |
| 69. 주인 선택·교리·런 시작 변수 | 보류 | [OwnerDoctrineCatalog](<../../Assets/Scripts/old/Models/Run/Core/OwnerDoctrineCatalog.cs>) | [NewGameDraft](<../../Assets/Scripts/World/GameStart/NewGameDraft.cs>) | 새 시작 주민 재추첨과는 다른 효과. 구형 주인 고유 규칙을 유지/폐기하기로 한 근거 및 새 효과 경로 미확정. |
| 70. 세력 식별·관계와 가변 신뢰/동맹/배신/배상 | 부분 | [FactionDomainRuntime](<../../Assets/Scripts/old/Models/Factions/Core/FactionDomainRuntime.cs>) | [CampaignRelationsSO](<../../Assets/Scripts/World/CampaignAuthoring/CampaignRelationsSO.cs>) | 새 국가·정적 적대 관계는 존재. old 신뢰 변화/동맹 예산/배신·배상/지원군 계약 대응은 미발견. |
| 71. 세력 계약·장별 진행 | 부분 | [V20CampaignRuntime](<../../Assets/Scripts/old/Services/Run/V20CampaignRuntime.cs>) | [QuestCampaign](<../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs>) | 새 퀘스트 조건/목표/보상 엔진은 있으나 old 세력 Contracts/Chapters 콘텐츠가 연결됐다는 증거는 없다. |
| 72. 계절·사회 사건·축제·손님 요청 선정 | 부분 | [V20SocietyEventRuntime](<../../Assets/Scripts/old/Services/Run/V20SocietyEventRuntime.cs>) | [QuestCampaign](<../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs>) | Calendar/Customs/Quest 기반이 있으나 old 통합 사건 선정·응답·완료 director와 모든 사건 콘텐츠의 이식은 미확인. |
| 73. 발견·관측 기반 도감 | 미발견 | [CodexSystem](<../../Assets/Scripts/old/Models/Codex/Core/CodexSystem.cs>) | [KnowledgeArchive](<../../Assets/Scripts/World/Intelligence/KnowledgeArchive.cs>) | old 인물/시설/연구/합성/진화 발견 기록 및 CodexPanel 존재. 새 지도 정보·주민 일지는 도감과 별도 기능이다. |
| 74. 장비 서사 진화·증거 기반 조합 | 부분 | [EquipmentEvolutionRules](<../../Assets/Scripts/old/Services/Combat/EquipmentEvolutionRules.cs>) | [WeaponArsenal](<../../Assets/Scripts/World/Equipment/WeaponArsenal.cs>) | 새 전투가 성장/품질 배율을 읽는 것만으로 old 증거→후보→선택→장비 변화의 전체 이식을 보장하지 않는다. |
| 75. 주민 기록·목격·소문 전파 | 핵심 대응 | [CharacterNarrativeRuntime](<../../Assets/Scripts/old/Services/Character/CharacterNarrativeRuntime.cs>) | [ResidentJournal](<../../Assets/Scripts/World/Residents/ResidentJournal.cs>) | ResidentJournalPersistence와 GridCharacterInspector 표시 연결. LLM 대화나 외교 소문 압력과 구분한다. |
| 76. 외부 명성·공포·적대 소문·생태 압력 | 미발견 | [ExternalInfluenceDomainRuntime](<../../Assets/Scripts/old/Models/CoreSession/ExternalInfluenceDomainRuntime.cs>) | [KnowledgeArchive](<../../Assets/Scripts/World/Intelligence/KnowledgeArchive.cs>) | old 지속 원장·정찰 노동·침공 공포 효과 대응 미발견. 주민 소문/정보 탐문이 같은 규칙은 아니다. |
| 77. LLM 기반 충동·장기 목표·사회 소문 요청 | 미발견 | [AiDirectorRuntime](<../../Assets/Scripts/old/Services/Character/AI/AiDirectorRuntime.cs>), [SocialReputationRuntime](<../../Assets/Scripts/old/Services/Character/AI/SocialReputationRuntime.cs>) | [ResidentJournal](<../../Assets/Scripts/World/Residents/ResidentJournal.cs>) | old ILocalLlmRuntime 요청/응답과 대응하는 새 World 통합 경로는 미발견. CharacterDialogueRuntime의 말풍선 자체는 템플릿 실행이며 LLM 증거로 세지 않는다. 후천 특성/기억소거는 인물 표에 별도 기록. 외부 B2~B5 파이프라인 상태는 이번 감사 대상이 아니다. |
| 78. 범용 인과 실행·게임 결과 원장 B0~B1 | 보류 | [CausalGameplayPlanExecution](<../../Assets/Scripts/old/Services/Narrative/CausalExecution/CausalGameplayPlanExecution.cs>) | [QuestCampaign](<../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs>) | old GameplayOutcomeLedger의 등록/저장 존재. 새 도메인 사실·일지를 같은 계약의 전면 대체로 볼 근거가 부족하다. 파이프라인 요구 계약을 별도로 남긴다. |

### 시작·저장·제품 기능

| 번호·기능 | 판정 | old 원본 | 새 월드 원본 | 확인한 경로와 남은 범위 |
|---|---|---|---|---|
| 79. 타이틀·정착지 선택·주민 구성·시작 | 핵심 대응 | [DungeonTitleUi](<../../Assets/Scripts/old/Views/UI/DungeonTitleUi.cs>) | [DemoStartFlow](<../../Assets/Scripts/World/Presentation/DemoStartFlow.cs>) | NewGameDraft→DemoScenarioSO→새 월드 생성/씬 전환. 구형 주인/메타 선택은 별도 행. |
| 80. 첫 런 8단계 목표 안내 | 보류 | [FirstRunObjectiveRuntime](<../../Assets/Scripts/old/Services/Run/FirstRunObjectiveRuntime.cs>) | [QuestCampaign](<../../Assets/Scripts/World/QuestsIntegration/QuestCampaign.cs>) | old 단계 목표 처리·HUD·등록 존재. 새 일반 퀘스트가 해당 안내를 대체하는 콘텐츠 연결은 미확인. 데모 구성에서 유지/대체/폐기할지도 미확정. |
| 81. 연습 침공·초반 외부 사건 보호 | 보류 | [ExperiencePacingRuntime](<../../Assets/Scripts/old/Services/Run/ExperiencePacingRuntime.cs>) | [DefenseSimulation](<../../Assets/Scripts/World/Defense/DefenseSimulation.cs>) | old TryBeginRehearsal 및 외부 사건 제한의 실행·등록 존재. 새 습격 예고/난이도 설정과 같은 규칙인지, 데모에서 대체할지 미확정. |
| 82. 월드 수동 저장·복원·이어하기 | 핵심 대응 | [DungeonGameSaveService](<../../Assets/Scripts/old/Services/Infrastructure/DungeonGameSaveService.cs>) | [GridSandboxSaveFile](<../../Assets/Scripts/World/SaveFiles/GridSandboxSaveFile.cs>) | 임시 파일·Flush·Replace, GZip 읽기와 새 월드 후보 복원. DemoStartFlow/게임 메뉴에서 실제 호출된다. |
| 83. 다중 슬롯·자동저장·빠른 저장/불러오기·저장 작업 분산 | 부분 | [DungeonAutosaveService](<../../Assets/Scripts/old/Services/Infrastructure/DungeonAutosaveService.cs>) | [GridSandboxTools](<../../Assets/Scripts/World/Presentation/GridSandboxTools.cs>) | 새 Demo는 world.grid.gz 한 경로로 수동 저장. old 영업일/종료 자동저장, 슬롯 목록·삭제·quicksave, 분할 캡처/비동기 쓰기 대응 미발견. |
| 84. old 저장파일을 새 월드로 변환 | 미발견 | [DungeonGameSaveService](<../../Assets/Scripts/old/Services/Infrastructure/DungeonGameSaveService.cs>) | [WorldCheckpoint](<../../Assets/Scripts/World/Persistence/WorldCheckpoint.cs>) | 새 v1~95 호환은 GridWorldSaveData 계열 내부 호환. old DungeonGameSaveData/섹션 envelope를 읽는 이식기로 볼 수 없다. |
| 85. 해상도·창 모드·음량·카메라·UI/글자 크기 설정 저장 | 미발견 | [DungeonUserSettings](<../../Assets/Scripts/old/Services/Infrastructure/DungeonUserSettings.cs>) | [DemoStartFlow](<../../Assets/Scripts/World/Presentation/DemoStartFlow.cs>) | old 설정 서비스/설정 UI/JSON 저장/ApplyCurrent 등록 존재. 새 World의 동등한 사용자 설정·영속 경로 미발견. 고정 화면 배율은 사용자 설정 기능과 다르다. |
| 86. 음악·환경음·효과/UI 음량과 사건 오디오 | 부분 | [DungeonAudioController](<../../Assets/Scripts/old/Services/Infrastructure/DungeonAudioController.cs>) | [GridEventNotifications](<../../Assets/Scripts/World/Presentation/GridEventNotifications.cs>) | 새 이벤트 알림음 AudioSource/합성 chime만 확인. old AudioLibrary/Mixer/음악·사건 큐·버튼 사운드 통합 전체는 미발견. |
| 87. 카메라·선택·명령·배속·주민/시설 UI | 핵심 대응 | [UIManager](<../../Assets/Scripts/old/Views/UI/UIManager.cs>) | [GridSandboxTools](<../../Assets/Scripts/World/Presentation/GridSandboxTools.cs>) | GridSelectionInput/우클릭 명령/탭/HUD가 새 공개 계약을 사용한다. 도감·설정·고급 경제 화면 전체의 동등성은 별개. |
| 88. 접근성·표시 선호·텍스트 현지화 연결 | 부분 | [DungeonUserSettingsContracts](<../../Assets/Scripts/old/Services/Foundation/DungeonUserSettingsContracts.cs>) | [GridCharacterInspector](<../../Assets/Scripts/World/Presentation/GridCharacterInspector.cs>) | 건강/표시명/한국어 화면은 있다. old highContrast/reducedMotion/크기 선호 및 기존 Localizer/텍스트 catalog 전체 연결은 미확인. |
| 89. 연구에 따른 던전 폭 단계 확장 | 부분 | [DungeonSpaceExpansionRuntime](<../../Assets/Scripts/old/Services/Infrastructure/DungeonSpaceExpansionRuntime.cs>) | [Grid](<../../Assets/Scripts/World/Spatial/Grid.cs>) | 새 생성 지형/굴착은 있다. Grid 폭·높이는 생성 시 고정이며 old 연구 단계별 실내 열/폭 확장 규칙의 대응은 미발견. 새 굴착으로 기획을 대체할지 미확정. |
| 90. 구형 에셋 이식 도구·검증 경로 | 부분 | [CharacterPerformanceFormulaDefinitionSO](<../../Assets/Scripts/old/Services/Foundation/CharacterPerformanceFormulaDefinitionSO.cs>) | [WorldPerformanceImport](<../../Assets/Scripts/World/Editor/WorldPerformanceImport.cs>) | 공식 결과 에셋은 이식됐어도 Import와 WorldWeaponAssetSetup/무기 QA가 구형 SO를 읽는다. 삭제 전 도구 의존은 별도 해소해야 한다. |

## 의도 변경의 근거

- 가족계획: 사용자 요청 “가족계획 토글 빼고 피임 시술 구현해”. 구형 토글의 복구는 요구와 충돌한다.
- 오펜스: 사용자 요청에 따라 카드/팝업식 전투에서 본거지와 동일한 횡스크롤 그리드·직접 지휘·자동 공성으로 바뀌었다.
- 불만 자동 이탈/반란: [긴급 자가관리와 욕구 붕괴 설계](../game-design/emergency-self-care-and-breakdown.md)의 “기분 저하만으로 자동 이탈·영구 인력 손실·반란·공격을 발생시키지 않는다” 규칙을 따른다.
- 나머지 미발견 기능은 이번 감사에서 임의로 폐기 승인하지 않았다. 현행 세계관과 맞지 않는 구형 주인/메타/엔딩도 유지·대체·폐기를 결정해야 한다.

## 콘텐츠·제품·파이프라인은 분리해서 판단

새 엔진이 있다고 구형 콘텐츠가 모두 옮겨진 것은 아니다. 예를 들어 새 Quest 엔진과 식당/풍습 퀘스트가 있어도 old V20 세력 계약·장·축제 요청 SO 전체의 이식 근거가 되지 않는다. 기본 재배 역시 구형 품종 유전 상태와 축산을 대신하지 않는다. 전체 old 아이템·시설·레시피·종족·특성·질환·사건 카탈로그의 1:1 목록 및 수치 동등성은 이번에 완료하지 않았다. 107개 공식 외 콘텐츠 완료율은 보고하지 않는다.

새 월드의 게임 사실·개인 일지·QuestFact와 old의 인과 실행/GameplayOutcomeLedger 계약은 구분한다. B0~B1 및 외부 B2~B5 연계 요구가 남아 있다면 그 소비 계약을 기준으로 보존/이식해야 한다. 형제 저장소를 읽거나 수정하지 않았다.

## 삭제 전에 남은 실제 연결

- 빌드 설정에 old 스크립트를 사용하는 TitleScene/StartPreparationScene/GameplayScene/SampleScene 4개가 활성화돼 있다.
- 구형 테스트 asmdef 2개가 old 어셈블리를 13회 참조한다. 새 World asmdef의 old 어셈블리 직접 참조는 앞선 정적 검사에서 0이었다.
- old 바깥 직렬화 파일 3,589개(.asset 3,548, .unity 35, .prefab 6)에 old C# GUID 참조가 있다. 폐기할 구형 자료와 새로 보존할 공유 에셋을 구분해야 한다. 해당 수는 참조 파일 수이며 새 게임이 모두 사용한다는 뜻이 아니다.
- 새 DemoTitle/Demo/GridSandbox 씬과 Assets/Settings/World SO의 old C# 직접 GUID 참조는 앞선 검사에서 0이었다. 이것은 구형 기능 이식 완료의 증거가 아니다.
- WorldPerformanceImport와 WorldWeaponAssetSetup은 Resources/SO의 구형 정의를 읽는다. 무기 검증에서도 작성기를 호출하므로 생성 결과만 남았다는 이유로 도구 의존을 무시하면 안 된다.
- old 경로는 현재 Git 미추적이다. 삭제 작업을 한다면 현재 소스와 .meta 및 필요한 원본 SO의 복구 가능한 보관을 먼저 확보해야 한다.

## 권장 후속 순서

1. 이 표의 미발견/부분/보류 항목을 유지할 기능과 의도적으로 버릴 기능으로 결정한다. 이번 감사가 모든 구형 설계를 되살리라는 제안은 아니다.
2. 데모 플레이 손실을 먼저 막는다: 자동저장/슬롯, 사용자 설정/오디오, 실제 원하는 경제 결산·건강/포로/생태 세부 기능을 국소적으로 연결한다.
3. 남길 기능마다 기존 모듈의 명령·조회·SO 조립·저장·실제 소비자까지 완성하고 해당 경계만 Unity에서 검증한다. 구형 클래스나 asmdef를 그대로 복사해 기능 수를 맞추지 않는다.
4. 원본 이식 도구/QA/빌드 씬/에셋 참조를 정리한 뒤 old를 제거하고 새 데모·샌드박스 컴파일/기동·저장 복원을 확인한다.

## 범위 목록

아래는 누락 영역을 찾기 위한 전체 입력 파일 목록의 도메인별 집계다. 모든 파일의 분기 검증 완료 표가 아니다.

| old 경로 묶음 | C# 파일 수 |
|---|---:|
| `Content` | 27 |
| `Content/CoreSession` | 4 |
| `Controllers` | 1 |
| `Controllers/Character` | 3 |
| `Controllers/Grid` | 14 |
| `Editor` | 17 |
| `Models/AI` | 39 |
| `Models/Automation` | 1 |
| `Models/Buildings` | 34 |
| `Models/Captivity` | 40 |
| `Models/CharacterNeeds` | 4 |
| `Models/Characters` | 19 |
| `Models/Codex` | 14 |
| `Models/Combat` | 27 |
| `Models/CoreSession` | 13 |
| `Models/Defense` | 2 |
| `Models/Economy` | 104 |
| `Models/Environment` | 11 |
| `Models/Evolution` | 10 |
| `Models/Exterior` | 3 |
| `Models/FacilityEvolution` | 4 |
| `Models/FacilityShop` | 4 |
| `Models/Factions` | 8 |
| `Models/GameData` | 2 |
| `Models/Grid` | 14 |
| `Models/Invasion` | 22 |
| `Models/Items` | 21 |
| `Models/Medical` | 16 |
| `Models/Meta` | 12 |
| `Models/NarrativeMechanics` | 4 |
| `Models/Offense` | 28 |
| `Models/Operation` | 10 |
| `Models/Production` | 14 |
| `Models/Recruitment` | 4 |
| `Models/Research` | 17 |
| `Models/Rooms` | 9 |
| `Models/Run` | 5 |
| `Models/ServiceRooms` | 1 |
| `Models/Shared` | 1 |
| `Models/Species` | 26 |
| `Models/Survival` | 25 |
| `Models/Synthesis` | 2 |
| `Models/Wildlife` | 22 |
| `Models/Work` | 12 |
| `Models/World` | 2 |
| `Services/Buildings` | 80 |
| `Services/Captivity` | 63 |
| `Services/Character` | 592 |
| `Services/Codex` | 4 |
| `Services/Combat` | 150 |
| `Services/Debugging` | 12 |
| `Services/Defense` | 35 |
| `Services/Economy` | 390 |
| `Services/Effects` | 6 |
| `Services/Evolution` | 9 |
| `Services/FacilityEvolution` | 54 |
| `Services/FacilityShop` | 11 |
| `Services/Factions` | 22 |
| `Services/Foundation` | 56 |
| `Services/Grid` | 11 |
| `Services/Infrastructure` | 507 |
| `Services/Invasion` | 59 |
| `Services/Items` | 215 |
| `Services/Medical` | 54 |
| `Services/Meta` | 4 |
| `Services/Narrative` | 544 |
| `Services/Offense` | 109 |
| `Services/Operation` | 19 |
| `Services/Performance` | 1 |
| `Services/Recruitment` | 11 |
| `Services/Research` | 16 |
| `Services/Rooms` | 4 |
| `Services/Run` | 130 |
| `Services/ServiceRooms` | 13 |
| `Services/Survival` | 74 |
| `Services/Synthesis` | 11 |
| `Services/Utils` | 6 |
| `Services/Wildlife` | 37 |
| `Views/Buildings` | 27 |
| `Views/Character` | 19 |
| `Views/FacilityEvolution` | 1 |
| `Views/Rooms` | 1 |
| `Views/Synthesis` | 1 |
| `Views/UI` | 163 |
| `Views/Wildlife` | 1 |

## 변경 경계 검토

문서와 이식 판단만 변경했다. 게임 상태의 소유권·공개 API·asmdef·저장 형식·주민 로그는 변경하지 않았다. 현행 기획에서 제거한 기능을 미이식 결함으로 세지 않도록 재검토했고, 기능의 존재·콘텐츠 등록·실제 플레이 검증을 분리했다.
