# asmdef 경계 검토 — 2026-12-09

> 이 문서는 변경 전 조사 기록이다. 아래 정리 제안은 같은 날 구현·Unity 검증을 마쳤다. 현재 책임과 확인 범위는 [정리 결과](asmdef-boundary-refactor-20261209.md)를 따른다. 옮긴 검증 소스는 `Assets/Scripts/World/Verification/Editor`에 있다.

## 검토 범위와 결론

새 World 아래 asmdef **60개**, 이들 사이의 직접 참조 **401개**, asmref **4개**를 정적으로 확인했다. 순환 탐색은 Assets에서 이름/GUID로 해석한 어셈블리를 따라갔다. 최근 시설·지형·Editor 코드와 생성/정의 소유 경계는 원본 C#까지 확인했다. 게임 전체의 모든 호출과 상태 변경을 의미 분석한 전수 감사는 아니다.

- 해석한 그래프의 순환 참조: 0.
- World 런타임 asmdef에서 Editor 전용 asmdef 또는 테스트 어셈블리로 향하는 직접 참조: 0.
- World 안에서 Presentation을 참조하는 어셈블리: Editor만 해당.
- asmref 4개는 모두 실제 소유 어셈블리로 해석됐다.

이번에는 코드·asmdef·에셋을 변경하거나 Unity를 실행하지 않았다. 위 결과는 정적 조사이며 새로운 컴파일/실행 PASS를 뜻하지 않는다. 조사 스크립트와 그래프는 `Artifacts/QA/Runs/2026-12/AsmdefReview/`에 보존했다.

## 실제 소유 경계

| 원본 위치 | 컴파일 어셈블리 | 확인한 책임 |
|---|---|---|
| Presentation/DungeonTerrainView, FacilitySpriteView | World.Presentation | 타일·표시 캐시·레이어·렌더 수명 |
| Authoring/GridDefinitionSO | World.Presentation (`.asmref`) | 외형 참조와 지형 생성/새 월드 생성 진입점이 동거 |
| Content/Facilities/FacilityBlueprintSO | World.Facilities (`.asmref`) | 시설 불변 정의를 기존 FacilityDefinition으로 등록 |
| Content/Shared/WorldSiteArtSO | World.ContentDefinitions | 여러 모듈이 공유하는 외형 정의, 가변 렌더 캐시 없음 |
| Composition/WorldContentCatalogSO, GridWorld | World.Composition | 월드 조립과 도메인 연결 |
| Editor/FacilityGridAuthoring, PixelEnvironmentAuthoring | World.Editor | Inspector 직렬화/에셋 가져오기·작성 |
| Editor/GridSandboxVerification 및 Editor 내 테스트 | World.Editor | 실제 실행 fixture·화면 검사·내부 구현 검사 |
| Tests/WorldContracts | World.Contracts.Tests | friend 권한을 받지 않는 공개 계약 검사 |

폴더·namespace와 실제 컴파일 소유자를 구분해야 한다. Facilities의 namespace가 Industry이고 Content/Facilities의 namespace가 Content여도 둘은 같은 어셈블리다. Environment와 Navigation도 각각 Grid의 asmref다.

## 정리할 부분

### 1. 우선: Editor 도구와 검증의 권한 분리

[Editor asmdef](../../Assets/Scripts/World/Editor/DungeonStory.World.Editor.asmdef)는 에셋 도구와 검증을 함께 컴파일하고 `TestAssemblies` 및 공개 계약 테스트 3종을 참조한다. Editor 바로 아래 C# 중 `NUnit.Framework`를 사용하는 파일은 130개다. 이 숫자는 조사한 소스 범위이며 게임 실행 클래스 수가 아니다.

[FacilitySystem.cs:11](../../Assets/Scripts/World/Industry/FacilitySystem.cs#L11)과 [WorkforceSimulation.cs:12](../../Assets/Scripts/World/Construction/WorkforceSimulation.cs#L12)는 `UNITY_EDITOR`에서 `World.Editor` 전체에 internal 접근을 허용한다. 실제 [MaterialTransportTests.cs:13](../../Assets/Scripts/World/Editor/MaterialTransportTests.cs#L13)는 내부 FacilityNode를 얻어 재고를 조회한다.

Player에 Editor 참조가 새는 문제는 발견하지 못했다. 다만 에셋 작성 도구도 검증용 내부 권한을 공유하고, 내부 구현에 의존하는 검사와 공개 계약 검사의 경계가 한 Editor 어셈블리 안에서 흐려진다.

권장 구조:

- `World.Editor`: 에셋 작성·Inspector·가져오기 도구. 테스트/QA 어셈블리 참조를 제거한다.
- `World.Verification.Editor`(제안): 실행 검증과 내부 구현 테스트. 필요한 경우에만 조건부 friend 권한을 이 어셈블리에 한정한다.
- `World.Contracts.Tests`: 현재처럼 friend 없이 공개 API 검사를 유지한다.
- 검증이 에셋 작성 도구를 호출할 수는 있으나, 도구가 검증을 역참조하면 안 된다.

분리 전에 실제 도구→테스트 호출을 찾아 옮겨야 한다. 파일을 옮긴다는 이유로 테스트용 public setter나 추가 friend 권한을 만들지 않는다. 에셋 도구의 UnityEngine.Object 참조 편집은 기존 SerializedObject 경로를 공유한다.

### 2. 후속: Presentation 안의 새 월드 생성 절차

[GridDefinitionSO.cs:34](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L34)는 월드 카탈로그와 캐릭터 외형·VFX를 함께 참조한다. [생성 경로](../../Assets/Scripts/World/Authoring/GridDefinitionSO.cs#L84)는 지형 생성 결과를 물/자원 초기 입력으로 변환하고 `content.CreateNewGame`을 호출한다.

Presentation에는 외부 참조 55개(그중 World 48개), Composition에는 World 참조 53개가 있다. 참조 개수 자체는 위반이 아니다. 조립부가 여러 도메인을 연결하는 것도 정상이다. 여기서 정리할 근거는 새 게임 입력/생성 절차와 렌더링 구현이 같은 컴파일 경계에 있다는 점이다.

생성 입력과 실행 절차는 Composition의 전용 생성 조립 경로로 추출하고, Presentation에는 외형·카메라·화면 선택과 요청 전달을 남기는 방향이 맞다. `GridDefinitionSO`는 CharacterAppearanceCatalogSO 등 Presentation 타입을 직접 참조하므로 파일 전체를 Composition으로 이동하면 역참조가 생긴다. 기존 직렬화 필드·GUID와 생성 동작을 보존하면서 책임을 추출해야 한다. 어셈블리 소유자를 고정한 GridCoreTests의 기대도 해당 계약 변경에 맞춰 함께 검토해야 한다.

### 3. 지형 표시 객체 분리는 기존 Presentation 내부에서

[DungeonTerrainView.cs](../../Assets/Scripts/World/Presentation/DungeonTerrainView.cs)의 벽/지붕 접합, 문, 동굴 단면은 내부 객체로 나눌 수 있다. 각 객체는 자신의 타일/캐시와 해제 수명을 소유하고, 상위 View는 경계 변경과 표시 갱신을 전달한다.

이 분리만을 위해 asmdef를 늘릴 근거는 아직 없다. 우선 `internal` 객체로 책임을 정리한다. 별도 렌더링 어셈블리가 필요해질 때 실제 입력 계약과 금지할 접근을 정한다. 도메인이 타일 그리기나 캐시를 역참조하지 않도록 현재 방향을 유지한다.

## 유지할 경계

- 시설 SO가 Facilities와 같은 어셈블리에 있는 구조는 현재 정의/실행 소유권 계약에 맞는다. 제작법·재고 상태를 Presentation으로 옮길 이유가 없다.
- `*.Authoring` 이름만 보고 Editor 전용으로 분류하면 안 된다. Fire.Authoring, Construction.Authoring 등은 Player에서도 SO를 불변 정의로 컴파일하는 런타임 어셈블리다.
- 시설 외형 카탈로그를 공용 ContentDefinitions로 통째로 옮기면 Facilities 참조가 필요해져 기존 Facilities→ContentDefinitions와 충돌할 수 있다. 단순 이동으로 해결하지 않는다.
- World.Contracts.Tests에 friend 권한은 선언돼 있지 않다. Editor 내부 구현 검사가 이 공개 계약 검사를 대신하지 않게 유지한다.

## 권장 의존 방향

아래는 **정리 후 제안**이며 현재 asmdef를 변경한 결과가 아니다.

```mermaid
flowchart TD
    Verification[World.Verification.Editor 제안] --> Editor[World.Editor 에셋 도구]
    Verification --> Contracts[World.Contracts.Tests 공개 계약]
    Verification --> Presentation[World.Presentation 화면과 렌더링]
    Verification --> Domain[World 도메인 모듈]
    Editor --> Presentation
    Editor --> Composition[World.Composition 생성과 조립]
    Presentation --> Composition
    Presentation --> Domain
    Composition --> Domain
    Domain --> Shared[World.Grid 및 공유 정의]
```

내부 검증이 필요한 경우 도메인의 조건부 friend 대상은 Verification에만 둔다. 도메인의 Presentation/Editor 역참조와 Contracts.Tests friend 허용은 계속 금지한다.

## 다음 정리 순서

1. 아트 가져오기 공통 코드와 최신 카탈로그 적용 경로를 Editor 안에서 통합한다.
2. Editor 에셋 도구와 검증을 별도 asmdef로 분리하고 내부 권한을 좁힌다.
3. 지형 표시 객체를 Presentation 내부에서 나눈다.
4. 새 월드 생성 절차의 추출은 별도 묶음으로 수행한다. 기존 SO·생성 결과·저장/시작 경로의 영향을 확인한다.

이번 검토는 정리 필요성을 판단한 것이다. 분리 구현·새 컴파일·Unity 회귀 검증은 아직 수행하지 않았다. 게임 상태를 바꾸지 않았으므로 주민 활동 기록 대상도 없다.
