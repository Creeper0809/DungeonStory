# Unity 실행 안내

이 문서는 Editor 제어·컴파일·Play 작업 때만 읽는다. [루트 지침](../../AGENTS.md)의 배타적 작업 창이 우선하며, 문서만 수정하는 작업에는 Unity를 실행하지 않는다.

## 연결 방식

격리 Windows Player에서 주민 운반·시공을 측정할 때 `GridRenderedBenchmark.RunResidentRoutines`는 배치 모드로 실행하고 D3D11 카메라와 그래픽 작업 스레드를 유지한다. 비대화형 데스크톱에서 창 모드로 입력을 폴링하면 Unity가 매 프레임 커서 오류를 동기로 기록해 프레임 시간이 늘어난다. `unity.log`의 그래픽 모드, 보고서의 카메라 프레임 수와 실제 픽셀 검사를 함께 확인한다. 물리 모니터의 표시 간격은 이 실행에서 측정할 수 없다.

긴 프레임을 분석할 때는 QA Player에 `tools/QA/FrameCause/build_render_probe.ps1`의 `-PlayerDirectory`로 D3D11 계측기를 설치하고 격리 런처의 `GridRenderedBenchmark.RunResidentThreadTrace`를 실행한다. 이어서 `python tools/QA/FrameCause/join_render_spikes.py <실행_폴더> <출력.csv>`를 실행하면 프레임 번호와 QPC로 메인 스레드, 화면 제출 대기, 카메라의 렌더 스레드·GPU 시간 및 GPU 완료 확인 시각을 대조할 수 있다. GPU와 CPU 구간은 겹친다. 완료 확인 시각이 다음 업데이트보다 늦으면 그 값만으로 CPU가 GPU를 기다렸는지 판정할 수 없다.

프로젝트의 현행 제어 경로는 공식 Unity CLI와 `com.unity.pipeline`이다. 구형 Assistant relay `unity-mcp`는 비활성 상태로 보존한다.
이 설명은 연결 허가가 아니다. 현재 사용자가 MCP 사용을 금지한 작업에서는 그 결정을 유지하고 서버를 임의 등록·재활성화하지 않는다.

V27 headless 증거 실행은 `DUNGEONSTORY_V27_HEADLESS_EVIDENCE=1`을 명시한다. 기존 `V27CiEvidenceBatch` 부트스트랩이 고정 Assistant 패키지의 `RelayService.SuppressAutoStart()` 테스트 API를 호출해 사용하지 않는 편집기 relay의 자동 시작만 억제한다. 패키지의 internal 타입 때문에 정확한 public 메서드를 reflection으로 연결하며 API가 없거나 달라지면 실행을 실패시킨다. 실제 Assistant 호출의 lazy initialization과 게임 콘솔 오류 검사는 유지한다. 패키지의 180초 정상 유휴 종료가 오류로 기록되는 서버 실행 문제를 피하기 위한 설정이며 일반 Editor에는 적용하지 않는다.

명령은 실제 주 프로젝트를 지정한다. 별도 임시 Unity 프로젝트로 검증을 대체하지 않는다.

```powershell
unity command editor_status --project-path C:/Users/vulpo/Documents/DungeonStory --format json
unity command console --level warn --project-path C:/Users/vulpo/Documents/DungeonStory --format json
```

위 예시는 기존 프로젝트 지침의 CLI 진입점이다. 실행 환경의 명령·옵션 지원을 확인하고 사용한다.
필요한 한정 C# 검증은 `unity command eval --code ...`에 같은 `--project-path`를 전달한다.
구형 문서의 `Unity_RunCommand`·`Unity_GetConsoleLogs`를 현재 연결이 제공한다고 가정하지 않는다.

## 작업 창 전환

| 단계 | 담당자 행동 |
|---|---|
| 편집 준비 | Play 종료, 실행 중인 명령 없음, 컴파일/import/reload 종료와 미저장 상태를 확인하고 `EDIT_READY`를 전달 |
| `SOURCE_EDIT` | 지정 파일만 편집. Unity 명령·명시적 Refresh·컴파일·Play를 실행하지 않음 |
| 편집 동결 | 모든 작성자의 `READY/FROZEN`을 확인하고 편집 창을 닫음 |
| `UNITY_VERIFY` | 대기 중인 import/컴파일/reload 종료와 현재 소스 반영을 확인한 뒤 필요한 검증을 직렬 실행 |
| 다음 수정 | 검증 종료를 확인하고 새 편집 창을 연 뒤 수정 |

Unity 사전 검사·읽기 전용 Editor 명령도 Unity 실행으로 취급한다.
검증 중 발견한 코드·테스트 수정은 다음 편집 창으로 모은다. 자동 import 설정을 임의 변경하지 않는다.

## 메모리 보호 중단의 판정

2026-11-07 사용자 지시에 따라 추가 커밋 2GiB 자동 중단 조건을 제거했다. 격리 런처는 시작 시 가용 물리 RAM 2GiB를 요구한다. B370부터 실행 중 1GiB 미만이 2초 지속되거나 512MiB 미만이면 소유 job을 중단한다. 250ms 간격의 일시적 저하 한 번으로 종료하던 조건을 바꿨으며, 회복하면 지속 시간을 초기화한다. 커밋 수치는 진단에만 남긴다. `owned-job-memory.txt`에 최저 여유·저여유 표본 수·관측한 최장 지속 시간을 기록한다. `QA_MEMORY_PRESSURE`는 RAM 보호 여유 조건을 위반해 런처가 소유 job을 종료했다는 뜻이다. 실제 OOM/할당 실패는 해당 예외나 OS 오류 등 별도 증거가 있을 때만 기록한다. OS 격리·포커스 비간섭·소유 job 종료와 timeout은 유지한다.

결과에는 당시 물리 여유·추가 커밋 여유·소유 job의 사용량·중단 단계를 함께 남긴다. RAM이 남은 상태의 정책 중단과 실제 자원 할당 실패를 구분하며, 다른 시점의 시스템 수치나 미완료 job의 peak로 Unity의 고정 최소 메모리를 정하지 않는다. 과거 실행량으로 추정한 8GiB 등을 필수 요건처럼 안내하지 않는다. [Windows MEMORYSTATUSEX 정의](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/ns-sysinfoapi-memorystatusex)는 물리 여유와 커밋 여유를 별도로 설명한다.

보호 한도 보존이 승인된 작업 범위이면 수치와 종료 동작을 임의로 완화하지 않는다. 정책 중단만으로 현재 프로그램의 메모리 결함이나 OOM을 확정하지 않으며, 실행하지 못한 검증은 미완료로 남긴다.

## 표시 모니터

2026-12-03 사용자 승인으로 실제 화면 검증의 사용자 데스크톱 실행 금지를 해제했다. 2번 모니터에서 실행하고 시작 시 일시적인 포커스 획득은 허용한다. 이 범위에서는 매 실행마다 승인을 다시 묻지 않는다. 측정 중 마우스·키보드 조작과 반복 창 활성화는 하지 않는다. 화면 없는 컴파일·빌드의 기존 격리 런처와 보호 장치는 유지한다. 일반 Player는 현재 사용자 권한으로 시작하며 관리자 권한을 요청하는 실행 옵션을 추가하지 않는다.

2026-11-16 사용자 요청에 따라 이후 실제 게임 Player는 2번 모니터를 사용한다. 승인된 desktop Player helper의 실행 인수에 `-monitor 2`를 지정하고 QHD `-screen-width 2560 -screen-height 1440`은 유지한다. Unity의 모니터 번호는1부터 시작한다([공식 Player 인수](https://docs.unity.com/en-us/engine/6000.3/manual/unity-editor/command-line-arguments/player)). 최초 실제 실행에서 대상 화면과 실제 렌더 크기를 확인하며, 연결된 화면이 부족하면1번으로 임의 대체하지 않는다. 격리 Editor 검증은 기존 비대화형 station/desktop에서 실행한다.

## 실행과 복구

선택적 `NATIVE_PROFILE_RESTORE_SLOT=<격리 slot ID>`는 실제 저장 파일을 새 QA persistence/Saves에 복사한 뒤 정상 `LoadGame`으로 복원하는 CPU 진단 전용 경로다. 고정60게임초 준비 후4배속60실초를 기록한다. 일반 비개발 Player도 사용할 수 있고, `OPERATIONAL_AI_PROFILE=1`일 때만 AI 상세 계측을 켠다. `NATIVE_CPU_TRACE=1`을 별도로 켜면 기존 Development 요구와 끝5초 binary 제한을 따른다. 인구·시설·욕구·공급·우선순위를 새로 구성하지 않는다. `native-restored-cpu-result.json`은 진단 완료/생존/이동을 기록하며 정상 신규 파티 준비와 전체 운영 합격을 포함하지 않는다. 기본 신규 파티 경로와90초 제한은 유지한다.

Native CPU 원인 기록은 `BUILD_PROFILING_PLAYER=1`의 full Development/Mono 빌드로만 수행한다. release seed의 scripts-only 조합은 거절한다. `NATIVE_CPU_TRACE=1`은 실제4배속 측정의 끝5실초에만64MiB 버퍼·allocation callstack off로 binary raw를 기록하고 종료/예외 때 recording/logFile을 닫는다. 일반/release는 기본off다. [공식 Profiler 파일 기록](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/profiling/profiler/enablebinarylog)을 사용하며 Development/계측 FPS는 최종 성능 수용에 쓰지 않는다.

기존 `PerformanceAuditBatch.RequestAttributionForBatch`에 `NATIVE_PROFILE_INPUT=<QA의 .raw 절대 경로>`를 주면 Play를 시작하지 않고 격리 Editor에서 파일을 분석해 `native-cpu-profile.json`을 쓴 뒤 종료한다. 입력은 Artifacts/QA 안의512MiB 이하 파일로 제한한다. thread0의 inclusive 시간은 서로 포함될 수 있으므로 합산하지 않는다. 기본 런처 모드/SerializedStartup/비대화형 probe는 유지한다.



`WORLD_QUERY_BATCH_CHECK=1`은 같은 주민 운영 setup 뒤 경로/문 권한, 실제 bulk membership과 복원 후보 교체·배송 정리, 수동 급수 소유권/위치/용량을 묶어 검사한다. `BuildScriptsOnly`가 Input System 등 데이터 레이아웃 변경으로 거부되면 실패를 보존하고 seed 없는 full build를 명시적으로 실행한다. 자동 성공 폴백을 추가하지 않는다.

`PROJECTION_BATCH_CHECK=1`은 기존 주민 운영 setup 뒤 incremental 효과의 실제 숫자/공급자 실패·재시도/후속 입력, 해부 정규화/능력치와 의복 선택을 한 번 확인한다. 기존 getter 호출 순서/횟수의 fulllegacy fixture를 기본 게이트로 확대하지 않는다. raw 분석의 `native-cpu-profile.json`은 inclusive와 직접 자식을 뺀 self 시간, GC.Alloc의 가까운 부모6개 경로를 함께 기록한다. 같은 binary raw를 재사용하는 분석이며 Player를 다시 실행하지 않는다.

성능 진단의 `PROFILE_ONLY=1`은 시작/종료의 전체 C# 소스 SHA256 계산을 생략하고 `audit-result.txt`에 `sourceCheck=not-requested-performance-diagnostic`를 명시한다. 소스 동결·현재 import/컴파일·표적 회귀 확인을 따른다. 비성능 경로의 기존 source 비교와 CI/committed artifact/필수 fixture 지문 검사는 유지한다.

`CPU_BATCH_CHECK=1`은 작업 우선순위/scan·운반 회귀와 불변 작업유형 매핑을 함께 확인한다. `CONSUMABLE_READ_REGRESSION=1`을 실제 주민 운영과 함께 지정하면 준비 완료 후 식품/물/폐기물 조회·물리 신선도 입력·경고 수와 기록 실패/재시도·쓰기 후 권위 재조회를 확인한다. 첫 배속만 필요한 경우 기존 `OPERATIONAL_FIRST_PHASE_ONLY=1`로 마감하며 전체운영 PASS로 확대하지 않는다.



`OPERATIONAL_AI_PROFILE=1`은 실제 Player에서도 기존 `ICharacterAiPerformanceRecorder`의 고정 ring을 배속별 `*-ai-profile.json`으로 기록한다. 측정 직전 Reset, 측정 후 CaptureReport, 종료 시 capture scope 해제이며 별도 slow trace와 raw를 켜지 않는다. 기존 Editor FuelTrace와 같은 평균/p95/최대·표본 수 의미를 유지한다. 진단 계측 오버헤드가 있으므로 최종 순수FPS 수용 실행과 구분한다.



주민 운영의 배속별 준비는 고정60게임초를 사용한다. FPS에 따라 시뮬레이션 나이가 달라지는180프레임 방식은 과거 진단으로 보존한다. `*-phase-settings.json`에 실제 준비 프레임/게임시간/실시간과 준비 전후 활동을 기록하며, 측정60실초의 생산 진척·작업자/생존·조명 판정은 유지한다. `DUNGEONSTORY_AUDIT_OPERATIONAL_FIRST_PHASE_ONLY=1`은 첫1배속만 표적으로 실행하고 `operational-first-phase-result.json`을 남긴다. 이 결과는 나머지 배속과 전체 서비스·장기 검증을 포함하지 않는다. 준비 중 동작도 실행 증거에 남기고, 최종 전체 성능 수용과 구분한다.



생산 소비자 링크 조회 회귀는 `DUNGEONSTORY_AUDIT_PRODUCTION_ROUTE_LOOKUP_CHECK=1`과 기존 Attribution/Play/SerializedStartup 진입점을 사용한다. 정책 순서/수요·미등록 저장 정책·새 의존성/제공자 거절·단일/빈 정책5항목을 검사하고 `production-route-lookup.txt`를 쓴다. `OPERATIONAL_WORLD=1`을 함께 주면 같은 실행에서 실제 주민 운영을 이어간다. 엔진/서비스 원인 분리는 기존 `ENGINE_PROFILE=1`, `ENGINE_DETAIL_PROFILE=1`, `ENGINE_TICK_PROFILE=1`, `OPERATIONAL_RECORDERS_ONLY=1`로 수행하며 raw를 추가하지 않는다. AI 하위는 기존 `OPERATIONAL_FUEL_TRACE=1`/`OPERATIONAL_AI_PROFILE=1`로 별도 측정한다.

주민 운영 검증의 기본값은100명이다(2026-11-16 사용자 확정). `DUNGEONSTORY_AUDIT_OPERATIONAL_RESIDENTS`로 명시한 주민 수를 생성·복원·결과 이름과 실제 인원 검사에 함께 사용한다. 기존300명 저장의 표적 회귀/선택적 스트레스 실행에는 이 값을300으로 지정한다. 이 설정은 QA 부하이며 게임 인구 제한이 아니다. 기존 도시/12 Craft·2 DrawWater·8 Refuel·38 general/haul 배정은 유지하므로100명에서는 나머지40명이 비근무 소비자다. 침공200명은 주민 운영 검사와 별도로 실제 전투 경로를 통해 구성해야 하며 이 설정만으로 생성되거나 검증되지 않는다.

`DUNGEONSTORY_AUDIT_WORK_ROUTINE_ADMISSION_CHECK=1`은 기존 `PerformanceAuditBatch.RequestAttributionForBatch`/`-Mode play -SerializedStartup`에서 배설·위생 회복 차단/회복 후 긴급 작업 및 최소 휴식 보호의7개 경계를 확인한다. 복원 경로를 지정하지 않으면 이 작은 검사만 실행한다.

저메모리 AI 하위 계측은 기존 운영 entry에서 `DUNGEONSTORY_AUDIT_OPERATIONAL_FUEL_TRACE`, `DUNGEONSTORY_AUDIT_OPERATIONAL_AI_PROFILE`, `DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY`를1로 설정한다. 기존 profile/canonical/natural-need 설정을 유지하며 raw ProfilerDriver를 켜지 않는다. 각 `*-ai-profile.json`은 고정512개 ring의 평균/p95/최대와 표본 수를 기록한다. 범주별 호출 수가 달라 포화된 ring의 평균×512를 전체 실행 비용으로 합산하지 않는다. 기존 `DUNGEONSTORY_AUDIT_HAUL_ROUTE_LOOKUP_CHECK=1`을 함께 쓰면 같은 Play 배치 앞에서 route/pickup/선택·순환/취소·재시도/부분 물량/창고 도달 회귀를 수행한다.

일반 desktop Player에서 보고서/PNG 기록과 Input System Shutdown 이후 프로세스가 남아 있으면 종료 성공으로 처리하지 않는다. 자신이 시작한 PID·실행 경로·고유 출력 경로가 든 명령줄을 확인하고 정리한 경우 별도 근거를 보존한다. helper의 정책 중단none과 직접 종료를 구분한다. B495 r1168은 이 경계에서 QA Player만 정리했고 원시 결과와 `owned-shutdown-stop.txt`를 보존했다.

전체 물품 Capture의 비용은 기존 운영 수집기의 `WorldItems.PhysicalCapture`/`WorldItems.PhysicalCapture.Validate`와 각 `.calls` CSV 열로 읽는다. 내부 검사는 전체 Capture에 포함된다.1/3/4배속의 Recorder 창이 완료돼도 이후 raw 수집이 중단되면 전체 검증 PASS로 취급하지 않는다. B494 r1164은 CSV 뒤 raw 수집 중 RAM 보호로 종료돼 JSON/전체 운영 판정이 없었다. 다음 조사는 확보된 Recorder 자료부터 사용하며 같은 raw 실행을 즉시 반복하지 않는다. 표적 계측만 추가했으며 Capture와 기존 저장 검사·게임 규칙은 그대로다.

초기 생산 관측의 같은 저장 비교는 기존 `PerformanceAuditBatch.RequestAttributionForBatch`의 `-Mode play -SerializedStartup`에서 수행한다. 자식 환경변수 `DUNGEONSTORY_AUDIT_PROFILE_ONLY`, `DUNGEONSTORY_AUDIT_CANONICAL_CITY`, `DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_FUEL_TRACE`, `DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY`를1로, `DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_WORLD`를 동일한 QA 초기 저장의 절대 경로로 설정한다. `OPERATIONAL_WORLD`는 이 복원 분기보다 앞서므로 함께 켜지 않는다. 선택적 `DUNGEONSTORY_AUDIT_OPERATIONAL_PRODUCTION_TRACE=1`만 바꿔 비교하며 기존180프레임/60실초·1배속·연료/생존 기준을 유지한다. `restored-production-window.json`은 두 모드의 전후 생산 상태를 기록하고, 추적을 켜면 기존 `restored-300-1x-production-flow.json`도 기록한다. 생산은 관측 항목이며 새 합격 조건이 아니다. 한 쌍의 결과 차이로 관측 무영향·전체 운영·FPS를 증명하지 않는다.

일상 회복의 기존 `OPERATIONAL_SERVICE_FLOW_PRIMITIVE_WORK_RECOVERY_CHECK`는 B493부터 대기의6종 욕구 양보와 실제 AI 대기→음수를 포함한11항목을 검사한다. 실제 authored wait를 선택한 뒤30초 이동 대기를 통제해 새 일반 갈증의 자율 중단/물1개 소비·회복을 확인한다. 해당 통제 입력과12초 한계는 실제300명/FPS 합격 기준으로 사용하지 않는다.

급유의 원격 공급/현장 준비 검사는 기존 격리 Play entry `PerformanceAuditBatch.RequestAttributionForBatch`에 자식 환경변수 `DUNGEONSTORY_AUDIT_PROFILE_ONLY`, `DUNGEONSTORY_AUDIT_CANONICAL_CITY`, `DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW`, `DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_REFUEL_READINESS_CHECK`를 각각 `1`로 설정해 실행한다. 기존 `-Mode play -SerializedStartup`과 OS 격리를 유지한다. 금지 재고 거절, 원격 배송 요청/중복 방지·공급 전 점등 없음, 실제 AI 운반/일반 Refuel1회와 물량 보존을 검사한다. 욕구·유한 물자와 시작 위치를 통제한 표적 검사이며 실제300/전체저장/FPS 검증은 별도다. B482의 r1111은 같은 검사에 자율 운반Off+준비휴식·On+준비휴식·Off+건강3개의 공개 CanStart/점수 경계를 추가해 통과했다. 작은 입력은 실제 준비된 휴식과 기존 개인 역치를 사용하고, 임시 변경한 수면·운반 우선순위를 복원한 뒤 원래 실제 연료 배송/급유를 이어간다.

생존 재고의 좁은 창고 운반 검사는 `-Mode edit -SerializedStartup -ExecuteMethod HaulPlanConstructionSafetyDebugScenarios.RunSurvivalTransitReserveForBatch`를 사용한다. 단일/분할 식량·물과 raw 수확의 5개 경계, 금지 재고 제외·운반 중 예비분·취소/재시도·실제 창고 입고와 수량 보존을 검사한다. 이 exact entry만 허용하며 Play mode·접미 entry는 거절한다. 매 실행의 순수 런처 검사와 OS 격리 창 probe를 유지한다. 실제 주민 AI 배송과 300명 운영 검증은 별도다.

첫 진행의 좁은 서버 검증은 기존 `FirstRunObjectivePlayModeVerifier.RequestGameplayProgressionForBatch`를 격리된 Linux headless batch의 `-executeMethod`로 실행한다(`-quit` 없이 runner가 Play 종료 후 자체 종료). `DungeonPersistencePaths.IsIsolatedVerification`을 요구하며 사용자 persistence snapshot을 읽지 않는다. 기존 통제 파티 기술로 GameplayScene에 직접 진입하고, 실제 raycast를 통과한 UI pointer callback→상점 결제/물리 배송→설계도 AI 운반→연구 작업·완료와 기본 시설 재구매를 검사한다. 최초 Loose 물품 발행 관측까지만 직원 AI를 멈췄다가 원상복구하며 초기 설계도 운반은 실제 AI로 실행한다. 연구 계측은 다른 직원·생존 결핍·도구 공급·운반 action을 통제하고, committed 작업 주기마다 한 번의 실제 명령으로 같은 연구대를 유지한다. 대기 중 반복 replan으로 후보 계산을 초기화하지 않는다. 총45초 연구 budget과 실제 승인 작업/마모·도구 회수/교체·104-section aggregate capture/preflight/sealed JSON·첫 프로젝트 완료를 요구한다. 잘못된 기본 구매의 무변경·동일 키 재시도, 일일 상품 중복 거절도 확인한다. 로그 폴더에 create-only `first-run-progression.txt`를 남긴다. Title/준비 화면의 모델 추론·장치 입력 polling·픽셀 렌더링은 이 실행 범위가 아니고 screenshot은 `NOT_RUN`으로 기록한다. Windows 격리 런처의 allowlist를 확장한 entry는 아니다.

### 학습 V10 로컬 4비트 시험 준비 (2026-10-18)

`TrainedNarrativeModelPlayModeVerifier.RequestForBatch`는 추가 selector/resume 없는 전용 `play` entry다. `-SerializedStartup`을 허용하며 기존 비대화형 station/desktop·창 프로브·UI 제한 job·메모리 보호를 그대로 사용한다. 실행 자체는 사용자 요청으로 보류되어 현재 이 entry의 Unity 컴파일/Play PASS는 없다.

`Tools/QA/run_trained_model_integration.ps1 -BundleRoot <절대 runtime 폴더> -OutputDirectory <새 Artifacts/QA 절대경로>`는 이 설정의 안전 예산으로 RAM8GiB/VRAM7GiB를 먼저 확인한다. 앱을 종료하거나 보호 기준을 낮추지 않는다. 지정 모델 root는 해당 자식 실행에만 전달되고 원래 환경변수는 복원한다. 기본 StreamingAssets의 1.7B 모델과 씬/프리팹은 변경하지 않는다. 검증기는 정상 파티 준비→실제 기술 생성→선택/커밋→공식 저장 복원에 한정하며 네 가지 학습 profile 전체·자연 사건·장기 게임 플레이 증거가 아니다. 실제 요청의 원문/응답은 create-only QA 기록에만 남기며 학습·사람 승인으로 사용하지 않는다.

C1 입력/targeting 경계는 `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestSkillTargetingForBatch`로 검증한다. selector/resume 없는 정확한 entry만 허용한다. 실제 GameplayScene 준비 직원과 기존 직원 관리 UI의 Button pointer event, 자동 Play Update/OnDisable, production GraphicRaycaster/UI 차단 및 camera/collider/PhysicsWorldPointerRaycaster를 연결한다. 입력은 검사용 IPlayerInputReader이며 사용자 장치·포커스를 조작하지 않는다. 로컬 실제 skill transaction/observer로 무효 대상 재시도·하나의 cooldown/buff/outcome·중복/취소 무효과를 확인하고 공식 baseline world를 복원한다. pending skill 영수증의 공식 전체 월드 복원을 뜻하지 않는다. 실행별 create-only `skill-targeting-actual.txt`와 baseline JSON을 남긴다.

C5 노동/도구 경계는 `-Mode edit -ExecuteMethod ArchitectureRefactorVerificationBatch.RunCaptivityLabor`로 검증한다. 기존 내부 배치의 검증용 저장 루트와 create-only `captivity-labor-boundary.txt`를 사용한다. 실제 native actor/work·물리 repository/spawner·batch disposition에 통제 배송 요청을 연결해 허용 임계값/실패 원복, 도구 할당 ACK 후 종결 실패의 JSON 재시도, 노동 권한/타입/수명, 근무 시 마모와 파손 도구 반납 실패/무중복 재시도를 확인한다. 원 D09 전환6·shared care owner5·노역 outbox/도구 정의 검사도 유지하며 과거 고정 보고서를 덮어쓰지 않는다. 자연 운반/직원 AI나 pending labor의 공식 전체 월드 복원을 주장하지 않는다.

C9 특수 능력 경계는 `-Mode edit -ExecuteMethod ArchitectureRefactorVerificationBatch.RunExtremeTraits`로 기존 여섯 capability 계약과 Golden Harvest jackpot/loss 실제 crop/물리/JSON 재시도 본문을 실행하며 create-only `extreme-trait-boundary.txt`를 남긴다. 과거 V26 고정 보고서나 AssetDatabase.Refresh를 호출하지 않는다. 이어 별도 새 디렉토리에서 `-Mode edit -ExecuteMethod ArcaneOverchargeA07DebugScenarios.RunBatch`를 실행해 실제 body health/equipment/identity의 부분 실패·fresh JSON 복원·누락 효과만 재시도와 terminal 무중복을 검사한다. 두 entry는 SerializedStartup selector를 사용하지 않으며 자연 UI/AI나 capability 전체 월드 복원을 주장하지 않는다.

### 포커스를 빼앗지 않는 실행

- 사건 효과 표적 회귀와 변경 영향 CI도 같은 격리 런처에서 실행한다. `-SerializedStartup`과 함께 `V20ContentResolutionRecoveryDebugScenarios.RunPrioritizedEffectBoundaries`, `V27CiEvidenceBatch.RunImpactEffectContracts`·`RunImpactCoreContracts`·`RunImpactCharacterContracts`는 `-Mode edit`, `RunImpactWorldRestore`·`RunImpactCrops`는 `-Mode play`를 사용한다. 여섯 정확한 진입점은 추가 selector/resume을 받지 않으며 edit 실행도 전용 persistence 경로를 사용한다. 해당 자식 프로세스에만 headless relay 억제 환경을 설정하고 기존 OS 격리 probe·메모리·시간 제한을 유지한다. `RunImpactCrops`는 기존 고정 crop 보고서를 재작성하므로 실행 전 보존하고 실제 결과를 별도 증거로 회수한 후 역사적 보고서 원본을 복구한다.

- 필수 경계는 **사용자 입력 데스크톱과 Unity 실행 데스크톱의 분리**다. 숨김 창 옵션은 보조 수단이며 그 자체를 안전 증거로 삼지 않는다.
- 직렬 시작은 job thread와 import process를 별도로 제한한다. `-job-worker-count 1`과 함께 `-desiredWorkerCount 1 -standbyWorkerCount 0`을 사용한다. in-process 초기 refresh 이후 Play 진입에서 import worker가 생성될 수 있으므로 초기 refresh 옵션만으로 프로세스 수 제한을 주장하지 않는다. 이 옵션은 해당 세션에만 적용된다([Unity 6000.3 CLI](https://docs.unity3d.com/6000.3/Documentation/Manual/EditorCommandLineArguments.html#asset-import-arguments)).
- 제공 런처 `Tools/QA/IsolatedUnityLauncher.cs`는 별도 비대화형 window station과 desktop을 만들고 `CreateProcessW`의 `STARTUPINFO.lpDesktop`에 그 대상을 명시한다. Unity를 정지 상태로 생성해 UI 제한·kill-on-close job에 넣은 뒤 실행하며, 자식 프로세스까지 함께 관리한다. `SwitchDesktop`이나 사용자 창 활성화 API를 호출하지 않는다. Windows 작업 보기의 가상 데스크톱 전환으로 대체하지 않는다.
- 별도 데스크톱을 쓸 수 없으면 이미 허용·구성된 비대화형 세션 또는 VM을 사용한다. 계정·서비스·원격 환경을 임의로 새로 만들거나 현재 사용자 데스크톱 실행으로 폴백하지 않는다.
- 격리 환경에서도 `-batchmode -nographics`, 명시적 프로젝트/로그 경로, 단일 실행, 격리 저장 경로를 유지한다. 창 숨김 설정은 계속 사용하되 포커스 안전성의 근거로 내세우지 않는다.
- 실제 UI 스크린샷을 요청받은 감사에 한해 `UiUxAuditCapture.RequestForBatch`와 `UiUxAuditCapture.RequestRemainingForBatch`는 `-Mode play -SerializedStartup`으로 같은 OS 격리 안에서 D3D11 그래픽 렌더링을 허용한다. 이 두 exact entry만 `-nographics`를 제외하고 나머지 entry는 기존 규칙을 유지한다. 순수 guard·native 자체 검사·비대화형 station/desktop 창 프로브·메모리 보호·격리 저장을 그대로 통과해야 한다. Game View는 포커스를 요청하지 않고 고정 해상도와 실제 Screen 크기 일치를 검사한다. PNG는 D3D 좌표 방향만 정규화하며 UI를 재구성하지 않는다. `RequestRemainingForBatch`는 초기 타이틀/관리 탭의 반복을 줄이고 추가 상세/통제 fixture를 촬영한다. 두 entry의 이미지와 console error를 별도로 판정하고 촬영 완료를 게임 기능 전체 PASS로 보고하지 않는다.
- 실행 전 런처가 대상 데스크톱을 명시하고 현재 입력 데스크톱을 사용하지 않는지 확인한다. 순수 검사 후 OS가 비대화형 station임을 확인한 프로브에서만 창 생성·종료를 시험하고, 통과한 동일 격리 경로에서 Unity를 검증한다. 일반 시작뿐 아니라 PlayMode 전환·도메인 리로드·오류 창·종료 경계도 검증 대상이다. 현재 사용자 데스크톱에 미검증 프로세스를 띄우는 시험은 금지한다.
- **2026-09-26 검증:** 비대화형 station/desktop 자식의 실제 창 생성·종료, Unity 컴파일·원장 core 회귀, 공식 전체 월드 81-section 저장 왕복·실제 자동저장이 통과했다. 최신 `u3-isolated-campaign-r7`은 실제 GameplayScene 훈련 4회·레벨 1→5→공식 world 복원→fresh owner/pending→동일 요청 wire 재생까지 PASS했다. 통합 `u3-exact-json-integration-r1`은 142/142 PASS다. 첫 통제 production interaction의 요청 증거이며 전체 장기 학습 파이프라인이나 오류 창 등 모든 UI 경계까지 전수 검증했다는 뜻은 아니다. 실행별 소스 해시·증거와 실패 이력은 `progress.md`를 따른다.
- 진입점은 아래 `run_isolated_unity_batch.ps1`이다. 호출마다 현재 런처를 새 `.launcher` 폴더에 컴파일하고 순수 검사·소스/바이너리 해시를 남긴다. 숨김 실행만 하던 `run_hidden_unity_batch.ps1`은 명시 오류로 차단되어 있다. 격리 생성/프로브 실패 시 Unity는 시작하지 않으며 대화형 실행으로 돌아가지 않는다.
- `-SerializedStartup`은 추가 selector/resume 입력 없는 `ArchitectureRefactorVerificationBatch.RunCore`·`ArchitectureRefactorVerificationBatch.RunCampaign`·`ArchitectureRefactorVerificationBatch.RunProductionBills`·`ArchitectureRefactorVerificationBatch.RunBuildings`·`ArchitectureRefactorVerificationBatch.RunDefense`·`ArchitectureRefactorVerificationBatch.RunBuildingVisual` edit, 전용 T01/T02 edit, 추가 selector 없는 crop/research/B129/B130/B131/B132 edit 검사, 명시 `-U0E09EnvironmentExposure` play 또는 추가 selector 없는 `ObserverCompositionClosureDebugScenarios.RequestActualContainerForBatch`·`GameWorldLineageDebugScenarios.RequestActualContainerForBatch`·`NarrativeContextLifetimeDebugScenarios.RequestActualContainerForBatch` play에서만 사용할 수 있다. 정확한 edit entry는 crop 두 observer entry, ResearchWorkObserverDebugScenarios.RunFromBatch, RemainingPresentationObserverDebugScenarios.RunForBatch, MigratedProducerRunOffenseEntryE2EDebugScenarios.RunRelationshipObservationBatch, ObserverCompositionClosureDebugScenarios.RunForBatch, PilotInputExperienceProfileExporter.RunForBatch이다. B132 edit는 기존100개의 source-bound 입력을 현행 경험 policy로 읽기 전용 재평가하며 Play/게임 저장/응답 생성을 수행하지 않는다. B131 전용 play는 실제 컨테이너의149 module/현재 fact binding exact-set만 짧게 읽고 create-only report 후 종료한다. B140 전용 play는 실제 GameplayScene 컨테이너의 저장 계보를 검사하며 별도 selector 없이 정확한 entry만 허용한다. narrative context lifetime 전용 play는 실제 GameplayScene의 request context resolution과 통제한 복수 컨테이너의 Dispose/recreate 수명, 이미 만든 public context의 고정 상태를 검사한다. 이어 실제 StartPreparationScene UI에서 후보 생성·문맥 JSON 왕복·후보 교체의 기존 요청 취소·전체 취소 후 재시작·Title 이동 후 context 폐기를 검사해 create-only report를 남긴다. 준비 후보의 실제 프로필/원장을 사용하며 모델 응답이나 스킬 선택 완료를 주입하지 않는다. 모델 추론이나 준비 파티의 Gameplay 게시 완료 증거는 아니며 B131 observer entry에는 포함하지 않는다. 해당 자식 실행에만 import를 in-process, Unity worker와 BEE 빌드를1작업으로 제한하며 다른 앱·OS설정·기본 실행은 바꾸지 않는다. 메모리 보호 기준을 유지하며 launcher-context.txt로 적용 설정을 확인한다. entry 허용·잘못된 mode/접두 entry/추가 selector 거절을 순수 검사에서 확인한다. 설정·순수 검사 PASS는 현재 소스 컴파일/실제 실행 PASS를 대신하지 않는다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/QA/run_isolated_unity_batch.ps1 `
  -ExecuteMethod GameplayLedgerAuditRemediationDebugScenarios.RunLedgerTemporalBatch `
  -OutputDirectory C:\Users\vulpo\Documents\DungeonStory\Artifacts\QA\<새-실행-폴더> `
  -Mode edit
```

`ExecutionPolicy Bypass`는 해당 자식 PowerShell에만 적용하며 시스템 정책을 바꾸지 않는다. `play`와 `campaign`은 `DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch`만 허용한다. `campaign`은 응답 없이 실제 요청을 관측하는 U3 통제 시험이다. 프로젝트 버전의 Unity 경로를 기본 선택하고 설치가 다르면 명시적 `-UnityExecutable`을 준다. 기존 증거 경로와 실행 중인 Unity가 있으면 거절한다. 테스트 산출물은 `<실행-폴더>/unity-evidence`, OS 격리 증거와 Unity 로그는 `<실행-폴더>`, 빌드/런처 로그는 `<실행-폴더>.launcher`에 남는다. 프로세스 exit0만으로 테스트 PASS를 선언하지 않는다.

- 시설 campaign의 실제 미완료 저장 또는 `-MealContinuation`의 현재 스키마와 호환되는 식사 중 QA checkpoint를 새 프로세스에서 이어 실행할 때만 `-CampaignResumeWorld <이전 QA JSON 절대경로> -CampaignResumeSha256 <파일 SHA-256>`를 함께 지정한다. 같은 프로젝트 `Artifacts/QA` 아래 원본 파일만 읽으며 재분석 지점·해시 불일치·부분 옵션은 Unity 시작 전에 거절한다. 기본 실행은 상속된 resume 환경변수를 제거하고 자동으로 최신 파일을 고르지 않는다.
- 재개 시험은 공식 전체 월드 복원과 fresh owner/session/faction/원장 보존을 먼저 확인한다. 이미 결제된 route를 재사용하며 이전 skill/trait PASS를 이번 실행의 PASS로 복사하지 않는다. 240실시간 초의 한정 실행마다 진행 시각을 기록하고 미완료 상태를 별도 checkpoint로 보존한다. 게임 시간 부족을 교역 실패/완료로 위장하지 않는다.

- `-Mode campaign -MedicalContinuation`은 실제 의료 owner의 공식 전체 월드 복원 시험이다. fixture 질병/물자와 통제 배송/치료 명령을 사용하며 자연 AI·질병 발생 시험이 아니다. FacilityContinuation 및 CampaignResumeWorld와 함께 쓸 수 없다. 같은 격리 런처/프로브와 create-only 출력 정책을 사용하고, 상속된 의료 시험 환경변수는 제거한 뒤 명시 옵션일 때만 주입한다.

- `-Mode campaign -ShopContinuation`은 실제 상점 사용 owner의 공식 전체 월드 복원 시험이다. 일반 campaign과 달리 손님의 기술 준비에는 실제 합법 요청을 읽은 명시적 시험 응답을 사용하며 모델 추론·학습 데이터가 아니다. 응답은 생산 품질 검사와 기술 parser를 그대로 거친다. FacilityContinuation, MedicalContinuation 및 CampaignResumeWorld와 함께 쓸 수 없으며, 상속된 상점 continuation 환경변수는 제거한 뒤 이 명시 옵션일 때만 주입한다.

- `-Mode campaign -MealContinuation`은 실제 authored D04와 owner `AIEat`의 공식 전체 월드 복원 시험이다. 통제된 허기와 배송 완료 음식으로 whole-world `eating`, `effects-published`, `completed` 각 상태의 저장·복원을 확인한다. FacilityContinuation, MedicalContinuation 및 ShopContinuation과 함께 쓸 수 없으며, 상속된 식사 continuation 환경변수는 제거한 뒤 이 명시 옵션일 때만 주입한다. resume 옵션이 없는 기존 r5는 같은 프로세스 안에서 이 세 상태를 복원하는 범위를 그대로 유지한다. 손님 결제, 자연 음식 생산 및 훈련은 이 시험 범위가 아니다.
- Meal cold-resume는 `-MealContinuation`에 현재 스키마(v15, CON03 물리 context/효과 미적용 사유와 A08 단식 후속 전달 표식 포함) 식사 중 QA checkpoint의 명시적 `-CampaignResumeWorld` 경로와 `-CampaignResumeSha256` 해시를 함께 지정한다. 구형 v12/v13/v14 QA를 수정하거나 현재 계약으로 위장하지 않는다. 새 격리 프로세스에서 정확히 하나의 `Eating` plan과 정확한 owner가 checkpoint에 있는지, 복원 전 raw clock이 저장된 `createdAt`보다 작은지 확인한 뒤 재개한다. 과거 r8/r9 및 v14 실행은 당시 소스의 역사적 증거이며 v15 PASS가 아니다. 이 cold 모드는 같은 프로세스 검증을 대체하지 않는 별도 증거다.
- 현재 MealContinuation은 위 식사 시험 뒤 실제 AIDrink의 이동 중 예약 저장·거절 무변경·성공 복원 후 transient 예약 정리·재계획 소비1회·완료 재복원도 검사한다. 음수 원본과 복원본은 각각 `drink-*-world.json`에 보존한다. 이 플래그의 resume 입력은 식사 중 checkpoint만 지원하며, 이 뒤의 음수 시험을 cold 음수 복원으로 부르지 않는다. 새 게임에서 식사 시작에 실패하면 물 branch는 미실행이다. 실패는 `failure-world.json`과 관측 보고로 보존하며 기존 성공 checkpoint 재개를 fresh 진입 PASS로 대신하지 않는다.
- `-Mode campaign -DrinkContinuation -CampaignResumeWorld <음수 이동 중 QA JSON 절대경로> -CampaignResumeSha256 <SHA-256>`는 별도 cold 음수 시험이다. 다른 continuation 플래그와 상호 배타이며 명시 resume 쌍이 필수다. 실제 QA 저장의 personal water claim1개/비교용 다른 예약을 확인하고 새 프로세스의 raw 시각이 저장 timeline보다 작은지 검사한다. 다른 physical 상태/needs 보존·transient claim 제거·실제 재계획/소비1회·완료 재복원을 검증한다. 실행하지 않은 식사 assertion은 false로 유지하며 보고 범위를 분리한다. 상속된 drink 환경변수는 제거하고 명시 옵션에서만 주입한다.
- MealContinuation의 late-publication 분기는 실제81개 section/등록된 모든 production participant를 재사용한 registry에 마지막 통제 fault를 추가한다. 즉시 전체 snapshot과actor/action/lease/revision/임시scale byte·reference 동일을 검사한다. 다음 paused frame에는 무복원 대조군에서도 갱신되는 wildlife.runtime RNG와 module.instanceEvolution.facilityStateVersion 두 필드만 비교 모델에서 정규화하며 나머지모든값/원본은그대로다. 원래 coroutine의 재계획 없는 완료까지별도로검증한다. 이것을 모든생산자/시간anchor/자연게임플레이 검증으로확대하지않는다.

- Unity 담당자 한 명만 한 번에 하나의 명령을 실행한다.
- WIM044 경력/은퇴 통합은 `-Mode play -ExecuteMethod V20CampaignDebugScenarios.RequestWim044IsolatedBatch`만 사용한다. 추가 selector/resume 인자는 거절한다. 기존 전체 검사와 경력 실제 Tick·숙련도 승급·저장 왕복 판정은 유지하며, 보고서와 여섯 단계 world JSON은 새 `unity-evidence` 아래 create-only로 기록한다. 역사적 `Artifacts/QA/wim-implementation/wim-044-retirement-choice-schedule.txt`를 덮어쓰는 일반 메뉴 entry를 배치에서 호출하지 않는다. 생산 UI dispatcher 호출은 격리 Unity 내부 경로이며 사용자 데스크톱 입력 자동화가 아니다.
- 급여 완료 cold 시험은 `-Mode play -U0E11Capture -ExecuteMethod CaptivityWildlifeLifecyclePlayModeVerifier.RunFeedColdResumeBatch`에 명시적 `-CampaignResumeWorld <급여 완료 QA world 절대경로> -CampaignResumeSha256 <64자리 SHA-256>` 쌍만 허용한다. 기존 campaign 자동 재개와 분리된 환경변수로 공식 전체 복원·원 소비/효과·동일 commit 재전달·정상 돌봄 주기를 검사한다. 같은 world의 `.observation.json`은 원본 해시와 정확히 결박하며 두 파일을 수정하지 않는다. 일반 capture/transport는 resume를 계속 거절하고 다른 selector(명시 false 포함)도 함께 쓰지 않는다. 코드 존재만으로 cold 실행 PASS를 의미하지 않는다.
- 현재 급여 checkpoint는 circus V8을 사용한다. process-local `nextCareAt`은 저장하지 않고 owner가 계산한 유한 0..5초 `remainingCareSeconds`를 새 clock에 복원한다. V6 QA 파일을 수정하거나 이관하지 않으며, 실제 새 V8 급여/저장 실행에서 만든 checkpoint만 재개한다. cold 음성 검사는 원본 불변 메모리 복사본의 manifest를 별도 봉인해 실제 잘못된 housing 결합이 Stage에서 거절되고 live 상태가 보존되는지 확인한다.
- 도축 완료 신원 pending cold 시험은 `-Mode play -U0E11Capture -ExecuteMethod CaptivityWildlifeLifecyclePlayModeVerifier.RunHusbandryPendingColdResumeBatch`와 `-CampaignResumeWorld <원 actual real-capture-slaughter-identity-pending-world.json 절대경로> -CampaignResumeSha256 <원 파일 SHA-256>` 쌍만 사용한다. 일반 capture/transport와 급여 cold는 기존 guard를 유지한다. 원 checkpoint/child/사체를 그대로 공식 복원하고 정상 owner Tick·독립 완료 이벤트·중복 방지를 검사한다. 잘못된 참조 음성 입력은 원본 파일을 바꾸지 않는 manifest 봉인 메모리 복사본이며 실제 실행 전에는 PASS가 아니다.
- 긴 작업은 기존 실행 handle로 확인한다. timeout만으로 작업 종료를 가정하거나 동일 명령을 재실행하지 않는다.
- 연결이 불명확하면 프로세스·로그 등 읽기 전용 증거로 현재 상태를 대조한다.
- 세션 중단·재개 시 과거 창 허가는 만료된다. 상태가 확인될 때까지 새 편집/실행을 시작하지 않는다.
- 미저장 변경을 잃을 수 있는 Editor 종료·재시작·씬 저장을 임의로 수행하지 않는다.
- 연결 확인만을 위해 테스트, 별도 Editor 실행, 씬 저장 또는 Editor 종료를 하지 않는다.
- 타입 위치는 원본 C#/asmdef에서 찾는다. Unity 메인 스레드에서 전체 AppDomain 타입을 열거하지 않는다.


추가 raw 없이 기존 ProfilerRecorder CSV만 수집하려면 `DUNGEONSTORY_AUDIT_OPERATIONAL_RECORDERS_ONLY=1`을 쓴다. `FUNCTION_ONLY`와 달리 Recorder는 유지하며, 게임 준비·배속·운영 판정은 바꾸지 않는다. 실제 r1169/r1172에서1·3·4배속을 수집했다. 달력은 `GameCalendar.MidnightState`·`DayEnded`·`DayStarted`·`ClockState`, 생애 처리는 `Life.AdvanceDaily`·`CelebrationDaily`·`GriefDaily`로 나뉘며 중첩 시간을 더하지 않는다.

종료 대기를 좁힐 때만 `DUNGEONSTORY_AUDIT_SHUTDOWN_TRACE=1`을 사용한다. 기존 로그에 LLM queue reset/host 해제, scope 준비/서비스 해제, 저장 대기 시작·완료를 남긴다. 성공 로그가 없는 경계를 다음 조사 대상으로 삼고, 이 로그를 정상 프로세스 종료의 대체 증거로 쓰지 않는다. 최종 종료는 소유 PID/런처 결과와 함께 확인한다.

## 성공 판정

캐릭터 복원 후보 수명은 `-Mode play -SerializedStartup -ExecuteMethod GameWorldLineageDebugScenarios.RequestCharacterRestoreLifetimeForBatch`, 복원 적용/후처리 실패 계약은 `GameWorldLineageDebugScenarios.RequestRestoreOutcomeForBatch`의 전용 play entry로 검증한다. 두 entry는 selector/resume 없이만 허용한다. 전자는 detached 후보 취소·stale token·stage·재시도와 live world 무변경을, 후자는 통제 commit/completion/hook/rollback 실패와 실제 컨테이너의 적용 결과·저장/진행/UI 차단을 구분한다. 전체 정상 월드 복원은 기존 `RequestActualContainerForBatch`에서 별도로 검사하며 모든 실행은 동일 OS 격리·메모리 보호를 유지한다.

캐릭터 정의/실행 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunCharacterDefinitions`로 검증한다. 정확한 entry만 selector/resume 없이 허용하며 다른 mode/유사 prefix는 순수 guard/native 자체 검사에서 거절한다. authored 캐릭터 정의의 factory/editor profile·JSON 복원·fixed-skill clone과 실제 personality semantic query/null 실패 순서, 기존 character model/action descriptor/work priority 소비자를 검사하고 실행별 create-only `character-definition-boundary.tsv`를 남긴다. 실제 GameplayScene 전체 복원은 별도 play entry이며 동일 OS 격리 probe와 메모리 보호를 유지한다.


EquipmentEvolution 런타임 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunEquipmentEvolution`로 검증한다. 정확한 entry만 selector/resume 없이 허용하며 다른 mode·유사 prefix와 추가 입력은 순수 guard/native 자체 검사에서 거절한다. 통제된 runtime queue의 수락·취소·재시도, JSON fresh-owner restore, 기존 lower-material outbox/input owner 회귀를 검사한다. 실제 자연 UI나 장기 campaign 실행은 이 범위에 포함하지 않는다.


Consumables policy 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunConsumablePolicies`로 검증한다. 정확한 entry만 selector/resume 없이 허용하며 다른 mode·유사 prefix와 추가 입력은 순수 guard/native 자체 검사에서 거절한다. 통제된 policy reserve/publish failure, JSON parent restore, ACK replay와 persistent actor retirement 회귀를 검사한다. 자연 UI/AI 실행이나 full cold-world 증거는 이 범위에 포함하지 않는다.


Consumables 실행 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunConsumableExecution`로 검증한다. 정확한 entry만 selector/resume 없이 허용하며 다른 mode·유사 prefix와 추가 입력은 순수 guard/native 자체 검사에서 거절한다. 통제된 실제 runtime의 meal/substance/detox/시간효과, ACK 손실, JSON fresh owner restore와 동일 재시도를 검사한다. 자연 UI/AI 실행이나 full cold world 증거로 확대하지 않는다.


이동 소유권 분리는 `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestActualContainerForBatch`로 검증한다. 정확한 fresh entry만 selector/resume 없이 허용한다. pure operation/receipt 8묶음 뒤 실제 GameplayScene의 protected route·선점 거절·도착 후 소유·취소, 실제 캐릭터 DTO의 receipt JSON/fresh owner/동일 재시도·해제를 확인한다. QA response ID는 campaign response가 아니므로 전역 복원 전에 해제하며 기존 official world 저장을 복원해 새 actor에 transient movement가 이어지지 않는지 검증한다. 기존 Brain/behavior tree fault runner의 core2/destinationless6을 실행별 새 QA 디렉터리에 기록한다. 과거 보고서를 덮어쓰지 않고 runner의 기존270초 실패 한계·OS 격리·메모리 보호를 유지한다. 전체104-section 복원/변조 검사는 별도 world entry다.

MovementOwnership의 destinationless/deprivation/primitive runner는 각각 `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestDestinationlessForBatch`, `RequestDeprivationForBatch`, `RequestPrimitiveForBatch`의 전용 fresh process 경계에서 실행한다. 기존 actual movement 8/core2 PASS 뒤 destinationless6·deprivation5·primitive8을 메모리 보호를 위해 분리하며 assertion 270초, 단위 대기 20초, 1GiB/2GiB 메모리 임계값과 OS 격리 probe는 변경하지 않는다.

Restock 전용 play는 기존 WimDoorConsumer의 pending/no-path, door cancellation, 실제 pickup/retail transfer와 자연 retry·수량 보존을 유지한다. 같은 실행 중 실제 Pending 예약과 물리 pickup 후 운반 상태를 각각 공식 whole-world JSON으로 캡처한다. 원래 시나리오 종료 후 각 JSON을 세 번 새 actor/shop/물리 원장으로 복원한다. 두 번째 취소 묶음 앞에서는 취소하지 않은 이전 cargo owner를 새 owner로 교체해 예약·운반품 보존을 먼저 확인하고, 각 취소 묶음에서 기존 작업 취소를 두 번씩 호출해 lease/shop admission 제거·상점 재고/물리 수량 보존·운반 물품의 현재 칸 회수를 확인한다. 이전 coroutine을 복원하지 않으며 finally에서 실행 전 baseline을 공식 복원하고 모든 정리 실패를 실패 보고에 보존한다. checkpoint JSON과 보고서는 실행별 evidence 경로에 create-only로 작성한다. 2026-10-17 current native r7은 정상 pickup/shop 입고와 selector reinjection을 통과한 뒤 pending world 복원 후 취소에서 예약 잔류를 재현했다. participant226은 기존 shop/quantity/fresh actor의 정확한 join으로 transient 취소 handle만 재연결하고, rollback·이전 actor retirement에서는 물리 명령 없이 그 handle을 분리한다. 이 수정과 live-owner 교체 검증의 실제 실행 결과는 해당 후속 QA 영수증을 따른다. 사고 경로와 디스크 slot 저장/로드는 이 entry의 검증 범위에 포함하지 않는다.

WorkAccident 전용 play는 `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestWorkAccidentForBatch`로 연결한다. 통제된 production 경계에서 `RecordApprovedWork`가 노동 원장을 먼저 기록한 뒤 사고를 적용하고 `AbortWorkRun`으로 종료하는 경로와, 후속 실패로 남은 기존 `WorkOrderRuntime` 후보 게시/완료를 `OnRestoreCompleted`에서 재시도하는 경로를 확인한다. 이는 controlled native 범위이며 whole-world restore나 자연 사고확률·UI 훈련 증거가 아니다. 화재 후처리 실패 입력은 실제 D04 Operate profile의 runtime-only SO clone에 명시적으로 구성하며 원 자산은 수정하지 않는다. 이 변형의 작업/화재 조합을 자연 콘텐츠 연결의 증거로 확대하지 않는다.

FactionReinforcement 전용 play는 `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestFactionReinforcementForBatch`로 연결한다. 현재 entry는 실제 GameplayScene의 실제 campaign 관계/동맹/지원 요청 명령과 도착 fact producer로 live faction root에 partial 및 post-publication response-loss 경로를 생성해 공식 whole-world pending/completed JSON 복원, fresh actual actor/root, production Tick의 현재 root 완료·이전 객체 무변경·무중복 및 정상 entry/조립을 검사하고 baseline world를 복원한다. 여행 clock과 publisher 응답만 통제하고 원 영수증/aggregate 검증을 유지한다. 실행별 create-only checkpoint4와 faction-reinforcement-actual.txt를 남긴다. 이전 local route-only JSON entry 본문은 보존하지만 이번 scope와 구분한다. 자연 strategic route 생성이나 LLM 훈련 증거는 아니다.

치료 owner 검사는 `-Mode edit -ExecuteMethod ArchitectureRefactorVerificationBatch.RunTreatmentExecution`로 실행한다. 기존 내부 직원/유료 환자의 치료·해독 work/physical/service fixture와 연료 공급 검사를 재사용하며 기존 scoped QA persistence와 create-only `treatment-execution-boundary.txt`를 쓴다. 실제 Unity actor/물리 소비·치료 효과/결제·공식 physical/service/survival/consumables section 복원과 ACK 실패·소유자 상실·같은 요청 retry를 검사한다. 자연 운반/AI·의료 UI·whole-world 치료 복원으로 주장하지 않으며, 과거 WIM-062 메뉴의 고정 보고서를 덮어쓰지 않는다. 이 entry는 SerializedStartup을 사용하지 않는다.

작물 저장/복원 책임 분리는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunCropPersistence`로 검증한다. 정확한 entry만 selector/resume 없이 허용한다. 동일 runtime의 root 교체 두 번, 잘못된 candidate의 무변경 거절, DTO 깊은 복사와 공개 작업 ID를 검사하고 실제 파종/관개/수확/물 보충/치료/황금 수확의 기존 복원·재시도를 실행한다. 실행별 create-only `crop-persistence-boundary.tsv`, `crop-query-cache-boundary.tsv`, `crop-command-observers.txt`와 PASS marker를 남긴다. 조회 cache의 명령/복원 invalidation·이전 view 격리와 기존 실제 terminal/완료 사실 게시의 reserve 거절·ACK 손실·새 runtime 복원·정확 키/중복 방지를 함께 검사한다. 전체 GameplayScene 공식 복원은 별도 play entry이며 OS 격리 프로브와 메모리 보호는 동일하다.

건물 정의/렌더링 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunBuildingVisual`로 검증한다. exact entry만 selector/resume 없이 허용하고 잘못된 mode/prefix는 순수 guard/native 자체 검사에서 거절한다. 이전 nested enum과 generic dictionary/comparer의 Odin binding, legacy5에셋과3개 authored scene의 원 YAML key/reference,8종 component mapping/생성·거절, 실제 Tilemap 그리기/삭제와 기존 visual alignment·모듈러 에셋/건물 상태 복원을 검사한다. 실행별 create-only TSV를 남기며 asset/scene 저장은 하지 않는다. 전체 GameplayScene 공식 복원은 별도 play entry다.

방어 효과 정의/실행 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunDefense`로 검증한다. 정확한 entry만 허용하고 selector/resume·다른 mode·유사 prefix를 순수 guard/native 자체 검사에서 거절한다. 실제 D06의 부분 효과·게시 실패 rollback·저장, 발동/효과 ACK 손실 후 fresh-owner 복원·동일 재시도,6개 효과의 pure 명령 순서와 authored SO JSON/type/field 왕복을 검사해 실행별 create-only 보고서를 남긴다. 실제 GameplayScene 복원은 별도 play 검사이며 동일 OS 격리/메모리 보호를 유지한다.

건물 정의/실행 경계는 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunBuildings`로 검증한다. 정확한 entry만 허용하고 selector/resume·다른 mode·유사 prefix를 순수 guard/native 자체 검사에서 거절한다. 정의13종 JSON/타입/ID·실행 capability 등록, Inspector managed-reference/revision 교체·미등록/중복/무효 factory 거절과 재시도, authored 에셋 로딩/인스턴스·state module 저장 왕복·범죄/외부 작업·production 명령/출력을 검사한다. 실행별 create-only `building-definition-contracts.tsv`와 `ARCHITECTURE_BUILDINGS_BATCH`를 기록한다. 실제 GameplayScene 전체 월드 복원은 별도 play entry이며 격리 OS probe·메모리 보호를 동일하게 적용한다.

생산 주문 owner 분리의 표적 검증은 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunProductionBills`를 사용한다. 정확한 entry만 허용하고 selector/resume·다른 mode·유사 prefix를 순수 guard/native 자체 검사에서 거절한다. 실제 명령 게시 재진입/ACK before·after JSON fresh owner 복원, 정상·부패성 준비 출력 저장 왕복, 실제 bill WIP 영수증 GC의 missing/duplicate/candidate identity/revision drift/정확 rollback/재시도를 검사해 `ARCHITECTURE_PRODUCTION_BILLS_BATCH`를 기록한다. GC 하위 child receipt는 통제 입력이므로 자연 시설 파괴 전체 검증으로 확대하지 않는다. 실제 GameplayScene 전체 월드 복원은 별도 play entry로 확인한다. 동일 격리 OS probe·메모리 보호를 유지한다.

V20 사건/효과 owner 분리의 표적 검증은 `-Mode edit -SerializedStartup -ExecuteMethod ArchitectureRefactorVerificationBatch.RunCampaign`을 사용한다. 정확한 entry만 허용하며 selector/resume와 다른 mode/유사 접두 entry는 시작 전에 거절한다. 기존 milestone/faction/candidate join, 일일 효과 날짜와 root 교체, 사건 게시 재진입, 응답/생애/손님 영수증 및 복원·재시도를 실행하고 `ARCHITECTURE_CAMPAIGN_BATCH`를 기록한다. 전체 core 검사는 같은 campaign 묶음을 호출한 뒤 기존 물리 검사를 계속한다. campaign 전용 PASS를 전체 core PASS로 보고하지 않는다. 과거 WIM040 전역 보고서를 덮어쓰지 않고 실행별 evidence 디렉터리에 create-only 보고서를 쓴다. 격리 프로브·메모리 보호 기준은 동일하다.

B139 공개 스킬 근거 회귀는 `-Mode edit -SerializedStartup -ExecuteMethod V25NarrativeInferenceDebugScenarios.RunSkillNarrativeEvidenceBatch`를 사용한다. 정확한 entry만 허용하며 기존 고정 캡처로 공개 선정/근거 매핑/JSON 복원을 검사한다. 새 게임 실행이나 모델 추론이 아니며 파생 공개 입력은 create-only 출력과 비학습 scope 표식을 갖는다.

B141 전체 복원 검사는 현재 컴파일을 마친 뒤 Roslyn 공유 컴파일 서버가 같은 격리 job에서 약3GB working set을 유지하는 경우를 확인했다. 메모리 보호로 중단됐다면 본체와 소유 보조 프로세스를 구분해 계측한다. 컴파일 성공·source pin 무변경·기존 job 종료를 확인한 다음 새 출력 디렉터리에서 같은 검사를 실행하면 이미 검증된 current-source 캐시를 사용하며 보조 서버의 잔류 비용을 분리할 수 있다. 이는 B141 r3에서 실제 확인한 절차이지 모든 메모리 실패의 자동 재시도나 근본 해결 보장이 아니다. current compile 실패/소스 변경 시 이 절차로 구 DLL을 통과 처리하지 않으며, 보호 임계값·검사 범위는 유지한다. `WorldRestoreMemory-20261011-b141-r1/verification-r3.json`을 증거로 참조한다.

B134 이름/직급 회귀는 `-Mode edit -SerializedStartup -ExecuteMethod MigratedProducerEconomyServiceEntryE2EDebugScenarios.RunFacilityUseObserverBatch`도 허용한다. 이 정확한 entry만 단일 import/worker로 실행하며, 잘못된 mode와 유사 접두 entry는 순수 검사에서 거절한다. 실제 CharacterActor의 개인 이름 포트·모델 이름/역할 분리와 시설 observer/저장·재전달 회귀를 확인한다.

현재 소스의 관련 컴파일 결과와 어셈블리 신선도를 확인한다.
`IsCompiling=false`, 콘솔 런타임 오류 0, 서버 발견만으로 현재 소스의 컴파일 성공을 판정하지 않는다.
현재 컴파일이 실패했는데 구형 DLL로 실행된 검사는 `NOT_VALID_CURRENT_SOURCE`이며 PASS 증거가 아니다.

필요한 Refresh·컴파일은 작성자를 동결한 뒤 관련 배치당 한 번 수행한다.
기존 경고와 새 오류를 구분하고, 실행한 경로·결과·남은 실패만 보고한다.


물리 철거의 실제 저장·복원/재시도는 `-Mode play -SerializedStartup -ExecuteMethod PhysicalItemLogisticsPlayModeVerifier.RequestDestructiveDrainPreparedOutputForBatch`의 전용 fresh entry로 실행한다. selector/resume/다른 mode는 허용하지 않는다. 기존 authored P03 sawmill의 prepared-output destructive-drain coroutine와 검증식은 그대로 재사용한다. 격리 batch만 기존 byte-preserving sanitized Gameplay scene lease의 정확한 경로에서 공식 fast-party command로 시작 파티를 준비한다. 현재 필수 철거 participant8의 정확한 ID 집합과 registry@5 지문을 함께 검사한다. 필요한 연구는 기존 정상 완료 명령으로 준비해 unlock과 완료 영수증의 부모 참조를 함께 게시한다. 저장 preflight를 우회하거나 완료 상태만 직접 주입하지 않는다. 구형 준비 UI 가정에서 멈춘 native r3 이후의 진입 수정이며, 수동 verification의 Title/준비 UI 경로는 유지한다. batch 보고서는 통제한 시작 파티 준비를 명시하고 사람의 준비 UI·모델 추론을 통과했다고 주장하지 않는다. batch request/report는 실행별 `unity-evidence` 아래에 create-only로 작성하며 기존 Temp/menu request·report와 사용자 persistence snapshot을 사용하지 않는다. launcher의 격리 저장 root와 OS station/desktop probe를 요구하고, 보고서·Play 종료·소유 start-scene lease 정리 뒤 종료 코드를 반환한다. 메모리 보호/timeout·사용자 데스크톱 비간섭 기준은 같다. 중첩 coroutine의 factory/MoveNext/Current/Dispose 예외와 중도 중단도 원래 예외를 보존하며 실패 영수증·종료 코드1로 연결한다. 이미 작성한 보고서는 덮어쓰지 않고 별도 오류 기록을 남기며, 보고서 작성 실패에도 소유 request 정리와 Play 종료를 시도한다. 소유 scene lease의 복구 실패도 종료 실패로 처리한다.

MovementOwnership의 base entry는 actual movement/receipt·공식 actor/work-module graph 복원과 core2까지만 실행한다. destinationless6/deprivation5/primitive6은 위 전용 entry에서 각각 새 프로세스로 실행하며 생략하지 않는다. restock entry는 실제 pending 작업 중 selector 재주입에서 같은 command/executor/run/cargo·lease payload를 보존하고 기존 NoPath/cancel·natural retry 경로를 이어서 확인한다.

의료 이송의 실제 확인은 `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestMedicalTransferForBatch` 전용 fresh entry를 사용한다. plain Play도 허용하되 다른 mode·selector·resume·접두 entry는 거절한다. 기존 isolated Gameplay/공식 시작 파티 뒤, batch의 방문객 준비는 기존 population preview의 level1 통제 후보와 Progression 선택/자동 습득 명령을 사용한다. population owner의 Changed 동기화·준비 완료·pending 요청 퇴역을 거치며 실제 프로필 DTO의 준비 플래그/성장 복사로 통과시키지 않는다. 준비 UI나 모델 추론은 검증 범위가 아니다. 검증 전 방문객0을 확인한 batch만 자동 생성 coroutine을 중단하며 명시적 TrySpawnCharacter/입장과 기존 respawn Update는 유지한다. 공식 복원 뒤에는 Unity의 지연 폐기 frame 경계를 기다리고 같은 profile의 중복 준비 owner를 거절한다. 일반 Customer도 독립적으로 저장되는 현행 계약에 따라 incoming ordinary/Society 소유권과 물품·돈 보존을 정확히 검사한다. 해결된 사건의 방문객은 기존 BeginExit 명령으로 퇴장 작업을 시작한 뒤 public 인계와 정확한 퇴역을 검사한다. 기존40초 방문객 입장 예산과 실제 TrySpawnCharacter/입장 경로를 유지한 뒤 WIM040의 실제 물리 식사→신체 붕괴→Society transfer 선택→staff AIRescue와 공식 in-memory capture/JSON/restore를 재사용한다. batch는 기존 고정 수동 보고서를 건드리지 않고 실행별 `society-medical-transfer-actual.txt`를 create-only로 남긴다. 자동 disk persistence는 격리 root의 해당 실행에서 정지하며 이것은 disk slot load·치료 완료 증거가 아니다. 기존 coordinator가 결과/실패·iterator 정리 뒤 종료 코드를 소유하고, C3와 C16은 공통 Editor coroutine observer로 nested/factory/disposal/중도 중단 실패를 기록한다. 메모리·시간·비간섭 기준은 기존과 같다. 이 entry의 코드 존재/순수 검사/컴파일과 실제 실행 PASS를 구분한다.


## 최적화 Player의 운영 기준 측정

300명·실제 다종 건물 운영은 `OperationalPopulationPerformanceScenario`를 Editor와 Player가 공유한다. Editor 회귀는 `OperationalPopulationEditorChecks`에서 먼저 실행한다. Player의 `-performance-operational-world`는 정상 준비 씬에서 Begin 후 비동기 준비 완료를 기다리고 snapshot/StartPreparedNewGame을 호출한다. 모델 요청·성장 완료를 주입하거나 취소하지 않는다.

Editor의 기존 운영 비용 계측은 `-Mode play -SerializedStartup -ExecuteMethod PerformanceAuditBatch.RequestAttributionForBatch`와 `DUNGEONSTORY_AUDIT_PROFILE_ONLY=1`, `DUNGEONSTORY_AUDIT_CANONICAL_CITY=1`을 함께 지정하고 `DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD`는 미지정으로 둔다. 시작 파티 bootstrap 뒤의 canonical 경로를 사용한다. PROFILE_ONLY가 없으면 과거 비교 검증 경로로 들어가므로 운영 측정으로 취급하지 않는다. 이 경로는 모델을 유예한 headless 진단이며 정상 모델·렌더 FPS 판정은 Player에서 따로 한다.

최적화 Windows64 Mono 빌드는 기존 격리 런처에 `-Mode edit -SerializedStartup -ExecuteMethod OperationalPlayerBuildBatch.RunForBatch`를 지정한다. 출력은 실행별 `unity-evidence/Player/DungeonStory.exe`다. Development/AllowDebugging을 사용하지 않으며 Frame Timing Stats를 켜고 finally에서 진입 시 API 값을 다시 지정한다. B370은 시작 전 ProjectSettings 원본을 보존했고 r647 종료 뒤 전체 바이트 동등을 확인했다. [Unity의 Frame Timing 설정](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityeditor/playersettings/enableframetimingstats)을 사용한다.

스크립트의 직렬화 layout과 씬·에셋이 바뀌지 않은 진단 수정은 `DUNGEONSTORY_AUDIT_BUILD_SEED_PLAYER`에 성공한 기존 QA Player 디렉터리의 절대 경로를 지정해 스크립트 전용 빌드를 사용할 수 있다. 런처는 새 출력만 허용하며, Editor helper가 같은 Unity 버전의 비개발 Mono 성공 보고서를 확인한 뒤 새 출력 안에 복사해 `BuildOptions.BuildScriptsOnly`를 적용한다. 원본 빌드는 보존하고 결과에 seed와 scriptsOnly를 기록한다. 직렬화 필드·콘텐츠를 바꿨으면 이 환경 변수를 지정하지 않고 전체 빌드를 사용한다. [Unity의 적용 조건](https://docs.unity.com/en-us/engine/6000.3/manual/building-and-publishing/build-scripts-only)을 따른다.

실행은 같은 `tools/QA/run_isolated_unity_batch.ps1`에 `-Mode player -ExecuteMethod DungeonGameplayPerformanceProbe.RunOperationalPlayer -UnityExecutable <해당 Player 절대 경로>`와 새 `-OutputDirectory`를 지정한다. 추가 selector/SerializedStartup은 받지 않는다. 런처의 순수 검사, 별도 비대화형 station/desktop과 창 생성 프로브, UI 제한 job·종료 시 자식 정리·물리 RAM 보호를 그대로 적용한다. Player는 D3D11·2560×1440 창 모드이며 batchmode/nographics를 사용하지 않는다. 정상 설정 서비스가 CLI 해상도를 기본값으로 덮지 않도록 해당 실행의 격리 저장 Settings/user-settings.json에 창 모드와QHD 세 필드만 준비한다. 나머지는 기존 필드 초기값을 사용하며 사용자 설정을 복사하거나 바꾸지 않는다. 사용자 데스크톱 전환이나 입력은 없다.

Player 저장은 명시 진입 옵션, `Artifacts/QA` 안의 실제 빌드, 런처가 제공한 프로젝트·증거 경로와 정확한 `persistent-data` 자식일 때만 허용한다. 잘못된 명시 설정은 오류로 중단하며 사용자 저장으로 폴백하지 않는다. 일반 실행은 기존 저장 루트를 사용한다.

프레임 CSV는 실제 벽시계 간격·Unity delta·GC·managed 메모리를 기록한다. CPU/GPU/Present의 FrameTiming readback은 자체 timestamp로 별도 CSV에 보관한다. 현재 프레임과 지연된 GPU 결과를 같은 프레임으로 합치지 않는다. [각 타이밍의 정의](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/frametiming)를 따른다. 누락 계측과 실제 해상도·품질·render scale도 결과에 남긴다. 빌드 성공/운영 성공/최종144fps 판정은 각각 구분한다. 이 운영 기준만으로 전체 디펜스·사건·장기 목표를 통과한 것으로 처리하지 않는다.


217차 실제 실행 상태: build-player-r4는 release Mono 빌드 PASS다. Player-r1은 native cursor 오류와90초 파티 준비 timeout, r2/r3는 비대화형 desktop의 DX11 해상도 전환 실패/정체로 종료했다. 숨김·SW_SHOWNOACTIVATE·BitBlt 진단을 구분해 보존했다. startup window는 격리 desktop 안에서만 활성화 없는 표시를 사용하며 사용자 station은 계속 비가시 상태다.

B370은 BitBlt 진단 옵션을 제거한 프로젝트 기본 D3D11 프로필이다. 격리 성능 실행의 창 크기는 CLI가 소유하고, 정상 설정 서비스는 요청/실제 크기를 기록하며 재전환하지 않는다. 일반 실행은 크기나 모드가 다를 때 기존 설정을 적용한다. r642/r644/r646의 최적화 release 빌드는 성공했고, r647은 정상 모델 준비를 마쳐 실제 300명 운영에 진입했다. B370 시작 전 ProjectSettings 원본과 r647 종료 뒤 전체 바이트가 같다. 실제 native QHD를 확인했지만 GPU timing은 전부0이고 캡처가 어두워 실제 게임 렌더링/표시 프레임은 미검증이다. 기존 요약의 `Rendered ... baseline` 문구만으로 렌더링 성공을 판정하지 않는다. 운영 자체도 주민 유지·생산·급유 검사 실패로 전체 FAIL이다.

B371부터 정상 준비가90초 내에 끝나지 않으면 `operational-preparation-timeout.json`에 기존 준비 소유자·스킬 생성 진단·요청 큐·모델 시작/실행 상태를 읽어 기록한다. B372는 측정 전 준비 구간만60fps로 제한하고 `finally`에서 기존 측정 프레임 제한으로 복귀한다. r647의 측정 요약에서 `targetFrameRate=-1`을 확인했다. 모델 응답·준비 완료를 주입하거나 오류를 제외하지 않는다. 준비 성공과 정상 모델/성장의 전체 장기 검증, GPU 렌더링, 최종144fps 판정을 구분한다.

B373의 `-player-frames.csv`는 실제 TimeScale·배속 요청·세션 pause·IsSaving을 함께 기록한다. `-render-state.json`과 URP 카메라 완료 콜백 수로 카메라 설정과 실제 렌더 실행을 구분한다. r649는 active QHD camera에도 콜백/GPU0이며, 저장 중 배속0과 무효 layout preflight 실패를 관측했다. 기존 과대 fixture의 결과를 정상 렌더/FPS 통과로 사용하지 않는다.

B374 저장 회귀는 `-Mode edit -SerializedStartup -ExecuteMethod ScheduledDungeonSaveDebugScenarios.VerifyForBatch`의 정확한 진입점으로 실행한다. 순수 guard·동일 OS 격리 probe 뒤 현재 소스의 scheduled-save 검증을 수행하며 `SCHEDULED_SAVE_REGRESSION=PASS`를 확인한다. 스냅샷 캡처/검증 동안 simulation hold를 유지하고, 검증된 detached DTO의 파일 쓰기 전에 해제한다. IsSaving의 경쟁 저장/로드 차단과 live 영수증 수거 유예는 유지한다. 이 Editor 회귀 PASS는 Player 운영·전체 저장/복원·성능 PASS를 대신하지 않는다.

B375의 단일 렌더 스레드 진단은 Player 실행 자식 환경에서만 `DUNGEONSTORY_AUDIT_RENDER_THREAD_DIRECT=1`을 지정한다. 기본은 미지정/0이며 Editor entry에는1을 허용하지 않는다. Player 인수에 공식 `-force-gfx-direct`만 추가하고 launcher-context.txt의 playerRenderThreadProfile에 명시한다. 순수 인수 검사·동일 격리 probe와 QHD/비활성화 표시 정책은 유지한다. r651은 native Direct 적용 후에도 URP/GPU0이어서 렌더링 해결책으로 인정하지 않는다. 진단 플래그는 실행 자식 환경에만 두고 정상 실행으로 넘기지 않는다.

B376~B378의 명시 렌더 smoke는 같은 Player 실행 자식 환경에만 `DUNGEONSTORY_AUDIT_RENDER_SMOKE=1`을 지정한다. 정확한 Player entry에서만 `-performance-render-smoke`를 추가하며 단일 렌더 스레드 진단과 함께 지정하지 않는다. 정상 모델/시작 파티/GameplayScene 준비 뒤60fps 제한에서 공식 `RenderPipeline.StandardRequest`로 QHD RT에1회 렌더하고 ReadPixels 이미지를 남긴다. 이 경로는300명 과대 fixture를 구성하지 않는다. 뒤이어 같은 카메라 RT로120개 일반 frame의 자동 콜백과 native timing 가용성을 관측하고 finally에서 카메라/active RT/이벤트/임시 texture를 정리한다. [공식 SubmitRenderRequest](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/rendering/renderpipeline/submitrenderrequest)를 사용한다. r657은 실제 세계 이미지/명시 콜백1을 확인했으나 자동 콜백0·GPU 양수 timing0이며 전체 activity는 native/locale 오류로false다. 동기 readback smoke와120frame 관측은 표시 프레임·전체 부하·최종FPS 판정에서 제외한다.

B377은 실제 선택 직원 전원의 현재 준비가 완료된 뒤 reroll용 prefetch를 시작한다. 준비 완료나 생성 결과를 주입하지 않으며 기존90초 기한을 유지한다. 부분 준비와 전원 준비의 실제 ready/prefetch 수는 실행별 `preparation-partial-ready.json`/`preparation-all-ready.json`에 기록한다. 두 관측 시점의 순서 검증을 정상 모델의 모든 재시도/성장/장기 성능 검증으로 확대하지 않는다.

B379 이층침대 정원 수정은 코드 작성자를 동결한 뒤 격리 Editor 단독 에셋 작성 명령 `-Mode edit -SerializedStartup -ExecuteMethod ServiceRoomContentAssetBuilder.RepairLodgingCapacityForBatch`로 수행한다. 현재 에셋/메타 원본을 보존하고 API가 정확한 에셋만 SaveAssetIfDirty로 저장한다. 작성 프로세스 종료와 diff 확인 뒤 에셋을 동결하고 별도 `ServiceRoomDebugScenarios.VerifyLodgingCapacityForBatch`의 같은 edit 프로필로 읽어 검사한다. R03 정원1→2와 다른 바이트/meta 보존을 확인하며 작성 성공을 회귀 PASS로 세지 않는다.

B380 실제 이용은 기존 `-Mode play -SerializedStartup -ExecuteMethod PerformanceAuditBatch.RequestAttributionForBatch`의 자식 환경에 `DUNGEONSTORY_AUDIT_PROFILE_ONLY=1`, `DUNGEONSTORY_AUDIT_LODGING_USE_ONLY=1`만 지정한다. 정상300명 운영 선택 플래그와 함께 지정하지 않는다. 이 작은 fixture는 빠른 파티/모델 유예, authored 이층침대와 문2개, 수면25·OffDuty·휴식 선호 요청을 명시하며 실제 AI 이동/방문/서비스/효과를 실행한다. 두 주민의 초기화된 Service phase 동시 이용·허브 세션2개·완료2회·수면 회복을 관측한다. 원래 시계/의무/스폰 플래그는 finally에서 돌려놓으며 사용자 씬을 건드리지 않는다. 출력 `lodging-capacity-play.json`/eligibility/rejection과 바깥 audit-result를 함께 읽는다. r663은 전체 종료0/표적 PASS이며 headless/deferred-model 결과를 QHD FPS나 정상 모델 검증으로 사용하지 않는다.

정상 맵 운영은 같은 격리 attribution Play entry의 자식 환경에 PROFILE_ONLY와 `DUNGEONSTORY_AUDIT_CANONICAL_CITY=1`을 지정한다. 연구87열/3층·단일 입구·초기 retail 보존, B459의 이층침대52개104석+원본소파12개24석으로 총휴식128 및 기존 생산/생활 부하를 사용한다. 소파는 원본 Entertainment/FUN 회복도 제공하며 이전 구성의 해당 필요 공급 누락을 고쳤다. 혼합 서비스의 정원/시간은 canonical-city-layout.json의 정의별 값으로 읽고, 기존 주거 metadata의 첫 서비스 시간 기반 균일 추정은 실제 처리량 판정에 사용하지 않는다. 임의 raw grid 확장을 하지 않는다. 초기300명 슬롯 저장은 측정 밖에서 실제 수행하고 별도 결과를 남긴다. service/fuel trace를 켠 실행은 원인 진단이며 무진단 FPS 비교로 쓰지 않는다. 기존 OPERATIONAL_WORLD와 함께 지정하지 않는다.

업무 탐색 진행의 표적 회귀는 위 canonical 실행에 `DUNGEONSTORY_AUDIT_OPERATIONAL_WORK_SCAN_CHECK=1`을 추가한다. 작은3/7후보 repair fixture의 동적 상태 변경 중 완료, 새 작업 발견·현재 winner 무효화·실제 배정과 후보 목록 변경을 확인하고 `work-scan-progress.txt`를 남긴다. 실제 도시의 탐색 관측은 `DUNGEONSTORY_AUDIT_OPERATIONAL_WORK_TRACE=1`로3/4배 구간의 `work-scan-trace.json`에 기록한다. 두 플래그는 Editor 진단 전용이며 게임 선택 규칙을 바꾸지 않는다. 이미 통과한 표적은 소스/관련 계약 변화가 없으면 반복하지 않는다.

geometry/room과 시작 파티 슬롯 저장/복원만 확인할 때는 canonical 대신 `DUNGEONSTORY_AUDIT_CANONICAL_CITY_SETUP_ONLY=1`을 지정한다. 기존 저장의 새 프로세스300명 복원/재캡처는 `DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_WORLD=<Artifacts/QA 안의 기존 JSON 절대 경로>`로 선택한다. 이 두 선택도 PROFILE_ONLY와 기존 격리 Play entry를 사용하며 서로/운영 선택과 겹치지 않는다. 입력은 QA 경계와 기존 manifest/restore 검증을 통과해야 하며 추가 내용 지문을 만들지 않는다. 복원 검사는300고유ID·87열·전체 재캡처와 잘못된 좌표/enum 거절을 구분한다. 정상 모델·활성 작업 도중 복원·렌더링 FPS 판정은 별도다.

시설 후보 누락의 작은 회귀는 `-Mode edit -SerializedStartup -ExecuteMethod CharacterAiPriorityCornerCaseDebugScenarios.VerifyFacilityCoverageForBatch`로 실행한다. 기존 OS 격리/프로브/물리RAM 정책을 사용하며 Play나 실제 도시/모델 준비는 하지 않는다. 작성된 문으로 닫힌 방과 침대8개에서 가까운6개가 파손됐어도 먼2개의 존재·ETA·일반/증분 선택·추가 조건을 확인하고 전체 불가 상태를 거절한다. 독립 Editor의 진단 문구를 위해 기존 Korean locale fixture 초기화 패턴을 사용하고 이전 locale을 finally에서 복원한다. `unity.log`의 `FACILITY_CANDIDATE_COVERAGE_RESULT=` JSON과 process exit를 함께 읽는다. launcher의 정확한 edit/suffix/잘못된 Play 모드 거절 검사를 유지한다.

긴급 시설 이동 deadline 표적은 `-Mode edit -SerializedStartup -ExecuteMethod CustomerAiDebugScenarios.VerifyPrimitiveTravelDeadlineForBatch`로 실행한다. 정확한 entry만 selector/resume 없이 허용하고 기존 모드/suffix 거절·비대화형 station/desktop·창 프로브·물리RAM 보호를 유지한다. 작은 실제 변기·Orc의 두 거리와 안전/일반/불가·기존 occupied 정책을 확인하며 실제 300명 운영과 FPS 증거는 별도다.

생산 공급자 종류 조회의 표적 검증은 `-Mode edit -SerializedStartup -ExecuteMethod BranchedProductionNetworkDebugScenarios.VerifyConsumerSupportForBatch`로 실행한다. 공개 Supports 조회의 현재 공급자 지원 변경·첫/뒤 일치·없음·빈 목록/null 항목과 warm thread 할당량을 확인한다. 기존 격리/프로브·물리RAM 보호와 edit/잘못된 suffix 거절은 유지한다. B460은 같은 진입점에서 건물 정의별 활성 WorkOrder의 실제 소유자 조회·공사 소비자·기존 값 동등성·사본 분리·진행/종료·원장 교체를 추가 확인한다. 제어 원장 레코드의 조회 검사이며 건설 명령·저장 실행 검증과 구분한다. thread 할당 카운터가 유효하지 않으면 해당 metric은 null로 읽고 원시 프로파일 계측과 구분한다.

수동 급수 readiness의 표적 검증은 `-Mode edit -SerializedStartup -ExecuteMethod PhysicalItemDebugScenarios.VerifyManualWaterReadinessForBatch`로 실행한다. 실제 물품/예약/fluid owner에서 부족·다른 목적지/상태·부분 예약·분할 수량·조회 무변경·실제 소비를 확인한다. 기존 snapshot 호환 경로를 작은 비교 참조로 쓰며 전체 클래스 복사·추가 해시는 없다. 격리/프로브·물리RAM 보호와 edit/suffix 검사는 유지한다.

실제 canonical `OPERATIONAL_CPU_TREE=1`의 3/4배 원시 호출 트리에서도 기존 `DUNGEONSTORY_AUDIT_REQUIRED_MARKER`를 지정할 수 있다. 지정한 실제 마커가 실행된 프레임을 기존 관측 시간 안에서 수집하며, 찾지 못하면 실패한다. 미지정 시 기존 PlayerLoop/haul-wake 선택을 유지한다. 이는 원시 비용 귀속용 선택이며 전체 구간의 활동·프레임 기록이나 성공 기준은 바꾸지 않는다.


회복 후 붕괴 후보 선택의 표적 회귀는 격리 런처에서 `-Mode edit -ExecuteMethod DarkSurvivalDebugScenarios.VerifyUnrelievedBreakdownForBatch`를 기본 startup 옵션으로 실행한다. `UNRELIEVED_BREAKDOWN_SELECTION=PASS`와 현재 컴파일을 확인한다. 실제 선택 함수의 위생 50/기존 종료 경계 30 제외·29.9 유지·다른 갈증 선택과 과거 부담/지연 상태 보존 검사다. 전체 Tick·저장·자연 운영과 구분한다. 실제 운영의 기존 VITAL_TRACE는 첫 붕괴 32명에 대해 직전 시설 로그 12개·5게임초 간격의 저위생 상태 8개를 `operational-first-breakdowns.json`에 남긴다. 붕괴 시점 상태는 실제 StopCurrentActionForReplan 뒤의 관측이다.

도달 탐색 결과와 방문 자격 조회의 표적 검사는 `-Mode edit -SerializedStartup -ExecuteMethod GridPathCacheAccountingVerifier.RunSearchAllocationForBatch`로 실행한다. `GRID_SEARCH_REGRESSION` JSON의 `status=PASS_SEARCH_ALLOCATION_CONTRACTS`, `GRID_LIVE_VISITABILITY` JSON의 `status=PASS_LIVE_VISITABILITY`와 현재 컴파일 결과를 확인한다. 작은 지형의 경로·비용·결과 소유, 기본 스냅샷과 현재 자격 조회, 캐시 모드 분리·요청 대상 오류·예산 거절을 검사한다. 기존 격리/창 프로브·물리 RAM 보호와 정확한 edit entry 제한을 유지한다. 이 통제 검사를 실제 도시 운영이나 FPS 결과로 확대하지 않는다.

간이 자가관리의 업무 회복과 물 소실 경계는 기존 격리 Play attribution entry의 자식 환경에 `DUNGEONSTORY_AUDIT_` 접두사의 `PROFILE_ONLY`, `CANONICAL_CITY`, `OPERATIONAL_SERVICE_FLOW`, `OPERATIONAL_SERVICE_FLOW_PRIMITIVE_WORK_RECOVERY_CHECK`를 각각 1로 지정해 검사한다. 식사 완료·부분/후속 세척의 업무 차단, 실제 접근 중 선택 물 소진 후 새 물 이동/소비·회복, 교체 물 없음의 미회복을 `primitive-work-recovery.json`에서 확인한다. 다른 소비는 통제한 물품 명령으로 주입하며 주민의 이동·세척·회복은 기존 공개 실행을 사용한다. 기존 3개 검사의 12초 한도는 유지하고, 두 물 위치를 포함한 접근/재선택 검사는 20초 한도를 별도로 사용한다. 물품 lease·저장 필드나 실제 게임 수치와 300명 운영 판정은 바꾸지 않는다.

같은 entry의 여섯 번째 검사는 허기31·물리 배급식2개·다른 욕구100에서 정상 AI를 실행한다. 직접 primitive 시작/완료 명령 없이 첫 부분 회복 뒤 두 번째 식사·실제2개 소비·업무 회복 소유자 해제를 확인한다. 이 새 검사에만24초를 사용한다. r1086과 공통 후보 평가 수정 후 r1094에서6개 모두 통과했다. 시설 공급이 제한된 통제 입력의 간이 식사 검증이며, 혼잡한 식당의 처리량은 별도로 확인한다.

분할 후보 평가의 진행성 검사는 격리 런처의 `-Mode edit -SerializedStartup -ExecuteMethod CharacterAiPriorityCornerCaseDebugScenarios.VerifyHierarchicalCandidateProgressForBatch`로 실행한다. 실제 pipeline/jobgiver/selector에 통제된 실행 불가 행동을 연결하고,2·3·4분기와 분기별2·3행동을 교차 배치해 미완료 분기 진행과 새 재판단의 무효화를 검사한다. `unity.log`의 `HIERARCHICAL_CANDIDATE_PROGRESS`를 확인한다. 각 새 평가가 기존 최소 slice보다 오래 걸리게 만든 재현 검사이므로 게임 처리량·FPS 측정으로 사용하지 않는다. 원본 r1092는 반복 실패, 수정 r1093은3/4/9tick과4/6/12검사로 통과했다.

기존 `OPERATIONAL_FUEL_TRACE`는 선택 직원의 실제 시설 완료/대기/취소/실패 로그와 재판단 이벤트, 실행 행동의 분기/목적지/위치, 기록된 decisionTick/branch/task/status를 수집한다. B480부터 제작 담당 관측은 처음4명에서12명으로 확대했고 기존 급유8명·일반4명 선택은 유지한다. 구독은 Dispose에서 해제한다. 상세 공급·자격 조회를 추가하는 `OPERATIONAL_SERVICE_TRACE`와 AI 세부 평가 수집은 별도 선택이며, 이 관측의 FPS나 서로 다른 실행 상태를 전후 개선율로 쓰지 않는다. B481부터 현재 pass의 Hygiene/Work 평가 거절과 Blackboard 최근 실패를 함께 읽는다. Blackboard 값은 새 결정에서 자동으로 지워지지 않으므로 decisionTick과 실제 값이 바뀐 시점을 대조한다. 이 필드는 추가 자격 조회나 공급 명령을 실행하지 않는다. B482에서는 빠져 있던 급수 담당2명을 더해 처음26명을 관측한다. 기존 WorkControl/WorkExecution 구독도 선택 급수자의 DrawWater 전이를 기록하며 workType을 함께 남긴다. 추가 시설 자격 조회나 공급/완료 명령은 없다.

강제 운반 알림의 좁은 검사는 같은 격리 Play attribution entry에 `PROFILE_ONLY`, `CANONICAL_CITY`, `OPERATIONAL_SERVICE_FLOW`, `FORCED_WAKE_CHECK`를 각각1로 지정한다(접두사 `DUNGEONSTORY_AUDIT_`). 실제6명과 실제 도시 시설을 준비하고 게임 시계를 정지한 상태에서 보호/긴급 제외·준비된 일상 휴식 보호·최대3명·일반 순위·빈 수락 후 재시도의5경계를 `forced-haul-wake.json`으로 확인한다. 계획 포트는 통제된 입력이며 실제 물품 배송이나300명 운영의 증거는 아니다. r1109에서5경계가 통과했다. 빈 수락 재시도는 갈증0과 회복시설 대기없음을 명시 검사하며, 준비된 회복의 보호는 별도 항목이다. 전체 도시의 운영 성공 여부와 분리해 실행할 수 있다.

대안 없는 정상 세면 중단 경계는 같은 격리 Play attribution entry에 `PROFILE_ONLY`, `CANONICAL_CITY`, `OPERATIONAL_SERVICE_FLOW`, `OPERATIONAL_SERVICE_FLOW_WET_CONTINUATION_CHECK`를 각각1로 지정해 실행한다(접두사 `DUNGEONSTORY_AUDIT_`). 실제 시설 버퍼에 물1개를 준비하고 기존 공급 명령으로 수로/목적지를 등록한 뒤 정상 AI가 세면대를 선택해 접근한다. 도중 위생0과 바닥 물의 없음/사용 가능/금지 상태에서 `CanContinue`와 `ShouldStop`을 확인하고, 실제 시설 완료·물 소비·위생 회복을 `wet-visit-continuation.json`에 기록한다. r1097의 등록 누락 setup 실패, r1098의 원본 중단 판정 실패와 r1099의4경계 PASS를 구분한다. 원본의 실제 시설 완료 자체도 성공했으며 그 결과는 보존한다. r1103에서는 같은 입력을 유지한4경계와 정상 부분 회복45의 후속 이용, 새 에피소드 초기 위생을 복귀선0.5 미달로 둔 후속 이용을 추가해6경계를 통과했다. 세 번의 실제 이용과 수동 물1→0.55·업무 차단 해제를 확인한다. 초기 위생 제어와 실제 회복을 구분하며 혼잡 처리량으로 확대하지 않는다.

`OPERATIONAL_WATER_WORKER_TRACE`에는 선택 급수자의 간이 세척 `Failed` 시 물리 물 재고의 상태·수량·예약·금지·목적지·위치를 읽는 `waterAtFailure`가 추가됐다. 공급·소비·자격 변경 명령은 없다. 실패가 없는 실행에는 해당 스냅샷이 생성되지 않는다. r1101은 실제 컴파일/운영을 마쳤지만 선택 급수자의 해당 실패가0회여서 새 스냅샷 분기의 실행 증거는 없다.

자동저장 메인 검사 시간은 기존 격리 Play attribution의 `PROFILE_ONLY`, `CANONICAL_CITY`, `OPERATIONAL_NATURAL_NEEDS`, `OPERATIONAL_FUNCTION_ONLY`, `SAVE_SECTION_TRACE`로 관측할 수 있다(접두사 `DUNGEONSTORY_AUDIT_`). 도시 입력의 기존 분산/초기 욕구/위생 공급 플래그를 유지하며 `save-capture-trace.json`의 frequency와 ticks·thread, `capture-preflight.before/after:<검사이름>`을 대조한다. `SAVE_SECTION_TRACE`는 정상1·3·4배속을 유지한다. 기존 `DAY_TRANSITION_TRACE`는1·3배속 전용이라4배속 증거로 쓰지 않는다. 초기 동기 저장과 `capture-detached-preflight.queued/after` 사이의 자동저장 메인 검사도 구분한다.

B487부터 `DUNGEONSTORY_AUDIT_OPERATIONAL_CPU_TREE_SPEED`는 비워두면 기존 원시 기록 범위를 유지하고, `3` 또는 `4`이면 해당 배속의 원시 프레임만 수집한다. 실제 도시의1/3/4배속 운영은 그대로다. `MARKER_MINIMUM_MS`는 operational marker의 method 최소값이0일 때도 적용하며, 기존 명시 method 최소값은 우선한다. 환경변수의 공통 접두사는 `DUNGEONSTORY_AUDIT_`다. 예를 들어 OPERATIONAL_CPU_TREE=1·OPERATIONAL_CPU_TREE_SPEED=3·REQUIRED_MARKER=WorldItems.HaulPlanning.Warehouse·MARKER_MINIMUM_MS=1은 창고 탐색 합계1ms 이상의 3배속 프레임을 선택한다. 이것은 비용 분석 조건이며 게임 통과 판정을 바꾸지 않는다. 선택 직후 warehouse-admission-state.json에는 소유자의 토큰 총수/예약/종료 수만 읽고 새 지문이나 게임 명령을 만들지 않는다.

r1132는 새 만료 순회의 기존 admission/저장·추가 동시 만료/갱신·종료 이력·복원 취소 회귀와 실제 300명 운영을 정상 종료했다. r1133은 요청한3배속 원시 기록 하나를 생성하고 RAM 보호 없이 종료했지만,1배속 초기 소등으로 게임 운영 FAIL이었다. 원시 자료·관련 실패와 기본 기능 실행의 PASS를 구분한다. 다른 배속 원시 기록과 무관한 core 회귀를 한 프로세스에 반복해서 묶지 않는다.

B486에서 `OPERATIONAL_WORLD` 진입은 기존 실제 준비 파티를 생성하고, `CANONICAL_CITY`이면 같은 T0 정리를 거친다. owner를 임의 지정하거나 저장의 owner1 조건을 완화하지 않는다. R28 대역은 물리 생성 기능이 없는 검사 조건에 맞춰 TryClassifyPhysicalOutputs에 None/false를 명시한다. r1129의 현재 소스는 R28·운반·공통 검사와 실제 300명 1/3/4배속 운영까지 정상 종료했다.

원시 비용은 `OPERATIONAL_CPU_TREE=1`, `REQUIRED_MARKER=WorldItems.HaulPlanning.Warehouse`로 수집했으며 `FUNCTION_ONLY`에서는 원시 수집을 생략한다. r1128은3/4배속 자료와 운영 판정을 남긴 뒤 가용 RAM 보호로 종료돼 전체 PASS가 아니다. 같은 QA 소스의 r1129는 `FUNCTION_ONLY=1`로 기능 검사를 끝까지 통과했다. 원시 프레임 수집과 기능 실행을 필요한 범위에서 분리하고, 무관한 회귀와 긴 원시 수집을 반복해서 묶지 않는다. 두 실행의 메모리 수치는 성능 목표 문서를 따른다.

B485 운반 선택 회귀는 기존 `PerformanceAuditBatch.RequestAttributionForBatch` play에서 `DUNGEONSTORY_AUDIT_PROFILE_ONLY=1`, `DUNGEONSTORY_AUDIT_OPERATIONAL_WORLD=1`, `DUNGEONSTORY_AUDIT_HAUL_ROUTE_LOOKUP_CHECK=1`일 때 실행된다. `HAUL_ROUTE_LOOKUP_CHECK`만 켜면 기본 프로필로 들어가며 표적 검사는 실행되지 않는다. r1123은 이 진입 누락으로 표적 미실행, r1124는 현재 `HAUL_SELECTION_PASS` 뒤 별도 `BranchedProductionNetworkDebugScenarios` 대역의 `TryClassifyPhysicalOutputs` 미구현으로 FAIL이다. 이 분기에는 공통 Editor 검사도 있으므로 운반 선택 PASS를 전체 검사 PASS로 쓰지 않는다. 실제 300명 운영은 해당 두 selector 없이 기존 `CANONICAL_CITY` 경로를 사용했고 r1125가 통과했다. 두 검사 모두 현재 소스·OS 격리 경로를 사용한다. C# 수량/상태/저장 형식 변경이 없어 B484의 무관한 cold 복원을 반복하지 않았다.

B484는 작업 신원 검사를 기존 `IDungeonDetachedCapturedSavePreflightValidator` 경로로 실행한다. 저장 DTO·불변 레지스트리 정의와 검사 전용 원장/버스만 사용하며 Unity 오브젝트나 실제 월드 상태를 조회하지 않는다. 기존 `ScheduledDungeonSaveDebugScenarios.VerifyForBatch`에 실제 수확 결과의 통지 전·후 저장을 작업 스레드에서 검사하는 두 경로를 연결했다. r1117의 현재 컴파일·기존 저장 회귀와 변조 거절·중복 효과 방지가 PASS다. r1118의 정상 1·3·4배속 실제 300명 실행은 1배속 전체 소등으로 FAIL이며, 자동저장 메인 목록에서 작업 신원 검사가 빠진 사실과 구분한다. r1119의 해당 실제 자동저장 약 67.7MB cold 복원은 주민 300명·104개 구간 재캡처·잘못된 위치/역할 거절 PASS다. 세 실행은 각각 독립 격리 프로브를 거쳤고, 저장 복원 성공을 장기 운영이나 렌더 FPS 통과로 확대하지 않는다.

B483의 저장 읽기는 전달 스레드에서 이미 복사한 독립 DTO를 세션의 첫 반환에 한 번 사용한다. 이후 반환은 외부에 공개하지 않는 읽기 전용 기준 DTO에서 다시 복사한다. 준비본·세션 사전과 폐기 수명은 각각 소유하며 저장 형식·검사·실패 처리는 유지한다. 기존 `-Mode edit -SerializedStartup -ExecuteMethod ScheduledDungeonSaveDebugScenarios.VerifyForBatch`에서 첫 반환의 중복 복사0과 후속 독립 복사1, 기존 값/변이·스레드·취소/실패 경계를 검사한다. r1114에서 통과했다.

실제300명 저장의 cold 검사는 같은 격리 Play attribution에 `PROFILE_ONLY=1`, `CANONICAL_CITY_RESUME_WORLD=<실제 QA 저장 절대경로>`를 지정한다(같은 접두사). 입력은 `Artifacts/QA` 안의 실제 파일이어야 하며 원본을 바꾸지 않는다. r1116은 현재 소스의 r1115가 만든 `persistent-data/Saves/autosave.json`을 복원해300명/고유ID300개·맵87칸·104구간 재캡처와 기존 잘못된 위치/역할 거절을 통과했다. 이 경로는 복원 후 두 프레임과 재캡처 검사이며 장기 운영·모델/성장·렌더 FPS와 구분한다.

B488의 초기 급유 재실행은 위 복원 프로필에 `DUNGEONSTORY_AUDIT_CANONICAL_CITY_RESUME_FUEL_TRACE=1`과 `DUNGEONSTORY_AUDIT_OPERATIONAL_FUNCTION_ONLY=1`을 추가한다. 공식 복원·재캡처 검사를 유지하며 실제 복원된 주민·시설·재고·욕구·우선순위를 그대로 사용한다. 새 시작 도시를 만들지 않는다. 원래와 같은180프레임 준비 후60실초·1x를 관측하고 점등/생존 조건을 적용한다. `restored-fuel-start.json`, `restored-300-1x-functional-window.json`, `restored-300-1x-fuel-trace.json`, `restored-fuel-result.json`과 전체 종료 결과를 함께 읽는다. 서비스 방문은 일반 운영 검사와 같이 Play 시계가 살아 있을 때 정리한다. r1135는 이 정리 누락으로 종료FAIL이었고 r1136은 현재 컴파일·공식 복원·초기 급유2회와 정상 종료까지 통과했다. 같은 초기 데이터의 기능 추적이며 결정적 스케줄 재현·전체 운영/장기·렌더 FPS 증거는 아니다. 기존 초기 소등 실패를 지우거나 준비/관측 기한을 늘리지 않는다.

B489의 기존 HAUL_ROUTE_LOOKUP_CHECK 선택 검사는 실제 물리 재고를 넣은 다중 창고의 거리·포화·이용률/ID 동점·만원 거절/취소와 도달 불가를 포함한다. 같은 비간섭 운영 프로필의 r1137과 단일3x 원시 프로필의 r1138은 정상 종료했다. 새 DistancePruned 표식은 실제 생략된 수용량 검사만 관측한다. 이 조건은 창고 선택 정책이나 게임 통과 수치를 바꾸지 않는다.

현재 전체 Player는 같은 빌드 명령으로 만든 build-r1140의 비개발 Mono/Unity6000.3.28f1 산출물이다. build-r1139의 CS0117 세 곳은 운영 진단의 Editor-only 식사 관측 훅이 Player에 포함된 문제였고, 필드·설치·정리의 컴파일 경계를 맞췄다. build-r1140은 Succeeded/오류0·전체 빌드186.000초이며 ProjectSettings.asset 원본 바이트가 유지됐다. 경고1개는 기존 CharacterAcquiredTraitInferenceService.cs의 반환문 뒤 도달 불가 코드(CS0162)다. 컴파일 성공을 정상 모델/성장이나 실제 렌더/FPS 통과로 세지 않는다.

기존 player-r657의 render-smoke-result는 명시적 카메라 완료1회, 자동120프레임의 완료0회, 유효 GPU 타이밍0회다. render-smoke.png에서는 실제 던전·건물·주민이 보인다. 이 수동 장면 렌더와 자동 프레임/출력 검증을 구분하며 다음은 자동 루프가 진행되지 않는 경로를 좁힌다. 현재 Player의 실제 운영/렌더 검증은 아직 실행하지 않았다.

B490의 현재 RenderSmoke는 기존 `DUNGEONSTORY_AUDIT_RENDER_SMOKE=1` 프로필에서 자기 PID native 창·PostLateUpdate 구성·BeforeRender/Canvas/context 호출을 관측한다. `render-smoke-window-before.json`/`render-smoke-window-after.json`과 state/result를 함께 읽는다. WinSta0나 검증용 desktop 이외에서는 native 창 관측을 거절한다. 자동 카메라0회이면 결과를 보존한 뒤 실패한다. 자동 렌더가 실제 발생했을 때만 별도 automatic PNG를 만든다. 이 진단은 최종 FPS 측정이 아니다.

r1141의 진단 빌드 뒤 player-r1142가 가시성false/clientQHD·자동카메라0을 재현했다. r1143에서 만든 표시 실험은 player-r1144에서 자기 창만 SetWindowPos(NOMOVE/NOSIZE/NOZORDER/NOACTIVATE/SHOWWINDOW/NOOWNERZORDER/ASYNC)로 요청했다. [공식 플래그 의미](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos)를 따랐고, OS가 요청을 수락해도 WS_VISIBLE1·IsWindowVisible false·자동0은 바뀌지 않았다. 사용자 데스크톱 전환·입력·상호작용 폴백은 실행하지 않았다. 해당 옵션은 최종 소스에서 제거했고 `b490-visibility-trial-source.cs.txt`와 실패 기록을 보존했다.

OS 창만 사용하는 probe-r1146은 현재 런처 컴파일·순수 검사·비대화형 창 생성/종료를 모두 종료0으로 통과했다. Unity는 실행하지 않았다. 같은 UI 제한255에서 프로브 창의 상위 창은 style86000000·IsWindowVisible false이며 WS_VISIBLE가 없었다. 프로브 창 자체는 숨김 시작 정책으로 style04C00000이었다. 이 관측은 격리 환경의 상위 창 가시성 제약을 확인하며, 자동 렌더 중단의 직접 원인은 일반 데스크톱 대조 없이 확정하지 않는다. 관측용 P/Invoke와 WS_EX_NOACTIVATE만 추가했고 station/desktop·job 제한과 입력 금지는 유지했다.

현재 최종 진단 Player는 build-r1145의 비개발 Mono/scriptsOnly 산출물이며 seed는 성공한 전체 build-r1140이다. 새 직렬화/콘텐츠 변경 없이 C#만 빌드했다. 세 빌드r1141/r1143/r1145는 각각117.874/126.731/124.681초·오류0이고, 설정 원본 바이트가 유지됐다. 현재 소스의 읽기 전용 진단 빌드와 두 native 실패 관측을 구분한다. 같은 격리 시험을 원인 변화 없이 반복하지 않는다. [AGENTS.md](../../AGENTS.md)의 비대화형 station/desktop 요구와 사용자 데스크톱 폴백 금지는 계속 적용된다. 이를 벗어나는 실제 표시 성능 검증은 사용자에게 해당 실행의 예외 승인을 받아야 한다.


B491의 실제 표시 기준선은 사용자가 이번 최적화에 컴퓨터 사용을 허용한 뒤 별도로 실행했다. 기본 격리 런처를 완화하지 않았다. 로컬 QA helper는 WinSta0/Default의 자기 desktop을 확인한 뒤 준비된 build-r1145 Player를 QHD로 시작했고, 저장·설정은 player-r1148/unity-evidence/persistent-data에 격리했다. 가용RAM2GiB 시작/1GiB2초/512MiB 즉시 중단과900초 한정을 적용하며 자기 Player만 관리했다. `computer-use`로 실제 창과 준비 화면을 확인했고, 이후1/3/4배속 측정에는 입력을 보내지 않았다. helper의 창이 없다는 launch_app 결과는 실제 Player의 종료를 뜻하지 않았으며, 생성된 PID29856/helper44640과 실제 창을 확인해 중복 실행하지 않았다. 두 프로세스는 모두 종료됐다.

player-r1148은 자동 카메라2224/830/619회와 실제 GPU 타이밍을 수집했다. 전체 exit2이며4배속 전체 조명 소등·배속 미달/프레임 목표 미달과 요청/종료 오류가 남았다. 최소 가용RAM8364736512B·보호 중단none이었다. 최종FPS/운영 PASS로 보고하지 않는다. 기존 격리용 요약의 표시 여부 고정 필드와 실제 desktop 증거가 다르므로 이번 자료는 desktop-context·자동카운터·PNG와 함께 읽는다. 원시 파일을 사후 수정하지 않는다.


B492의 Player 진단은 phase 종료의 기존60명 기록에 `routineAdmissionNeed`/값/복귀선·FUN/MOOD·`scoringPending`/`pathDeferred`/거절 사유를 함께 남긴다. `pending` 문자열은 원래 공통 런타임 getter를 사용하며 Player에서도 출력한다. 렌더 요약은 표시 여부 고정 필드 대신 실제 자기 `desktopContext.station`/`desktop`을 기록한다. 이 메타데이터 수정은 build-r1149와 실제 player-r1150/r1151에서 확인했다. 표시·최종 성능 판정은 실제 창/자동카메라/GPU/PNG와 함께 확인한다.

자가관리와 유휴를 구분하려면 기존 `DUNGEONSTORY_AUDIT_OPERATIONAL_WATER_WORKER_TRACE=1`을 사용한다. 이 옵션은 원래 DrawWater가 허용된 작업자의 실제 primitive/AI/방문/서비스/급수 완료 이벤트를 기록하고, 전체 cohort 파일에는 공통 외부 행동 소유권을 추가한다. r1151에서2명/35개 이벤트를 확인했다. 일반 bestAction이 없어도 외부 관리자가 실행하는 식사/세척이 있을 수 있으며, 남은 continuation 문자열만으로 현재 후보 계산이 막혔다고 단정하지 않는다. 물 소실 실패 시 실제 재고 조회가 포함될 수 있는 원인 조사 옵션이며 순수 FPS A/B 입력으로 사용하지 않는다.

r1152는 기존 서비스 흐름의 `DUNGEONSTORY_AUDIT_OPERATIONAL_SERVICE_FLOW_PRIMITIVE_WORK_RECOVERY_CHECK=1`에서 원본 음수 자격 실패를 재현했다. 수정 뒤 r1153은 같은 표적과 실제 AI 음수/물1개 소비/작업 진입 및 기존 회복9항목을 통과했다. r1154 실제300명 운영은1배속 초기 생산 무진척으로 FAIL이다. 현재 음수 Runtime 수정은 Editor 실행으로 확인했으며 build-r1149/player-r1150/r1151에 포함된 것으로 보고하지 않는다.

- Persona admission 표적 검증: `-Mode play -SerializedStartup -ExecuteMethod PersonaAdmissionDebugScenarios.RequestForBatch`. 격리된 빈 씬의 실제 캐릭터 OnEnable·코루틴으로 접수 대기, 중복 방지, 비활성/복원 취소, host/model 실패와 총 대기열 한도 내 일반 응답 자리 확보를 검사한다. 모델을 호출하지 않는 통제 검사이며 실제 저장 복원·모델 생성 결과는 별도 Player에서 확인한다.

- 사망·전체 저장 표적 검증: `-Mode play -SerializedStartup -TerminalDeathSave -ExecuteMethod DungeonFullWorldRoundTripPlayModeFacade.RequestIsolatedBatch`. 기존 격리 런처의 import worker1·Bee1·server GC 비활성 시작 옵션을 사용한다. 기본 병렬 시작1390/1391은 실제 가용 RAM 고갈로 중단됐고, 이 옵션의1393은 사망 후 건강 기록 정리·치료 거래 재처리·전체 복원·최종 비동기 자동저장 검사를 통과했다. 자동저장은 두 프레임 같은 고정 대기 대신 실제 슬롯 저장 완료를 기다리며, 제한 시간과 실패 판정은 유지한다. 런처 순수 guard191건과 각 실행의 격리 프로브를 확인했다.

- 연료 열원 작성·검증: `-Mode edit -SerializedStartup -ExecuteMethod EnvironmentalFieldDebugScenarios.SynchronizeFuelHeatAndVerifyForBatch`. 화덕D01·그릴D02·화로E02의 열원 모듈만 Editor API로 갱신하고 실제 에셋·환경 adapter의 연료/온도/상태/복원 경계를 검사한다. 출력은 격리 evidence의 `authored-fuel-heat-report.txt`다. edit1394에서 통과했으며 실제 주민 피난·도시 운영·렌더 성능과 구분한다. 이 entry는 에셋 작성도 수행하므로 읽기 전용 검사로 사용하지 않는다.

- 피난 이동 검증: `-Mode play -SerializedStartup -ExecuteMethod MovementOwnershipDebugScenarios.RequestEnvironmentalShelterForBatch`. 실제 GameplayScene의 actor와 환경 정책을 사용하고, 한랭/독성 공기 입력을 통제해 루트 선택·도착·취소·경로 부재·기존 이동 보호를 검사한다. 작업 환경 중단 검사와 종료 재계획 후 피난 연결도 포함한다. 결과는 실행 출력 디렉터리 바로 아래 `environment-shelter-report.txt`이며 play1397에서 통과했다. 전체 생산 작업, 자연 도시 운영이나 FPS 검사로 대신하지 않는다.
