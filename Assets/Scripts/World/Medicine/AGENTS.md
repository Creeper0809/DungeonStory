# DungeonStory.World.Medicine

`MedicalProcedure`와 `MedicalTreatment`가 시술의 대상·소요 작업·중단·성공 여부와 치료 효과 적용을 처리한다.

새 시술은 효과와 시술 SO로 조립한다. 구조자·병상·간병인 배정은 MedicalCare가 맡고, 변경된 신체 상태는 Actors가 보관한다.

개방형 이식물도 기존 FitImplantEffect를 사용한다. 노출 완화는 전신 대상에서 억제 여부와 최소 부담을 Actors에 묻고, 제거는 선택 부위의 비대체형 보강물만 지원한다. 두 효과 모두 기존 단계의 조건부 재료 소비 안에서 명령을 재검사한다. 취소에 별도 환급 경로를 만들지 않으며 제거는 부품을 새로 만들거나 잔여 부담을 없애지 않는다.

MedicalProcedure는 불변 MedicalStage 목록을 소유하고 MedicalTreatment는 선택한 단계 한 건의 작업·성공·효과 확정만 맡는다. 단계 완료 후 다음 재료를 가져오는 배정은 MedicalCare가 한다. 기존 단일 효과 SO는 한 단계로 유지한다. 수량 소모품 준비와 개별 장기 교환은 각각의 단계로 작성해 완료된 준비 재료를 취소 때 돌려주지 않는다.

TissueBank는 몸 밖 장기의 물품 ID에 조직 ID·기증자·적합성·손상을 연결한다. 실제 위치·무게·보존·예약은 Inventory, 몸 안의 조직 상태와 거부반응은 Actors가 소유한다. 적출/이식은 BodyTissueChange와 개별 입력/출력 예약을 한 확정 경계에서 교환한다. 장기 종류와 실물 품목 관계는 시술 SO에서 작성하며 수량 재료와 개별 실물을 각각 맞는 콘텐츠 등록 계약으로 검증한다. 저장 복원은 몸/물품의 조직 중복, 메타데이터 누락과 잘못된 품목 연결을 거절한다.

MedicationEffect/VaccinationEffect는 기존 시술의 실제 재료 소비 경계에서 신체의 투여·접종 명령을 요청한다. 약품 재료는 연결한 MedicationSO의 품목을 사용하며, 효과에서 별도 재고나 개인 약물 상태를 만들지 않는다. 경구 투여의 의식 조건·과량 투여 거절·접종 중복 여부는 신체가 다시 판정한다.

SubstanceCareEffect는 SO가 지정한 한 성분의 체내량·의존 부담 감소를 Actors에 원자 명령으로 요청한다. 내성이나 다른 성분을 초기화하지 않는다. 재료 소비·완료·취소는 기존 MedicalTreatment의 단계 확정 절차를 사용한다.

같은 시술은 현지·원정·원격 인물에 적용할 수 있다. MedicalTreatment는 ActorPopulation의 불변 ParticipantHealth로 생존/부상 revision을 확인하고 동일한 효과 명령을 호출한다. 야영은 등록된 FieldAid 시술만 사용하며 재료는 기존 StockReservation을 통해 완료/실패 시 소비, 중단 시 해제한다.

SplintEffectSO는 실제 부목 재료와 고정/제거 효과를 기존 시술에 조립한다. MedicalTreatment의 소비·취소 확정 경계에서 Actors 명령을 호출하며 별도 회복 상태나 재료 환급을 만들지 않는다. 부위별 허용·기능 보정은 BodyPartSO 정의를 받은 Actors가 맡는다.
