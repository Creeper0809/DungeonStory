# 시설 픽셀 원화 세트

50개 시설 정의의 대응 원화. Unity 연결 전 작화 자료입니다.

- 캐릭터 원본 128×128, 시설 기본 캔버스 192×160. 투명 여백을 포함한 캔버스 크기입니다.
- 원본 픽셀 밀도와 팔레트를 공유하며, 확대 미리보기는 정수배 최근접 보간입니다.
- body / contents / activity / foreground는 존재하는 레이어만 내보냅니다.
- active, idle, empty는 합성 확인용입니다. 이 그림만으로 작동 애니메이션이 구현되지는 않습니다.
- 물 채집대는 이전 정의의 작화만 보존하며 게임에 다시 등록하지 않습니다.
- 실제 셀 점유, 피벗, 사용자 상호작용 위치는 기존 게임 정의를 보존했습니다. Unity 배치 검증은 남아 있습니다.

## water
![컬러](sheets/water.png)
[흑백](sheets/water-gray.png)

## production
![컬러](sheets/production.png)
[흑백](sheets/production-gray.png)

## utilities
![컬러](sheets/utilities.png)
[흑백](sheets/utilities-gray.png)

## living
![컬러](sheets/living.png)
[흑백](sheets/living-gray.png)

## defense
![컬러](sheets/defense.png)
[흑백](sheets/defense-gray.png)

## shops
![컬러](sheets/shops.png)
[흑백](sheets/shops-gray.png)

## 시설 대응
| 정의 | 표시명 | 원화 |
|---|---|---|
| `water-purifier` | 정수기 | [water-purifier](sprites/water-purifier/active.png) |
| `shore-water-collector` | 물 채집대 | [shore-water-collector](sprites/shore-water-collector/active.png) |
| `water-boiling-stove` | 물 끓임 화덕 | [water-boiling-stove](sprites/water-boiling-stove/active.png) |
| `area-lamp` | 구역등 | [area-lamp](sprites/area-lamp/active.png) |
| `drainage-pump` | 배수펌프 | [drainage-pump](sprites/drainage-pump/active.png) |
| `drainage-outlet` | 배출구 | [drainage-outlet](sprites/drainage-outlet/active.png) |
| `bed` | 침대 | [bed](sprites/bed/active.png) |
| `commons-table` | 공용 식탁 | [commons-table](sprites/commons-table/active.png) |
| `demo-terrain-pump` | 취수 펌프 | [demo-terrain-pump](sprites/demo-terrain-pump/active.png) |
| `demo-site-extractor` | 광맥 추출기 | [ore-extractor](sprites/ore-extractor/active.png) |
| `demo-start-storage` | 보관 창고 | [demo-start-storage](sprites/demo-start-storage/active.png) |
| `demo-commons-table` | 공용 식탁 | [commons-table](sprites/commons-table/active.png) |
| `medicine-cabinet` | 약품 수령함 | [medicine-cabinet](sprites/medicine-cabinet/active.png) |
| `burst-turret` | 연발 포탑 | [burst-turret](sprites/burst-turret/active.png) |
| `burst-entry-trap` | 연발 입구 함정 | [burst-entry-trap](sprites/burst-entry-trap/active.png) |
| `buffet-counter` | 뷔페 배식대 | [buffet-counter](sprites/buffet-counter/active.png) |
| `dungeon-core` | 던전 핵 | [dungeon-core](sprites/dungeon-core/active.png) |
| `drinking-tank` | 식수통 | [drinking-tank](sprites/drinking-tank/active.png) |
| `double-bed` | 더블 침대 | [double-bed](sprites/double-bed/active.png) |
| `wooden-fire-cabinet` | 목재 보관함 | [wooden-fire-cabinet](sprites/wooden-fire-cabinet/active.png) |
| `water-sprinkler` | 스프링클러 | [water-sprinkler](sprites/water-sprinkler/active.png) |
| `soil-planter` | 토양 재배대 | [soil-planter](sprites/soil-planter/active.png) |
| `entry-trap` | 입구 함정 | [entry-trap](sprites/entry-trap/active.png) |
| `room-cooler` | 방 냉각기 | [room-cooler](sprites/room-cooler/active.png) |
| `mushroom-bed` | 버섯 재배대 | [mushroom-bed](sprites/mushroom-bed/active.png) |
| `irrigated-planter` | 관개 재배대 | [irrigated-planter](sprites/irrigated-planter/active.png) |
| `food-disposal` | 음식물 처리기 | [food-disposal](sprites/food-disposal/active.png) |
| `wood-generator` | 목재 발전기 | [wood-generator](sprites/wood-generator/active.png) |
| `wired-worklight` | 유선 작업등 | [wired-worklight](sprites/wired-worklight/active.png) |
| `watch-turret` | 감시 포탑 | [watch-turret](sprites/watch-turret/active.png) |
| `washbasin` | 세면대 | [washbasin](sprites/washbasin/active.png) |
| `unattended-buffet` | 무인 뷔페 | [unattended-buffet](sprites/unattended-buffet/active.png) |
| `trap:thermal-spray` | 열 분사 함정 | [trap-thermal-spray](sprites/trap-thermal-spray/active.png) |
| `trap:stone-frame` | 돌틀 함정 | [trap-stone-frame](sprites/trap-stone-frame/active.png) |
| `toilet` | 화장실 | [toilet](sprites/toilet/active.png) |
| `medical-bed` | 병상 | [medical-bed](sprites/medical-bed/active.png) |
| `staffed-smelting-kiln` | 작업자 제련로 | [staffed-smelting-kiln](sprites/staffed-smelting-kiln/active.png) |
| `smelting-kiln` | 제련로 | [smelting-kiln](sprites/smelting-kiln/active.png) |
| `shop-shelf` | 진열대 | [shop-shelf](sprites/shop-shelf/active.png) |
| `shop-checkout` | 계산대 | [shop-checkout](sprites/shop-checkout/active.png) |
| `shock-plate` | 충격 발판 | [shock-plate](sprites/shock-plate/active.png) |
| `room-guard` | 방 경비 장치 | [room-guard](sprites/room-guard/active.png) |
| `room-discharge-trap` | 방 배출 함정 | [room-discharge-trap](sprites/room-discharge-trap/active.png) |
| `restaurant-kitchen` | 식당 주방 | [restaurant-kitchen](sprites/restaurant-kitchen/active.png) |
| `tailoring-workbench` | 재봉 작업대 | [tailoring-workbench](sprites/tailoring-workbench/active.png) |
| `research-bench` | 연구대 | [research-bench](sprites/research-bench/active.png) |
| `blacksmith-workbench` | 대장장이 작업대 | [blacksmith-workbench](sprites/blacksmith-workbench/active.png) |
| `quest:dining-table` | 장식 식탁 | [decorated-table](sprites/decorated-table/active.png) |
| `quest:furnishing-bench` | 장식품 작업대 | [quest-furnishing-bench](sprites/quest-furnishing-bench/active.png) |
| `prison-workshop` | 포로 작업장 | [prison-workshop](sprites/prison-workshop/active.png) |
