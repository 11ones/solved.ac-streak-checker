solved.ac 스트릭 위젯 · Windows 11 x64

1. ZIP 파일의 압축을 위젯을 보관할 폴더에 모두 풉니다.
2. SolvedStreak.exe를 실행합니다. 기본 닉네임은 11one입니다.
3. 첫 실행 시 현재 사용자의 시작프로그램 폴더에 SolvedStreak 바로가기가 생깁니다. 다음 Windows 로그인부터 위젯이 자동으로 열립니다.
4. 오른쪽 위 ‘옵션’ → ‘닉네임 선택’에서 닉네임을 입력하고 ‘저장’을 누르면 즉시 전환됩니다.
5. ‘옵션’ → ‘종료’를 누르면 위젯이 닫힙니다. 자동 실행도 해제하려면 Win+R에서 shell:startup을 열고 SolvedStreak 바로가기를 삭제하세요.

사용 방법
위젯을 드래그해 위치를 옮길 수 있습니다. 닉네임과 위치는 다음 실행에도 유지됩니다.
‘옵션’ → ‘불투명도 조절’에서 위젯 전체의 불투명도를 30~100%로 미리 보고 저장할 수 있습니다. ‘취소’는 원래 값으로 되돌립니다.
10분마다 상태를 갱신합니다. 문제를 푼 직후에는 ‘새로고침’을 누르세요.
연결이 끊기면 ‘확인할 수 없음’으로 표시하고 2분 후 다시 시도합니다.
휴가가 활성화되어 있고 오늘 풀이가 반영되지 않았으면 ‘스트릭 휴가 중’으로 표시합니다.
바탕화면 위젯이나 알림 영역 아이콘을 오른쪽 클릭하면 프로필을 열거나 위젯을 종료할 수 있습니다.
Windows 바탕화면에 연결할 수 없는 환경에서는 일반 창으로 열립니다.

스트릭 알림
‘옵션’ → ‘알림 설정’에서 ‘스트릭 미완료 알림 켜기’를 선택하고 시작 시각과 반복 간격(1~1440분)을 저장하세요.
초기 설정은 알림 꺼짐, 한국 시간 23:00 시작, 30분 간격입니다. 이 예에서는 05:30이 마지막 알림입니다.
위젯은 매일 시작 시각부터 다음 오전 6시 직전까지 예약 시각마다 현재 닉네임의 공개 프로필을 확인합니다.
미완료가 확인되면 Windows 알림을 보냅니다. 알림 표시와 소리는 Windows 알림 설정을 따릅니다.
완료나 휴가가 확인되면 해당 닉네임은 그 스트릭 날짜의 남은 알림을 건너뜁니다. 상태 조회에 실패한 회차도 건너뜁니다.
위젯이 종료되거나 PC가 절전 중일 때 놓친 알림은 소급해서 보내지 않습니다.

데이터
앱 전용 WebView2가 지정한 사용자의 공개 프로필을 엽니다. 로그인과 API 키 입력은 필요하지 않습니다.
프로필의 일별 활동 응답에 있는 countedToday와 currentStreak를 표시합니다.
다른 브라우저의 로그인 정보는 사용하지 않습니다. 사이트 반영 시점에 따라 표시가 늦어질 수 있습니다.
설정과 웹 캐시 위치는 %LOCALAPPDATA%\SolvedAcStreakDesktop 입니다.

실행 환경과 소스
DLL과 runtimes 폴더는 실행 파일과 함께 두세요.
Microsoft Edge WebView2 Runtime이 없는 PC에서는 Microsoft 배포 페이지에서 Evergreen Runtime x64를 설치하세요.
https://developer.microsoft.com/microsoft-edge/webview2/
전체 C# 소스는 src 폴더에 있습니다. build.cmd를 실행하면 같은 폴더에 실행 파일을 다시 빌드합니다.
실행 파일은 별도 코드 서명이 없는 개인용 빌드입니다.

참고
https://solved.ac/ko/u/11one
https://backstage.solved.ac/developer/docs#GET/api/v4/users/{handle}/activity/days
https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution
