# asmdef와 생성·표시 책임 정리

2026-12-09 경계 검토에서 확인한 정리 항목을 반영했다. 게임 규칙과 저장 DTO는 변경하지 않았다.

## Editor 도구와 검증

에셋 작성·Inspector·가져오기는 `World.Editor`, 실행 fixture·내부 구현 검사는 `World.Verification.Editor`가 맡는다. 기존 검증 C# 148개와 `.meta`를 함께 옮겼고 namespace와 실행 진입점은 유지했다.

도구에서 테스트 참조와 `TestAssemblies` 설정을 제거했다. Facilities·Workforce의 Editor 조건부 friend 대상도 Verification으로 제한했다. 공개 계약 테스트에는 friend 권한이 없다. 도구가 검증을 호출하던 혼합 명령은 `WorldAuthoringVerification`으로 옮겨 작성 명령을 먼저 실행하고 검증을 이어가게 했다. 격리 런처의 허용 진입점도 함께 변경했다.

분리 과정에서 드러난 실제 작성 의존성은 불변 시설 SO 5종과 `FacilityEmissionTrigger`의 공개 작성 계약으로 해결했다. 가변 시설 구현과 상태 변경은 계속 internal이다. 구형 포탑 센서 마이그레이션은 기존 SerializedObject 필드를 읽는다.

## 월드 생성

`Composition/LocalWorldFactory`가 생성 크기 검증, 지역 셀 구성, 자연 물·자원 입력, 옛 임베디드 식탁 정의와 최초 외기를 조립한다. `GridDefinitionSO`는 기존 직렬화 필드·외형 참조를 보존하고 입력을 변환해 팩토리를 호출한다.

`LocalTerrainProfileSO`는 Composition으로 옮겼다. 원본 GUID·namespace를 유지하고 이전 어셈블리를 `MovedFrom`에 명시했다. Composition은 Presentation을 참조하지 않는다. 기존 저장 복원은 저장된 지형을 읽으며 생성기를 재실행하지 않는다.

고정 지역 입력과 시드 지형 입력은 같은 팩토리의 생성 경로를 사용한다. 새 지형 콘텐츠는 기존 생성 SO에서 설정하며 카메라·외형 클래스에 생성 규칙을 추가하지 않는다.

## 지형 표시

`DungeonTerrainView`는 갱신 순서와 공통 표시 수명을 조정한다. 건축 경계의 벽·바닥·문·계단·벽지는 `DungeonBuildingBoundaryView`, 자연 암반·동굴 배경·단면은 `DungeonCaveTerrainView`가 맡는다. 원본 픽셀 절단·변환·해제는 `DungeonTerrainSprites`로 공유한다.

각 표시 객체가 자기 캐시와 생성 자원을 해제한다. 기울기 절단 복구·재적용, 강수 경계 무효화, 복도 타일 순서를 유지했다. 세 클래스는 Presentation 내부 구현이며 새 렌더링 asmdef를 만들지 않았다.

## 아트 가져오기

`NativePixelAtlasImporter`가 Point·무압축·FullRect·PPU·슬라이스와 기존 spriteID/fileID 보존을 처리한다. 시설과 기존 환경 도구가 같은 경로를 사용한다. 입력 파일·중복 이름·사각형 범위를 먼저 검사한다.

`Install Pixel Environment`는 최신 시설 명세를 선택 적용한다. 옛 명세로 카탈로그 전체를 덮어쓰던 경로를 제거했다. 지형·나무·작물 설치는 별도 `Install Terrain Artwork` 명령으로 남겼다. 문·침대 이불·배경의 개별 명령도 유지한다.

Unity import 도중 발생한 예외는 호출자에게 전달한다. 여러 에셋 import 전체의 원자적 롤백은 제공하지 않는다.

## 의존 방향

```mermaid
flowchart TD
    Verification[Verification.Editor] --> Tools[Editor 에셋 도구]
    Verification --> Contracts[Contracts.Tests 공개 계약]
    Verification --> Presentation[Presentation]
    Verification --> Domain[도메인 공개 계약]
    Tools --> Presentation
    Tools --> Composition[Composition / LocalWorldFactory]
    Presentation --> Composition
    Presentation --> Domain
    Composition --> Terrain[TerrainGeneration]
    Composition --> Domain
    View[DungeonTerrainView] --> Building[DungeonBuildingBoundaryView]
    View --> Cave[DungeonCaveTerrainView]
    Building --> Sprites[DungeonTerrainSprites]
    Cave --> Sprites
```

최종 World asmdef는 61개이며 직접 World 참조는 458개다. 검증 어셈블리가 분리되면서 검증에 필요한 참조가 별도 집계됐다. 순환, 런타임의 Editor·테스트 역참조는 모두 0이다. 참조 개수 감소나 실행 성능 향상을 주장하는 변경은 아니다.

## Unity에서 확인한 범위

최종 `BoundaryRefactor/play-07`에서 현재 소스 import·컴파일과 Play가 종료 코드 0으로 끝났다.

- 실제 로드된 어셈블리의 도구·검증 소유권, friend 범위와 Composition의 Presentation 비참조를 검사했다.
- friend 없는 공개 생성 계약 3건을 실행했다. 입력 복사, 잘못된 지역 거절 후 재시도, 미등록 식탁 자재 거절을 확인했다.
- 아트 설치와 반복 적용 전후의 전체 시설 카탈로그 직렬화 값 및 GUID/fileID 참조가 유지됐다.
- 실제 새 Demo에서 비교용 시설 배치, 가로·세로 겹침 거절, 현재 저장 복원을 확인했다. 좌·우·T 지붕 접합과 지붕 제거·복구도 확인했다.
- 정리 전 `RoofJunction/play-02/grid-state.json`을 복원해 셀·경계·시설·재고·식품 상태·물량·개별 물품·예약·욕구·신체를 비교했다.
- 복원한 주민에게 실제 이동 명령을 내려 도착을 확인한 뒤 다시 저장·복원했다. 좌표를 직접 덮어쓰지 않았다.

실제 화면은 통제 비교 배치다. 주민이 건설부터 운영까지 진행하는 영상은 이번에 재촬영하지 않았다. 지상 지형·시설·접합을 확인했으며, 밝힌 지하 동굴과 모든 문·계단 상태 조합을 별도로 재실행하지 않았다. Release QHD·GC 성능도 이번 구조 정리에서는 재측정하지 않았다.

이 변경은 새 게임 사건을 만들지 않으므로 주민 활동 기록을 추가하지 않는다. 기존 상태 변경과 사건 생산자는 유지한다.

증거와 재시도 내역은 `Artifacts/QA/Runs/2026-12/BoundaryRefactor/REPORT.md`, 최종 화면·이동 GIF와 로그는 그 아래 `play-07/`에 있다.
