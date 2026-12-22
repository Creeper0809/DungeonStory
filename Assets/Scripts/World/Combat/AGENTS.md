# DungeonStory.World.Combat

FreezeSurface 효과는 선택적 ICombatSurfaceFreezingWorld에 실제 표면의 결빙 명령을 요청한다. 표면 물량·오염·온도나 마찰 상태를 Combat 상태로 복제하지 않으며, 마른 표면은 해당 반응을 실행하지 않는다.

CombatStatusDefinition과 CombatReactionDefinition은 불변 키워드·조건·소모·효과를 정의한다. CombatReactionResolver는 실제 명중/이동/주기 사건을 순서대로 처리하고 같은 원인에서 같은 반응·대상은 한 번만 실행한다. 신체 누적량·지속 시간과 이동 좌표는 저장하지 않으며 소유자 포트에 명령한다. 반응은 소모 전 대상과 출력을 검사한다. 새 조합은 SO로 작성하고 새 실행 규칙은 재사용 가능한 효과/조건으로 추가한다.
반응의 `StopsEvent`는 해당 반응이 확정된 뒤 같은 이벤트의 하위 우선순위 반응을 중단하며, `CombatStatusCost.ConsumeAll`은 최소 문턱 이상일 때 현재 누적량 전체를 소비해 실제 소비량을 출력 배율에 전달한다. `CombatDisplacementMode.RadialFromOrigin`은 선택적 `ICombatRadialDisplacementWorld`에서 폭발 중심 기준 바깥 방향을 조회하고, `SkipUnavailableAreaTargets`는 주 대상이 유효할 때 불가한 주변 대상만 건너뛴다. 확정된 반응은 `CombatReactionNotice`(VisualCue·대상 목록)로 표현 계층에 알린다.

개인 무기의 불변 공격·거리·탄약·소재 정의와 명중/회피/피해/관통의 공통 계산을 소유한다. 기존 무기 수치를 SO에서 받아 사용하며 무기 ID별 분기를 두지 않는다. 신체·재고·장착·장전·마나·이동 상태를 복제하지 않는다. Equipment가 실물별 사용 절차를 소유하고 Composition 어댑터가 원래 소유자의 명령을 연결한다. 평지·요새의 무장 캐릭터 호출자는 같은 ICharacterWeaponUse 계약을 사용한다.

WeaponGasExposure는 채널과 실제 노출량을 함께 전달하는 불변 값이다. 무기 발사와 탄약 방출은 WeaponOutcome에서 별도로 유지하며 대상 노출 명령에도 탄약 채널을 전달한다. 가스 선택·등록과 건강 상태는 이 모듈에 두지 않는다.

WeaponTraitTuning은 기존 특성의 점사 수·추가 탄 피해·전력 소모/배율·장갑 마모·제압 수치를 소유한다. WeaponRangeScaling은 거리별 피해 배율을 입력 배열에서 복사하며 누락한 거리의 중립값은1이다. 산탄 특성과 탄약의 산개/구조물 피해는 별도 정의를 읽는다. 기존 직접 C# 생성자의 기본값은 이전 호출의 수치 계약을 보존하는 명시적 호환 경로다. SO는 작성값을 직접 전달한다. 이 정의에 탄창·전력 잔량·예약·교체 상태를 두지 않는다.

WeaponHandlingSettings는 최소 유지 시간과 거리 효율 전환 문턱의 불변 정의다. ICharacterWeaponUse.TryReadEngagementWeapon은 현재 거리에 준비할 수 있는 무기 정의를 조회하고 물품/예약/활성 무기를 변경하지 않는다. 기존 구현의 기본 계약은 현재 무기 조회를 사용하며 실제 후보 선택과 교체 상태는 Equipment가 맡는다.

반응의 EnvironmentCosts는 실제 기체 채널과 농도 소모량을 불변으로 갖는다. 조립부는 신체/기체 비용을 모두 검사한 뒤 콜백 없는 동기 명령으로 확정하며, 가스 수치를 Combat에 복제하지 않는다. CorrodeArmor 효과는 Equipment의 실제 착용물 내구 원장에 명령한다.

ProjectileShieldDefinition은 물리 투사체의 입사 방향·작성된 각도/거리 구간·실제 내구에 따른 저지 한도를 소유한다. WeaponVerb.PhysicalProjectile은 마나 비용과 독립된 작성 속성이며 Arsenal은 명중 가능한 실제 물리 발사체에만 장착 소유자의 방패 차단을 요청한다. Blocked 결과는 실제 탄약/공격 주기를 유지하며 몸 피해와 명중 상태/반응을 발행하지 않는다.

CombatantStats.HasBody는 피해 전 읽은 대상의 신체 효과 수신 계약이다. Construct와 별개라 구조물은 false, 몸이 있는 구성체는 true를 유지한다. 파괴 후 대상을 재조회해 종류를 추정하지 않는다.
