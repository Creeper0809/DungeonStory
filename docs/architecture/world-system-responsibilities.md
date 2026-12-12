# 기존 System 클래스 8개의 책임

새 월드에서 이름이 `System`으로 끝나던 클래스 8개를 검토했다. 호출자가 요청한 행동부터 실제로 값이 바뀌는 지점까지 따라갔다. 함께 변경해야 하는 값은 같은 소유자에게 두고, 입력과 결과를 좁힐 수 있는 규칙은 기존 어셈블리 안에 뒀다.

| 기존 클래스 | 실제 호출 경로 | 남긴 책임과 이유 |
|---|---|---|
| ResidentSystem | 놀이 완료 → `CreditPlay` → `CourtshipRules.Interest` → 관계 원장. 공동 수면 완료 → `ReadIntimacy` → `NextAffairChance` | `CourtshipRules`는 두 사람의 나이·성별·성향·관계를 읽어 관심과 확률을 구한다. 놀이·수면 완료 여부, 관계 반영, 실제 목격, 기분과 일지 발행은 행동의 순서에 맞춰 처리한다. 조회만으로는 난수를 소모하지 않는다. [놀이](../../Assets/Scripts/World/Residents/ResidentPlayExecutor.cs) · [연애 규칙](../../Assets/Scripts/World/Residents/CourtshipRules.cs) |
| ShopSystem | 소매 계산과 식당 결제 → `CompleteCustomerSale` → `ShopSalesLedger.Record`. 방별 매출 조회와 저장도 같은 원장을 읽는다. | 현재 고객의 소지품·결제 단계·직원 처리는 상점에 남겼다. 매출은 고객이 나가거나 계산대를 철거한 뒤에도 남기 때문에 별도 원장이 전체·계산대별 금액과 복원 검사를 함께 맡는다. [식당 결제](../../Assets/Scripts/World/Shops/RestaurantService.cs) · [매출 원장](../../Assets/Scripts/World/Shops/ShopSalesLedger.cs) |
| FacilitySystem | 월드 콘텐츠 조립 → 시설·품목 등록 → `FacilityCatalog`. 저장 복원 후보도 카탈로그에서 검증된 정의를 복사한다. | 정의 하나는 여러 시설이 공유한다. `FacilityCatalog`가 품목 태그·질량과 시설 정의의 호환성을 검사하고, 설치 위치·가동·철거는 설치된 시설 인스턴스의 수명에 맞춰 관리한다. [콘텐츠 조립](../../Assets/Scripts/World/Composition/WorldContentCatalogSO.cs) · [시설 카탈로그](../../Assets/Scripts/World/Industry/FacilityCatalog.cs) |
| ConstructionSystem | 시설 화면 → `TryStart` → 공간 예약과 현장 등록. 작업자의 노동 → `Work` → `ConstructionSite.TryApplyLabour` → 시설 설치 후 현장 제거. | 착공·취소·완공에서 공간 예약과 현장의 소유권을 함께 넘겨야 한다. 현장별 자재·진척과 주민별 운반 예약에는 이미 별도 소유자가 있어 기존 조정 명령을 유지했다. [건설 명령](../../Assets/Scripts/World/Construction/ConstructionSystem.cs) |
| ResidentBodySystem | 생리 틱 → `AdvancePhysiology` → `BodyAgeClock.Advance` → 성장 단계에 도달한 신체 갱신 → 자율 행동 변경 통지. | 다음 생일을 언제 검사할지는 여러 신체가 공유하는 시간표다. 실제 나이와 성장에 따른 능력·자율성은 그 주민의 신체가 소유한다. [생리 틱](../../Assets/Scripts/World/Actors/ResidentBodySystem.cs) · [성장 시계](../../Assets/Scripts/World/Actors/ResidentBodyAging.cs) |
| DefenseSystem | 포탑 발동 → `Fire` → 표적 선택·범위 검사 → `Hit`. QA에서는 같은 사격에서 `DefenseHitAudit`에 사격·피격을 기록한다. | 쏜 시점의 표적·사거리·피해는 한 발의 결과를 정하므로 함께 둔다. 조사 실행에만 필요한 직전 표적, 사격 번호, 피격 전후 기록은 별도 수명을 가진다. [실제 사격](../../Assets/Scripts/World/Defense/DefenseSystem.cs) · [QA 기록](../../Assets/Scripts/World/Defense/DefenseHitAudit.cs) |
| RoomTemperatureSystem | 환경 틱 → `Accumulate` → `RoomHeatSources`가 실내 열원을 방에 연결 → `Step`에서 열교환. 방 변경 → 열원 연결 무효화 및 온도·대기 열량 재분배. | 열원 위치의 캐시는 방 구조가 바뀔 때 다시 만든다. 방이 합쳐지거나 나뉠 때 온도와 미적용 열량은 같은 셀 부피를 기준으로 옮겨야 해서 같은 소유자에 뒀다. [온도 계산과 열원](../../Assets/Scripts/World/Environment/RoomTemperatureSystem.cs) |
| ResearchSystem → ResearchLedger | 연구대에 도착 → `ReportPresence` → 실제 작업량 `Contribute` → `Finish`. 착공과 제작은 완료 여부를 조회한다. | 연구 완료 때 대기열, 작업자·연구대 예약, 완료 이력이 함께 바뀐다. 시설·레시피 해금 인덱스도 같은 연구의 완료 값을 읽는다. 별도 해금 상태를 저장하지 않는다. [연구대](../../Assets/Scripts/World/Research/ResearchSimulation.cs) · [연구 원장](../../Assets/Scripts/World/Research/ResearchLedger.cs) |

`world.Research`의 명령과 조회, 연구 저장 형식은 유지했다. C#에서 공개 타입 이름을 직접 쓴 호출자는 `ResearchLedger`를 사용한다. 기존 프로젝트 안의 해당 호출부를 함께 변경했다. 이 검토로 어셈블리나 어셈블리 참조를 추가하지 않았다.
