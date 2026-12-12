# GC 할당·정리 측정과 최적화 — 2026-11-26

상태: 코드 수정·현재 소스 컴파일·133개 회귀·실제 운영 전후 측정·인덱스 마감 완료. 작업 틱1ms·4배속 전체1.5ms 목표는 남아 있다.

## 측정 범위

- Unity 6000.3.28f1, Windows Mono, 증분 GC 설정 유지.
- QHD, 주민 100명·침입자 200명, 장비 표시·장비 정책·자동 생산 8개가 가동되는 기존 3·4배속 시나리오.
- GC 진단은 동일 Development Player 설정과 Profiler CPU/Memory 활성 상태끼리 비교한다. 일반 Player의 프레임 예산은 별도 일반 빌드로 확인한다.
- 전체 프레임의 `GC Allocated In Frame`과 동기 실행 구간의 `ProfilerRecorder.CurrentValue` 차이를 수집한다. 이 값은 모든 스레드의 할당을 포함한다. 구간 안에서 다른 스레드가 할당하면 함께 잡히므로 정확한 메인 스레드 단독 귀속으로 해석하지 않는다.
- 할당 B/frame, B/게임초, 같은 첫 180게임초의 총할당과 처리량, GC 런타임 수집 카운터, `GC.Collect`와 `GarbageCollector.CollectIncremental` 시간, 관리 힙 사용·예약량을 함께 본다. 중첩 구간과 중첩 GC 마커는 합산하지 않는다.
- 관측용 Update에는 실제 시나리오 명령 발행·진행 확인도 포함된다. 별도 할당 구간으로 표시하지만 게임 외 순수 측정기 비용이라고 단정하지 않는다.
- 시작 때 8,192바이트 배열이 헤더 포함 8,224바이트로 관측되는지 확인한다. GC 시간도 실제 정리 호출을 넣어 확인하며, 지원하지 않거나 양성 대조가 실패한 값은 0으로 통과시키지 않는다.
- 시작 양성 대조와 종료 후 수동 전체 정리는 측정 구간 밖이다. 실행 중 정리를 강제하거나 GC를 비활성화하지 않는다. 종료 후에도 월드와 고정 측정 버퍼를 유지한 채 정리하므로 잔류 힙에는 이들이 포함된다.

## 기준 자료

유효 기준: [3배속](../../Artifacts/QA/GcOptimization/perf-before-validated/gc-profile-3x.json), [4배속](../../Artifacts/QA/GcOptimization/perf-before-validated/gc-profile-4x.json).

처음 시도한 `GC.GetAllocatedBytesForCurrentThread()`는 이 Player에서 양성 대조에도 0을 반환했다. `perf-before`의 할당 구간 결과는 비교 기준에서 제외했다. Unity의 실시간 할당 카운터로 바꾸고 시간 마커가 실제 호출을 기록하는지 확인한 `perf-before-validated`만 사용한다.

## 공식 참고

- [Unity 6.3 GC 개요](https://docs.unity3d.com/6000.3/Documentation/Manual/performance-garbage-collector.html): 관리 힙 정리와 증분 GC의 동작을 구분한다.
- [ProfilerRecorder.CurrentValue](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Unity.Profiling.ProfilerRecorder.CurrentValue.html): 완료 프레임 값과 즉시 조회할 카운터를 구분하는 근거다.

## 원인과 수정

세분화 진단의 외형 조립 할당은 3배속 108,549,636B, 4배속 115,612,040B였다. 부모 FacilityView 구간은 122,563,428B / 128,576,550B였고, 메시 전송 자체의 SymbolUpload 구간은 두 배속 모두 0B였다. 구간 카운터는 모든 스레드 범위라는 한계를 가지며, 이 경우 원본 호출 경로와 반복 생성물을 함께 확인했다.

`CharacterAppearanceComposer.GetPlan`은 신체 기능 revision이나 장비 스냅샷이 바뀌면 조각을 다시 골라 정렬한다. 최종 모양이 같을 때 기존 불변 plan은 유지했지만, 판정 과정의 `List<OrderedPiece>`와 성장 배열·인터페이스 열거자·캐시 엔트리를 매번 새로 만들었다. 특히 부상·회복 중인 침입자 표시에서 이 경로가 반복됐다.

- Presentation 안에서 동기 조립용 private 목록을 재사용한다. 반환한 plan과 그 Pieces에는 이 목록의 참조를 전달하지 않는다.
- 목록을 인덱스로 순회하고 정렬 비교자를 재사용한다. 최종 모양이 바뀌면 기존처럼 새로운 불변 plan과 렌더 기하를 만든다.
- 기존 캐시 엔트리의 판정 메타데이터는 조립 성공 후 갱신한다. 오류가 난 조립으로 이전 plan을 덮어쓰지 않는다. 인물 퇴장·월드 교체 시 기존 캐시 해제 경로를 유지한다.
- Facilities의 `FacilityProduction.NetUnits`와 `QueuedNet`은 같은 불변 레시피·큐를 인덱스로 읽어 열거자 박싱을 제거했다. 수량 계산 순서·작업 진행·예약과 무효화는 바꾸지 않았다.

## 변경 경계 검토와 기능 검증

게임 동작 수정은 Presentation의 표시 조립과 Facilities의 순수 계산 순회에 한정된다. 모듈 참조·저장 형식·공개 게임 명령은 늘리지 않았다. 기존 캐시의 생명주기를 유지했고, SO·신체·욕구·재고의 원본은 변경하지 않았다. QA 전용 조립부 메서드는 실제 외부 측정자가 할당 카운터를 주입하는 용도이며 Player 게임 명령 권한을 넓히지 않는다.

현재 소스 컴파일, 133개 공개 계약·통합 검사와 실제 UI 교전·저장 복원이 통과했다. [검사 원본](../../Artifacts/QA/GcOptimization/play-optimized/architecture-contracts.txt), [Play 로그](../../Artifacts/QA/GcOptimization/play-optimized/unity.log). 실제 QHD 운영의 처리량과 전후 할당 결과는 아래 비교에 기록한다.

## 전후 결과

할당 비교는 동일한 첫 1,800작업 틱, 즉 180게임초다. GC 시간은 동일 시나리오 전체(3배속 약90.17초, 4배속 약80.76초)의 누적 마커 시간이다. MB는 10⁶B, MiB는 2²⁰B다.

| 지표 | 3배속 전 → 후 | 4배속 전 → 후 |
|---|---:|---:|
| 180게임초 총할당 | 129.62 → 52.46 MB | 121.65 → 45.10 MB |
| 할당 감소율 | 59.5% | 62.9% |
| 180게임초 평균 할당/프레임 | 1503 → 653 B | 2080 → 808 B |
| 180게임초 p99 할당/프레임 | 45,208 → 13,678 B | 60,520 → 20,768 B |
| 180게임초 런타임 수집 카운터 증가 | 9 → 4 | 5 → 2 |
| 전체 GC.Collect 누적 | 44.30 → 28.35 ms | 30.71 → 11.44 ms |
| 전체 GC.Collect 최대 단일 프레임 합 | 3.005 → 3.012 ms | 3.002 → 3.011 ms |
| 전체 증분 정리 마커 누적 | 100.23 → 90.32 ms | 95.99 → 78.24 ms |
| 전체 증분 정리 마커 최대 | 4.011 → 3.917 ms | 4.970 → 3.494 ms |
| 종료 후 진단용 전체 정리 벽시계 시간 | 14.07 → 14.60 ms | 21.44 → 21.80 ms |
| 종료 후 전체 정리 뒤 잔류 힙 | 75.20 → 75.88 MiB | 97.55 → 97.95 MiB |
| 진단 프레임 p99 | 1.5598 → 1.7319 ms | 1.8483 → 1.8891 ms |
| 180게임초 진단 작업 틱 p99 | 1.4144 → 1.4243 ms | 1.0144 → 1.0892 ms |

자연 발생한 GC의 누적 처리 비용과 수집 횟수는 줄었다. 최대 GC.Collect 시간은 약3ms로 유지됐고 종료 후 수동 전체 정리는 빨라지지 않았다. 정리 후 잔류 힙도 약75.9/97.9MiB로 비슷하다. 이번 결과는 임시 쓰레기 생성량을 줄인 증거이며, 장기간 메모리 누수가 없다는 증명으로 확대하지 않는다.

전후 모두 주민100명·162현장 완공·자재1848개 납품·수량/자재보존 PASS다. 첫180게임초 경로 탐색은 3배속3524회, 4배속3475회로 같고, 자동 산업8개 라인의 기존12초 산출물도 각35/47개로 유지됐다. 원시 CSV에서 음수 할당·누락 표본은 없으며, CSV 전체 바이트 합과 JSON 합이 일치한다.

처리 시간 개선은 별도로 구분한다. GC 진단 Player의 frame/tick p99는 개선되지 않았다. 기준 측정 이후 외형 내부 구간 카운터를 추가해 관측 비용도 달라졌으므로 이 값만으로 일반 Player의 회귀나 개선을 단정하지 않는다. 일반 빌드의 Profiler/GC 관측을 끈 검증을 별도 기록한다.

[수정 후 GC 3배속](../../Artifacts/QA/GcOptimization/perf-after/gc-profile-3x.json) · [4배속](../../Artifacts/QA/GcOptimization/perf-after/gc-profile-4x.json) · [180초 비교·검사 결과](../../Artifacts/QA/GcOptimization/comparison.json).

## 재실행 설정

`GridRenderedPlayerBuild.RunForBatch`를 기존 격리 런처로 실행할 때 `DUNGEONSTORY_QA_GC_DEVELOPMENT=1`이면 Development 진단 빌드를 만든다. Player 실행 시 `DUNGEONSTORY_QA_GC_PROFILE=1`을 지정하면 양성 대조·구간별 할당·GC 마커·힙·원시 프레임 CSV를 기록한다. 미지정 시 기존 측정 경로를 사용한다. 같은 부하는 `GridRenderedBenchmark.RunResidentDefense`와 `DUNGEONSTORY_QA_EQUIPPED_RESIDENTS=1`, `DUNGEONSTORY_QA_EQUIPMENT_POLICIES=1`, `DUNGEONSTORY_QA_AUTOMATIC_PRODUCTION_LOAD=1`로 재현한다.

GC 관측 버퍼는 시작 전에 확보하고 CSV/요약은 측정 종료 뒤 저장한다. 정리 횟수는 이 Mono 런타임의 수집 카운터 증가량이며 세대별 GC 통계로 부르지 않는다. 마커 invocation 수와 수집 카운터는 서로 다른 값이다. 고정 버퍼와 실행 중인 월드가 살아 있는 상태의 잔류 힙과 OS 가용 RAM도 구분한다.

![GC 비교](../../Artifacts/QA/GcOptimization/gc-comparison.png)

## 일반 Player 프레임 검증

GC 관측을 켜지 않은 일반 빌드를 직전 동일 QHD100/200·장비200·정책100·자동생산8 부하의 일반 빌드와 각1회 비교했다. GC 진단 빌드의 수치와 섞지 않는다.

| 지표 | 3배속 전 → 후 | 4배속 전 → 후 |
|---|---:|---:|
| 프레임 p99 | 1.4384 → 1.3537 ms | 1.7127 → 1.5765 ms |
| 프레임 p99.9 | 3.2642 → 2.7738 ms | 3.7024 → 3.3952 ms |
| 최대 프레임 | 28.0565 → 23.4474 ms | 7.8863 → 6.7484 ms |
| 첫180게임초 작업 틱 p99 | 1.5304 → 1.3294 ms | 1.1737 → 1.0413 ms |
| 6.94ms 초과 프레임 | 6 → 4회 | 1 → 0회 |

두 배속 모두 평균·p99의144fps 기준은 통과했다. 3배속에는6.94ms를 넘는 프레임4개가 남았고, 작업 틱 p99는 두 배속 모두1ms를 넘었다. 전체 프레임1.5ms 기준도4배속1.5765ms로 미달이다. 이번 배치를 이 목표들까지 완료한 것으로 보고하지 않는다.

[직전 일반 빌드 원본](../../Artifacts/QA/ArchitectureReviewFixes/perf-after/grid-rendered-profile.json) · [현재 일반 빌드 원본](../../Artifacts/QA/GcOptimization/perf-release-after/grid-rendered-profile.json).

## 관리 힙 추이

| 측정 지점 | 3배속 전 → 후 | 4배속 전 → 후 |
|---|---:|---:|
| 측정 시작 사용량 | 73.58 → 69.92 MiB | 113.50 → 113.91 MiB |
| 측정 종료 사용량 | 88.36 → 80.71 MiB | 133.45 → 124.00 MiB |
| 종료 후 전체 정리 뒤 사용량 | 75.20 → 75.88 MiB | 97.55 → 97.95 MiB |
| 정리 후 확보된 힙 영역 | 103.97 → 88.14 MiB | 141.55 → 141.72 MiB |

실행 중 힙은 각 초의 원시 `heap` 표본으로 남겼다. 시작 시점의 힙과 확보된 영역이 완전히 같지는 않으므로 수집 횟수만으로 개선율을 계산하지 않는다. 같은180게임초의 실제 할당량과 외형 조립 구간의 반복 생성 감소를 주근거로 삼았다.

## 마감

`AGENTS.md:108`에 처리 시간뿐 아니라 할당 B/frame·게임 시간당·수집 횟수/시간·관리 힙을 함께 확인하는 기준을 추가했다. 최신 실행 빌드는 일반/Development 각1개, 총2개다. 기존 보고·PNG·CSV·필수 입력을 보존했고 소유한 Unity·Player·격리 런처는 모두 종료했다. 콘텐츠 DB와 지식베이스 재생성·검증·현재 소스 freshness 실패는0이다. 기존 콘텐츠의 중복/미해결 관계 목록을 이번 수정에서 해결한 것으로 확대하지 않는다.
