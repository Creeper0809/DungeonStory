# 위생·장비 리뷰 타당성 검토 (2026-12-11)

아래 표는 수정 전 C#·SO와 직접 호출 경로를 대조한 정적 검토 기록이다. 검토 당시에는 게임 수정·Unity 재현·성능 측정을 하지 않았다. KB 조회는 freshness 단계에서 장시간 반환하지 않아 중단하고 원본을 확인했다. 이전 계약 45개 PASS는 아래 교차 상태의 정상 동작을 입증하지 않는다. 이후 확정 문제의 수정과 실행 결과는 [수정 보고서](hygiene-review-fixes-20261211.md)에 기록한다.

소스 경로의 기준은 `Assets/Scripts/World/`이다.

## 상태·진행 결함

| 지적 | 판정과 근거 |
|---|---|
| 제작 배치와 수선/분해 동시 저장 | 타당. `Industry/FacilityProduction.cs:318,321,375,530,534,655`. 작업자가 떠난 배치가 유지된 채 서비스가 시작돼 started/hasItemService 충돌과 첫 주문 진행도 오기록이 가능하다. |
| 반납 대기 무기 전투 재착용 | 타당. `Equipment/EquipmentRuntime.cs:226`이 SelectedForWear를 생략한다. `EquipmentOutfitter.cs:358,379`에서 잔존 반환 의도를 저장한 뒤 착용·예약 상태와 충돌해 복원을 거절한다. |
| 생산 음식의 잘못된 lot 오염 | 타당. `Inventory/PerishableStock.cs:103,162`에서 낮은 ID lot에 합친 신제품을 최신 ID로 찾는다. 높은 ID가 예약 중이면 `Industry/FacilityFoodSafety.cs:36` 예외, 기존 오염 lot면 잘못된 대상에 노출 추가가 가능하다. 동일 threshold·복수 lot 조건이 필요하다. |
| 떨어뜨린 개별 상품 예약 | 타당. `Shops/ShopMerchandise.cs:172`의 DropAt 성공 후 continue가 Release를 생략한다. `Inventory/IndividualLooseItems.cs:17`과 `ItemInstances.cs:225`는 예약을 유지하며 저장에도 남는다. |
| 귀향 고객 구매품 | 타당, 영향 보정. `JourneyCare/JourneyCare.cs:172,293,305,325`는 counted StackCount만 순회한다. 개별품만 구매하면 폐기 시 실물이 삭제될 수 있다. 혼합 구매는 counted 이송 후 BoughtItems 불일치로 퇴장이 거절될 수 있다. |
| 비활성 연구대 UI | 타당. `Presentation/GridResearchPanel.cs:68,73,91`의 빈 choices가 null 조회로 이어진다. 같은 시설 복구 후에도 목록을 다시 구성하지 않는다. |
| 배변 사고·강박 세척 | 부분 타당. `Residents/ResidentBreakdowns.cs:168,181,377,404`는 구 위생 욕구를 사용하지만 새 세척은 회복하지 않아 종료 조건이 어긋난다. **PrimitiveCare.cs가 몸 오염을 전혀 기록하지 않는다는 주장은 틀리다.** `ResidentPrimitiveCare.cs:67–69`에 야외 배변 접촉·간이 세척 반영이 있다. |

## 위생·배관·연구

| 지적 | 판정과 근거 |
|---|---|
| 야외 비축장 노출 누락 | 타당. `Composition/WorldStockExposure.cs`는 시설과 Ground.PileSnapshots만 순회한다. `Construction/ConstructionSystem.cs:373`의 stockpile은 별도 StockInventory/Supply다. IsStockpile 공급원을 포함하되 시설의 중복 등록분을 제외해야 한다. |
| 변소 Storage 분류·이젝터 | 부분 타당. Latrine stock.asset은 Storage여서 일반 반입·약탈 자격을 얻는다. 현재 beltIn/out=0이므로 **현재 변소에 이젝터를 연결해 80% 조건을 우회한다는 주장은 성립하지 않는다.** 일반 MaterialTransport와 개별품 픽업의 출고 조건 누락은 별도 공통 계약 문제다. 원정 보급 영향은 확정하지 않았다. |
| 유체 서비스 태그/필터 우회 | 타당. `Industry/FacilitySeating.cs:132,143,165`의 UsesFluid 경로가 공급 태그와 AllowsItem을 검사하지 않는다. 코드를 작성한 의도까지 단정하지 않는다. |
| 유체 완료 판정 불일치·revision | 타당. `FacilityServiceResources.cs:42,54`의 사전 판정에는 없는 FluidIntake 제한을 `Inventory/FluidStock.cs:257`의 실제 TryFill에서 검사한다. 잘못 조립하면 완료 대기가 반복될 수 있다. 완료 알림도 일반 유체 처리의 OperationChanged/ProductionSupplyChanged와 다르다. 현재 기본 에셋의 오조립은 확인하지 않았다. |
| raw-feces 손 오염 | 타당. Character hygiene.asset에 해당 Handling/ProcessingInput 매핑이 없다. 일반 수거·가공에 해당하며 Disposal 경로는 이미 공통 WasteContact를 적용한다. |
| 긴급 식사 세척 우회 | 타당. `Residents/ResidentSystem.cs:940` 일반 선택에는 준비가 있지만 `:701`→`ResidentRoutine.cs:437` 긴급 TryTakeOver에는 없다. |
| 손님·포로·침공 음식 노출 | 타당, 범위 한정. ShopCustomerRest·FacilityCaptiveMeals·DefenseLoot는 lot 노출을 전달하지 않는다. **손님의 식당 주문은 RestaurantDishes가 이미 전달한다.** 손님 누락은 구매해서 들고 있는 음식 섭취 경로다. |
| 비섭취 공급품 노출 적용 | 조건부 타당. `Industry/FacilitySeating.cs:174`에 용도 검사가 없다. 노출 정보가 붙은 비섭취 공급품에 해당하며 모든 세면용 물에서 발생하는 것은 아니다. |
| 위생 프로필 검증 | 부분 타당. ResidentHygieneProfileSO는 카탈로그 등록을 대조하지 않는다. null 참조 검사는 있다. 미등록 병원체는 런타임 예외, 미등록 아이템은 주로 접촉 누락이다. |
| 다중 연구대 큐 순서 | 타당. `Research/ResearchSimulation.cs:108,114`는 연구대를 바깥 루프로 순회해 전역 큐보다 먼저 등록된 연구대가 우선할 수 있다. |
| 연구 자재 반환 제한 해제 알림 | 타당. FacilityReplenishment.ReleaseStock→FacilityRestocking.UpdateCandidate에서 이미 충족된 Listed=false 수요는 Changed가 생략된다. 일반 목표 변경과 달리 supplyPolicyChanged를 전달하지 않는다. |
| 연구 태그 등록 검증 | 타당. FacilityResearchStationSO·ResearchProjectSO가 relations.Tag 대신 Key를 직접 읽어 미등록 참조가 통과할 수 있다. |

## 장비·성능

| 지적 | 판정과 근거 |
|---|---|
| 오물 매 프레임 revision | 타당, 비용 미측정. `Composition/GridWorld.cs:1024,1136`→WorldStockExposure가 소스마다 Deposit/TryAddPollution을 호출한다. EnvironmentSimulation/LiquidSimulation revision과 GasField forcedBands를 갱신한다. 관련 캐시가 무효화되지만 **모든 경로가 매 프레임 다시 탐색되는 것은 아니다.** 소비자의 다음 요청 때 재계산한다. |
| 노출 갱신 Snapshot GC | 타당, 조건부. StockAndSeating 변경마다 전체 시설 Snapshot을 읽고 FacilityReservoirs는 이름 있는 탱크 배열/래퍼를 만든다. seatsPublished 이후 다음 좌석 변경에서 Clone한다. 모든 시설의 좌석 배열을 매 틱 즉시 복제한다는 설명은 부정확하다. 규모별 비용은 미측정이다. |
| 작업 중 손 씻기 재탐색 | 타당, 표현 보정. ResidentStationDuty/ResidentHygiene가 전역 DecisionSearchNodeBudget 밖에서 매 작업 틱 재시도하고 실패 시 CareStatus를 덮는다. 각 탐색에는 반경/costLimit이 있으므로 ‘무제한 A*’는 부정확하다. |
| 파손·침수 시설 장비 반납 | **부당.** EquipmentSupplyRoutes→ResidentWorkAccess.PlanFacility→FacilitySystem.TryReadApproach에서 Operational을 검사한다. 직접 필드 검사만 빠졌을 뿐 공용 경계에서 거절한다. |
| 활성 장비 규칙 간 교체 반복 | 조건부 타당. EquipmentOutfitter는 다른 활성 규칙의 만족을 보호하지 않는다. 가용 신체 부위를 경쟁하고 두 장비가 계속 조달되면 반복 교체가 가능하다. 실행 재현은 미실시다. |
| ItemMaintenance 중간 상태·알림 | 부분 타당. stock 알림이 실물 예약 해제/revision 증가보다 앞선다. 다만 기존 stock.Changed와 후속 items.Revision은 있으므로 대기자가 영원히 깨어나지 않는다는 결론은 입증되지 않았다. |
| CanCarryPurchase 할당/전역 순회 | 부분 타당. IndividualCount=0에도 List 생성/전체 entries 순회가 가능하다. 매 틱 호출은 수영 가능 방문객·가방 allowance 등에 종속된다. 모든 손님 매 틱은 과장이고 병목 크기는 미측정이다. |
| 내구도0 마모 무효화 | 핵심 타당. lifetime이 있는 0% 장비도 TryWear가 revision/알림을 올려 장비 검색을 무효화한다. **dictionary는 재사용하고 품목별 List를 새로 만든다.** dictionary 재할당 주장은 부정확하다. |
| 원정 수면 페널티 | 조건부 타당. WorldEquipmentComfort의 원정+열 민감 장비 조기 반환이 수면 페널티도 건너뛴다. 열 민감성이 없는 수면 전용 효과는 해당하지 않는다. 원정 삭제 예정 지시에 따라 수정 범위에서는 제외한다. |

## 수정 우선순위

1. 저장 복원 거절, 생산 예외, 실물 유실·예약 잔존, 연구 UI 예외부터 해결한다. 소비·완료·취소·복원 시점의 같은 소유권을 검사한다.
2. 구 위생 욕구와 새 신체 오염의 연결, 섭취/비섭취 경계, 유체 사전 판정과 실제 완료를 일치시킨다.
3. 오물 공급원을 빠짐없이 포함하고 기존 환경 입력/작업 틱을 이용해 배출을 묶는다. 이동·취소·밀폐 전환에서 누적량을 보존한다. revision을 무시해 낡은 캐시를 유지하지 않는다.
4. 반복 탐색·Snapshot·할당을 줄인 뒤 대표 운영 부하의 Release와 별도 GC로 전후 비교한다. 정적 검토만으로 특정 ms 원인이나 개선 폭을 단정하지 않는다.
