# 임시 스프라이트 목록

2026-12-18 기준. 새 월드에서 다른 대상의 그림을 빌려 쓰는 사례와 `Assets/Images/Placeholders`의 P1 파일을 구분했다. **대용**은 연결된 그림과 대상의 용도가 다른 경우다. **공유**는 여러 대상이 같은 그림을 쓰고 있어 전용 그림이 필요한지 검토할 항목이다. **미연결**은 원화가 있지만 해당 용도의 목록에 들어 있지 않은 경우다.

## 데모에서 먼저 확인할 그림

| 대상 | 현재 연결 | 교체할 때 확인할 범위 |
|---|---|---|
| [염색대](../Assets/Settings/World/Demo/Dye%20workbench.asset) | 대용. 장식품 작업대의 본체 그림을 공유한다. | [시설 그림 목록](../Assets/Resources/FacilityArtCatalog.asset)에서 염색대 본체만 교체한다. 가로 3칸, 높이 2칸과 바닥 기준점을 유지한다. |
| [야생 물고기](../Assets/Settings/World/Demo/SurfaceLife/Swimming%20fish.asset) | [river-trout.png](../Assets/Art/Environment/SurfaceLife/river-trout.png) · 42×20px | base32 임시 원화. 유영과 낚시터 회수 연출에 같은 그림을 쓴다. 오른쪽을 향한 원화의 입은 왼쪽 아래 기준 (41.5, 9.5)px이다. 교체 시 [시설 그림 목록](../Assets/Resources/FacilityArtCatalog.asset)의 입 좌표도 맞춘다. |
| [낚시터](../Assets/Settings/World/Demo/SurfaceLife/Fishing%20stand.asset) | [fishing-stand.png](../Assets/Art/Environment/SurfaceLife/fishing-stand.png) · 64×64px | base32 임시 원화. 물가에 맞춰 좌우로 반전한다. 낚싯대 끝 좌표는 원본 왼쪽 아래 기준 (56.5, 58.5)px이다. [생성 도구](../tools/Art/draw_river_fishing.py) |
| [낚시찌](../Assets/Resources/FacilityArtCatalog.asset) | [fishing-float.png](../Assets/Art/Environment/SurfaceLife/fishing-float.png) · 11×15px | base32 임시 원화. 낚시터와 분리해 투척과 착수, 수면 위 움직임, 회수에 사용한다. |
| [석재절단기](../Assets/Settings/World/Demo/CoreResearch/Stonecutter.asset) | 대용 · [대장간 숫돌](../Assets/Settings/World/VisualOverhaulDecor/decor_grindstone.asset)의 [grindstone.png](../Assets/Art/Environment/VisualOverhaulDecor/grindstone.png) | [시설 그림 목록](../Assets/Resources/FacilityArtCatalog.asset)에서 석재절단기 본체만 분리한다. 2×2칸 설치 영역과 현재 32px/칸 설정을 함께 확인한다. |
| [암반 핵 파편](../Assets/Settings/World/Demo/CoreResearch/Core%20fragment.asset) | 대용 · [광석 그림](../Assets/Settings/World/SandboxContent/Ore%20symbol.asset) | [채취 전 원천](../Assets/Settings/World/Demo/CoreResearch/Core%20fragment%20source.asset)과 채취 후 바닥·운반 그림을 모두 확인한다. 철광석과 구별해야 한다. |
| [이동식 사다리](../Assets/Settings/World/Demo/FieldEquipment/Field%20ladder.asset) | 대용 · [목재 묶음](../Assets/Settings/World/SandboxContent/Timber%20symbol.asset) | 바닥과 운반 중인 물품을 구분한다. 설치된 사다리 그림은 별도다. |
| [밧줄](../Assets/Settings/World/Demo/FieldEquipment/Field%20rope.asset) | 대용 · [공용 포장](../Assets/Settings/World/WorldProps/Package.asset) | 운반용 밧줄과 설치된 밧줄을 구분한다. |
| [다듬은 석재](../Assets/Settings/World/SandboxContent/Dressed%20stone.asset) · [던전석 보강판](../Assets/Settings/World/Demo/CoreResearch/Dungeon%20stone%20plate.asset) | 대용 · 두 품목 모두 [공용 포장](../Assets/Settings/World/WorldProps/Package.asset) | 가공 후 바닥에 놓인 모습과 던전석까지 나르는 모습을 품목별로 확인한다. |

## 사냥 연출의 임시 그림

[HuntingView](../Assets/Scripts/World/Presentation/HuntingView.cs)는 96px/칸 격자에서 단궁·화살·줄작살을 픽셀 도형으로 그린다. 목재 3색, 금속 2색과 줄 색을 사용하며 주민 원화는 유지한다. 활시위 당김, 화살 비행, 줄작살 투척과 회수, 빈 작살과 성공 회수의 물보라는 실제 사냥 단계에서 읽는다. 전용 무기 원화로 교체할 때 손 부착점·표적 방향·발사/회수 시점을 보존한다.

작살에 걸린 물고기는 기존 수중 그림 한 마리를 숨기고 같은 원화 한 장을 끝점으로 옮겨 표시한다. 오른쪽을 향한 원화의 선두 입 픽셀을 부착점으로 사용한다. 다른 입 위치를 가진 전용 원화를 도입하면 이 부착점도 외형 정의로 옮긴다. [GroundHarvestView](../Assets/Scripts/World/Presentation/GroundHarvestView.cs)의 경계·위협 표식과 도주 먼지도 임시 픽셀 도형이며, 사체는 기존 동물 그림을 낮게 기울여 표시한다.

## 지상 환경

나무와 풀의 기존 연결 기록과 이번 지상 확장에 사용하는 임시 그림을 함께 관리한다. 크기나 상호작용을 검토할 때 기존 원화를 찾기 위한 목록이다. 아래 그림의 최종 교체 여부는 미정이다.

### 지상 확장 전 연결 기록

아래 표는 2026-12-17 지상 확장 전의 연결 상태다. 확장 작업의 수목 구분과 새 임시 그림은 다음 절에 기록한다.

| 대상 | 그림과 사용처 | 상태 |
|---|---|---|
| 벌목 가능한 나무 | [PixelSet](../Assets/Art/Environment/PixelSet)의 `TerrainDepth__trees__` 계열. `pine-tall`, `oak-short`, `pine-short`, `sapling`의 줄기와 잎 각 한 쌍 | [나무 외형 설정](../Assets/Settings/World/SandboxContent/Tree%20symbol.asset)에 4종 연결. [표시 코드](../Assets/Scripts/World/Presentation/GroundHarvestView.cs)는 좌표로 외형을 정하므로 목재가 많은 나무도 묘목처럼 보일 수 있다. |
| 큰 참나무·고목·그루터기 | [큰 참나무 줄기](../Assets/Art/Environment/PixelSet/TerrainDepth__trees__oak-tall-trunk.png)와 [잎](../Assets/Art/Environment/PixelSet/TerrainDepth__trees__oak-tall-crown.png), [고목](../Assets/Art/Environment/PixelSet/TerrainDepth__trees__dead-tree-trunk.png), [그루터기](../Assets/Art/Environment/PixelSet/TerrainDepth__trees__stump-trunk.png) | 미연결 · 벌목용 나무 4종에 포함되지 않는다. |
| 거목 2종 | [forest-details.png](../Assets/Art/Environment/ForestDetails/forest-details.png)의 `elder-oak`과 `high-cedar` 줄기·잎 | 미연결 · [원화 영역](../Assets/Art/Environment/ForestDetails/forest-details.json)은 각각 320×448px, 224×480px이다. 현재 64px/칸 기준으로 높이 7칸, 7.5칸에 해당한다. |
| 초지 식물과 바위 | [meadow-flora-p32.png](../Assets/Art/Environment/ForestDetails/meadow-flora-p32.png)의 클로버, 노란 꽃, 들장미, 라벤더, 고사리, 열매 덤불, 이끼 낀 돌, 붉은 버섯 | [지상 설정](../Assets/Settings/World/Demo/DemoSiteArt.asset)의 `meadowProps` 8종. [장식 타일](../Assets/Scripts/World/Presentation/SurfaceSceneryView.cs)로 그린다. 열매나 버섯이 보여도 이 타일에는 채집 기능이 없다. |
| 물가 식물 | [forest-details.png](../Assets/Art/Environment/ForestDetails/forest-details.png)의 `bank-reeds`, `fern` | `bankProps`에 연결된 장식 2종. 같은 시트의 `low-shrub`과 `moss-stones`는 이 설정의 초지·물가 목록에서 빠져 있다. |

![기존 초지 장식 원화 8종. 왼쪽부터 클로버, 노란 꽃, 들장미, 라벤더, 고사리, 열매 덤불, 이끼 낀 돌, 붉은 버섯](../Assets/Art/Environment/ForestDetails/meadow-flora-p32.png)

### 채집용 돌과 풀숲 장식 (2026-12-19)

[작은 돌](../Assets/Settings/World/SandboxContent/Rock%20symbol.asset)은 [숲 원화](../Assets/Art/Environment/ForestDetails/forest-details.png)의 `moss-stones`를 한 칸 너비로 쓴다. 원화 크기는 64×34px이다. 작은 돌과 큰 바위(`boulder`)는 모두 **채집 → 돌**로 지정한다.

[데모](../Assets/Settings/World/Demo/DemoSiteArt.asset)와 [기본 지상 설정](../Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset)의 초지 장식에선 돌만 그린 `moss-stones`와 `meadow_mossy_rock`, 풀에 바위가 섞인 `meadow_3x1_fern_moss`와 `meadow_2x1_fern_stones`를 제외했다. 남은 초지 장식은 데모 9종, 기본 설정 10종이다. 물가 식물은 기존 구성을 유지한다.

### 지상 확장의 수목 구분

[새 게임 배치 설정](../Assets/Settings/World/Demo/SurfaceLife/Habitat.asset)에서 숲과 채집물의 분포를 정한다. 벌목 대상과 배경 숲은 [다 자란 나무 6종](../Assets/Settings/World/Demo/SurfaceLife/Canopy.asset)을 공유한다. `ancient-oak`, `ancient-pine`, `elder-oak`, `high-cedar`, `oak-tall`, `pine-tall`이 여기에 들어간다. 벌목 후에는 [그루터기](../Assets/Settings/World/Demo/SurfaceLife/stump.asset)와 [묘목](../Assets/Settings/World/Demo/SurfaceLife/sapling.asset) 순으로 그림이 바뀐다.

| 그림 | 용도와 교체 주의 |
|---|---|
| 기존 `pine-tall`, `oak-short`, `pine-short`, `sapling` 줄기·잎 | 기존 수목 원화와 작은 수목의 임시 재활용 기준이다. 묘목은 기존 `sapling`을 사용한다. 성장 단계 그림을 바꿀 때 자원량·성장 상태와 표시 크기의 관계를 함께 확인한다. |
| 기존 `oak-tall`, `dead-tree`, `stump` | 기존 큰 참나무·고목 원화를 보존한다. 그루터기는 기존 `stump` 임시 그림을 재활용한다. 벌목 전 나무와 벌목 후 그루터기의 접지점이 이어지는지 확인한다. |
| `elder-oak-trunk` / `elder-oak-crown`, `high-cedar-trunk` / `high-cedar-crown` | [ForestDetails 시트](../Assets/Art/Environment/ForestDetails/forest-details.png)의 기존 대형 수목 2종. 각각 320×448px, 224×480px로 대형 숲과 원경 수목을 구성할 때 사용한다. 줄기·잎이 분리된 원화이므로 공통 발밑 기준과 레이어를 보존한다. [draw_forest_details.py](../tools/Art/draw_forest_details.py)로 그린다. |
| `ancient-oak`, `ancient-pine` | 아래 SurfaceLife 시트의 새 대형 숲·원경 수목이다. 각각 430×600px, 322×550px이며 줄기와 잎을 한 장에 그렸다. 분리형 수목 슬롯에 연결할 때 같은 그림을 줄기·잎 양쪽에 중복 표시하지 않는다. |

### SurfaceLife 임시 원화 13종

[surface-life.png](../Assets/Art/Environment/SurfaceLife/surface-life.png)는 2048×640px 투명 시트다. [surface-life.json](../Assets/Art/Environment/SurfaceLife/surface-life.json)에 각 영역을 기록했다. 좌표의 `y`는 아래 기준이고 영역 사이 간격은 4px이다. 64px/칸, 발밑 중앙을 배치 기준으로 사용한다. 모든 원화는 [Tools/Art/draw_surface_life.py](../tools/Art/draw_surface_life.py)에서 원본 크기로 그린다. 기존 이미지를 변형해 만든 그림은 없다.

| 스프라이트 이름 | 용도 | 원화 크기 | 교체할 때 확인할 범위 |
|---|---|---|---|
| `fallen-log` | 숲의 쓰러진 통나무 | 128×62px | 가로로 긴 몸통과 잘린 단면, 접지점을 유지한다. 채취 가능 여부는 연결된 콘텐츠 정의에서 확인한다. |
| `boulder` | 지상 바위와 이끼 낀 암석 | 110×95px | 그림의 높이와 실제 점유 영역을 함께 확인한다. |
| `fishing` | 이전 저장의 물가 채집 지점 | 100×48px | 뛰는 물고기·물보라·수면 파문을 함께 그렸다. 물가에 접지하고 물품 생선 아이콘과 구분한다. |
| `ruins` | 수풀에 덮인 석조 아치와 보물상자 파편 | 210×192px | 아치 안쪽의 투명 영역과 상자 위치를 보존한다. 탐색·전리품 결과와 그림만으로 표현하는 장식을 구분한다. |
| `old-camp` | 찢어진 천막과 유류품이 있는 버려진 야영지 | 158×100px | 천막·꺼진 화덕·유류품을 하나의 접지 그림으로 교체한다. |
| `berry-bush` | 붉은 열매 채집 덤불 | 88×68px | 장식용 초지 덤불과 구별하고 수확 전후 표현을 확인한다. |
| `herb` | 청록색 약용 잎과 노란 꽃이 있는 약초 | 60×52px | 일반 풀과 구별되는 잎·꽃 형태와 채집 지점의 크기를 유지한다. |
| `hive` | 짧은 고사목에 매달린 벌집 | 76×80px | 고사목과 벌집이 합쳐진 그림이다. 벌집만 별도로 추가해 중복 표시하지 않는다. |
| `hollow` | 토끼굴과 흙 둔덕 | 108×64px | 어두운 입구와 지면 경계를 유지한다. 움직이는 토끼 그림은 별도다. |
| `reed` | 물가의 부들·갈대 | 72×76px | 장식용 `bank-reeds`와 용도를 구별하고 물가 접지점을 확인한다. |
| `mushroom` | 붉은 갓 버섯 채집 지점 | 60×45px | 초지 장식 버섯 및 수확 후 물품 아이콘과 구별한다. |
| `ancient-oak` | 굵게 뒤틀린 줄기와 넓은 수관의 대형 참나무 | 430×600px | 줄기·뿌리·수관이 한 그림이다. 발밑 중앙, 큰 수관의 가림과 원경 배치를 확인한다. |
| `ancient-pine` | 층진 가지를 가진 높은 대형 소나무 | 322×550px | 줄기·뿌리·침엽 수관이 한 그림이다. 발밑 중앙과 대형 참나무 옆의 높이 차이를 확인한다. |

![SurfaceLife 임시 원화 13종. 왼쪽부터 통나무, 바위, 낚시 지점, 유적, 폐야영지, 열매 덤불, 약초, 벌집, 토끼굴, 갈대, 버섯, 대형 참나무, 대형 소나무](../Assets/Art/Environment/SurfaceLife/surface-life.png)

### 기존 그림을 빌려 쓰는 지상 콘텐츠

지상 콘텐츠를 추가하면서 빌려 쓴 그림이다. 아래 세 식품은 기존 공유 품목 집계와 별도로 기록했다.

| 대상 | 임시로 재활용하는 그림 | 교체 주의 |
|---|---|---|
| [사슴 사냥 대상](../Assets/Settings/World/Demo/SurfaceLife/deer.asset) | [forest-deer.png](../Assets/Art/Animals/forest-deer.png) | 기존 동물 그림을 사용한다. 사냥 대상·생존 상태·결과를 구별하고 이동 중 발밑 기준을 확인한다. |
| [멧돼지 사냥 대상](../Assets/Settings/World/Demo/SurfaceLife/boar.asset) | [wild-boar.png](../Assets/Art/Animals/wild-boar.png) | 기존 동물 그림을 사용한다. 대상 크기와 표시 방향을 확인한다. |
| [토끼 사냥 대상](../Assets/Settings/World/Demo/SurfaceLife/rabbit.asset) | [wild-rabbit.png](../Assets/Art/Animals/wild-rabbit.png) | 기존 동물 그림을 사용한다. `hollow` 토끼굴과 별개로 관리한다. |
| [사냥 고기](../Assets/Settings/World/Demo/SurfaceLife/game-meat.asset)·[민물고기](../Assets/Settings/World/Demo/SurfaceLife/river-fish.asset)·[야생 꿀](../Assets/Settings/World/Demo/SurfaceLife/wild-honey.asset) | [공용 식량 아이콘](../Assets/Settings/World/SandboxContent/Food%20symbol.asset) | 대용 · 세 품목의 전용 그림은 미정이다. 바닥·운반·UI 아이콘을 함께 확인하며 낚시 지점 그림을 생선 물품 그림으로 쓰지 않는다. |
| [채집용 풀](../Assets/Settings/World/SandboxContent/GrassGathering.asset) | `meadow_grass_clover` | 클로버는 풀·짚을 얻는 대상이다. 주변 들꽃 장식과 구분한다. |
| [열매를 딴 덤불](../Assets/Settings/World/Demo/SurfaceLife/bare-bush.asset) | `low-shrub` | 장식 관목과 공유한다. 열매가 다시 열리면 `berry-bush`로 바뀐다. |
| [물고기가 빠진 낚시터](../Assets/Settings/World/Demo/SurfaceLife/quiet-bank.asset) | `reed` | 이전 저장의 대기 지점에서 채집용 갈대와 공유한다. 물고기가 돌아오면 `fishing`으로 바뀐다. |
| [야생 곡식](../Assets/Settings/World/Demo/SurfaceLife/grain.asset) | 기존 밀의 다 자란 작물 그림 | 대용 · 재배 중인 밀과 야생 채집 지점의 구분을 확인한다. 기존 밀의 성장 단계 원화와 참조를 보존한다. |

## 여러 대상이 공유하는 그림

### 물품과 건설 자재

[데모 카탈로그](../Assets/Settings/World/Demo/DemoCatalog.asset)의 `items`에서 같은 바닥 그림을 참조하는 품목을 묶었다. 숫자는 아이템 정의 수다. 위의 대용 사례도 이 수에 포함된다. 착용·설치·작물 성장 그림은 별도로 관리한다.

| 바닥 그림 | 품목 수 | 사용처와 설정 |
|---|---:|---|
| [package](../Assets/Art/Items/WorldProps/world-props.png) | 65 | [공용 포장](../Assets/Settings/World/WorldProps/Package.asset) 60종에 철괴, 보강판, 다듬은 석재, 밧줄, 의약품, 탄약 등이 포함된다. 별도로 [곡물·씨앗](../Assets/Settings/World/WorldProps/616dd77e613d3ba46b83b8418e174ddc.asset) 2종, [버섯·표본](../Assets/Settings/World/WorldProps/1297f0def801da24e821e1f54cea745b.asset) 2종, [작은 목각 인형](../Assets/Settings/World/PersonalCare/Bedside%20keepsake.Attachment.asset) 1종도 같은 그림을 쓴다. |
| [equipment-bundle](../Assets/Art/Items/WorldProps/world-props.png) | 33 | 활, 석궁, 창, 투구 등 [장비 꾸러미](../Assets/Settings/World/WorldProps/Equipment%20bundle.asset) |
| [sword-3-ground](../Assets/Art/Items/Workpieces/workpieces.png) | 14 | 장검, 포획봉, 성광봉 등 [공용 검 그림](../Assets/Settings/World/WorksiteVisuals/sword%20item.asset) |
| [food-2-ground](../Assets/Art/Items/CarriedGoods/carried-goods.png) | 5 | [곡물 식사, 버섯 스튜, 보존 식량, 배급식, 스튜](../Assets/Settings/World/SandboxContent/Food%20symbol.asset) |
| [water-2-ground](../Assets/Art/Items/CarriedGoods/carried-goods.png) | 3 | [식수, 물, 원수](../Assets/Settings/World/SandboxContent/Water%20symbol.asset) |
| [ore-2-ground](../Assets/Art/Items/CarriedGoods/carried-goods.png) | 2 | [암반 핵 파편, 광석](../Assets/Settings/World/SandboxContent/Ore%20symbol.asset) |
| [wood-2-ground](../Assets/Art/Items/CarriedGoods/carried-goods.png) | 2 | [이동식 사다리, 목재](../Assets/Settings/World/SandboxContent/Timber%20symbol.asset) |
| [waste-pail](../Assets/Art/Environment/PrimitiveHygiene/waste-pail.png) | 2 | [수거 오물, 오수 슬러지](../Assets/Settings/World/PlumbedHygiene/Sealed%20waste%20cargo.asset) |

건설 현장에서는 운반 그림이 없는 자재에 [건설 자재 설정](../Assets/Settings/World/WorksiteVisuals/Construction%20materials.asset)의 `wrappedMaterial`을 쓴다. 이때 표시하는 [material-3](../Assets/Art/Items/Workpieces/workpieces.png)은 위 표의 `package`와 별개다. [자재 표시 규칙](dev/worksite-material-visuals.md)을 참고한다.

### 시설 본체

[시설 그림 목록](../Assets/Resources/FacilityArtCatalog.asset)에서 [facilities.png](../Assets/Art/Environment/FacilityGrid/facilities.png)의 같은 영역을 쓰는 쌍이다. 본체를 교체할 때 한쪽만 바꿀지 함께 바꿀지 확인한다.

| 영역 | 공유하는 시설 |
|---|---|
| `facility-grid-0` | 정수기 · 오수 처리기 |
| `facility-grid-9` | 배출구 · 처리수 배출구 |
| `facility-grid-14` | 공용 식탁 두 정의(`CommonsTable`, `DemoCommons`) |
| `facility-grid-15` | 지하수 펌프 · 취수 펌프 |
| `facility-grid-20` | 보관 창고 · 무구 거치대 |
| `facility-grid-26` | 연발 입구 함정 · 입구 함정 |
| `facility-grid-28` | 뷔페 배식대 · 무인 뷔페 |
| `facility-grid-30` | 던전석 · 던전 핵 |

## P1 플레이스홀더 이미지

[Placeholders 폴더](../Assets/Images/Placeholders)에 PNG 60개가 있다. 아래 목록은 파일 단위로 관리한다. `Defense`와 `Defense/Tactical`에는 이름이 같은 파일이 있어 경로를 함께 확인해야 한다.

| 구분 | 파일 수 | 직접 참조가 있는 PNG |
|---|---:|---|
| 시설 | 13 | 없음 |
| 방어 시설 | 12 | 없음 |
| 전술 방어 시설 | 20 | [P1 방어 시설 정의](../Assets/Resources/SO/Building/P1)에서 16개 |
| 재고 아이템 | 4 | [재고 아이템 정의](../Assets/Resources/SO/Stock/Item)에서 `item_food.png`와 `item_weapon.png` |
| 캐릭터 | 5 | 없음 |
| UI 상태 | 6 | 없음 |

직접 참조는 PNG의 Unity GUID를 기준으로 확인했다. `Assets/Resources`에서 위 18개를 참조한다. `Assets/Settings/World`, `Assets/Scripts/World`와 `Demo`, `DemoTitle`, `GridSandbox` 씬에서는 이 60개를 직접 참조하는 항목을 찾지 못했다. 간접 참조와 실행 중 로드는 이 집계에서 제외했다.

### 기존 P1 제작 기준

P1 구현에서는 최종 아트를 만들지 않고, 검증용 플레이스홀더 이미지를 사용한다.

- 기본 라벨 이미지는 흰 배경에 검은 한글로 표시한다.
- 라벨 이미지는 기능을 구분하기 위해 사용한다.
- Unity import 설정은 `Sprite`, `Single`, `Point`, `PPU 16`, 압축 없음으로 둔다.
- P1 시설, 종족, 상태 피드백을 구현할 때 아래 이미지를 우선 연결한다.
- 최종 아트가 들어오면 같은 의미의 Sprite 참조만 교체한다.

### 위치

```text
Assets/Images/Placeholders
```

### 시설

```text
Assets/Images/Placeholders/Facilities/facility_food_basic.png
Assets/Images/Placeholders/Facilities/facility_meat_restaurant.png
Assets/Images/Placeholders/Facilities/facility_general_store.png
Assets/Images/Placeholders/Facilities/facility_weapon_shop.png
Assets/Images/Placeholders/Facilities/facility_rest_room.png
Assets/Images/Placeholders/Facilities/facility_training_room.png
Assets/Images/Placeholders/Facilities/facility_research_lab.png
Assets/Images/Placeholders/Facilities/facility_mana_storage.png
Assets/Images/Placeholders/Facilities/facility_warehouse.png
Assets/Images/Placeholders/Facilities/facility_battle_dining.png
Assets/Images/Placeholders/Facilities/facility_premium_meat_restaurant.png
Assets/Images/Placeholders/Facilities/facility_battlefield_dining.png
Assets/Images/Placeholders/Facilities/facility_noble_dining.png
```

### 방어 시설

```text
Assets/Images/Placeholders/Defense/defense_spike.png
Assets/Images/Placeholders/Defense/defense_poison.png
Assets/Images/Placeholders/Defense/defense_fire.png
Assets/Images/Placeholders/Defense/defense_lightning.png
Assets/Images/Placeholders/Defense/defense_ice.png
Assets/Images/Placeholders/Defense/defense_guard_room.png
Assets/Images/Placeholders/Defense/defense_venom_spike.png
Assets/Images/Placeholders/Defense/defense_alarm_coil.png
Assets/Images/Placeholders/Defense/defense_barracks.png
Assets/Images/Placeholders/Defense/defense_corrosion_freezer.png
Assets/Images/Placeholders/Defense/defense_storm_fire.png
Assets/Images/Placeholders/Defense/defense_war_barracks.png
```

### 전술 방어 시설

| 파일 | 참조하는 P1 정의 |
|---|---|
| [defense_alarm_coil.png](../Assets/Images/Placeholders/Defense/Tactical/defense_alarm_coil.png) | [P1_AlarmCoil](../Assets/Resources/SO/Building/P1/P1_AlarmCoil.asset) |
| [defense_barracks.png](../Assets/Images/Placeholders/Defense/Tactical/defense_barracks.png) | 직접 참조 없음 |
| [defense_control_desk.png](../Assets/Images/Placeholders/Defense/Tactical/defense_control_desk.png) | [DefenseControlDesk](../Assets/Resources/SO/Building/P1/DefenseControlDesk.asset) |
| [defense_corridor_detector.png](../Assets/Images/Placeholders/Defense/Tactical/defense_corridor_detector.png) | [DefenseCorridorDetector](../Assets/Resources/SO/Building/P1/DefenseCorridorDetector.asset) |
| [defense_corrosion_freezer.png](../Assets/Images/Placeholders/Defense/Tactical/defense_corrosion_freezer.png) | [P1_CorrosionFreezer](../Assets/Resources/SO/Building/P1/P1_CorrosionFreezer.asset) |
| [defense_facilities_sheet.png](../Assets/Images/Placeholders/Defense/Tactical/defense_facilities_sheet.png) | 직접 참조 없음 |
| [defense_fire_vent.png](../Assets/Images/Placeholders/Defense/Tactical/defense_fire_vent.png) | [P1_FireVent](../Assets/Resources/SO/Building/P1/P1_FireVent.asset) |
| [defense_guard_room.png](../Assets/Images/Placeholders/Defense/Tactical/defense_guard_room.png) | 직접 참조 없음 |
| [defense_ice_vent.png](../Assets/Images/Placeholders/Defense/Tactical/defense_ice_vent.png) | [P1_IceVent](../Assets/Resources/SO/Building/P1/P1_IceVent.asset) |
| [defense_lightning_pillar.png](../Assets/Images/Placeholders/Defense/Tactical/defense_lightning_pillar.png) | [P1_LightningPillar](../Assets/Resources/SO/Building/P1/P1_LightningPillar.asset) |
| [defense_linked_drop_gate.png](../Assets/Images/Placeholders/Defense/Tactical/defense_linked_drop_gate.png) | [DefenseLinkedDropGate](../Assets/Resources/SO/Building/P1/DefenseLinkedDropGate.asset) |
| [defense_maintenance_bench.png](../Assets/Images/Placeholders/Defense/Tactical/defense_maintenance_bench.png) | [DefenseMaintenanceBench](../Assets/Resources/SO/Building/P1/DefenseMaintenanceBench.asset) |
| [defense_poison_pool.png](../Assets/Images/Placeholders/Defense/Tactical/defense_poison_pool.png) | [P1_PoisonPool](../Assets/Resources/SO/Building/P1/P1_PoisonPool.asset) |
| [defense_spike_trap.png](../Assets/Images/Placeholders/Defense/Tactical/defense_spike_trap.png) | [P1_SpikeTrap](../Assets/Resources/SO/Building/P1/P1_SpikeTrap.asset) |
| [defense_storm_fire.png](../Assets/Images/Placeholders/Defense/Tactical/defense_storm_fire.png) | [P1_StormFireTrap](../Assets/Resources/SO/Building/P1/P1_StormFireTrap.asset) |
| [defense_supply_depot.png](../Assets/Images/Placeholders/Defense/Tactical/defense_supply_depot.png) | [DefenseSupplyDepot](../Assets/Resources/SO/Building/P1/DefenseSupplyDepot.asset) |
| [defense_treasury_ballista.png](../Assets/Images/Placeholders/Defense/Tactical/defense_treasury_ballista.png) | [P1_TreasuryBoltThrower](../Assets/Resources/SO/Building/P1/P1_TreasuryBoltThrower.asset) |
| [defense_venom_spike.png](../Assets/Images/Placeholders/Defense/Tactical/defense_venom_spike.png) | [P1_VenomSpikeTrap](../Assets/Resources/SO/Building/P1/P1_VenomSpikeTrap.asset) |
| [defense_wall_launcher.png](../Assets/Images/Placeholders/Defense/Tactical/defense_wall_launcher.png) | [DefenseWallLauncher](../Assets/Resources/SO/Building/P1/DefenseWallLauncher.asset) |
| [defense_war_barracks.png](../Assets/Images/Placeholders/Defense/Tactical/defense_war_barracks.png) | 직접 참조 없음 |

### 재고 아이템

```text
Assets/Images/Placeholders/Items/item_food.png
Assets/Images/Placeholders/Items/item_general.png
Assets/Images/Placeholders/Items/item_weapon.png
Assets/Images/Placeholders/Items/item_mana.png
```

### 캐릭터

```text
Assets/Images/Placeholders/Characters/character_slime.png
Assets/Images/Placeholders/Characters/character_orc.png
Assets/Images/Placeholders/Characters/character_vampire.png
Assets/Images/Placeholders/Characters/character_owner.png
Assets/Images/Placeholders/Characters/character_intruder.png
```

### UI 상태

```text
Assets/Images/Placeholders/UI/ui_happy.png
Assets/Images/Placeholders/UI/ui_angry.png
Assets/Images/Placeholders/UI/ui_confused.png
Assets/Images/Placeholders/UI/ui_tired.png
Assets/Images/Placeholders/UI/ui_stock_empty.png
Assets/Images/Placeholders/UI/ui_work.png
```

### 기존 P1 사용 원칙

- `BuildingSO.sprite`와 `BuildingSO.icon`에는 같은 플레이스홀더를 먼저 연결한다.
- 합성 결과 시설은 원본 시설 이미지를 그대로 재사용하지 않고, 결과 시설 이름이 보이는 별도 플레이스홀더를 우선 연결한다.
- `SaleItem.itemSprite`는 재고 분류에 맞는 임시 그림을 먼저 연결한다.
- 캐릭터 SO에는 종족별 플레이스홀더를 먼저 연결한다.
- UI 이모티콘 풍선은 `UI` 폴더의 플레이스홀더로 시작한다.
- 새 P1 에셋이 필요하면 같은 규칙으로 파일명만 추가한다.
