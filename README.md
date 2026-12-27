# System BG

태양계의 실제 위치를 보여 주는 Windows 배경화면. 전체 설계는 [구현 계획서](docs/IMPLEMENTATION_PLAN.md)에 있다.

바탕화면 아이콘 뒤에 태양계를 띄우는 상주 프로그램, 독립 창 프리뷰, 그 바탕이 되는 로컬 코어(카탈로그, SQLite 저장소, JPL Horizons 클라이언트, 보간, 케플러 폴백, 로그)가 있다. 상주 프로그램은 자동 시험만 마쳤고, 실제 바탕화면에서 확인할 절차는 [바탕화면 통합 결과](docs/PHASE2_4_RESULTS.md)에 있다.

## 구성

| 폴더 | 내용 |
|---|---|
| `src/SystemBG.Core` | 결과 형식, 데이터 경로, 이벤트 버스, 개인정보를 지우는 로그 |
| `src/SystemBG.Ephemeris` | 시각계, 시뮬레이션 시계, 시계 변경 감지, 케플러 전파, Horizons 클라이언트, 갱신 예약, Hermite 보간, 소스 선택 |
| `src/SystemBG.Data` | SQLite 마이그레이션, 저장소, 설정, 캐시 보존 정책, 카탈로그 검증·가져오기 |
| `src/SystemBG.Ipc` | 화면과 주고받는 메시지의 검증과 화면 세션 |
| `src/SystemBG.App` | 상주 프로그램: 레이어, 상세 패널, 트레이, 명령줄, 자체 점검 |
| `src/SystemBG.Desktop` | 바탕화면 결합과 복원, 아이콘 지도, 전역 입력, 쉬는 정책 |
| `src/SystemBG.Guardian` | 비정상 종료 때 바탕화면을 되돌리고 다시 시작하는 감시 프로그램 |
| `src/SystemBG.Host` | 읽기 전용 진단 명령, 상주 서비스 조립, 공통 WebView2 설정 |
| `src/SystemBG.Preview` | 독립 창 렌더링 프리뷰(WebView2) |
| `src/ui` | 화면: 스케일, 투영, 궤도, 히트테스트, 툴팁, 상세 패널 |
| `tools/PoC/DesktopProbe` | 바탕화면 결합과 전역 입력을 직접 시험하는 도구([결과와 명령](docs/PHASE0_RESULTS.md)) |
| `tools/CatalogBuilder` | 출처 자료에서 카탈로그, 표면 지도, 테스트 픽스처 생성 |
| `catalog`, `contracts` | 생성된 카탈로그, 플러그인 예제, JSON 스키마 |

## 빌드와 테스트

.NET SDK 10.0.4xx가 필요하다. 저장소의 `.dotnet` 폴더에 SDK가 있으면 그것을 먼저 쓴다.

```powershell
.\build\build.ps1             # 복원, 빌드(경고는 오류), 테스트
.\build\build.ps1 -Coverage   # 커버리지 포함
```

테스트는 네트워크를 쓰지 않는다. Horizons 응답은 `tests/fixtures/horizons`에 저장된 실제 응답이다.

## 바탕화면에서 실행

```powershell
$env:DOTNET_ROOT = "$PWD\.dotnet"   # .NET 10 런타임을 시스템에 설치하지 않았을 때만
$app = '.\src\SystemBG.App\bin\Release\net10.0-windows\SystemBG.App.exe'
& $app                        # 시작. 조작은 트레이 메뉴에서
& $app --quit | Out-Host      # 끝내기
& $app --restore | Out-Host   # 이상할 때: 끝내고 바탕화면을 원래대로
```

배경 그림 설정은 바꾸지 않는다. 전체 화면 앱, 잠금 화면, 원격 데스크톱, 화면 꺼짐에서는 전역 입력을 해제하고 그리기를 멈춘다. `--no-input`은 화면만 띄우고, `--self-test <폴더>`는 실제 바탕화면을 건드리지 않고 화면 밖에서 전체 흐름을 점검한다.

## 렌더링 프리뷰
바탕화면에 붙이지 않는 일반 창이다. 입력은 창 안의 마우스와 키보드만 쓰고, 네트워크 요청은 보내지 않는다. 캐시에 Horizons 자료가 있으면 그것을, 없으면 케플러 근사를 보여 준다.

```powershell
$env:DOTNET_ROOT = "$PWD\.dotnet"   # .NET 10 런타임을 시스템에 설치하지 않았을 때만
.\src\SystemBG.Preview\bin\Release\net10.0-windows\SystemBG.Preview.exe --portable
.\src\SystemBG.Preview\bin\Release\net10.0-windows\SystemBG.Preview.exe --portable --self-test <폴더>   # 숨은 창에서 화면을 점검하고 그림과 결과를 저장
.\tools\Measure-PreviewGpu.ps1 <폴더>   # 숨은 창으로 약 1분 동안 GPU 사용률, 그래픽 메모리, 프레임 간격 측정
```

`--no-webgl`을 붙이면 WebGL2가 없을 때의 2D 화면을 확인할 수 있다.

| 조작 | 동작 |
|---|---|
| 휠, `+` `−` | 확대, 축소(휠은 커서 기준) |
| 끌기 | 이동 |
| `맞춤`, `0` | 처음 크기로 |
| `실제 선형` / `가독성 압축` | 1 AU의 길이가 어디서나 같은 축척 / 먼 거리를 줄인 축척 |
| `내태양계 선형` | 화성과 소행성대까지만 실제 선형으로 |
| 행성 크기 | 행성끼리의 비율은 항상 실제와 같다. `실제 1×`는 거리와 같은 축척이라 거의 점으로 보인다 |
| 천체에 마우스 올리기 | 지금 태양광 방향으로 비춘 확대 구체와 요약 |
| 겹친 천체 누르기 | 목록에서 고르기 |

화면은 `src/ui`의 ES 모듈을 그대로 읽는다. 빌드 단계와 외부 라이브러리가 없다. 천체 본체는 WebGL2 셰이더로, 나머지는 Canvas 2D로 그린다. 표면 지도의 출처와 라이선스는 [ASSETS_ATTRIBUTION.md](docs/ASSETS_ATTRIBUTION.md)에 있고, 실측 영상이 없는 천체는 무늬를 만들어 그리고 "상상도"라고 적는다. 계산은 `js/core`에 모여 있고 단위 테스트가 .NET 안에서 그대로 실행한다. 화면과 Host가 주고받는 메시지는 `contracts/ipc`에 있다.

## 위치 확인
```powershell
$env:DOTNET_ROOT = "$PWD\.dotnet"   # .NET 10 런타임을 시스템에 설치하지 않았을 때만
$host_ = 'src\SystemBG.Host\bin\Release\net10.0-windows\SystemBG.exe'
& $host_ --diag ephem --portable                       # 현재 시각, 캐시 → 시드 → 케플러 순
& $host_ --diag ephem --portable --source kepler       # 오프라인 계산만
& $host_ --diag ephem --portable --refresh orcus       # Horizons 요청 1건으로 캐시 갱신
& $host_ --diag status --portable                      # 설정, 네트워크, 갱신 대기열(요청을 보내지 않음)
& $host_ --diag poc-inspect --portable                 # 바탕화면 창 계층, 모니터, 아이콘 배치, WebView2(읽기 전용)
```

`--portable`은 데이터와 로그를 실행 파일 옆 `data` 폴더에 저장한다. 없으면 `%LOCALAPPDATA%\SystemBG`를 쓴다.

## 카탈로그 다시 만들기

수치는 손으로 고치지 않는다. JPL·NAIF·IANA·NSSDCA 원문을 내려받아 추출하며, 필요한 파일은 스크립트 머리말에 적혀 있다. 탐사 임무의 사건(`mission_events.csv`)은 원문 문구와 주소를 함께 적는다.

```powershell
.\tools\CatalogBuilder\Extract-Sources.ps1 <원문 폴더>
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe verify-standish
tools\CatalogBuilder\bin\Release\net10.0\CatalogBuilder.exe build-catalog
```

출처를 확보하지 못한 값은 비워 둔다. 예를 들어 오르쿠스, 콰오아, 공공, 세드나의 반지름과 질량은 JPL 자료에 없어 비어 있고, 별자리 35개는 국문 이름의 출처를 찾지 못해 라틴명만 있다.
