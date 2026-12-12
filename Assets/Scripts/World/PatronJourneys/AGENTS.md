# DungeonStory.World.PatronJourneys

거점별 고객 출발 간격, 여행·접대·귀향 단계와 방문 선점을 이어가는 여정을 소유한다. Travel의 부대·이동·조우 점유를 재사용한다. 고객 신체·욕구·호감도·결제는 소유하지 않으며 Admissions의 계약으로 같은 인물을 입장·귀향시킨다.

정의는 Campaign.Authoring의 국가·거점·방문 SO에서 조립한다. UI에는 IPatronTraffic의 불변 여정 조회만 제공한다. 현재 출발·방문·귀향 중인 신원은 재선발하지 않는다. 접대가 실제 수락한 때만 방문 횟수가 증가한다. 매장 수용 대기 한도는 SO 정책이며 미접대 귀환을 성공 접대로 세지 않는다.

일상적인 고객 왕복은 여정·방문 원장에서 관리한다. 매번 원정용 중요 개인 이력으로 적립해 보통 고객의 용량 회수를 막지 않는다. 실제 접대·결제·영입의 일지와 호감도는 기존 소유자 경로를 재사용한다.

플레이어 조회는 PatronTravel.Query의 비공개 IPatronTraffic 객체로 전달한다. 조회 객체를 PatronTravel로 형변환해 Configure/Advance/Restore 권한을 얻을 수 없어야 한다.
