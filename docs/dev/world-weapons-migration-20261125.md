# 기존 무기 이식 — 2026-11-25

## 이식한 범위

원본 `Assets/Resources/SO/Combat/Equipment`의 무기 31종(근접 14·투사체 15·회수 투척 2), 소재 12종, 탄약 프로필 23종을 새 월드 SO로 이식했다. 플레이 중 old 어셈블리를 참조하지 않는다. Editor 가져오기에서 원본을 읽고 관계가 끊어지면 해당 정의와 항목을 알린다.

| 항목 | 새 월드 연결 |
|---|---|
| 공격 종류·피해 종류·기본 피해·관통·간격·추적·발사 속도 | `WeaponAttackSO` → 불변 `WeaponVerb` |
| 거리 구간의 명중·피해 배율·최대 거리 | `WeaponSpecSO` → `WeaponSpec`; 실제 구간이 없는 사거리에서는 공격하지 않음 |
| 탄창·장전 시간·호환 탄약·사격 방식·오발·화약 연기·마나 | 같은 `WeaponArsenal` 실행 절차 |
| 소재의 피해·관통·내구·무게·가치 배율 | typed `WeaponMaterialSO`; 기본 소재 관계와 아이템 무게 연결 |
| 품질 8단계 | 원본 배율 0.8/0.9/1/1.1/1.2/1.32/1.48/1.7 |
| 연사·산탄·동력·갑옷 파괴·끌어당김 | 가져오기에서 공통 기능 flag로 변환; 플레이 중 무기 ID 분기 없음 |
| 탄약의 피해·관통·제압·비살상·진정·마나 봉쇄·화상 | 같은 원시 신체 피해·전투 상태 명령; 가스 노출은 기존 질병 규칙 적용 |

장검은 검증용의 부위 피해 15%·1초·1.5칸·양손을 원본의 **기본 피해 10·관통 7·1.05초·1칸·한 손**으로 바꿨다. 같은 item/gear ID와 에셋 GUID를 유지한다. v71까지의 기존 양손 연결은 한 손 요구로 이식하고, v72의 잘못된 손 점유는 거절한다.

## 소유자와 경계

- **Combat**: Unity 참조 없이 불변 정의와 명중·회피·피해·관통 계산을 소유한다.
- **Equipment**: 장착·신체 부위 점유와 무기별 탄창·장전 예약·사용 간격·사격 방식을 소유한다. UI는 명령/불변 조회만 받고 전투 진행 포트는 조립부가 전장에 주입한다.
- **Inventory**: 실제 탄약 출고 예약/소비/반납과 투척 실물 ID·바닥 위치를 소유한다. 다른 일감이 예약한 탄약은 장전에 쓸 수 없다.
- **Actors**: 같은 신체 부위의 피해·출혈·의식·마나·상태 진행/복원을 소유한다. Equipment 구현을 역참조하지 않는다.
- **Battlefields / Expeditions**: 장소·표적·시야·이동을 판단하고 같은 무기 실행 계약을 호출한다. 경비와 원정대에 별도 탄창/피해 코드를 만들지 않았다.
- **Composition**: 위 소유자들의 명령과 일지만 연결한다. 무기 시계는 월드 작업 틱에서 한 번 진행한다.

SO·정의 배열은 복제한 읽기 전용 값으로 전달한다. 기존 표시용 `CharacterAttack`은 비무장/기존 장비 호환 경로이며, 이식한 무기는 원시 피해와 탄약 절차를 사용한다.

## 저장과 실제 확인

v72는 물품·예약 수량, 탄창·재장전 잔여 시간·선택 탄약, 마나와 전투 상태를 보존한다. 바닥 물품의 장소와 좌표는 실제 저장 맵에 대조한다. 투척 시 고유 ID를 지운 뒤 새 물건을 생성하지 않는다.

최종 `play-atomic`에서 공개 계약 **73개**와 기존 unusable-cargo 이식 검사, 실제 보급 운반 → 원정 도착 → 전투 중 재장전 → 두 번 JSON 복원 경로를 통과했다. 장전 예약/탄창 수량과 고유 ID, 원정 중 장전 완료 일지도 확인했다. 신규 무기 31종/소재 12종/탄약 23종의 공개 컴파일 및 두 rig의 무기 외형 62쌍 참조도 별도 검사했다.

- [최종 공개 계약 결과](../../Artifacts/QA/WeaponMigration/play-atomic/weapon-final-contracts.txt) · [실제 Play 결과](../../Artifacts/QA/WeaponMigration/play-atomic/grid-play.txt) · [장전/복원 원본](../../Artifacts/QA/WeaponMigration/play-atomic/weapon-world.tsv)
- [실행 GIF](../../Artifacts/QA/WeaponMigration/weapons-demo.gif) · [장비창 QHD PNG](../../Artifacts/QA/WeaponMigration/play-atomic/weapon-frames/036-final-save-restored.png) · [전투 QHD PNG](../../Artifacts/QA/WeaponMigration/play-atomic/weapon-frames/035-verified-ranged-body-hits.png)
- [핵심 호출 경계 PNG](../../Artifacts/Design/WeaponMigration/weapon-boundaries.png) · [SVG](../../Artifacts/Design/WeaponMigration/weapon-boundaries.svg) · [해당 경계의 일부 관계 JSON](../../Artifacts/Design/WeaponMigration/relations.json)

원본 무기의 외부 제작·연구·성장 시스템, 방어구 21종·방패 9종의 전체 이식은 이번 작업 범위에 포함하지 않았다. 같은 무기에 다른 소재로 제작하는 가변 제작 정책도 새로 만들지 않았다. 캐릭터의 능력 입력은 현재 월드의 신체·파생 공식 체계를 사용한다. 과거 별도 기본 능력치를 임의의 수치로 채우지 않았으므로 과거 전투 밸런스 전체와 동일하다고 주장하지 않는다. `RuneDamage`는 탄약의 마법 분류이며 별도 보너스 피해를 임의로 추가하지 않았다. 탄약의 지속 turn 값은 현재 실시간 월드에서 게임초로 진행한다.

## 표시 오류 수정

복원 직후 인원과 소재 종류가 바뀔 때 native mesh index buffer가 96개인데 submesh가 240개를 참조하는 실제 실패를 재현했다. material run 변경 뒤 버퍼를 다시 확보하는 순서로 고쳤다. 기하가 같은 일반 프레임의 캐시/Burst 변환과 한 번의 정점 업로드는 유지했다. submesh 수를 줄이면 인덱스 버퍼도 줄어드는 동작은 [Unity 공식 API 설명](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Mesh-subMeshCount.html)에도 명시돼 있다. 검증용 외형은 종류를 구별하는 실루엣이며 최종 무기 아트 31종을 그린 결과로 보고하지 않는다.


## Player 성능과 남은 범위

Unity 6000.3.28f1 Strict Player 빌드와 콘텐츠 검사를 통과했다. 기존 콘텐츠 자산 4,133개의 보호 ID를 유지하고 이번 무기 범위의 SO 252개만 공식 절차로 등록했다. [등록 비교](../../Artifacts/QA/WeaponMigration/identity-publication.json).

같은 PC(i9-14900HX / RTX 4080 Laptop)·QHD·100주민·실제 의복200개·침공자200명·3/4배속에서 이전 Player 재측정과 마지막 신체 수정 후 최종 Player 측정을 대조했다. 각 버전 1회이며 VSync0/무제한, 격리 데스크톱의 실제 카메라 렌더다. 물리 모니터 표시 간격을 측정한 결과는 아니다. 각 실행에서 침공200명 실제 입장/표시, 100명 유지, 완공162개·납품1,848개와 180게임초 작업틱1,800개를 검사했다.

| 지표 | 3배속 이전 → 이후 | 4배속 이전 → 이후 |
|---|---:|---:|
| 전체 프레임 p99 | 1.3067 → 1.2813ms | 1.5499 → 1.5031ms |
| 전체 프레임 p999 | 2.6817 → 2.6566ms | 3.4051 → 3.4422ms |
| 표시 CPU p99 | 0.3579 → 0.3493ms | 0.4340 → 0.4091ms |
| 180게임초 작업틱 p99 | 1.2888 → 1.3428ms | 0.8929 → 0.8948ms |
| 최대 프레임 | 25.1264 → 21.4615ms | 6.9006 → 6.6165ms |
| 6.94ms 초과 / 전체 | 3/157,621 → 2/158,088 | 0/137,462 → 0/140,762 |
| 운영 완료 시간 | 93.1437 → 93.1440초 | 96.2277 → 96.2280초 |

최종 측정의 프레임 p99는 1.2813/1.5031ms다. 3배속 작업틱 p99는 1.2888→1.3428ms로 증가했고, 4배속은 0.8929→0.8948ms다. 중간본 1.4213/1.6933ms도 비교 JSON에 보존했다. 측정 변동이 있어 한 쌍의 실행만으로 성능 개선의 인과관계를 단정하지 않는다. 인원·처리량 감소로 통과시킨 결과는 없으며, 평균/p99의 144fps 예산은 통과했다. **모든 프레임 144fps 보장, 전체 프레임 p99 1.5ms 및 작업틱 p99 1ms 달성은 보고하지 않는다.** 증가 원인을 아직 특정 구간의 코드로 확정하지 않았으므로 외부 부하 탓이나 무기 데이터 단독 비용이라고 단정하지 않는다. 일반 본거지 운반·시공·방어 부하의 회귀 측정이며, 300명이 모두 이식한 원거리 무기를 동시에 쏘는 검사는 아니다.

첫 `perf-after`는 주민 전용 실행으로 침공자가0명이라 비교에서 제외했다. [검사한 비교 JSON](../../Artifacts/QA/WeaponMigration/comparison.json) · [최종 측정 원본](../../Artifacts/QA/WeaponMigration/perf-atomic/grid-rendered-profile.json) · [재실행한 이전 Player 원본](../../Artifacts/QA/WeaponMigration/perf-before-fresh/grid-rendered-profile.json).

Player 종료 시 `ComputeBuffer` 해제 경고는 이전/이후 로그에 모두 있었다. 이번 소스 변경의 새 경고로 세지 않으며, 해당 기존 자원의 별도 수명 점검은 남아 있다.

## 변경 경계 검토와 정리

World asmdef41개 참조에서 순환0, 새 Combat의 Unity/타 모듈 참조0, 스크립트/asmdef의 누락 meta0을 검사했다. 이는 변경 경계와 참조 그래프 점검이며 게임 전체 설계가 완벽하다는 판정은 아니다. 새 공개 표면은 실제 UI 명령·불변 무기 값, 전장 실행 포트, 원래 신체/재고 소유자의 명령과 실제 호출자가 있는 위치 조회다. 외부 상태 setter·friend 테스트 권한은 추가하지 않았다.

[경계 검사](../../Artifacts/QA/WeaponMigration/boundary-review.json). 실행 후 최신 Player2개만 남겼고 이번 작업의 두 정리에서 이전 실행 폴더2개를 제거해 합계 약14.36GiB를 회수했다. [정리 결과](../../Artifacts/QA/WeaponMigration/prune-players-final.txt). 기존 검증 증거와 old 코드는 보존했다. 콘텐츠/지식 인덱스 재생성과 검증도 통과했다.


### 신체 반영 순서 보완

둔기 피해의 출혈량을 사후에 되돌리면 일시적인 쓰러짐 판정과 그 히스테리시스가 남을 수 있었다. 부위 피해에 최종 출혈 배율을 함께 전달하고 체력·출혈·의식은 한 번에 반영하도록 수정했다. 혈액 손실0.54에서 부위10% 둔기 피격 후 실제 손실0.55 미만인 인물이 쓰러지지 않는 공개 회귀를 추가했고, 최종73개와 실제 원정/JSON복원을 다시 통과했다.

최종 Strict Player는 `Artifacts/QA/WeaponMigration/player-atomic/unity-evidence/Player/DungeonStory.exe`다. 마지막 빌드가 임시 PerformanceTest 리소스 메타를 정리한 뒤 인덱스를 다시 생성해 freshness까지 통과했다. [최종 인덱스 검증 로그](../../Artifacts/QA/WeaponMigration/documentation-final.log).
