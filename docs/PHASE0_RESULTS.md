# Phase 0 검증 결과

[구현 계획서](IMPLEMENTATION_PLAN.md) §10.1의 V-01~V-20을 이 PC에서 확인한 기록이다. 자동으로 확인한 것은 읽기 전용 진단과 단위 테스트뿐이다. 바탕화면 결합, 전역 입력, Explorer 재시작은 실행하지 않았고 아래 명령으로 직접 확인해야 한다.

측정일: 2026-12-26. 브랜치: `feat/phase0-poc`.

## 요약

| 상태 | 뜻 | 항목 수 |
|---|---|---|
| PASS_AUTO | 합격 기준을 자동으로 확인함 | 1 |
| FAIL_AUTO | 합격 기준에 맞지 않음 | 0 |
| PENDING_MANUAL | 직접 실행하거나 눈으로 봐야 함. 일부만 확인된 항목도 여기에 둔다 | 19 |
| INFO | 판정과 무관한 참고 값(아래 실측 표) | — |

## 항목별 상태

| ID | 확인할 것 | 상태 | 지금까지 확인된 것 |
|---|---|---|---|
| V-01 | `0x052C` 뒤의 창 계층 | PENDING_MANUAL | 지금은 배경이 분리되기 전(Unsplit)이다. Progman에 `WS_EX_NOREDIRECTIONBITMAP`이 있어 Raised 계열로 보인다. 메시지는 보내지 않았다 |
| V-02 | Raised에서 `WS_EX_LAYERED` 필요 여부, WebView2 표시 | PENDING_MANUAL | Explorer의 `SHELLDLL_DefView`도 `WS_EX_LAYERED`를 쓴다 |
| V-03 | `WS_DISABLED` 레이어 위의 입력 전달 | PENDING_MANUAL | — |
| V-04 | Progman DPI 컨텍스트, 혼합 DPI 좌표 | PENDING_MANUAL | Progman은 PerMonitorV2(96 DPI). 모니터가 1대라 혼합 DPI는 이 PC 구성으로 확인할 수 없다 |
| V-05 | 가림 판정을 껐을 때 rAF 유지 | PENDING_MANUAL | — |
| V-06 | Raw Input 수신율과 CPU | PENDING_MANUAL | 버튼 좌우 교환은 꺼져 있다 |
| V-07 | 저수준 훅 지연 | PENDING_MANUAL | `LowLevelHooksTimeout` 값이 레지스트리에 없어 Windows 기본값을 쓴다 |
| V-08 | IFolderView 위치와 실제 경계의 차이 | PENDING_MANUAL | 아이콘 16개를 30~43ms에 읽었다. 모든 호출이 `S_OK`. 경계 비교와 아이콘 100개 시간은 확인하지 않았다 |
| V-09 | UI Automation 점 조회 지연 | PENDING_MANUAL | — |
| V-10 | `SetForegroundWindow` 성공률 | PENDING_MANUAL | 시험 도구 없음. 패널 창이 생기는 4단계에서 측정한다 |
| V-11 | Horizons API 형식 | PASS_AUTO | 천체 19종과 오류 4종의 실제 응답을 픽스처로 저장했고 파서 테스트가 모두 통과한다. 한도 초과 응답은 일부러 만들지 않아 확인하지 않았다 |
| V-12 | 위성·탐사선의 Horizons 제공 여부 | PENDING_MANUAL | 달(301)만 확인했다 |
| V-13 | 전체 화면 신호 | PENDING_MANUAL | `SHQueryUserNotificationState`는 정상 응답(5, 알림 허용) |
| V-14 | Explorer 재시작 뒤 복구 | PENDING_MANUAL | 금지 항목이라 실행하지 않았다 |
| V-15 | 가상 호스트 로드 시간, CSP | PENDING_MANUAL | 3단계 프리뷰에서 일부 확인: 새 프로필로 4번 띄웠을 때 DOM 준비까지 219ms, 490ms, 265ms, 245ms(기준 300ms 이하, 1번 초과. 490ms는 전체 테스트 직후에 쟀다), 파일 17개, CSP 위반 0건. 프리뷰는 Three.js와 Preact를 쓰지 않으므로 두 라이브러리와 디스크 캐시 인자는 확인하지 않았다 |
| V-16 | GTX 1050의 렌더링 예산 | PENDING_MANUAL | 이 PC의 GPU가 기준 모델인 GTX 1050이다 |
| V-17 | 종료 뒤 잔상 | PENDING_MANUAL | — |
| V-18 | 절전 모드 상태 읽기 | PENDING_MANUAL | 대안인 `GetSystemPowerStatus`는 정상 응답(꺼짐). 알림 GUID는 시험하지 않았다 |
| V-19 | 안티치트 게임과 동시 실행 | PENDING_MANUAL | — |
| V-20 | 두 스레드의 WebView2 환경 공유 | PENDING_MANUAL | 시험 도구 없음. T-Layer와 T-UI를 나누는 2단계에서 확인한다 |

계획서의 완료 기준은 23H2와 25H2 양쪽을 요구한다. 이 PC는 25H2뿐이라 23H2(Legacy 구조)는 다른 PC나 가상 머신이 필요하다. 탐지 코드의 Legacy 분기는 단위 테스트로만 확인했다.

## `--diag poc-inspect` 실측 (INFO)

| 항목 | 값 |
|---|---|
| Windows | 11 25H2, 빌드 26200.10251, x64 |
| 창 계층 | `Progman`(ex `0x00200080`) → `SHELLDLL_DefView`(ex `0x00080000`) → `SysListView32` → `SysHeader32`. `Progman`에 자식 `WorkerW` 없음 |
| 최상위 `WorkerW` | 13개. 모두 숨김이고 136×39 이하라 배경 창이 아님 |
| 판정 | Unsplit |
| 모니터 | 1대, 1920×1080, 60Hz, 96 DPI(100%), 작업 영역 1920×1032 |
| 작업 표시줄 | 아래쪽, (0, 1032)–(1920, 1080), 자동 숨김 꺼짐. 보조 작업 표시줄 없음 |
| 아이콘 | 16개, 보기 모드 1(아이콘), 크기 48px, 격자 76×100px, 폴더 플래그 `0x40200224`(격자 맞춤 켜짐, 자동 정렬 꺼짐) |
| WebView2 런타임 | 159.0.4402.78 |
| GPU | NVIDIA GeForce GTX 1050 |
| 처리되지 않은 예외, 구역 오류 | 0건 |

IFolderView 조회 단계별 HRESULT:

| 호출 | HRESULT |
|---|---|
| `CoCreateInstance(ShellWindows)` | `0x00000000 S_OK` |
| `IShellWindows.FindWindowSW(SWC_DESKTOP)` | `0x00000000 S_OK` |
| `IServiceProvider.QueryService(STopLevelBrowser)` | `0x00000000 S_OK` |
| `IShellBrowser.QueryActiveShellView` | `0x00000000 S_OK` |
| `IFolderView2.GetCurrentFolderFlags` | `0x00000000 S_OK` |
| `IFolderView2.GetViewModeAndIconSize` | `0x00000000 S_OK` |
| `IFolderView.GetSpacing` | `0x00000000 S_OK` |
| `IFolderView.ItemCount` | `0x00000000 S_OK` |
| `IFolderView.GetItemPosition` ×16 | `0x00000000 S_OK` |

실패하면 그 호출의 HRESULT가 마지막 줄에 남고 진단은 계속된다. 출력에는 창 제목, 아이콘 이름, 사용자 경로를 넣지 않는다.

## 수동 검증 명령

준비:

```powershell
.\.dotnet\dotnet.exe build SystemBG.sln -c Release
$env:DOTNET_ROOT = "$PWD\.dotnet"
$probe = '.\tools\PoC\DesktopProbe\bin\Release\net10.0-windows\DesktopProbe.exe'
$app   = '.\src\SystemBG.Host\bin\Release\net10.0-windows\SystemBG.exe'
```

`DesktopProbe`는 `--interactive` 없이는 아무것도 하지 않고, 키 입력을 받을 수 없는 환경에서도 시작하지 않는다. ESC, Ctrl+C, 콘솔 창 닫기, 시간 만료 중 무엇으로 끝나도 시험 창을 없애고 바탕화면을 다시 그린 뒤 창 계층이 실행 전과 같은지 출력한다.

| 항목 | 명령 | 볼 것 |
|---|---|---|
| 읽기 전용 | `& $app --diag poc-inspect --portable` | 위 표와 같은지 |
| V-01 | `& $probe layer --interactive --send-052c` | `구조: Raised`, 자식 순서가 `SHELLDLL_DefView > [시험 창] > WorkerW` |
| V-02 | `& $probe layer --interactive --send-052c --content webview --seconds 600` | 아이콘 뒤에 파란 화면이 보이고 깜박이지 않음 |
| V-02 비교 | 위 명령에 `--no-layered` 추가 | 화면이 사라지면 `WS_EX_LAYERED`가 필요한 것 |
| V-03 | V-01 실행 중 바탕화면을 클릭, 드래그, 우클릭 | 평소와 같이 동작 |
| V-04 | 배율이 다른 모니터 2대에서 V-01 실행 | `경계` 줄의 요청과 실제가 같음 |
| V-05 | V-02 실행 중 다른 창으로 가렸다 열기. `--default-occlusion`으로 한 번 더 | 보이는 동안 `visible`과 fps 유지 |
| V-06 | `& $probe input --interactive --backend rawinput --seconds 120` | 버튼 누름과 뗌의 수, p99 ≤ 20µs, CPU |
| V-07 | `& $probe input --interactive --backend llhook --force-gc --seconds 120` | p99 ≤ 50µs, 최악 ≤ 5ms |
| V-08, V-09 | `& $probe icons --interactive` | 최대 오차 ≤ 6px, 점 조회 p95 ≤ 10,000µs |
| V-12 | `Invoke-RestMethod "https://ssd.jpl.nasa.gov/api/horizons.api?format=json&COMMAND='801'&OBJ_DATA='YES'&MAKE_EPHEM='NO'"` | 501~504, 606, 801, 901, -31, -32, -98로 바꿔 가며 응답 확인. 요청 사이 2초 이상 |
| V-13, V-18 | `& $probe policy --interactive --seconds 300` | 전체 화면 게임·동영상·F11, 절전 모드 전환 때 1초 안에 줄이 바뀜 |
| V-14 | V-01을 `--seconds 300`으로 실행한 뒤 작업 관리자에서 Windows 탐색기 다시 시작 | `시험 창이 외부에서 파괴됐습니다`가 나오고 정상 종료. 자동 재결합은 2단계 범위 |
| V-17 | V-01 종료 직후 바탕화면 확인. 잔상이 있으면 `& $probe restore --interactive`, 그래도 남으면 `--reapply-wallpaper` 추가 | 어느 단계에서 사라지는지 |

주의할 점:

- `--send-052c`를 쓰면 Explorer가 배경용 `WorkerW`를 만든다. 배경 그림은 그대로지만 이 창은 Explorer가 다시 시작하거나 로그오프할 때까지 남는다. 도구가 되돌리는 기준은 이 분리 직후의 상태다.
- 프로세스를 강제로 끝내면 복원 코드가 돌지 않는다. 시험 창은 Windows가 없애지만 잔상이 남을 수 있으니 `& $probe restore --interactive`를 실행한다.
- V-15의 나머지와 V-16은 WebGL2 화면이 생긴 뒤, V-19는 상주 모드가 생긴 뒤 확인한다.

## 3단계 진행 판정

| 조건 | 결과 |
|---|---|
| 빌드 경고·오류 0건, 테스트 실패·건너뜀 0건, 기존 348건 유지 | 통과. 392건 통과(기존 348 + 신규 44) |
| `poc-inspect`가 처리되지 않은 예외 없이 끝나고 이 문서가 있음 | 통과. 종료 코드 0 |
| WebView2 런타임 버전 검출 | 통과. 159.0.4402.78 |

독립 창 미리보기는 바탕화면에 결합하지 않으므로 남은 PENDING_MANUAL 항목이 막지 않는다. 바탕화면에 결합하는 2단계는 적어도 V-01~V-05와 V-17을 확인한 뒤 시작해야 한다.
