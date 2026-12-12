# 현재 종족 원화 연결 (2026-12-11)

## 반영 범위

인간·수인 남녀의 기존 form/GUID를 유지하고, 악마·고블린 남녀를 기존 인간 신체 계획과 렌더 리그에 연결했다. 슬라임 성체 남녀는 여성95와 남성106으로 분리했다. 유년89는 기존 성장 단계/신체를 유지한다. 총12스타일이며, 남성106 slim3종은 원본 보관만 하고 이번 기본 외형에는 사용하지 않았다.

- 여성 인간94 / 수인94 몸 + 기존 수인 머리·꼬리 보존
- 남성 인간106 공용 머리 +96 몸 / 수인96
- 악마 여성103(최신 뿔 부착), 남성106(눈 수정)
- 고블린 여성104, 남성106
- 슬라임 여성 최신95 native, 남성106, 유년89

원본은 `Z:/01_Project/01_Aseprite/작업물_모음`에서 읽기 전용으로 복사했다. `Tools/Art/import_current_species.py`가 `Assets/Art/Characters/CurrentSpecies/manifest.json`과 레이어를 준비하고, Unity 메뉴 **DungeonStory/Art/Connect Current Species Artwork**가 SO 참조를 갱신한다. 이전 CurrentCharacterBody/SlimeSpecies 명령도 현재 manifest가 있으면 이 importer를 사용한다.

## 흑백과 염색

기존 SlimeSpeciesAuthoring.WritePixels가 흑백 원본을 읽고도 팔레트6번(파랑)으로 먼저 칠해 저장했다. 기존 파일이 있으면 갱신을 생략했다. 현재 외형은 새 경로의 중성 회색 RGBA와 명시적 data 텍스처를 참조한다. 원색(-1)은 회색이며 material4와 tone0~2가 기존 CharacterDyes.Hair(슬라임의 표시명은 몸빛) 행을 피부·머리에 함께 적용한다. 눈은 원본의 고정색을 보존했다. 남성106은 원래16색 슬라임 염색표가 없으므로 원본 피부 명암을3tone 데이터로 대응했다. 고정 잉크/광택과 원색 명암은 별도로 유지한다.

LayeredCharacter 셰이더의 고정 청록색 반사광도 원래 몸색과 중성 흰색을 따라가도록 바꿨다. 액체 움직임·반사·기포·반투명과 소화 효과는 기존 경로를 유지한다. 보존된 기존 저장에서 플레이어가 선택한 몸빛은 유지되며, 원색을 선택하면 현재 흑백 원본이 보인다.

여성95 native는 과거 Parts/Body.png와9픽셀(알파2/색7)이 달랐다. 최신 native를 추출해 반영했다. 발밑 긴 젤 선과 허리 명암은 실제 visible Body 레이어에 있어 보존했다. 자동으로 reference/hidden 레이어를 넣은 결과가 아니다.

## 연결과 설계 검토

- SO: 종족·form·레이어·의복 참조. Runtime: 기존 Appearance/Equipment/Actors가 개체 상태를 소유한다. importer는 살아 있는 인물·장비·염색이나 저장 DTO를 덮어쓰지 않는다.
- 새 종족도 기존 `CharacterSpeciesSO`, `CharacterVisualStyleSO`, 월드 카탈로그, 리그·조합기를 사용한다. 새 asmdef, 런타임 종족 분기나 별도 장비 원장은 없다.
- 기존 의복 레이어 SO의 순서를 신발20→바지21→셔츠22로 교정했다. 원화처럼 바지 위로 셔츠가 오며 갑옷30/겉옷40과의 관계를 유지한다. 새 시각 전용 순서를 이중 관리하지 않는다.
- 가져오기 manifest는 타입/텍스처 역할·참조를 확인하고 원본을 보존한다. 스타일 복제로 기존 젖음·누락 신체 영역·장비 피팅을 유지하며, 준비된 상의·바지·신발 레이어만 교체한다. 전체 무구·투구 피팅의 새 승인을 뜻하지 않는다.
- 표시 연결을 바꿨으며 새로운 주민 행동·활동 기록은 추가하지 않았다. 원래의 장비·외형·저장 명령을 사용한다.

## 확인한 결과

QA: `Artifacts/QA/Runs/2026-12/CurrentSpecies/verify-01`.

- 현재 C# 컴파일 및 셰이더 오류 없음.
- Aseprite native15개 보존·레이어 재합성 검사. 기본 의상 순서에 맞춘 대표6원본 합성이 변경0픽셀. Runtime12개128²/이진 알파/팔레트·data 범위 검사 결과는 `Assets/Art/Characters/CurrentSpecies/validation.json`.
- 실제 Play의 기존 CharacterAppearanceComposer/CharacterSpriteBatch로 다섯 종족 남녀10인과 각4장비를 렌더했다. 원색 회색 슬라임 및 몸빛3/10을 확인했다.
- 공개 염색 명령이 실제 합성 피부·머리를 바꾸고, JSON 복원 후10인의 종족·form·염색과 착용 실물 ID가 유지됐다. 원색/두 색의 합성 차이도 검사했다.
- 전체 화면 운영·새 장비 전수 피팅·전체 Player 성능/GC는 이번 시각 묶음에서 측정하지 않았다. 실제 캡처는 통제된 Play 렌더이며 장시간 AI 플레이 GIF와 구분한다.

`current-species-game.png`는 실제 렌더의 여백만 잘라 남녀 두 행을 이어 붙였다. 왼쪽부터 인간·수인·슬라임·악마·고블린이다. 픽셀 리샘플링은 하지 않았다.
