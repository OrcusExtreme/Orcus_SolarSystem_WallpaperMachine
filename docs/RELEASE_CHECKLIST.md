# 배포 점검표

포터블 배포본과 설치 프로그램을 만들고 확인하는 절차와, `main`에 합치거나 배포하기 전에 볼 목록이다. 마지막으로 확인한 날은 2026-12-27, 브랜치는 `main`이다.

## 상태 요약

| 항목 | 상태 |
|---|---|
| 빌드와 자동 시험 | 통과. 경고 0, 오류 0, 실패 0, 건너뜀 0 |
| 2·4단계의 실제 바탕화면 확인 | 사용자가 확인함([결과](PHASE2_4_RESULTS.md)). V-18 등 일부는 PENDING_MANUAL |
| 5단계의 실제 바탕화면 확인 | PENDING_MANUAL([절차](PHASE5_RESULTS.md#직접-확인하는-절차)) |
| 배포본의 실제 바탕화면 실행 | 설치본으로 확인함(ZIP과 같은 실행 파일). 바탕화면에 붙고 `--restore`로 정상 복원되며, PC를 다시 켜면 저절로 실행됨. 포터블의 제거와 .NET이 없는 PC는 PENDING_MANUAL |
| 설치 프로그램 | 컴파일과 정적 점검 통과. 실제 설치, 업그레이드, 제거, 자동 실행도 확인함. WebView2가 없는 PC는 PENDING_MANUAL([결과](#설치-프로그램-시험)) |
| 실제 바탕화면의 성능 측정 | 10분 측정에서 CPU가 목표를 조금 넘고 나머지는 합격([결과](#실제-바탕화면에서-잰-값)). 다른 측정은 PENDING_MANUAL |
| 코드 서명 | 하지 않음 |
| 1900~2100년 전체 시드 DB | v0.1.0에는 넣지 않기로 함([이유와 영향](#시드-db)) |

## 배포본 만들기

```powershell
.\scripts\publish-portable.ps1 -SelfTest
```

"이 시스템에서 스크립트를 실행할 수 없으므로"라는 오류가 나면 Windows의 기본 정책이 막은 것이다. 그 PowerShell 창에서만 풀고 다시 실행한다. 이 문서의 다른 `.ps1`도 같다.

```powershell
Set-ExecutionPolicy -Scope Process Bypass
```

`artifacts\publish`에 폴더, ZIP, 기호 파일 ZIP, `SHA256SUMS.txt`가 생긴다. .NET 런타임이 들어 있어 받는 쪽에는 WebView2 런타임만 있으면 된다(Windows 11에는 기본으로 있다).

| 옵션 | 뜻 |
|---|---|
| `-SelfTest` | 만든 배포본을 저장소 밖의 임시 폴더에 복사해 화면 밖 자체 점검을 돌림. 실제 바탕화면은 쓰지 않음 |
| `-IncludeSeed` | 전체 시드 DB를 함께 넣음. 없거나 온전하지 않으면 실패. v0.1.0에는 쓰지 않는다 |
| `-SignScript <스크립트>` | 서명(아래) |
| `-OutDir <폴더>`, `-NoZip` | 결과 위치 / 압축하지 않음 |

스크립트는 필요한 파일이 빠졌거나, 실행 파일에 Windows 10/11 호환 선언이 없거나, 시험 파일·기호 파일·로그가 섞였거나, 빌드한 PC의 경로가 남았으면 실패한다. 배포본 폴더에서 앱을 실행해 `data`가 생겼으면 덮어쓰지 않는다.

### 배포본 시험

```powershell
$try = "$env:TEMP\orcus-try"
Expand-Archive artifacts\publish\OrcusSolarSystemWallpaperMachine-0.1.1-win-x64.zip $try
$dir = "$try\OrcusSolarSystemWallpaperMachine-0.1.1-win-x64"
& "$dir\OrcusSolarSystemWallpaperMachine.App.exe"          # 실행. 끝내기는 트레이에서
& "$dir\Restore-Desktop.cmd"                               # 끝내고 바탕화면 되돌리기
& "$dir\Remove-OrcusSolarSystemWallpaperMachine.cmd" -WhatIf -RemoveAutostart -RemoveData   # 무엇을 지울지만 표시
```

같은 폴더에 새 배포본을 덮어 풀면 `data`가 남는다. 앞의 배포본이 거듭 죽어 안전 모드가 됐다면 새 배포본도 트레이만 뜬다. 앞의 배포본에서 `--restore`를 실행하거나, 트레이 메뉴에서 안전 모드를 끝낸다.

자동 시작은 설정 → 일반에서 켜거나 끈 뒤 확인한다.

```powershell
reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v OrcusSolarSystemWallpaperMachine   # 켰으면 경로와 --autostart, 껐으면 찾을 수 없다고 나옴
```

### 설치 프로그램

[Inno Setup 7](https://jrsoftware.org/isdl.php)이 필요하다. 위에서 만든 폴더를 그대로 쓰므로 `publish-portable.ps1`을 먼저 실행한다. 배포본을 다시 만들면 앞서 만든 Setup.exe는 지워진다.

```powershell
.\scripts\build-installer.ps1
```

`artifacts\publish`에 `OrcusSolarSystemWallpaperMachine-0.1.1-win-x64-Setup.exe`가 생기고 `SHA256SUMS.txt`에 한 줄이 더해진다.

| 옵션 | 뜻 |
|---|---|
| `-IncludeSeed` | 전체 시드 DB도 넣음. `publish-portable.ps1 -IncludeSeed`로 만든 배포본이 필요함. v0.1.0에는 쓰지 않는다 |
| `-StageOnly` | 컴파일하지 않고 넣을 파일만 모음. Inno Setup이 없어도 됨 |
| `-SignCommand <명령>` | 서명([아래](#서명)) |
| `-PackageDir <폴더>`, `-OutDir <폴더>`, `-Iscc <경로>` | 배포본의 위치 / 결과 위치 / 컴파일러의 위치 |

포터블에만 쓰는 `portable.flag`, `data`, `README.txt`, `Remove-OrcusSolarSystemWallpaperMachine`은 넣지 않는다. 컴파일러가 경고를 하나라도 내거나, 든 파일의 수가 넣으려던 수와 다르면 실패한다. 폴더 이름의 빈칸, 괄호, `[ ]`는 문제없다.

설치 프로그램은 다음과 같이 동작한다.

- 관리자 권한 없이 현재 사용자에게만 설치한다. x64 Windows 11이 아니거나 WebView2 런타임이 없으면 멈춘다.
- 포터블 폴더와 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine`에는 설치하지 않는다. 앞의 것은 설치본이 포터블로 동작하게 되고, 뒤의 것은 제거할 때 자료와 섞인다.
- 다시 설치할 때 자동 시작 체크는 지난번에 고른 값이 아니라 지금 상태를 따른다.
- 제거할 때는 `--restore`를 먼저 실행한다. 앱이 끝나지 않으면 아무것도 지우지 않고 멈춘다. 자동 시작 항목은 이 설치본을 가리킬 때만 지운다.

### 설치 프로그램 시험

2026-12-27에 Windows 11 25H2에서 0.1.0(커밋 `c3bbcc8`)의 Setup.exe로 1~8을 확인했다. 9는 PENDING_MANUAL이다.

- 1과 7, 8은 설치와 제거 창을 넘기며, 5와 6은 `/SILENT`와 `/VERYSILENT`로 확인했다.
- 4는 로그아웃 대신 PC를 다시 켜서 확인했다. Windows는 모든 사용자용 시작 프로그램을 하나씩 먼저 실행하므로 우리 앱의 차례가 늦을 수 있다. 이때는 Explorer가 뜬 지 1분 48초 뒤에 실행됐다. 바로 보이지 않아도 2~3분은 기다려 본다.
- 5에서는 설정 창 대신 `Run` 값을 지워 자동 시작을 껐다. 앱은 다음에 시작할 때 설정을 끔으로 맞췄다.
- 바탕화면의 상태는 `--diag poc-inspect`로 창 계층을 읽어 판정했다. 결합하면 레이어 창이 아이콘 바로 뒤에 있고, 복원하면 실행하기 전과 같다.
- 전체 화면 앱이 떠 있으면 앱은 쉬면서 바탕화면에 붙지 않는다. 시험할 때는 전체 화면 앱을 먼저 닫는다.

같은 날 0.1.1(커밋 `28c1037`)의 Setup.exe로는 판을 올리는 것만 확인했다. 0.1.0을 켜 둔 채 `/SILENT`로 설치하니 10초 만에 끝났고, 설정과 자동 시작이 그대로 남았으며, 시작 메뉴로 실행하면 바탕화면에 붙었다. 설치 스크립트는 0.1.0과 같아 나머지는 되풀이하지 않았다.

이미 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine`에 자료가 있으면 설치본이 이어서 쓴다. 포터블이 실행 중이면 먼저 끝낸다.

**앞선 이름(구 SystemBG)의 시험 설치본이 있으면 먼저 제거한다.** `AppId`가 달라 새 설치 프로그램이 알아보지 못하고, 뮤텍스 이름도 달라 둘이 함께 실행된다.

| 순서 | 할 일 | 합격 기준 |
|---|---|---|
| 1 | 설치. 자동 시작을 켠 채로 둠 | 관리자 권한을 묻지 않음. 시작 메뉴에 Orcus SolarSystem WallpaperMachine과 "Orcus SolarSystem WallpaperMachine 바탕화면 복원"이 생김. 아래 확인에서 `portable.flag`는 False, `Run` 값은 설치한 경로와 `--autostart` |
| 2 | 시작 메뉴에서 실행 | 아이콘 뒤에 태양계가 보이고, 설정 → 일반의 자동 시작이 켜져 있음. 프로그램 폴더에 `data`가 생기지 않음 |
| 3 | 시작 메뉴의 "Orcus SolarSystem WallpaperMachine 바탕화면 복원" | 앱이 끝나고 원래 바탕화면으로 돌아옴 |
| 4 | 로그아웃했다가 로그인하거나 PC를 다시 켬 | 저절로 실행됨. 몇 분 걸릴 수 있음 |
| 5 | 설정에서 자동 시작을 끄고, 앱을 켜 둔 채 Setup.exe를 다시 실행(업그레이드) | 앱을 끝내고 설치함. 자동 시작 체크가 꺼져 있고 설정이 그대로 남음 |
| 6 | 앱을 켜 둔 채 설정 → 앱에서 제거. 자료 삭제는 "아니요" | 바탕화면이 돌아온 뒤 지워짐. 프로그램 폴더, 시작 메뉴, `Run` 값이 없고 `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine`은 남음 |
| 7 | 다시 설치하고 제거. 자료 삭제는 "예" | `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine`도 없음. **지금까지의 설정과 받아 둔 자료가 지워진다** |
| 8 | 영어로 한 번 설치(`/LANG=en`) | 글이 잘리거나 섞이지 않음 |
| 9 | WebView2가 없는 PC(가상 머신)에서 실행 | 안내가 나오고, "예"를 누르면 내려받는 페이지가 열리며, 설치하지 않고 끝남 |

```powershell
$setup = '.\artifacts\publish\OrcusSolarSystemWallpaperMachine-0.1.1-win-x64-Setup.exe'
& $setup "/LOG=$env:TEMP\orcus-setup.log"             # 설치와 업그레이드. 기록을 남긴다. 창을 닫은 뒤 아래로 넘어간다
$app = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{F9D7CE7F-EBC5-460C-A897-E451B001D543}_is1').InstallLocation.TrimEnd('\')   # 고른 위치
Test-Path "$app\portable.flag"                        # False
reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v OrcusSolarSystemWallpaperMachine
& "$app\unins000.exe" "/LOG=$env:TEMP\orcus-uninstall.log"   # 제거. 설정 → 앱에서 해도 같다
Test-Path $app, "$env:LOCALAPPDATA\OrcusSolarSystemWallpaperMachine"   # 제거가 끝난 뒤. 6에서는 False, True
```

### 서명

기본은 미서명이다. 인증서가 생기면 파일 목록을 `-Files`로 받아 서명하는 스크립트를 만들어 넘긴다. 인증서와 비밀번호는 저장소에 두지 않는다.

```powershell
# sign.ps1 - 인증서 저장소에 있는 코드 서명 인증서를 쓰는 예
param([string[]]$Files)
$signtool = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'
& $signtool sign /sha1 $env:SIGN_THUMBPRINT /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 @Files
if ($LASTEXITCODE -ne 0) { throw '서명 실패' }
```

```powershell
.\scripts\publish-portable.ps1 -SignScript .\sign.ps1 -SelfTest
```

`OrcusSolarSystemWallpaperMachine*.exe`, `OrcusSolarSystemWallpaperMachine*.dll`, `*.ps1`이 대상이며, 하나라도 서명이 유효하지 않으면 배포본을 만들지 않는다. 압축과 해시 계산은 서명 뒤에 한다.

설치 프로그램은 그 배포본으로 만들면서 서명 명령을 따로 준다. Inno Setup이 `$f`를 서명할 파일로, `$q`를 큰따옴표로 바꾸고, Setup.exe와 제거 프로그램에 한 번씩 부른다. 작은따옴표로 감싸야 PowerShell이 `$`를 건드리지 않는다.

```powershell
.\scripts\build-installer.ps1 -SignCommand '$qC:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe$q sign /sha1 <지문> /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $f'
```

인증서가 없어 두 방법 모두 실제 서명으로는 시험하지 않았다. 설치 프로그램 쪽은 명령이 불리는 것과, 서명이 붙지 않으면 컴파일이 실패하는 것까지 확인했다.

### 시드 DB

v0.1.0과 v0.1.1 배포본에는 넣지 않는다. 배포본이 약 13MB 커지고, 만들 때 JPL Horizons에 요청 150건을 보내야 하기 때문이다. `CatalogBuilder build-seed`와 `-IncludeSeed`는 필요한 사람이 쓰는 선택 도구로 남긴다. 절차는 [seed/README.md](../seed/README.md)에 있다.

시드가 없을 때 위치를 구하는 방법은 다음과 같다.

| 보는 시각 | 위치 |
|---|---|
| 현재 | Horizons에서 받아 둔 자료. 처음 실행하면 1분 뒤에 받기 시작하고, 그 전에는 근사 |
| 받아 둔 구간 안 | 같은 자료. 연결이 끊겨도 쓴다. 구간은 현재를 기준으로 달 −15일~+75일, 안쪽 행성 −60일~+2년, 바깥 행성과 왜행성 −2년~+10년이며 세레스(−1년~+5년)와 세드나(−5년~+20년)만 다르다 |
| 그 밖의 시각 | 근사. **연결되어 있어도 새로 받지 않는다.** 받는 구간은 타임 머신이 아니라 현재를 따라간다 |

근사값은 화면에 "근사"라고 표시한다. 저장해 둔 Horizons 응답(행성은 1900~2100년의 10년 간격, 나머지는 그 사이의 11개 시각)과 비교했을 때 방향의 오차는 다음을 넘지 않았다.

| 천체 | 오차 |
|---|---|
| 수성, 금성, 지구, 화성, 천왕성, 해왕성 | 2050년까지 0.04°, 그 뒤 0.17° |
| 목성, 토성 | 0.34° |
| 세레스 | 3.3°(1900년). 2000~2050년에는 0.7° |
| 나머지 왜행성과 후보 | 0.02° |
| 달 | 0.5° |

세레스가 유난히 큰 것은 시드에 든 1년 간격의 궤도 요소 대신 2026년의 요소 한 벌로 계산하기 때문이다. `FallbackAccuracyTests`가 더 나빠지지 않는지 확인한다.

## 자동 점검

```powershell
.\.dotnet\dotnet.exe build OrcusSolarSystemWallpaperMachine.sln -c Release
.\.dotnet\dotnet.exe test OrcusSolarSystemWallpaperMachine.sln -c Release --no-build
$env:DOTNET_ROOT = "$PWD\.dotnet"
$app = '.\src\OrcusSolarSystemWallpaperMachine.App\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.App.exe'
& $app --self-test artifacts\check\gl | Out-Host; $LASTEXITCODE
& $app --self-test artifacts\check\2d --no-webgl | Out-Host; $LASTEXITCODE
.\.dotnet\dotnet.exe list OrcusSolarSystemWallpaperMachine.sln package --vulnerable --include-transitive
```

2026-12-27에 0.1.1로 확인한 결과다.

| 확인 | 결과 |
|---|---|
| Release 빌드 | 경고 0, 오류 0 |
| 단위 시험 | 1,279개 통과, 실패 0, 건너뜀 0 |
| 상주 앱 자체 점검 | WebGL2 72/72, Canvas 2D 72/72. 가만히 있을 때 시계를 다시 쓰지 않는지 보는 항목이 늘었다 |
| 프리뷰 자체 점검 | WebGL2 37/37, Canvas 2D 35/35 |
| 배포본 자체 점검(.NET을 찾지 못하게 하고 저장소 밖에서 실행) | 72/72. ZIP을 따로 풀어 2D로 돌려도 72/72 |
| 배포본 크기 | 파일 342개, 141MB, ZIP 60MB. 목표는 150MB 이하([이유](#크기-목표)) |
| 설치 프로그램 | Inno Setup 7.1.1로 컴파일, 경고 0, 오류 0. 파일 338개, 47MB |
| 설치할 파일만으로 자체 점검 | 0.1.0에서 71/71. 프로그램 폴더의 파일은 늘거나 바뀌지 않음. 0.1.1에서는 되풀이하지 않음 |
| 설치 스크립트의 판단 부분 | 이름을 바꾸기 전에, 설치하기 전에 반드시 멈추는 시험용 컴파일본으로 확인: WebView2 확인, 포터블 폴더와 자료 폴더 거부, 앱에 보내는 명령이 대화 상자로 막히지 않음, 자동 시작의 기본값 |
| 취약한 패키지 | 0건 |

커밋 `28c1037`에서 만든 파일이다. 0.1.0의 값은 [0.1.0 릴리스 노트](RELEASE_NOTES_v0.1.0.md#설치와-실행)에 있다. 문서만 고친 뒤에는 다시 만들지 않는다. 다시 만들면 해시가 달라진다.

| 파일 | 바이트 | SHA-256 |
|---|---|---|
| `OrcusSolarSystemWallpaperMachine-0.1.1-win-x64-Setup.exe` | 49,680,399 | `53b6153c8dbe4e7b9bb495df5c42b58c43dc511132ec45ca8fdedc9343d738b9` |
| `OrcusSolarSystemWallpaperMachine-0.1.1-win-x64.zip` | 63,250,827 | `0dc6f3c6be42023462b318fde5e1461c2d49dfdae79b8ade6a0a4c3dbda399f4` |

자체 점검은 화면이 멈춘 시간도 재므로 다른 무거운 일과 함께 돌리지 않는다. 시험과 동시에 돌렸을 때 시작할 때의 멈춤이 기준 1,000ms를 3ms 넘었고, 배포본을 막 빌드한 직후에 시작 뒤의 멈춤이 기준 500ms를 넘어 695ms로 실패한 적이 한 번 있다. 곧바로 다시 돌리면 89~93ms였다. 0.1.1에서도 두 개를 나란히 돌리거나 설치 프로그램을 컴파일하면서 돌리면 한 항목씩 실패했고, 따로 돌리면 모두 통과했다. 실패하면 배포본 스크립트를 한 번 더 실행한다. 같은 항목이 거듭 실패하면 결과에 적힌 자리("… 다음")부터 살핀다.

### 배포본에서만 난 문제

2026-12-27, 첫 배포본을 실제 바탕화면에서 실행하자 태양계가 잠깐 보였다가 원래 배경으로 돌아갔다. 개발용 실행 파일은 정상이었다.

- **원인**: 크기를 줄이려고 WPF 파일을 빼는 규칙(`Directory.Build.targets`)이 UI Automation까지 뺐다. 앱은 바탕화면에 붙은 직후 아이콘의 경계를 UI Automation으로 읽으므로, 그때 `UIAutomationClient`를 찾지 못해 죽었다. 감시 프로그램이 두 번 다시 시작했고, 세 번째로 죽자 안전 모드로 바꿔 원래 배경만 남았다.
- **놓친 이유**: 시험과 개발용 실행 파일은 PC에 설치된 온전한 런타임을 쓴다. 배포본의 자체 점검은 가짜 바탕화면이 아이콘 경계를 지어내 UI Automation을 부르지 않았다.
- **수정**: 우리 코드에서 참조와 네이티브 호출을 따라가 닿는 파일은 모두 남긴다. UI Automation은 `PresentationCore`와 `DirectWriteForwarder`까지 부르므로 22MB가 늘었다. 아이콘을 읽지 못하는 것만으로는 앱이 끝나지 않으며, 원인을 `icons.fail`로 남긴다.
- **재발 방지**: `PackageTests`가 빼는 목록과 참조를 대조하고, 자체 점검이 직접 만든 목록 창을 실제 UI Automation 코드로 읽는다. 둘 다 고치기 전의 목록에서는 실패한다.
- **확인**: 사용자가 고친 배포본(ZIP)을 실제 바탕화면(Windows 11 25H2)에서 실행했다. 기록에 남은 값은 다음과 같다.

| 기록 | 값 |
|---|---|
| `icons.map` | 3번. 모두 아이콘 16개, `calibrated=true`, `dx=-14`, `dy=3`. 2·4단계의 기록과 같음 |
| `app.crash`, `app.safeMode`, `guardian.crash`, `icons.fail` | 0건 |
| `--restore` | 원래 바탕화면으로 정상 복원 |

### 크기 목표

처음 목표는 120MB였다. v0.1.0에서는 **150MB 이하**로 바꾼다. 지금은 141MB로 9MB가 남는다.

- 늘어난 22MB는 `UIAutomationClient`와 그것이 부르는 `PresentationCore`, `DirectWriteForwarder` 등이다. 아이콘의 위치를 읽어 천체와 툴팁이 아이콘을 피하게 하는 데 필요하므로 뺄 수 없다.
- 전체 시드를 넣으면 약 154MB로 새 목표도 넘는다.
- v0.2에서 줄이는 방법: .NET의 UI Automation 대신 Windows의 COM 인터페이스 `IUIAutomation`을 직접 부른다. WPF가 모두 빠져 119MB 정도가 된다. 아이콘 회피를 실제 바탕화면에서 다시 확인해야 하므로 v0.1.0에서는 하지 않는다.

## 성능과 메모리 측정

목표는 구현 계획서 §8.1이다. 바탕화면이 보이고 마우스를 움직이지 않을 때의 값이다.

### 자동: 화면 밖에서 잰 값

```powershell
$p = Start-Process $app '--self-test artifacts\check\idle --idle 85' -PassThru
Start-Sleep 12
.\scripts\measure-app.ps1 -ProcessId $p.Id
```

1280×800 가짜 바탕화면에서 1분 동안 잰 값이다. 실제 해상도, 바탕화면 결합, 감시 프로그램이 빠져 있으므로 합격 판정에는 쓰지 않는다.

| 항목 | WebGL2 | Canvas 2D | 목표 |
|---|---|---|---|
| CPU 평균 | 0.21~0.94% | 0.18% | 0.3% |
| GPU 3D 평균 | 0% | 0% | 1% |
| 그래픽 메모리 최대 | 87MB | 108MB | 320MB |
| 메모리 합계 | 119~125MB | 116MB | 320MB |
| 상주 프로그램 메모리 | 29~35MB | 30MB | 60MB |
| 스레드 / GDI / USER 최대 | 24 / 4 / 26 | 21 / 4 / 24 | 25 / 50 / 60 |

**CPU는 PC의 상태에 따라 크게 흔들린다.** 처음에는 0.21%였는데, 같은 날 원격 데스크톱 창과 편집기를 켜 둔 상태로 다시 재니 0.48%, 0.80%, 0.94%로 목표를 넘었다. 0.21%를 쟀던 커밋과 나란히 돌리면 그쪽이 0.79%, 지금 코드가 0.54%였으므로 코드가 바뀌어 늘어난 것은 아니다. 목표를 지키는지는 아래의 10분 측정으로 판정한다. Canvas 2D는 처음 한 번만 쟀다.

1920×1080의 그래픽 메모리는 프리뷰 창에서 따로 쟀다(유휴 313MB, [0단계 결과](PHASE0_RESULTS.md)의 V-16). 목표까지 7MB밖에 남지 않아 걱정했지만, 실제 바탕화면에서는 최대 259MB였다([결과](#실제-바탕화면에서-잰-값)).

### 직접: 실제 바탕화면에서 재는 절차

앱을 실행하고 2분쯤 기다린 뒤 잰다. `measure-app.ps1`은 읽기만 하며, 항목마다 목표와 비교해 합격이나 초과로 적는다.

| 순서 | 명령이나 조작 | 합격 기준 | 상태 |
|---|---|---|---|
| 1 | `.\scripts\measure-app.ps1 -Minutes 10` | 모든 항목 합격(증가 항목은 6에서 판정) | **초과**: CPU. 나머지는 합격([결과](#실제-바탕화면에서-잰-값)) |
| 2 | 상세 패널을 고정하고 `.\scripts\measure-app.ps1` | 메모리 합계가 1의 값 + 80MB 이하 | PENDING_MANUAL |
| 3 | 설정 창을 열고 `.\scripts\measure-app.ps1` | 메모리 합계가 1의 값 + 80MB 이하 | PENDING_MANUAL |
| 4 | 딥슬립을 1분으로 줄이고, `.\scripts\measure-app.ps1 -Minutes 5 -Csv artifacts\sleep.csv`를 시작한 뒤 전체 화면 동영상을 재생 | CSV의 마지막 표본에서 메모리 합계 70MB 이하, CPU 0.05% 이하 | PENDING_MANUAL |
| 5 | 재부팅 직후 한 번, 이어서 껐다 켜기를 아홉 번 한 뒤 아래 명령 | 첫 번째 2.5초, 나머지 1.2초 이하 | 재부팅 직후 한 번은 2.45초로 합격. 나머지 아홉 번은 PENDING_MANUAL이며, 앞선 기록 두 번은 [목표를 넘음](#시작-시간) |
| 6 | `.\scripts\measure-app.ps1 -Minutes 1440 -Csv artifacts\soak.csv` | 메모리 증가 5% 이하, 핸들 증가 0 | PENDING_MANUAL |

표본은 잴 때마다 CSV에 더하므로 6을 재다가 끊겨도 그때까지의 값이 남는다.

### 실제 바탕화면에서 잰 값

2026-12-27에 설치본(커밋 `c3bbcc8`)을 1920×1080 바탕화면에서 10분씩 두 번 쟀다. 바탕화면이 보이는 채로 입력은 각각 한 번뿐이었고, 다른 프로그램까지 더한 PC 전체의 CPU는 평균 15%와 14%였다.

| 항목 | 켠 지 4분 뒤 | 켠 지 23분 뒤 | 목표 | 판정 |
|---|---|---|---|---|
| CPU 평균 | 0.36% | 0.34% | 0.3% | **초과** |
| GPU 3D 평균 | 0% | 0% | 1% | 합격 |
| 그래픽 메모리 최대 | 259MB | 259MB | 320MB | 합격 |
| 메모리 합계 | 130MB | 132MB | 320MB | 합격 |
| 상주 / 감시 / WebView2 | 40 / 3.4 / 87MB | 40 / 3.3 / 89MB | 60 / 5 / 255MB | 합격 |
| 스레드 / GDI 최대 | 25 / 15 | 22 / 15 | 25 / 50 | 합격 |
| USER 최대 | 47 | 45 | 60 | 합격 |
| 핸들 / GDI + USER 증가 | 17 / 1 | -15 / 0 | 0 / 0 | 6에서 판정 |

**CPU는 매초 시계 문구를 다시 쓰는 일이 가장 많이 쓴다.** 프로세스별로 70초 동안 1초마다 재니 73%를 화면 쪽(GPU 프로세스와 렌더러)이 썼고, 대부분 매초 고르게 나왔다. 나머지 27%는 상주 프로그램이 1초와 5초마다 하는 점검이다. 화면 밖 자체 점검 세 벌을 나란히 1분 돌려 원인을 가렸다(화면 쪽 CPU의 초당 중앙값).

| 조건 | 화면 쪽 CPU |
|---|---|
| 0.1.0 그대로 | 0.110% |
| 초 표시만 끔 | 0.107% |
| 초 표시를 끄고, 글자가 같으면 다시 쓰지 않도록 고친 사본 | 0.004% |

0.1.0은 `stage.js`의 `updateTime`이 글자가 그대로여도 매초 다시 써넣어 화면을 새로 그리게 했다. 그래서 초 표시를 꺼도 CPU가 줄지 않았다. **0.1.1에서 둘 다 고쳤다.** 글자가 바뀔 때만 쓰고, 초 표시는 기본으로 끈다. 초 표시를 켜면 매초 글자가 바뀌므로 줄어든 만큼 다시 쓴다. 자체 점검은 시작할 때 설정을 초기화하므로, 설정에 따른 차이는 이 방법으로 잴 때 화면 코드에 직접 넣어야 한다.

**USER 핸들은 새는 것이 아니라 기본으로 필요한 수가 처음 목표(30)보다 많았다.** 45개를 종류와 스레드별로 모두 나눴다.

| 종류 | 수 | 만든 곳 |
|---|---|---|
| 창 | 23 | 우리 코드가 직접 만든 것은 5개(알림, 레이어, 상세 패널, 트레이, 마우스 입력). 나머지는 WebView2, WinForms, .NET, COM, GDI+, 한글 입력기(IME)가 만든 숨은 창 |
| 입력기 문맥 | 10 | Windows가 스레드마다 하나씩 |
| 창 이벤트 훅 | 7 | 우리 코드는 1개(전체 화면 감지). 나머지는 라이브러리 |
| 아이콘과 커서 / 타이머 / 마우스 입력 등록 | 2 / 2 / 1 | 트레이 아이콘, 1초 타이머 등 |

처음 목표 30은 재 보기 전에 정한 값이고, 숨은 창과 입력기 문맥은 줄일 방법이 마땅치 않다. 그래서 목표를 **60**으로 올렸다. 새는지는 24시간 측정(위 표의 6)의 "증가 0"으로 판정한다.

### 시작 시간

프로그램을 실행하고 첫 화면이 나올 때까지 **1.45초와 1.89초**가 걸렸다. 다시 켤 때의 목표 1.2초보다 0.25~0.69초 길다. 재부팅 직후에는 설치본으로 한 번 재어 **2.45초**였고 목표 2.5초 안이다.

아래는 2·4단계에서 사용자가 개발용 빌드를 두 번 실행한 기록을 나눈 값이다.

| 구간 | 첫 번째 | 두 번째 | 계획서 §8.1의 추정 |
|---|---|---|---|
| 프로그램 시작 → 바탕화면에 결합 | 0.52초 | 0.56초 | 0.48초 |
| 결합 → 화면 페이지를 열기 시작(WebView2 준비) | 0.37초 | 0.44초 | 0.6~1.2초 |
| 페이지를 열기 시작 → 첫 화면 | 1.00초 | 0.46초 | 0.3초 |
| 합계 | 1.89초 | 1.45초 | 1.38~1.98초 |

- 계획서의 추정을 더하면 가장 짧아도 1.38초다. 1.2초는 구간별 추정과 맞지 않는 목표였다.
- 시간의 62~72%는 WebView2를 띄우고 첫 화면을 그리는 데 든다. 두 기록의 차이도 거의 여기서 났다.
- 두 번뿐이고, 미리 컴파일한(ReadyToRun) 배포본으로 잰 값도 아니다. 위 표의 5를 배포본으로 재기 전에는 목표를 바꾸거나 합격으로 적지 않는다.

시작 시간은 기록에서 읽는다.

```powershell
$logs = "$env:LOCALAPPDATA\OrcusSolarSystemWallpaperMachine\logs"   # 포터블이면 배포본의 data\logs
$start = $null
Get-ChildItem $logs -Filter orcussolarsystemwallpapermachine-*.log | Sort-Object LastWriteTime | Get-Content -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json } | ForEach-Object {
  if ($_.evt -eq 'app.start') { $start = [datetime]$_.'@t' }
  elseif ($_.evt -eq 'ui.firstFrame' -and $start) { '{0:s}  {1:0.00}초' -f $start, ([datetime]$_.'@t' - $start).TotalSeconds; $start = $null }
}
```

## 클릭 1,000회

### 자동: 가짜 바탕화면

```powershell
& $app --self-test artifacts\check\clicks --clicks 1000 | Out-Host; $LASTEXITCODE   # 약 30초
```

천체와 빈 곳을 번갈아 눌러 패널을 500번 열고 500번 닫는다. 클릭은 입력 줄에 바로 넣으므로 Windows가 전달하는 부분은 확인하지 못한다.

| 항목 | WebGL2 | Canvas 2D | 기준 |
|---|---|---|---|
| 받은 누름 / 뗌 / 처리 | 1,000 / 1,000 / 1,000 | 1,000 / 1,000 / 1,000 | 모두 1,000 |
| 클릭에서 패널까지 p95(최대) | 42ms(145ms) | 56ms(181ms) | p95 150ms |
| GDI 핸들 | 12 → 12 | 11 → 11 | 5개 넘게 늘지 않음 |
| USER 핸들 | 39 → 40 | 39 → 42 | 5개 넘게 늘지 않음 |
| 상주 프로그램 메모리 | 42.8 → 36.2MB | 42.4 → 42.0MB | 5% 넘게 늘지 않음 |

USER 핸들은 4,000번을 눌러도 38 → 41, 41 → 40이었다. 클릭 수에 비례해 늘지 않으므로 누수가 아니라 스레드 수에 따른 오르내림으로 본다.

### 직접: 실제 바탕화면(V-06)

앱을 실행한 상태에서 다음을 실행하고 화면의 안내를 따른다. 실제 마우스 클릭을 1,000번 보내므로 약 2분 동안 마우스를 만지지 않는다.

```powershell
.\scripts\measure-clicks.ps1 -Interactive
```

- 합격 기준: 보냄, 받은 누름, 받은 뗌, 처리가 모두 1,000.
- 커서가 움직이거나, Esc를 누르거나, 커서 밑이 바탕화면이 아니면 멈춘다. 커서 밑에 아이콘이 있으면 시작하지 않는다.
- 이 스크립트는 문법과, 창과 기록을 읽는 부분만 시험했다. 클릭을 보내는 부분은 아직 실행하지 않았다(PENDING_MANUAL). 처음에는 `-Count 20`으로 해 본다.
- 입력 콜백의 지연(p99 20µs 이하)은 `DesktopProbe input --interactive --seconds 120`으로 잰다([0단계 결과](PHASE0_RESULTS.md)에서는 17µs).

## 기록과 덤프

로그는 `logs` 폴더에 파일당 2MB, 최대 5개까지 남는다. 사용자 폴더, 설치 폴더, 공유 폴더 이름, SID, IP, 이메일은 가려서 적고, 창 제목과 아이콘 이름은 처음부터 적지 않는다. 처리하지 못한 예외는 `app.crash`로 남는다.

메모리 덤프는 기본으로 만들지 않는다. 메모리에는 가릴 수 없는 경로와 이름이 들어 있기 때문이다. 원인을 찾는 데 꼭 필요하면 PowerShell 창 하나에서만 켜고 실행한다.

```powershell
New-Item -ItemType Directory -Force "$env:TEMP\orcus-dumps" | Out-Null
$env:DOTNET_DbgEnableMiniDump = '1'
$env:DOTNET_DbgMiniDumpType = '1'
$env:DOTNET_DbgMiniDumpName = "$env:TEMP\orcus-dumps\orcussolarsystemwallpapermachine-%p.dmp"
& $app
```

다른 사람에게 문제를 알릴 때는 `logs`만 보낸다. `webview2` 폴더에는 가리지 않은 경로가 있다. WebView2가 스스로 남기는 덤프는 최근 5개, 합계 200MB까지만 둔다.

## 직접 확인할 것

자동으로 확인할 수 없어 `PENDING_MANUAL`로 남긴 항목이다.

| 항목 | 방법 |
|---|---|
| V-18 절전 모드, 모니터 끄기, 원격 데스크톱 | [2·4단계 절차](PHASE2_4_RESULTS.md#직접-확인하는-절차)의 12 |
| V-04 배율이 다른 모니터 여러 대 | 같은 절차의 13. 모니터 두 대가 필요함 |
| V-08 아이콘 30개 이상, 크기 3종, 격자 맞춤 끔 | 같은 절차의 5, 8 |
| V-19 안티치트 게임과 함께 실행 | 경고나 차단이 없는지 확인 |
| 5단계 기능 15가지 | [5단계 절차](PHASE5_RESULTS.md#직접-확인하는-절차) |
| 성능 6가지와 실제 클릭 1,000회 | 위의 두 절차 |
| WebView2가 없는 PC에서의 안내 | 위의 [설치 프로그램 시험](#설치-프로그램-시험) 9 |
| .NET이 없는 깨끗한 Windows 11에서 배포본 실행과 제거 | 위의 "배포본 시험". 끝난 뒤 폴더, 자동 시작 항목, 배경 잔상이 남지 않아야 함 |
| Windows 11 23H2(Legacy 바탕화면 구조) | 가상 머신에서 2·4단계 절차 |

## main 병합 전 점검표

v0.1.0을 기준으로 끝낸 것에 표시했다.

- [x] `build`와 `test`가 경고 0, 오류 0, 실패 0, 건너뜀 0
- [x] `--self-test`가 WebGL2와 `--no-webgl` 모두 종료 코드 0
- [x] 이름을 바꾼 배포본을 실제 바탕화면에서 실행하고 기록에 `icons.map`이 있는지 확인. `--restore`로 복원(설치본으로 확인)
- [ ] 5단계 절차 1~14를 실제 바탕화면에서 확인(15는 노트북이 있을 때)
- [x] 바탕화면의 기본 조작이 그대로인지 다시 확인: 왼쪽 끌기, Ctrl+휠, 우클릭 메뉴, 아이콘 이동(사용자가 설치본으로 확인)
- [ ] `measure-app.ps1 -Minutes 10` 합격. 두 번 쟀고 CPU 0.34~0.36%(목표 0.3%)만 남음
- [ ] 실제 클릭 1,000회에서 놓친 클릭 0
- [ ] 배포본에서 자동 시작 켜고 끄기, `Restore-Desktop.cmd`, `Remove-OrcusSolarSystemWallpaperMachine.cmd` 확인
- [x] 설치 프로그램 시험 1~8을 실제 PC에서 확인(9는 WebView2가 없는 PC가 있을 때)
- [x] `git log --oneline`에 의도하지 않은 커밋이 없음
- [x] 비밀 값, 개인 경로, 데이터 파일이 커밋에 없음(`git ls-files`)

v0.1.1부터는 `main`에서 바로 작업한다. 새 판을 낼 때는 문서까지 커밋한 뒤 태그를 붙여 함께 올린다.

```powershell
git tag -a v0.1.1 -m "Orcus SolarSystem WallpaperMachine v0.1.1"
git push origin main v0.1.1
```

이미 올린 태그는 옮기지 않는다. 고칠 것이 있으면 판 번호를 올린다.

공개 배포에는 다음이 더 필요하다.

- [ ] 24시간 측정 합격
- [ ] 서명. 하지 않으면 그 사실과 해시 확인 방법 안내
- [ ] 깨끗한 가상 머신(23H2, 25H2) 시험
- [ ] `Directory.Build.props`의 버전과 태그 일치
- [ ] 시드 DB를 넣는 판에서만: JPL 자료 이용 정책 재확인

## 알려진 제한

| 항목 | 지금 동작 |
|---|---|
| 다른 창이 바탕화면을 모두 가렸을 때 멈추기 | 가려져도 1분에 한 번 그린다. 전체 화면, 잠금, 화면 꺼짐, 원격 접속에서는 멈춘다 |
| 배경 그림을 바꾸는 정적 스냅샷 모드 | 없다. 화면이 거듭 죽으면 레이어 창이 마지막 화면을 그리고, 결합하지 못하면 원래 바탕화면을 그대로 둔다 |
| 다른 라이브 배경화면 앱 감지 | 없다. 함께 쓰지 않는다 |
| 서랍형 패널, 텍스트로 복사, 궤도 다이어그램 | 카드형 패널과 수치만 있다 |
| 품질 등급, 앰비언트 모션, 타임 머신 북마크, 데이터 "지금 갱신", 카탈로그 탭 | 없다 |
| 자동 업데이트, ARM64 | 없다. 새 판은 Setup.exe를 다시 실행하거나 ZIP을 풀어 바꾼다 |
| 포터블에서 설치본으로 옮기기 | 설정과 자료를 저절로 옮기지 않는다 |
| 시드 DB | 없다. 받아 둔 구간 밖의 시각은 연결되어 있어도 근사로 보인다([오차](#시드-db)) |
| 시작 시간 | 1.45~1.89초로 목표 1.2초를 넘는다([내역](#시작-시간)) |
| 배포본 크기 | 141MB. 처음 목표 120MB를 150MB로 바꿨고 v0.2에서 줄인다([이유](#크기-목표)) |
| Guardian의 Native AOT | 일반 .NET 프로그램이라 메모리 목표 5MB를 넘을 수 있다 |
| 출처를 찾지 못한 값 | 오르쿠스, 콰오아, 공공, 세드나의 반지름과 질량, 별자리 35개의 국문 이름, 위성 7개의 위치는 비워 둔다 |
