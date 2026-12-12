# 캐릭터 기준 타일·시설 아트

**최신 직접 픽셀 작화 기준 세트:** [캐릭터 픽셀 기준 시설과 방 단면](../PixelFacilitiesV3/README.md). [V2](../PixelFacilitiesV2/README.md)와 [V1](../PixelFacilitiesV1/README.md)도 비교용으로 보존했다. 아래는 이전 이미지 생성 시안이다.

아래는 내장 imagegen으로 그린 **방향 검토용 원화**다. 기존 Aseprite 캐릭터의 광원·재질·팔레트 방향을 참조했다. 실제 Unity 화면 또는 픽셀 단위 규격을 통과한 스프라이트로 표시하지 않는다.

- [아트 디렉션](README.md)
- [시설 정의 50개 대응표](facility-index.md)
- [원본 팔레트](palette-reference.png)
- [검수 결과](review.md)
- 각 시트의 생성 지시는 같은 폴더의 `.prompt.txt`에 보관했다.

## 실제 원본 캐릭터 비교 (우선 확인)

캐릭터 원본 PNG를 최근접 보간으로 정확히 2배 확대하여 합성했다. 캐릭터는 재생성·재색칠하지 않았다. 가구와 배경은 기존 생성 시안이며 Unity 화면이 아니다.

![실제 캐릭터와 침대·식탁·문](reference-comparison/bed-table-door.png)

[실제 원본 합성 전체 장면](reference-comparison/actual-character-room.png) · [생성 인물과 실제 원본 비교](reference-comparison/generated-vs-original.png) · [원본 픽셀 보존 검사](reference-comparison/checks.json)

## 이전 전체 방향 (캐릭터도 생성된 참고 그림)

![방 기준 장면](concepts/00-room-direction.png)

## 침대·생활·의료

![침대·생활·의료](concepts/01-living-medical-v2.png)

## 상점·재배

![상점·재배](concepts/02-shops-cultivation.png)

## 제작 시설

![제작 시설](concepts/03-production-v2.png)

## 급수·배수

![급수·배수](concepts/04-water.png)

## 방어 장치

![방어 장치](concepts/05-defense.png)

## 발전·보관·수정핵

![발전·보관·수정핵](concepts/06-power-storage.png)

## 벽·바닥·천장·문·계단

![건축](concepts/07-architecture.png)

## 지형·물·나무

![자연 지형](concepts/08-landscape.png)

## 벨트·배관·전선

![물류 연결](concepts/09-logistics.png)
