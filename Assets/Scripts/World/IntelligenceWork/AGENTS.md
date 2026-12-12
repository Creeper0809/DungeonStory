# DungeonStory.World.Intelligence.Work

InformationOffice는 탐문 세션·진행·중복 요청·작업자 배정을 소유한다. 실제 정보는 IInformationSource가 제공하고 정보 원장은 Intelligence가 소유한다. 주민은 기존 IResidentStationWork 계약으로 일감을 선택하고 도착을 보고한다. UI는 명령과 불변 스냅샷만 사용한다. 유료 정보는 검증 후 기존 교역 잔액에서 차감한다. SO 정의와 월드별 진행을 섞지 않는다.

플레이어와 화면에는 `InformationOffice.Access`의 `IInformationOffice`를 전달한다. 비공개 AccessPort는 요청·취소·정보원 대화 상태와 읽기 전용 지식·방법·제안·요청 조회만 위임한다. Configure·Advance·저장 복원·작업 배정은 실행 소유자가 담당하며 이 포트를 원래 InformationOffice나 IResidentStationWork로 형변환할 수 없다.

정보 수집 재개 토큰은 기존 세션 ID와 접촉 위치를 참조한다. 작업자 해제는 세션 진척을 보존하며 재개는 원래 세션의 존재·유효 시간·정보원 접근성을 다시 확인한다. 완료·취소·문제가 있는 세션은 재개하지 않는다.

정보원은 TryComplete 한 명령으로 실제 완료를 확정한다. Office는 보고서 수신 가능성을 먼저 검사한 뒤 이 명령과 보고서 수령을 동기 실행한다. Purchase는 작업 시간과 가격을 함께 설정할 수 있으며 실제 접촉 보고 전에는 진행하지 않는다. IInformationContactLocation은 이동에 필요한 읽기 전용 위치만 제공한다. 상단의 정의 ID와 방문 ID를 구분하고 세션은 정규화된 실제 방문 ID를 저장한다. IsCompletingService는 조립부가 기존 결제 실행 포트의 틱 내부 권한을 연결하는 읽기 전용 단계값이다. UI에 완료 실행 권한을 제공하지 않는다.
