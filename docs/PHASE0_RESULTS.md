# Phase 0 검증 결과

[구현 계획서](IMPLEMENTATION_PLAN.md) §10.1의 V-01~V-20을 이 PC에서 확인한 기록이다. 자동으로 확인한 것은 읽기 전용 진단, 단위 테스트, 숨은 창의 프리뷰 측정뿐이다. 바탕화면 결합, 전역 입력, Explorer 재시작은 자동으로 실행하지 않으며 아래 명령으로 직접 확인해야 한다.

측정일: 2026-12-26(`feat/phase0-poc`), 2026-12-27에 수동 실행 기록과 V-15, V-16 측정을 더했다(`feat/phase3-render-preview`).

## 요약

| 상태 | 뜻 | 항목 수 |
|---|---|---|
| PASS_AUTO | 합격 기준을 자동으로 확인함 | 1 |
| PASS_MANUAL | 사용자가 직접 실행했고, 그 결과를 뒷받침하는 기록이 있음 | 1 (25H2만) |
| FAIL_AUTO | 측정했고 합격 기준에 맞지 않음 | 1 |
| PENDING_MANUAL | **확인 대상**. 직접 실행하거나 눈으로 봐야 함. 일부만 확인된 항목도 여기에 둔다 | 17 |
| INFO | 판정과 무관한 참고 값(아래 실측 표) | — |

## 항목별 상태

| ID | 확인할 것 | 상태 | 지금까지 확인된 것 |
|---|---|---|---|
| V-01 | `0x052C` 뒤의 창 계층 | PASS_MANUAL (25H2) | 분리 전(Unsplit)에서 분리 뒤 Raised로 바뀌었고 Progman의 자식 순서가 `SHELLDLL_DefView > WorkerW`로 계획서 §3.1.2와 같다. 근거는 아래 "직접 실행한 기록". 23H2는 확인 대상이다 |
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
| V-15 | 가상 호스트 로드 시간, CSP | PENDING_MANUAL | 3단계 프리뷰에서 일부 확인: 새 프로필로 4번 띄웠을 때 DOM 준비까지 219ms, 490ms, 265ms, 245ms(기준 300ms 이하, 1번 초과. 490ms는 전체 테스트 직후에 쟀다), 파일 17개, CSP 위반 0건. WebGL2와 지도를 넣은 2026-12-27에는 새 프로필 511ms, 같은 프로필로 다시 띄웠을 때 314ms로 기준을 넘었다(파일 27~31개, CSP 위반 0건). 프리뷰는 Three.js와 Preact를 쓰지 않으므로 두 라이브러리와 디스크 캐시 인자는 확인하지 않았다 |
| V-16 | GTX 1050의 렌더링 예산 | FAIL_AUTO | GPU 사용률과 60FPS는 기준 안, **그래픽 메모리는 기준 초과**(225~313MB, 기준 128MB). 아래 "V-16 측정" |
| V-17 | 종료 뒤 잔상 | PENDING_MANUAL | — |
| V-18 | 절전 모드 상태 읽기 | PENDING_MANUAL | 대안인 `GetSystemPowerStatus`는 정상 응답(꺼짐). 알림 GUID는 시험하지 않았다 |
| V-19 | 안티치트 게임과 동시 실행 | PENDING_MANUAL | — |
| V-20 | 두 스레드의 WebView2 환경 공유 | PENDING_MANUAL | 시험 도구 없음. T-Layer와 T-UI를 나누는 2단계에서 확인한다 |

계획서의 완료 기준은 23H2와 25H2 양쪽을 요구한다. 이 PC는 25H2뿐이라 23H2(Legacy 구조)는 다른 PC나 가상 머신이 필요하다. 탐지 코드의 Legacy 분기는 단위 테스트로만 확인했다.

## 직접 실행한 기록

사용자가 `DesktopProbe`를 직접 실행해 정상이라고 확인했다. 어느 명령을 실행했는지는 전달받지 못했고, 도구는 결과를 파일로 남기지 않는다. 그래서 PC에 남은 흔적으로 뒷받침되는 항목만 PASS_MANUAL로 적었다.

| 시각(KST) | 읽기 전용 진단의 결과 |
|---|---|
| 2026-12-26 23:54 | Unsplit. `Progman`에 자식 `WorkerW` 없음 |
| 2026-12-27 | Raised. `Progman`의 자식이 `SHELLDLL_DefView`(보임, 1920×1080) > `WorkerW`(보임, 1920×1080). 시험 창은 남아 있지 않음 |

Explorer는 2026-12-26 19:48부터 다시 시작하지 않았다. 따라서 두 시각 사이에 `0x052C`가 전달됐고, `layer --interactive --send-052c`(V-01 또는 V-02 명령)를 실행했다는 설명과 맞는다. 다른 배경화면 프로그램이 같은 메시지를 보냈을 가능성까지 배제하지는 못한다.

나머지는 흔적이 남지 않아 확인 대상으로 둔다. 실행해 본 항목이 있으면 아래에 날짜와 본 것을 적고 상태를 바꾼다.

| 항목 | 이 도구로 볼 수 있는 것 | 직접 확인한 날짜와 결과 |
|---|---|---|
| V-02 | 아이콘 뒤 WebView2 표시, 깜박임, `--no-layered` 비교 | 확인 대상 |
| V-03 | 레이어 위의 클릭, 드래그, 우클릭 | 확인 대상 |
| V-05 | 가려졌다 열렸을 때 rAF 유지 | 확인 대상 |
| V-06, V-07 | Raw Input 지연, 저수준 훅 지연 | 확인 대상 |
| V-08, V-09 | 아이콘 경계 오차, 점 조회 지연 | 확인 대상 |
| V-13, V-18 | 전체 화면과 절전 모드 신호 | 확인 대상 |
| V-14 | Explorer 재시작 때 시험 창 정리 | 확인 대상 |
| V-17 | 종료 뒤 잔상 | 확인 대상 |

## V-16 측정

2026-12-27, GTX 1050, 숨은 1920×1080 독립 창(바탕화면 결합 아님). `.\tools\Measure-PreviewGpu.ps1 <폴더>`로 다시 잴 수 있다. GPU는 WebView2 GPU 프로세스에서 가장 바쁜 엔진의 사용률, 메모리는 같은 프로세스의 전용 사용량 최댓값이다.

| 단계(9초씩) | 기준(§8.1의 80%) | WebGL2 GPU 평균 / 최대 | WebGL2 메모리 | 2D 대체 화면 GPU 평균 / 최대 | 2D 메모리 | 프레임 |
|---|---|---|---|---|---|---|
| 유휴(심우주, 천체 18개, 위성 전부) | ≤ 0.8% | 0% / 0% | 313MB | 0% / 0% | 240MB | 0FPS |
| 호버(확대 구체 여닫기) | ≤ 9.6% | 0% / 0% | 225MB | 0% / 0% | 185MB | 필요할 때만 |
| 재생 1개월/초 | ≤ 20% | 10.6% / 11% | 250MB | 9.1% / 10% | 198MB | 60FPS, p95 16.8ms |
| 토성을 화면 높이의 60% 이상으로 확대하고 재생 1시간/초 | ≤ 20% | 12.5% / 13% | 306MB | 10.3% / 15% | 256MB | 60FPS, p95 16.8ms |

- 그래픽 메모리는 WebGL2를 끈 화면에서도 기준을 넘는다. 표면 지도는 이 가운데 22~56MB이고 나머지는 브라우저와 화면 크기의 버퍼다. 같은 단계도 실행할 때마다 60MB 안팎으로 달라진다.
- `--force-gpu-mem-available-mb=64`는 효과가 없었다. `--disable-accelerated-2d-canvas`는 165~216MB로 줄었지만 재생이 34~45FPS로 떨어져 쓰지 않았다.
- 계획서의 대안(MSAA 끔)은 이미 적용돼 있다. 바탕화면에 결합하는 2단계에서 버퍼 수와 해상도를 줄이는 방법을 정해야 한다.
- 별 2,500개와 궤도 17개, 위치가 있는 천체 26개로 쟀다. V-16의 궤도 20개, 천체 34개보다 조금 적다.
- 숨은 창이라 모니터에 내보내는 비용은 빠져 있다.

## `--diag poc-inspect` 실측 (INFO)

2026-12-26, `0x052C`를 보내기 전의 값이다.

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
- V-15의 나머지는 바탕화면 결합 단계에서, V-19는 상주 모드가 생긴 뒤 확인한다.

## 3단계 진행 판정

| 조건 | 결과 |
|---|---|
| 빌드 경고·오류 0건, 테스트 실패·건너뜀 0건, 기존 348건 유지 | 통과. 392건 통과(기존 348 + 신규 44) |
| `poc-inspect`가 처리되지 않은 예외 없이 끝나고 이 문서가 있음 | 통과. 종료 코드 0 |
| WebView2 런타임 버전 검출 | 통과. 159.0.4402.78 |

독립 창 미리보기는 바탕화면에 결합하지 않으므로 남은 PENDING_MANUAL 항목이 막지 않는다. 바탕화면에 결합하는 2단계는 적어도 V-01~V-05와 V-17을 확인한 뒤 시작해야 한다.
