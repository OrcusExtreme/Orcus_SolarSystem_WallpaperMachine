Orcus SolarSystem WallpaperMachine - 태양계의 실제 위치를 보여 주는 Windows 배경화면

시작
  OrcusSolarSystemWallpaperMachine.App.exe를 실행합니다. 설치하지 않으며, 설정과 자료는 이 폴더의 data에 저장됩니다.
  쓰기 권한이 있는 폴더에 두십시오(Program Files는 피하십시오).
  Windows 11과 WebView2 런타임이 필요합니다. Windows 11에는 WebView2가 기본으로 들어 있습니다.
  서명되지 않은 프로그램이라 처음 실행할 때 Windows의 보호 화면이 나올 수 있습니다. 받은 zip의 SHA-256을 SHA256SUMS.txt와 비교한 뒤 "추가 정보 > 실행"을 누르십시오.

쓰는 법
  설정: 알림 영역의 Orcus SolarSystem WallpaperMachine 아이콘을 두 번 누르거나 OrcusSolarSystemWallpaperMachine.App.exe를 다시 실행
  천체: 마우스를 올리면 요약, 누르면 상세 정보
  확대와 이동: 빈 바탕화면에서 Shift+휠, 가운데 단추로 끌기
  시점 조절 모드: Ctrl+Alt+Z. 휠로 확대하고 왼쪽 단추로 끌어 이동. Esc로 끝냄
  자동 시작: 설정 > 일반. 폴더를 옮겼으면 다시 켜십시오.
  끝내기: 아이콘을 오른쪽 단추로 누르고 "끝내기"

문제가 생기면
  Restore-Desktop.cmd     프로그램을 끝내고 바탕화면을 원래대로 되돌림
  Restore-Desktop.cmd -ReapplyWallpaper   그래도 태양계가 남아 보일 때
  기록은 data\logs에 있습니다. 사용자 이름, 경로, 주소는 지운 채로 저장합니다.
  다른 사람에게 보낼 때는 logs만 보내십시오. data\webview2에는 가리지 않은 경로가 있습니다.

지우기
  Remove-OrcusSolarSystemWallpaperMachine.cmd -RemoveAutostart -RemoveData 를 실행한 뒤 이 폴더를 지웁니다.
  배경 그림 설정은 처음부터 바꾸지 않습니다.

네트워크
  위치 자료를 받으려고 ssd.jpl.nasa.gov에만 접속합니다. 설정에서 끌 수 있습니다.
  현재 앞뒤의 자료만 받아 둡니다. 그 밖의 시각과 아직 받지 못한 천체는 근사 위치로 계산하고 "근사"라고 표시합니다.

외부 자료와 라이브러리의 라이선스는 licenses 폴더에 있습니다.

----
English: run OrcusSolarSystemWallpaperMachine.App.exe. Settings are in the notification area icon (double-click), where you can switch the language.
If the desktop looks wrong, run Restore-Desktop.cmd. To uninstall, run Remove-OrcusSolarSystemWallpaperMachine.cmd -RemoveAutostart -RemoveData, then delete this folder.
