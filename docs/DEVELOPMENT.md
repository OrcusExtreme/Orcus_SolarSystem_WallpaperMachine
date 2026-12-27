# 개발 안내

전체 설계는 [구현 계획서](IMPLEMENTATION_PLAN.md)에 있다. 사용법은 [README](../README.md)를 본다.

## 구성

| 폴더 | 내용 |
|---|---|
| `src/OrcusSolarSystemWallpaperMachine.Core` | 결과 형식, 데이터 경로, 이벤트 버스, 개인정보를 지우는 로그, 예외 기록 |
| `src/OrcusSolarSystemWallpaperMachine.Ephemeris` | 시각계, 시뮬레이션 시계, 시계 변경 감지, 케플러 전파, Horizons 클라이언트, 갱신 예약, Hermite 보간, 소스 선택 |
| `src/OrcusSolarSystemWallpaperMachine.Data` | SQLite 마이그레이션, 저장소, 설정, 캐시 보존 정책, 카탈로그 검증·가져오기 |
| `src/OrcusSolarSystemWallpaperMachine.Ipc` | 화면과 주고받는 메시지의 검증과 화면 세션 |
| `src/OrcusSolarSystemWallpaperMachine.App` | 상주 프로그램: 레이어, 상세 패널, 설정 창, 시점 조절 모드, 트레이, 명령줄, 자체 점검 |
| `src/OrcusSolarSystemWallpaperMachine.Desktop` | 바탕화면 결합과 복원, 아이콘 지도, 전역 입력, 쉬는 정책, 자동 시작 |
| `src/OrcusSolarSystemWallpaperMachine.Guardian` | 비정상 종료 때 바탕화면을 되돌리고 다시 시작하는 감시 프로그램 |
| `src/OrcusSolarSystemWallpaperMachine.Host` | 읽기 전용 진단 명령, 상주 서비스 조립, 공통 WebView2 설정 |
| `src/OrcusSolarSystemWallpaperMachine.Preview` | 독립 창 렌더링 프리뷰(WebView2) |
| `src/ui` | 화면: 스케일, 투영, 궤도, 히트테스트, 툴팁, 상세 패널, 설정 |
| `scripts` | 배포본과 설치 프로그램 만들기, 성능과 클릭 측정, 배포본에 넣는 복구·제거 스크립트 |
| `installer` | 설치 프로그램의 Inno Setup 7 스크립트 |
| `tools/PoC/DesktopProbe` | 바탕화면 결합과 전역 입력을 직접 시험하는 도구([결과와 명령](PHASE0_RESULTS.md)) |
| `tools/CatalogBuilder` | 출처 자료에서 카탈로그, 표면 지도, 시드 DB(선택), 테스트 픽스처 생성 |
| `catalog`, `contracts` | 생성된 카탈로그, 플러그인 예제, JSON 스키마 |

화면은 `src/ui`의 ES 모듈을 그대로 읽는다. 빌드 단계와 외부 라이브러리가 없다. 천체 본체는 WebGL2 셰이더로, 나머지는 Canvas 2D로 그린다. 계산은 `js/core`에 모여 있고 단위 테스트가 .NET 안에서 그대로 실행한다. 화면과 Host가 주고받는 메시지는 `contracts/ipc`에 있다.

## 빌드와 테스트

.NET SDK 10.0.4xx가 필요하다. 저장소의 `.dotnet` 폴더에 SDK가 있으면 그것을 먼저 쓴다.

```powershell
.\build\build.ps1             # 복원, 빌드(경고는 오류), 테스트
.\build\build.ps1 -Coverage   # 커버리지 포함
```

Windows의 기본 정책은 `.ps1`을 막는다. 그때는 그 창에서 `Set-ExecutionPolicy -Scope Process Bypass`를 먼저 실행한다.

테스트는 네트워크를 쓰지 않는다. Horizons 응답은 `tests/fixtures/horizons`에 저장된 실제 응답이다.

저장소를 깊은 폴더에 두지 않는다. 이름이 길어 빌드 중간 파일의 경로가 저장소 안에서만 172자까지 간다. 저장소의 경로가 86자를 넘으면 Windows의 260자 제한에 걸릴 수 있다.

## 빌드한 것을 바로 실행

```powershell
$env:DOTNET_ROOT = "$PWD\.dotnet"   # .NET 10 런타임을 시스템에 설치하지 않았을 때만
$app = '.\src\OrcusSolarSystemWallpaperMachine.App\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.App.exe'
& $app                        # 시작
& $app --quit | Out-Host      # 끝내기
& $app --restore | Out-Host   # 이상할 때: 끝내고 바탕화면을 원래대로
```

| 인자 | 동작 |
|---|---|
| `--settings` | 설정 창도 함께 엶 |
| `--no-input` | 마우스와 단축키를 쓰지 않고 화면만 표시 |
| `--no-guardian` | 감시 프로그램 없이 실행 |
| `--no-webgl` | 2D로 그림 |
| `--safe-mode` | 바탕화면에 결합하지 않고 트레이만 표시 |
| `--portable` | 데이터와 로그를 실행 파일 옆 `data` 폴더에 저장. 없으면 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine` |
| `--self-test <폴더>` | 실제 바탕화면을 건드리지 않고 화면 밖에서 전체 흐름을 점검. 결과는 폴더의 `self-test.json`과 그림 |
| `--self-test <폴더> --clicks <횟수>` | 화면 밖에서 클릭을 되풀이하며 놓친 클릭과 늘어나는 자원을 잼 |
| `--self-test <폴더> --idle <초>` | 화면 밖에서 화면만 띄우고 기다림 |

성능 측정과 병합 전 점검은 [배포 점검표](RELEASE_CHECKLIST.md)에 있다.

## 배포본과 설치 프로그램

```powershell
.\scripts\publish-portable.ps1 -SelfTest   # 포터블 폴더와 ZIP
.\scripts\build-installer.ps1              # 그 폴더로 Setup.exe. Inno Setup 7이 필요함
```

- 설치본과 포터블은 같은 실행 파일이다. 옆에 `portable.flag`가 있으면 포터블로 동작하고, 없으면 설정과 자료를 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine`에 둔다(`AppPaths`). 그래서 `build-installer.ps1`은 이 파일과 `data` 폴더를 빼고, `OrcusSolarSystemWallpaperMachine.iss`는 둘 중 하나라도 섞여 있으면 컴파일을 멈춘다.
- `OrcusSolarSystemWallpaperMachine.iss`는 자동 시작 명령, 뮤텍스 이름, WebView2 확인 방법을 앱과 따로 적어 둔다. 앱에서 바꾸면 함께 고친다. 앞의 둘은 `InstallerTests`가 대조한다.
- 업그레이드는 새 파일을 덮어쓰기만 한다. 파일을 없애거나 이름을 바꾼 판에서는 `[InstallDelete]`로 옛 파일을 지운다.

옵션, 서명, 시험 절차는 [배포 점검표](RELEASE_CHECKLIST.md#설치-프로그램)에 있다.

## 렌더링 프리뷰

바탕화면에 붙이지 않는 일반 창이다. 입력은 창 안의 마우스와 키보드만 쓰고, 네트워크 요청은 보내지 않는다. 캐시에 Horizons 자료가 있으면 그것을, 없으면 케플러 근사를 보여 준다.

```powershell
.\src\OrcusSolarSystemWallpaperMachine.Preview\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.Preview.exe --portable
.\src\OrcusSolarSystemWallpaperMachine.Preview\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.Preview.exe --portable --self-test <폴더>   # 숨은 창에서 화면을 점검하고 그림과 결과를 저장
.\tools\Measure-PreviewGpu.ps1 <폴더>   # 숨은 창으로 약 1분 동안 GPU 사용률, 그래픽 메모리, 프레임 간격 측정
```

휠과 `+` `−`는 확대와 축소, 끌기는 이동, `0`은 처음 위치다. `--no-webgl`을 붙이면 WebGL2가 없을 때의 2D 화면을 확인할 수 있다.

## 위치 확인

```powershell
$diag = 'src\OrcusSolarSystemWallpaperMachine.Host\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.exe'
& $diag --diag ephem --portable                       # 현재 시각, 캐시 → 시드(있으면) → 케플러 순
& $diag --diag ephem --portable --source kepler       # 오프라인 계산만
& $diag --diag ephem --portable --refresh orcus       # Horizons 요청 1건으로 캐시 갱신
& $diag --diag status --portable                      # 설정, 네트워크, 갱신 대기열(요청을 보내지 않음)
& $diag --diag poc-inspect --portable                 # 바탕화면 창 계층, 모니터, 아이콘 배치, WebView2(읽기 전용)
```

## 카탈로그와 시드

수치는 손으로 고치지 않는다. JPL·NAIF·IANA·NSSDCA 원문을 내려받아 추출하며, 필요한 파일은 스크립트 머리말에 적혀 있다. 탐사 임무의 사건(`mission_events.csv`)은 원문 문구와 주소를 함께 적는다.

```powershell
.\tools\CatalogBuilder\Extract-Sources.ps1 <원문 폴더>
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe verify-standish
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe build-catalog
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe build-seed --dry-run   # 1900~2100년 시드의 행 수, 요청 수, 용량만 표시
```

시드 DB는 없어도 되며 v0.1.0 배포본에도 넣지 않는다. 만들려면 [seed/README.md](../seed/README.md)를 본다.

출처를 확보하지 못한 값은 비워 둔다. 예를 들어 오르쿠스, 콰오아, 공공, 세드나의 반지름과 질량은 JPL 자료에 없어 비어 있고, 별자리 35개는 국문 이름의 출처를 찾지 못해 라틴명만 있다.
