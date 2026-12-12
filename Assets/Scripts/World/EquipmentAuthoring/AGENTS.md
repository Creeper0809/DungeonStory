# DungeonStory.World.Equipment.Authoring

EquipmentPolicySO의 각 규칙은 평시·전시와 외기온도 범위를 함께 지정할 수 있다. 하한은 포함하고 상한은 제외하여 인접한 온도대가 경계에서 겹치지 않게 한다. 조건을 비워 둔 기존 규칙은 항상 적용된다. 같은 정책 안에서 한 품목은 하나의 규칙이 소유한다.

장비 카탈로그·정의·착용층·재사용 기능 SO의 불변 작성 데이터를 소유한다. 장비 정의는 공유 `WorldItemSO`와 `BodyAttachmentKindSO`를 타입 참조로 연결하며 Equipment의 불변 정의로 컴파일한다.

실물·착용·예약·내구도 상태는 보관하지 않는다. 개별 실물 취급과 등록된 아이템 여부는 조립부가 전달한 `requireIndividual`에서 검증한다. Actors·Residents 구현과 Presentation을 참조하지 않는다. 새로운 기능은 기능 SO와 Equipment의 재사용 기능으로 확장하며 콘텐츠 ID별 분기를 넣지 않는다.

EquipmentFireProtectionSO는 0~1의 화상 저항을 EquipmentFeatures.FireProtection 불변 기능으로 컴파일한다. 보온 기능과 별도로 선택하며, 적용 부위와 착용층은 같은 EquipmentDefinitionSO의 기존 연결을 사용한다.

착용층의 표시명도 SO에서 작성한다. 기존 직접 C# 정의의 표시명 미지정은 ID를 보존하지만 SO의 미지정 표시명은 오류다. Actors 의존은 공통 불변 CharacterAttack 값 계약을 위한 것이며 주민 AI 구현은 참조하지 않는다.

장비 자동 정책은 EquipmentPolicySO의 rule별 EquipmentDefinitionSO 선택 목록을 우선순위순으로 작성한다. 최소 내구와 표시명은 정책 정의에 두며, 선택 관계는 같은 EquipmentCatalogSO에 등록된 정의의 타입 참조로 연결한다. CompilePolicies는 누락·미등록 정의·같은 품목의 중복 rule·정책 ID 중복을 거절하고, 실제 아이템 ID를 가진 불변 EquipmentPolicyDefinition으로 변환한다. 주민별 정책 배정·착용 진행·수거 예약은 이 SO에 보관하지 않는다.

무기·탄약의 가스 노출은 각각 EnvironmentChannelSO 참조와 양으로 작성한다. 양수 노출의 비가스·미등록 SO 참조를 컴파일 전에 거절하고 ID가 같아도 다른 SO를 대신 연결하지 않는다.

WeaponSpecSO는 연발 탄수·추가 탄 피해·전력 상태별 피해와 소모·갑옷 마모·제압 배율·산탄 거리별 피해를 인라인으로 작성하고 WeaponTraitTuning에 전달한다. AmmunitionSpecSO는 산개 거리별 피해와 구조물 피해 배율을 작성한다. Traits/Effects는 기존 동작의 활성화를 결정하며 수치만 바꾼 콘텐츠는 SO 작성으로 추가한다. 런타임 전력·탄창·내구 상태는 Combat이 소유한다.

WeaponSpecSO의 minimumWeaponHoldSeconds와 weaponSwitchAdvantage는 유한한 비음수 값으로 작성하고 불변 WeaponHandlingSettings로 전달한다. 실제 무기 선택·유지 상태는 SO에 보관하지 않으며 전환 소요 시간은 기존 EquipmentDefinitionSO.wearSeconds를 사용한다.

EquipmentShieldSO는 방패의 각도·최소/최대 입사 거리·저지량·명중 마모를 불변 ProjectileShieldDefinition으로 작성한다. WeaponAttackSO.physicalProjectile은 원소/마나 사용 여부와 독립해 실제 물리 투사체인지 명시한다. 수치와 종류를 바꾸는 방패는 SO 조합으로 추가한다.
