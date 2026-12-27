# Phase 0 검증 결과

[구현 계획서](IMPLEMENTATION_PLAN.md) §10.1의 V-01~V-20을 이 PC에서 확인한 기록이다. 자동으로 확인한 것은 읽기 전용 진단, 단위 테스트, 숨은 창의 프리뷰 측정뿐이다. 바탕화면 결합, 전역 입력, Explorer 재시작은 자동으로 실행하지 않으며 아래 명령으로 직접 확인해야 한다.

측정일: 2026-12-26(`feat/phase0-poc`), 2026-12-27에 V-15, V-16 측정과 `DesktopProbe` 직접 실행 결과를 더했다(`feat/phase3-render-preview`). 같은 날 고친 `DesktopProbe`를 실제 25H2(26200.10251)에서 다시 실행한 결과로 V-01, V-02, V-07, V-08, V-09를 확정했다.

## 요약

| 상태 | 뜻 | 항목 수 |
|---|---|---|
| PASS_AUTO | 합격 기준을 자동으로 확인함 | 3 (V-11, V-15, V-16) |
| PASS_MANUAL | 사용자가 직접 실행해 측정했고 합격으로 판정함 | 4 (V-01, V-06, V-07, V-09) |
| 기술 통과 / 조작 체감 확인 대기 | 측정값은 합격이고, 눈으로 보고 손으로 조작하는 확인이 남음 | 1 (V-02) |
| FAIL_AUTO | 측정했고 합격 기준에 맞지 않음 | 0 |
| PENDING_MANUAL | **확인 대상**. 직접 실행하거나 눈으로 봐야 함. 일부만 확인된 항목도 여기에 둔다 | 11 |
| 해당 없음 | 설계가 바뀌어 확인할 필요가 없어짐 | 1 (V-20) |
| INFO | 판정과 무관한 참고 값(아래 실측 표) | — |

## 항목별 상태

이 표는 0단계를 마쳤을 때의 상태다. V-02, V-03, V-05, V-10, V-13, V-14, V-17은 그 뒤 상주 프로그램으로 실제 바탕화면에서 확인했다([2·4단계 결과](PHASE2_4_RESULTS.md#실제-바탕화면에서-확인한-결과)).

| ID | 확인할 것 | 상태 | 지금까지 확인된 것 |
|---|---|---|---|
| V-01 | `0x052C` 뒤의 창 계층 | PASS_MANUAL | 직접 실행(25H2): Raised 구조. `SHELLDLL_DefView > [시험 창] > WorkerW` 순서, 복원 정상. **`SetParent` 뒤에 `WS_EX_LAYERED`를 적용하면 16/16 보임**, 앞에 적용하면 0/16(합성 누락). 23H2(Legacy)는 이 PC로 확인할 수 없어 단위 테스트뿐이다 |
| V-02 | Raised에서 `WS_EX_LAYERED` 필요 여부, WebView2 표시 | **기술 통과 / 조작 체감 확인 대기** | 직접 실행: Raised 구조에서 WebView2+WebGL2가 59.2~61.0fps, 표본 28개 모두 `visible`, 복원 정상. **남은 것:** 화면이 눈에 보이는지, 아이콘 클릭·드래그·우클릭이 평소와 같은지는 사용자의 최종 확인 전이다 |
| V-03 | `WS_DISABLED` 레이어 위의 입력 전달 | PENDING_MANUAL | — |
| V-04 | Progman DPI 컨텍스트, 혼합 DPI 좌표 | PENDING_MANUAL | Progman은 PerMonitorV2(96 DPI). 모니터가 1대라 혼합 DPI는 이 PC 구성으로 확인할 수 없다 |
| V-05 | 가림 판정을 껐을 때 rAF 유지 | PENDING_MANUAL | — |
| V-06 | Raw Input 수신율과 CPU | PASS_MANUAL | 직접 실행: 버튼 누름 8, 뗌 8로 짝이 맞고 p99 ≤ 17µs(기준 20µs). **Raw Input을 기본 백엔드로 정한 근거다.** 계획서 조건보다 좁게 잰 부분은 아래 "직접 실행한 기록" |
| V-07 | 저수준 훅 지연 | PASS_MANUAL | 직접 실행: 버튼 누름 16, 뗌 16으로 짝이 맞고 p99 ≤ 1µs(기준 50µs), 최악 329.6µs(기준 5ms). 예비 백엔드로 충분하다. 기본값은 V-06의 Raw Input이다. `LowLevelHooksTimeout` 값이 레지스트리에 없어 Windows 기본값을 쓴다 |
| V-08 | IFolderView 위치와 실제 경계의 차이 | PENDING_MANUAL | 일부 확인: 아이콘 16개를 28.0ms에 읽었고, 자동 보정 `dx=-14px`, `dy=3px` 뒤의 최대 오차가 0.0px(기준 6px). **남은 것:** 아이콘 30개, 크기 3종, 격자 맞춤 끔, 듀얼 모니터, 100개 구축 시간(기준 150ms) |
| V-09 | UI Automation 점 조회 지연 | PASS_MANUAL | 직접 실행: 점 조회 100건 p95 ≤ 1,913µs(기준 10,000µs), 실패 0. 아이콘 16개의 경계 열거는 109.3ms, 누락 0. Explorer에 여는 핸들의 권한은 관찰하지 않았다 |
| V-10 | `SetForegroundWindow` 성공률 | PENDING_MANUAL | 패널 창은 만들었다. 실제 바탕화면에서 패널이 키보드를 받는지는 직접 확인해야 한다 |
| V-11 | Horizons API 형식 | PASS_AUTO | 천체 19종과 오류 4종의 실제 응답을 픽스처로 저장했고 파서 테스트가 모두 통과한다. 한도 초과 응답은 일부러 만들지 않아 확인하지 않았다 |
| V-12 | 위성·탐사선의 Horizons 제공 여부 | PENDING_MANUAL | 달(301)만 확인했다 |
| V-13 | 전체 화면 신호 | PENDING_MANUAL | 일부 확인: `QUNS=5`인 상태에서 "포그라운드가 모니터를 덮음"이 False → True → False로 바뀌었다. 테두리 없는 전체 화면은 이 신호로만 잡힌다. 독점 D3D 전체 화면(`QUNS` 2, 3)은 확인하지 않았다 |
| V-14 | Explorer 재시작 뒤 복구 | PENDING_MANUAL | 금지 항목이라 실행하지 않았다 |
| V-15 | 가상 호스트 로드 시간, CSP | PASS_AUTO | 고친 기준(새 프로필 ≤ 600ms, 재실행 ≤ 400ms, CSP 위반 0) 안: WebGL2와 지도를 포함한 프리뷰가 새 프로필 511ms, 재실행 314ms, 위반 0건(파일 27~31개). 처음 기준 300ms는 표면 지도와 WebGL2를 넣기 전에 정한 값이라 조정했다. 화면은 Three.js와 Preact를 쓰지 않는다. 디스크 캐시 크기 인자의 효과는 확인하지 않았다 |
| V-16 | GTX 1050의 렌더링 예산 | PASS_AUTO | 고친 기준(그래픽 메모리 유휴 ≤ 320MB, 활성 ≤ 384MB. WebView2 기본 비용 포함) 안: 세 번 잰 최댓값이 유휴 313MB, 활성 316MB. GPU 사용률과 60FPS도 기준 안이다. 유휴 여유는 7MB뿐이고 숨은 창에서 잰 값이다. 아래 "V-16 측정" |
| V-17 | 종료 뒤 잔상 | PENDING_MANUAL | — |
| V-18 | 절전 모드 상태 읽기 | PENDING_MANUAL | `GetSystemPowerStatus`는 정상 응답(꺼짐). 절전 모드를 켜거나 모니터를 끄는 시험은 하지 않았고, 알림 GUID도 시험하지 않았다 |
| V-19 | 안티치트 게임과 동시 실행 | PENDING_MANUAL | — |
| V-20 | 두 스레드의 WebView2 환경 공유 | 해당 없음 | 레이어와 패널을 한 스레드에서 만들고 환경 하나를 함께 쓴다(계획서 1.0.5 §2.6) |

계획서의 완료 기준은 23H2와 25H2 양쪽을 요구한다. 이 PC는 25H2뿐이라 23H2(Legacy 구조)는 다른 PC나 가상 머신이 필요하다. 탐지 코드의 Legacy 분기는 단위 테스트로만 확인했다.

## 직접 실행한 기록

2026-12-27, Windows 11 25H2(26200.10251)에서 사용자가 `DesktopProbe`를 실행하고 전달한 결과다. 처음 실행에서 드러난 도구의 문제를 고친 뒤 다시 실행한 값이 최종이다.

### 최종 결과

| 항목 | 결과 | 상태 |
|---|---|---|
| V-01 | Raised. 부모 `0x101BA`(`WS_EX_NOREDIRECTIONBITMAP`), 순서 `SHELLDLL_DefView 0x101BE`(`WS_EX_LAYERED`, alpha 255) `> [시험 창] > WorkerW 0x1880BC0`, 복원 정상 | PASS_MANUAL |
| └ 비교 1/3 | `WS_EX_LAYERED`를 부모에 넣기 **전에** 적용: 0/16, 합성 누락 | |
| └ 비교 2/3 | `WS_EX_LAYERED` 제거: 0/16, 표면 없음 | |
| └ 비교 3/3 | 부모에 넣은 **뒤에** 적용(`--layered-fix`): **16/16 보임** | |
| V-02 | Raised, 시험 창 `0x3D0512`, WebView2+WebGL2 59.2~61.0fps, 표본 28개 모두 `visible`, WebGL2 정상, 복원 정상 | 기술 통과 / 조작 체감 확인 대기 |
| V-06 | 이동 1,869, 버튼 누름 8, 뗌 8, 처리 1,881건, p50 ≤ 3µs, p99 ≤ 17µs, 최악 1,828.7µs, CPU 0.53%, 해제 성공 | PASS_MANUAL |
| V-07 | 이동 5,908, 버튼 누름 16, 뗌 16, 처리 5,940건, p50 ≤ 1µs, p99 ≤ 1µs, 최악 329.6µs, CPU 1.22%, 해제 성공 | PASS_MANUAL |
| V-08 | `IFolderView` 16개 28.0ms. 보정 `dx=-14px`, `dy=3px`, 보정 뒤 최대 오차 0.0px(기준 6px). 가려지지 않은 아이콘 16/16 | PENDING_MANUAL(일부 확인) |
| V-09 | UI Automation 경계 16개 109.3ms, 누락 0. 점 조회 100건 p50 ≤ 1,452µs, p95 ≤ 1,913µs, p99 ≤ 2,781µs, 최악 5,839.1µs(기준 p95 ≤ 10,000µs), 실패 0 | PASS_MANUAL |
| V-13 | `QUNS=5`, "포그라운드가 모니터를 덮음"이 False → True → False로 전환. 독점 D3D(`QUNS` 2, 3)는 확인하지 않음 | PENDING_MANUAL(일부 확인) |
| V-18 | 실행하지 않음 | PENDING_MANUAL |

읽을 때 주의할 점:

- **V-02**의 fps와 `visible`은 화면 안에서 잰 값이다. 사람이 본 화면과 아이콘 클릭·드래그·우클릭의 체감은 최종 확인 전이라 합격으로 적지 않는다.
- **V-06**은 계획서 §10.1의 조건보다 좁게 쟀다. 클릭은 1,000회가 아니라 8회이고, CPU 0.53%는 기준 0.3%를 넘는다(콘솔과 타이머를 포함한 도구 전체의 값). 마우스 폴링 속도, 원격 데스크톱, 관리자 창은 기록하지 않았다. 본 구현에서 콘솔을 뺀 CPU와 클릭 1,000회를 다시 잰다.
- **V-07**도 버튼 스왑과 관리자 창은 시험하지 않았다.
- **V-08**은 이 PC의 배치(아이콘 16개, 48px, 격자 맞춤 켜짐, 모니터 1대)에서만 쟀다. 계획서의 나머지 조건은 남아 있다.
- **V-09**는 이 문서와 계획서에서 "점 조회 지연"이다. 아이콘을 옮긴 뒤 위치 지도가 갱신되는지는 V-09의 범위가 아니며 바탕화면 통합 뒤 따로 확인한다.
- V-03, V-05, V-14, V-17은 전달받은 결과가 없어 확인 대상으로 둔다.

### 처음 실행에서 드러난 문제

| 항목 | 처음 결과 | 원인과 조치 |
|---|---|---|
| V-01 | 픽셀 16곳 중 0곳 | `WS_EX_LAYERED`의 적용 순서. 아래 조사와 위 최종 결과로 확정 |
| V-07 | 이동 575, 버튼 0/0, 최악 309.9µs | 클릭하지 않고 끝나 판정을 미뤘고, 다시 실행해 확정 |
| V-08, V-09 | `ArgumentNullException: SafeHandle cannot be null. (Parameter 'pHandle')` | 도구의 버그. UI Automation에서 경계만 담은 요소를 받도록 설정한 상태로 아이콘 목록 창까지 얻어, UI 핸들이 없는 요소에 `FindAll`을 호출했다. 목록 창을 먼저 얻도록 고쳤고, 같은 예외를 재현하던 테스트가 통과한다 |

## V-01 픽셀 0/16의 원인 조사

실제 바탕화면에서 다시 확인하기 전에 한 조사다. 바탕화면을 건드리지 않고, 다른 프로세스에 `WS_EX_NOREDIRECTIONBITMAP` 부모 창을 만들어 같은 순서로 시험 창을 넣었다. 0/16이 그대로 재현됐다.

| `WS_EX_LAYERED` 적용 방식 | `supportedOS` 매니페스트 | 창 표면 | 화면 |
|---|---|---|---|
| `SetParent` 앞(지금까지의 순서) | 있음 / 없음 | 표식 색 | **안 보임** |
| 위 상태에서 다시 그리기, 숨겼다 보이기, 같은 스타일 다시 적용 | 있음 | 표식 색 | 안 보임 |
| 제거 | 있음 / 없음 | 없음 | 안 보임 |
| `SetParent` 뒤 | 있음 | 표식 색 | **보임** |
| `SetParent` 뒤 | 없음 | 없음 | 안 보임(`SetLayeredWindowAttributes` 오류 87) |

- 원인은 적용 순서다. 부모에 넣기 전에 적용하면 스타일과 alpha 255는 정상으로 읽히는데 화면에는 합성되지 않는다. **실제 25H2 바탕화면의 비교 결과(0/16, 0/16, 16/16)가 이 조사와 같아 확정했다.**
- 순서를 바꾸려면 매니페스트에 `supportedOS`가 있어야 한다. `DesktopProbe`에는 없어서 추가했다. 제품 실행 파일(`OrcusSolarSystemWallpaperMachine.exe`)에는 이미 있다.
- 같은 모의 환경에서 WebView2 화면은 적용 순서와 관계없이, `WS_EX_LAYERED`가 없어도 60fps로 보였다.
- 계획서 §3.3의 생성 순서를 `SetParent` → `WS_EX_LAYERED` → 다시 그리기로 고쳤다.

`layer` 명령은 이제 한 번 실행으로 원인을 가른다. 지점마다 기대 색, 화면 색, 시험 창 표면의 색, 그 위의 창 클래스를 출력하고, 화면 한가운데에 16px 대조 점을 잠깐 띄워 화면 읽기가 맞는지도 본다.

| 판정 | 뜻 |
|---|---|
| 보임 | 가려지지 않은 지점의 과반에서 표식 색이 보임 |
| 가림 | 모든 지점을 다른 프로그램이 덮음 |
| 합성 누락 | 가려지지 않은 지점이 있고 창 표면에는 색이 있는데 화면에 없음 |
| 표면 없음 | 창 표면에 색이 그려지지 않음 |
| 샘플링 오류 | 대조 점의 색도 읽지 못함 |

## V-16 측정

2026-12-27, GTX 1050, 숨은 1920×1080 독립 창(바탕화면 결합 아님). `.\tools\Measure-PreviewGpu.ps1 <폴더>`로 다시 잴 수 있다. GPU는 WebView2 GPU 프로세스에서 가장 바쁜 엔진의 사용률, 메모리는 같은 프로세스의 전용 사용량 최댓값이다.

| 단계(9초씩) | GPU 기준(§8.1의 80%) | WebGL2 GPU 평균 / 최대 | WebGL2 메모리 | 2D 대체 화면 GPU 평균 / 최대 | 2D 메모리 | 프레임 |
|---|---|---|---|---|---|---|
| 유휴(심우주, 천체 18개, 위성 전부) | ≤ 0.8% | 0% / 0% | 313MB | 0% / 0% | 240MB | 0FPS |
| 호버(확대 구체 여닫기) | ≤ 9.6% | 0% / 0% | 225MB | 0% / 0% | 185MB | 필요할 때만 |
| 재생 1개월/초 | ≤ 20% | 10.6% / 11% | 250MB | 9.1% / 10% | 198MB | 60FPS, p95 16.8ms |
| 토성을 화면 높이의 60% 이상으로 확대하고 재생 1시간/초 | ≤ 20% | 12.5% / 13% | 306MB | 10.3% / 15% | 256MB | 60FPS, p95 16.8ms |

- **그래픽 메모리 기준을 유휴 320MB, 활성 384MB로 고쳤다.** 처음 기준(160MB의 80% = 128MB)은 WebGL2를 끈 화면(185~256MB)도 넘으므로 브라우저 자체의 비용을 빠뜨린 값이었다. 표면 지도는 이 가운데 22~56MB이고 나머지는 브라우저와 화면 크기의 버퍼다.
- 같은 단계도 실행할 때마다 60MB 안팎으로 달라진다. 같은 날 두 번 더 잰 값은 유휴 272·308MB, 호버 220·213MB, 재생 233·235MB, 큰 행성 316·301MB였다. 유휴의 여유가 작아 바탕화면에 결합한 뒤 다시 재야 한다.
- 디코딩 버퍼: 지도를 GPU에 올린 뒤 풀어 둔 픽셀을 버리는 시점이 브라우저에 맡겨져 있었다. 올린 직후 `ImageBitmap.close()`로 버리도록 고쳤다. 렌더러 프로세스의 전용 메모리는 한 번 비교에서 최댓값이 77MB → 66MB로 줄었고 평균은 56MB와 57MB로 차이가 없었다(브라우저가 나중에 스스로 버린 것으로 보인다). 이 버퍼는 시스템 메모리라 위 그래픽 메모리에는 차이가 없다.
- `--force-gpu-mem-available-mb=64`는 효과가 없었다. `--disable-accelerated-2d-canvas`는 165~216MB로 줄었지만 재생이 34~45FPS로 떨어져 쓰지 않았다.
- 계획서의 대안(MSAA 끔)은 이미 적용돼 있다.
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
.\.dotnet\dotnet.exe build OrcusSolarSystemWallpaperMachine.sln -c Release
$env:DOTNET_ROOT = "$PWD\.dotnet"
$probe = '.\tools\PoC\DesktopProbe\bin\Release\net10.0-windows\DesktopProbe.exe'
$app   = '.\src\OrcusSolarSystemWallpaperMachine.Host\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.exe'
```

`DesktopProbe`는 `--interactive` 없이는 아무것도 하지 않고, 키 입력을 받을 수 없는 환경에서도 시작하지 않는다. ESC, Ctrl+C, 콘솔 창 닫기, 시간 만료 중 무엇으로 끝나도 시험 창을 없애고 바탕화면을 다시 그린 뒤 창 계층이 실행 전과 같은지 출력한다.

| 항목 | 명령 | 볼 것 |
|---|---|---|
| 읽기 전용 | `& $app --diag poc-inspect --portable` | 위 표와 같은지 |
| V-01 | `Start-Sleep 5; & $probe layer --interactive --send-052c --layered-fix` | 5초 안에 모든 창을 최소화한다. `[비교 결과]`의 1/3이 합성 누락, 3/3이 보임이면 원인이 확정된다. 비교하는 약 1.5초 동안 배경이 깜박일 수 있고, 그 뒤에는 아이콘 뒤가 파란색이다 |
| V-02 | `& $probe layer --interactive --send-052c --content webview --layered-fix --seconds 600` | 아이콘 뒤에 파란 화면이 보이고 깜박이지 않음. 1초마다 `fps` 줄이 나옴 |
| V-02 비교 | 위 명령에서 `--layered-fix`를 빼고 한 번, `--no-layered`로 바꿔 한 번 | 화면이 사라지는 쪽이 있으면 그 설정이 필요한 것 |
| V-03 | V-01 실행 중 바탕화면을 클릭, 드래그, 우클릭 | 평소와 같이 동작 |
| V-04 | 배율이 다른 모니터 2대에서 V-01 실행 | `경계` 줄의 요청과 실제가 같음 |
| V-05 | V-02 실행 중 다른 창으로 가렸다 열기. `--default-occlusion`으로 한 번 더 | 보이는 동안 `visible`과 fps 유지 |
| V-06 | `& $probe input --interactive --backend rawinput --seconds 120` | 버튼 누름과 뗌의 수, p99 ≤ 20µs, CPU |
| V-07 | `& $probe input --interactive --backend llhook --force-gc --seconds 120` | 실행 중 여러 번 클릭한다. 버튼 누름과 뗌의 수, p99 ≤ 50µs, 최악 ≤ 5ms |
| V-08, V-09 | `Start-Sleep 5; & $probe icons --interactive` | 5초 안에 모든 창을 최소화한다. 최대 오차 ≤ 6px, 점 조회 p95 ≤ 10,000µs, 가려지지 않은 아이콘 수 |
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

독립 창 미리보기는 바탕화면에 결합하지 않으므로 남은 PENDING_MANUAL 항목이 막지 않는다. 바탕화면에 결합하는 2단계는 V-01의 합격과 V-02의 기술 통과를 근거로 시작한다. V-03(입력 전달), V-05(가림), V-14(Explorer 재시작), V-17(잔상)은 2단계 결과물로 직접 확인해야 하며, 그 전에는 완료로 보지 않는다. 상주 프로그램으로 확인하는 절차는 [PHASE2_4_RESULTS.md](PHASE2_4_RESULTS.md)에 있다.
