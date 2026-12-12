# 신체 연동 장비·의복 구현

2026-11-25. 새 월드에 장비 실물, 신체 부착점과 겹쳐 입기, 실제 수거·착용 행동, UI와 공통 인물 표시, 방어·무기 효과, v71 저장을 연결했다. 현재 그림은 층과 부착 위치를 확인하는 검증용 픽셀 리그다. 기획자는 외형 SO의 스프라이트와 앵커를 바꿀 수 있다.

![실제 Unity의 장비와 소지품](../../Artifacts/QA/Equipment/play-release/equipment-frames/061-final-equipment-ui.png)

[실제 수거·겹쳐 입기·교체 GIF](../../Artifacts/QA/Equipment/equipment-layering.gif) · [전체 QHD 캡처](../../Artifacts/QA/Equipment/play-release/equipment-frames) · [구현 구조 PNG](../../Artifacts/Design/Equipment/equipment-implemented.png) · [SVG](../../Artifacts/Design/Equipment/equipment-implemented.svg) · [관계 JSON](../../Artifacts/Design/Equipment/equipment-implemented-relations.json)

## 상태와 모듈

| 모듈 | 상태·규칙의 소유자 | 외부에 제공하는 것 |
|---|---|---|
| Inventory | `ItemInstances`, `StockInventory` | 실물 ID·위치·상태의 불변 조회, 특정 실물과 목적지 공간의 예약·이송 |
| Actors | 기존 신체·캐릭터 | `IBodyAttachments`, `IBodyProtection`, `ICharacterArmament` 소비 계약 |
| Equipment **신규 asmdef** | 내부 `EquipmentWardrobe`의 착용 집합·진행 지시·층/손 점유·효과 | UI용 Commands/Query, 실행기용 Work, 신체용 Protection, 전투용 Armament |
| Equipment.Authoring **신규 asmdef** | 장비·층·기능 SO의 관계 검증과 불변 정의 컴파일 | 품목·신체 부착점·기능을 선택하는 Inspector 작성 |
| Residents / Hauling | 기존 행동 선택·이동·운반 | `ResidentEquipmentExecutor`, 기존 `HaulBooking`을 쓰는 실물 운반 lease |
| Composition | 생성·주입·실행 순서 | `ResidentEquipmentAccess`로 주민의 자체 포트와 장비·기존 이동을 연결 |
| Persistence | 저장 표현과 복원 순서 | v71 실물·착용·진행 명령, 구형 장비 목록의 실물 이식 |
| Presentation | 외형 SO·그릴 조각·메시·UI | 같은 `CharacterAppearanceComposer`와 `CharacterSpriteBatch`를 본거지·요새·평지에서 사용 |

`Equipment`는 Actors·Inventory·Hauling만 참조한다. Actors와 Inventory는 Equipment를 참조하지 않는다. Residents도 Equipment를 직접 참조하지 않는다. 런타임 수명 핸들인 `EquipmentRuntime`은 조립·저장 경로에서만 보유하며 UI에는 좁은 명령/조회 계약을 준다. 도메인은 UnityEngine을 참조하지 않는다.

[어셈블리 경계 검사](../../Artifacts/QA/Equipment/assembly-boundary-review.json)에서 새 월드 40개 asmdef의 순환 의존이 없고 Runtime asmdef도 없음을 확인했다. 새 Equipment 두 어셈블리에 friend 접근을 추가하지 않았다. 기존 Industry·Workforce의 Editor 검사 권한 2개는 이 검사 기록에 별도로 구분했다.

착용·층 충돌·실제 손 선택·교체·효과는 같은 불변식을 공유하므로 `EquipmentWardrobe` 안에 둔다. 실물 원장은 모든 역할의 개인 재고와 시설 재고를 함께 다뤄 신체나 갑옷 종류를 알 필요가 없다. 이동과 가방 무게는 기존 코드가 판단한다. 외부 상태 setter나 `InternalsVisibleTo`는 추가하지 않았다.

## 실제 절차와 보존

1. UI가 물건의 실물 ID를 지정한다. Equipment가 현재 지휘권·출처·신체 기능·층/손 점유와 적재 가능 여부를 검사한다.
2. 해당 물건과 목적지 공간을 함께 예약한다. 다른 주민은 같은 물건이나 확보한 공간을 쓸 수 없다.
3. 주민 행동 실행기가 기존 이동으로 창고에 접근하고 같은 운반 예약 절차로 그 실물만 수거한다. 실제 수거에서도 현재 신체의 적재 능력을 다시 검사한다.
4. 착용 시간이 끝나면 신체와 점유를 재검사하고 확정한다. 교체할 옷은 새 옷을 입을 때까지 유지되며, 벗은 물건은 가방에 남는다.
5. 완료 뒤 로그와 표시 revision을 갱신한다. 긴급 행동은 이동을 중단해도 착용 의도를 보존한다. 명시적 취소는 상위 예약을 해제하고 물건을 현재 위치에 남긴다.

착용물도 같은 개인 재고의 물리 무게를 차지한다. 운반 일감의 수량은 `CountedTotal`, 전체 물리 점유는 `Total`/무게로 구분했다. 높은 신체 배율이 가방의 물리 상한을 늘리지는 않는다. 기존 `InventoryAllowance` 규칙을 계획·예약·수거에서 함께 쓴다.

저장에는 실물 ID·정의·위치·내구와 필요한 출입고 예약, 착용 부위와 진행 명령을 보존한다. 그림·메시·경로는 재구성한다. 구형 장비 목록은 실제 실물로 한 번 이식하며, 이미 손을 잃어 착용할 수 없는 정상 구형 장비는 같은 인물의 소지품으로 보존한다. 신규 저장의 잘못된 부위·중복 소유는 거절한다.

## SO와 효과

대표 콘텐츠는 속옷·티셔츠·흉갑·외투·양손 장검이다. 착용층, 부착점의 종류·개수·기능, 보호할 신체 부위, 방어·보온·무기 기능과 외형을 참조 관계로 조립한다. 장착 부위와 보호 부위, 그림 조각은 별도 관계다. 소매 그림이 팔 방어력을 자동으로 만들지는 않는다.

공통 신체 피격 경로가 선택된 부위의 갑옷 보호를 묻고 내구를 소모한다. 전장 공격은 같은 `ICharacterArmament`에서 피해·공격 간격·사거리를 읽고 기존 시야 차단을 적용한다. 보온은 현재 합산 점수와 UI 조회까지 연결했으며, 한랭 질환 소비자는 이번 범위에 없다.

외형은 실제 선택된 부착점과 표시 리그를 사용한다. 조각마다 GameObject나 Update를 만들지 않고 인물 그룹의 재사용 메시로 제출한다. 스프라이트 기하·재질과 변경 없는 조립 결과를 재사용하고, 여러 atlas에서도 연속 그리기 순서를 유지한다. 양손 무기의 손 점유는 두 손을 확보하며 현재 검증 리그는 검 조각 하나를 선택한 손에 표시한다.

`GridDefinitionSO`가 외형 카탈로그를 타입 참조로 소유하고 본거지와 전장의 표시 생성자에 전달한다. 첫 Player 빌드는 이 연결이 이름 기반 Resources 조회에만 있던 탓에 콘텐츠 등록 검사에서 거절됐다. 실제 월드 에셋의 관계로 고쳤으며, 보호 검사를 건너뛰거나 기존 등록값을 변경하지 않는다.

첫 대규모 Player 실행에서는 인원이 줄 때 이전 삼각형 인덱스가 남아 더 작은 정점 배열을 거절하는 오류를 재현했다. `CharacterSpriteBatch.End`에서 정점 수가 줄 때만 메시를 비운 뒤 새 기하를 제출하도록 고쳤다. 인물 퇴장·부위 상실·탈의에 같은 규칙이 적용된다. 실패 증거는 `Artifacts/QA/Equipment/perf-after`에 보존했다.

그다음 실행은 일반 운영을 통과했으나, 비교 검사가 의복 수량 0개를 발견했다. 준비 단계가 주민 AI 등록 전의 빈 명단을 읽은 QA 입력 오류였다. `WorkerSnapshots`의 실제 생성된 100명을 사용하고 각자 2개를 착용했는지 측정 전에 확인하도록 고쳤다. `perf-after-final`은 의복 부하 증거에서 제외하며, 최종 의복 비교에는 `perf-equipped`만 사용한다.

## 검증 범위

- [현재 소스 공개 계약 39개](../../Artifacts/QA/Equipment/core-capacity-final/equipment-core-contracts.txt) PASS. 특정 실물·입고 공간 경합, 혼합 제작 출력의 원자적 알림, 층/손 충돌, 지휘권 재검사, 신체 변화, 적재 능력 감소, 취소·교체·잘못된 복원 거절과 구형 이식, 실제 주민 이동/착용, 착용한 채 원정 왕복, 기존 수감·영입·공성, 무기 사거리/시야/간격을 포함한다. 보호 계산은 덮인 몸통과 덮지 않은 손을 비교했다.
- [최종 Play/UI 7개](../../Artifacts/QA/Equipment/play-release/equipment-world-contracts.txt) PASS. 실제 버튼이 표시되고 hit-test되는지 검사한 뒤 입력했다. 5층 착용과 같은 ID 복원, 교체 중 JSON 복원·완료 후 기존 옷 보존을 확인했다.
- 실제 QHD 캡처 61장. GIF는 같은 연속 장면을 병합해 53프레임·16.1초로 저장하고 전부 디코딩했다.
- [메타 검사](../../Artifacts/QA/Equipment/metadata-check.json): 25,325파일, 오류 0·기존 경고 97. 폐기 예정 old 코드의 경고를 이번 변경으로 고치지 않았다.
- [콘텐츠 등록 검토](../../Artifacts/QA/Equipment/published-identities-review.json): 기존 4,092개 등록 레코드를 값까지 그대로 보존하고 실제 월드에서 참조하는 새 SO 41개만 추가했다.

실제 조작은 하단 **장비** 메뉴 또는 주민 상세창의 **장비와 소지품**에서 한다. 자기 소지품·공유 창고에 있는 실물을 골라 착용하고, 현재 장비를 선택해 교체하거나 벗는다. 거절 이유와 진행 중인 착용 지시도 같은 패널에 표시한다. 대표 콘텐츠는 `Assets/Settings/World/SandboxContent/Equipment`, 외형 연결은 `GridSandbox.asset`의 Character Appearance에서 확인할 수 있다.

## 성능

현재 PC(i9-14900HX, RTX 4080 Laptop, Unity 6000.3.28f1, D3D11/Ultra/렌더 스케일 100%)에서 QHD·무제한 프레임으로 격리 데스크톱의 카메라를 실제 렌더했다. 월드맵을 닫고 주민 100명과 최대 침공자 200명을 표시했다. 배속마다 5초 준비 뒤 운영이 끝날 때까지 측정했으며, 작업 틱 비교는 양쪽 모두 첫 180게임초·1,800작업 틱이다.

이전 CellTravel Player와 최종 `player-equipped`를 한 번씩 실행했다. 이후 입력은 주민 100명이 실제 속옷·상의 200개를 착용하며, 침공자도 초기 장비 경로를 사용한다. 같은 실물의 무게와 부위·효과·표시가 추가된 **기능 비용의 전후 비교**다. 단일 실행 쌍으로 각 수치 차이의 원인을 하나로 단정하지 않는다.

| 지표 | 3배속 이전 → 이후 | 4배속 이전 → 이후 |
|---|---:|---:|
| 전체 프레임 p99 | 1.1381 → **1.6571ms** | 1.3115 → **1.8671ms** |
| 전체 프레임 p999 | 2.3768 → 3.9313ms | 2.7758 → 4.3627ms |
| 최대 프레임 | 19.9732 → 27.0694ms | 6.4720 → 8.7222ms |
| 6.94ms 초과 / 전체 프레임 | 3/151,424 → 5/151,652 | 0/109,924 → 6/135,493 |
| 180게임초 작업 틱 p99 | 1.3562 → **1.2447ms** | 0.8695 → **0.9138ms** |
| 시설·인물 표시 갱신 CPU p99 | 0.2105 → 0.9232ms | 0.2488 → 1.0180ms |
| 카메라 제출 p99 | 0.3918 → 0.3813ms | 0.4446 → 0.4296ms |
| 실제 운영 완료 시간 | 91.876 → 93.142초 | 74.553 → 96.228초 |

전후 모든 구간이 기능·측정 검사를 통과했다. 각 구간 시공 162개·납품 1,848개를 완료했고, 침공자 최대 200명·실제 표시 최대 200명을 기록했다. 최종 입력의 주민 착용 100명·의복 200개도 결과 파일에서 재검사했다. 운반량 보존과 기존 구조·방어·욕구 검사에 오류가 없었다.

전체 프레임 p99는 144fps 예산 안에 들지만, **모든 프레임 144fps 유지, 전체 p99 1.5ms, 3배속 작업 틱 p99 1ms는 달성하지 못했다.** 인물 표시 갱신 비용이 증가했으며 이번 추가 기능을 무비용 최적화로 보고하지 않는다. 최대 프레임의 원인을 이 실행만으로 외부 환경 탓으로 돌리지 않는다. 4배속 운영 완료 시간도 늘었으므로 평균 FPS만으로 처리량이 같다고 판단하면 안 된다.

원본: [이전](../../Artifacts/QA/Equipment/perf-before/grid-rendered-profile.json) · [최종 의복 부하](../../Artifacts/QA/Equipment/perf-equipped/grid-rendered-profile.json) · [검증된 요약 JSON](../../Artifacts/QA/Equipment/performance-comparison.json). `player-equipped` Strict 빌드와 최종 Player 실행은 통과했다. GPU 실행 시간이나 정상 프레임의 무할당을 이번 수치로 주장하지 않는다.

## 마감 검토

장비 규칙을 Composition이나 UI로 옮기지 않았고, 신체·재고의 역참조와 주민의 장비 구현 직접 참조가 없는지 확인했다. 착용·복원의 점유 판정, 가방의 계획·예약·수거 한도, 역할 전환의 같은 실물 소유권을 대조했다. 수정한 도메인 계약은 공개 검사로, 표시의 인원 감소는 실제 대규모 Player로 확인했다. 코드 존재·공개 계약·실제 UI·성능 결과를 구분해 기록했다.
