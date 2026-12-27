# 배포 점검표

포터블 배포본을 만들고 확인하는 절차와, `main`에 합치거나 배포하기 전에 볼 목록이다. 마지막으로 확인한 날은 2026-12-27, 브랜치는 `feat/phase6-release`다.

## 상태 요약

| 항목 | 상태 |
|---|---|
| 빌드와 자동 시험 | 통과. 경고 0, 오류 0, 실패 0, 건너뜀 0 |
| 2·4단계의 실제 바탕화면 확인 | 사용자가 확인함([결과](PHASE2_4_RESULTS.md)). V-18 등 일부는 PENDING_MANUAL |
| 5단계의 실제 바탕화면 확인 | PENDING_MANUAL([절차](PHASE5_RESULTS.md#직접-확인하는-절차)) |
| 배포본의 실제 바탕화면 실행 | PENDING_MANUAL. 첫 배포본은 바탕화면에 붙은 직후 죽었고, [고친 뒤](#배포본에서만-난-문제) 화면 밖에서만 확인함 |
| 실제 바탕화면의 성능 측정 | PENDING_MANUAL |
| 코드 서명 | 하지 않음 |
| 1900~2100년 전체 시드 DB | 만들지 않음. 없으면 받아 둔 구간 밖의 시각을 근사로 표시함 |

## 배포본 만들기

```powershell
.\scripts\publish-portable.ps1 -SelfTest
```

`artifacts\publish`에 폴더, ZIP, 기호 파일 ZIP, `SHA256SUMS.txt`가 생긴다. .NET 런타임이 들어 있어 받는 쪽에는 WebView2 런타임만 있으면 된다(Windows 11에는 기본으로 있다).

| 옵션 | 뜻 |
|---|---|
| `-SelfTest` | 만든 배포본을 저장소 밖의 임시 폴더에 복사해 화면 밖 자체 점검을 돌림. 실제 바탕화면은 쓰지 않음 |
| `-RequireSeed` | 전체 시드가 없으면 실패. 공개 배포에는 이 옵션을 쓴다 |
| `-SignScript <스크립트>` | 서명(아래) |
| `-OutDir <폴더>`, `-NoZip` | 결과 위치 / 압축하지 않음 |

스크립트는 필요한 파일이 빠졌거나, 실행 파일에 Windows 10/11 호환 선언이 없거나, 시험 파일·기호 파일·로그가 섞였거나, 빌드한 PC의 경로가 남았으면 실패한다. 배포본 폴더에서 앱을 실행해 `data`가 생겼으면 덮어쓰지 않는다.

### 배포본 시험

```powershell
$try = "$env:TEMP\sbg-try"
Expand-Archive artifacts\publish\SystemBG-0.1.0-win-x64.zip $try
& "$try\SystemBG-0.1.0-win-x64\SystemBG.App.exe"          # 실행. 끝내기는 트레이에서
& "$try\SystemBG-0.1.0-win-x64\Restore-Desktop.cmd"       # 끝내고 바탕화면 되돌리기
& "$try\SystemBG-0.1.0-win-x64\Remove-SystemBG.cmd" -WhatIf -RemoveAutostart -RemoveData   # 무엇을 지울지만 표시
```

같은 폴더에 새 배포본을 덮어 풀면 `data`가 남는다. 앞의 배포본이 거듭 죽어 안전 모드가 됐다면 새 배포본도 트레이만 뜬다. 앞의 배포본에서 `--restore`를 실행하거나, 트레이 메뉴에서 안전 모드를 끝낸다.

자동 시작은 설정 → 일반에서 켜거나 끈 뒤 확인한다.

```powershell
reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v SystemBG   # 켰으면 경로와 --autostart, 껐으면 찾을 수 없다고 나옴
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

`SystemBG*.exe`, `SystemBG*.dll`, `*.ps1`이 대상이며, 하나라도 서명이 유효하지 않으면 배포본을 만들지 않는다. 압축과 해시 계산은 서명 뒤에 한다. 인증서가 없어 실제 서명으로는 시험하지 않았다.

### 시드 DB

행 수, 요청 수, 용량과 절차는 [seed/README.md](../seed/README.md)에 있다. JPL Horizons에 요청 150건을 보내므로 직접 실행한다.

## 자동 점검

```powershell
.\.dotnet\dotnet.exe build SystemBG.sln -c Release
.\.dotnet\dotnet.exe test SystemBG.sln -c Release --no-build
$env:DOTNET_ROOT = "$PWD\.dotnet"
$app = '.\src\SystemBG.App\bin\Release\net10.0-windows\SystemBG.App.exe'
& $app --self-test artifacts\check\gl | Out-Host; $LASTEXITCODE
& $app --self-test artifacts\check\2d --no-webgl | Out-Host; $LASTEXITCODE
.\.dotnet\dotnet.exe list SystemBG.sln package --vulnerable --include-transitive
```

2026-12-27의 결과다.

| 확인 | 결과 |
|---|---|
| Release 빌드 | 경고 0, 오류 0 |
| 단위 시험 | 1,248개 통과, 실패 0, 건너뜀 0 |
| 상주 앱 자체 점검 | WebGL2 71/71, Canvas 2D 71/71. 아래 배포본으로 돌린 결과 |
| 프리뷰 자체 점검 | WebGL2 37/37, Canvas 2D 35/35 |
| 배포본 자체 점검(.NET을 찾지 못하게 하고 저장소 밖에서 실행) | 71/71. ZIP을 따로 풀어 2D로 돌려도 71/71 |
| 배포본 크기 | 파일 342개, 141MB. **목표 120MB를 넘는다**(아래 "배포본에서만 난 문제"). ZIP 60MB. 시드 DB를 넣으면 약 154MB |
| 취약한 패키지 | 0건 |

자체 점검은 화면이 멈춘 시간도 재므로 다른 무거운 일과 함께 돌리지 않는다. 시험과 동시에 돌렸을 때 시작할 때의 멈춤이 기준 1,000ms를 3ms 넘어 실패한 적이 있다.

### 배포본에서만 난 문제

2026-12-27, 첫 배포본을 실제 바탕화면에서 실행하자 태양계가 잠깐 보였다가 원래 배경으로 돌아갔다. 개발용 실행 파일은 정상이었다.

- **원인**: 크기를 줄이려고 WPF 파일을 빼는 규칙(`Directory.Build.targets`)이 UI Automation까지 뺐다. 앱은 바탕화면에 붙은 직후 아이콘의 경계를 UI Automation으로 읽으므로, 그때 `UIAutomationClient`를 찾지 못해 죽었다. 감시 프로그램이 두 번 다시 시작했고, 세 번째로 죽자 안전 모드로 바꿔 원래 배경만 남았다.
- **놓친 이유**: 시험과 개발용 실행 파일은 PC에 설치된 온전한 런타임을 쓴다. 배포본의 자체 점검은 가짜 바탕화면이 아이콘 경계를 지어내 UI Automation을 부르지 않았다.
- **수정**: 우리 코드에서 참조와 네이티브 호출을 따라가 닿는 파일은 모두 남긴다. UI Automation은 `PresentationCore`와 `DirectWriteForwarder`까지 부르므로 22MB가 늘었다. 아이콘을 읽지 못하는 것만으로는 앱이 끝나지 않으며, 원인을 `icons.fail`로 남긴다.
- **재발 방지**: `PackageTests`가 빼는 목록과 참조를 대조하고, 자체 점검이 직접 만든 목록 창을 실제 UI Automation 코드로 읽는다. 둘 다 고치기 전의 목록에서는 실패한다.
- **확인**: 배포본과 같은 조건의 런타임으로 이 PC의 바탕화면 아이콘을 읽기만 했을 때 16개, `dx=-14`, `dy=3`으로 2·4단계의 기록과 같았다. 배포본을 바탕화면에 붙여 보는 것은 직접 확인해야 한다.

크기를 다시 줄이려면 .NET의 UI Automation 대신 Windows의 `IUIAutomation`을 직접 부르면 된다. WPF가 모두 빠져 119MB 정도가 되지만, 아이콘 회피를 실제 바탕화면에서 다시 확인해야 한다.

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
| CPU 평균 | 0.21% | 0.18% | 0.3% |
| GPU 3D 평균 | 0% | 0% | 1% |
| 그래픽 메모리 최대 | 87MB | 108MB | 320MB |
| 메모리 합계 | 119MB | 116MB | 320MB |
| 상주 프로그램 메모리 | 29MB | 30MB | 60MB |
| 스레드 / GDI / USER 최대 | 21 / 4 / 25 | 21 / 4 / 24 | 25 / 50 / 30 |

1920×1080의 그래픽 메모리는 프리뷰 창에서 따로 쟀다(유휴 313MB, [0단계 결과](PHASE0_RESULTS.md)의 V-16). 목표까지 7MB밖에 남지 않으므로 실제 바탕화면에서 다시 봐야 한다.

### 직접: 실제 바탕화면에서 재는 절차

앱을 실행하고 2분쯤 기다린 뒤 잰다. `measure-app.ps1`은 읽기만 하며, 항목마다 목표와 비교해 합격이나 초과로 적는다.

| 순서 | 명령이나 조작 | 합격 기준 | 상태 |
|---|---|---|---|
| 1 | `.\scripts\measure-app.ps1 -Minutes 10` | 모든 항목 합격 | PENDING_MANUAL |
| 2 | 상세 패널을 고정하고 `.\scripts\measure-app.ps1` | 메모리 합계가 1의 값 + 80MB 이하 | PENDING_MANUAL |
| 3 | 설정 창을 열고 `.\scripts\measure-app.ps1` | 메모리 합계가 1의 값 + 80MB 이하 | PENDING_MANUAL |
| 4 | 딥슬립을 1분으로 줄이고, `.\scripts\measure-app.ps1 -Minutes 5 -Csv artifacts\sleep.csv`를 시작한 뒤 전체 화면 동영상을 재생 | CSV의 마지막 표본에서 메모리 합계 70MB 이하, CPU 0.05% 이하 | PENDING_MANUAL |
| 5 | 재부팅 직후 한 번, 이어서 껐다 켜기를 아홉 번 한 뒤 아래 명령 | 첫 번째 2.5초, 나머지 1.2초 이하 | PENDING_MANUAL. 사용자의 실행 기록 두 번은 1.89초, 1.45초로 뒤의 기준을 넘었다 |
| 6 | `.\scripts\measure-app.ps1 -Minutes 1440 -Csv artifacts\soak.csv` | 메모리 증가 5% 이하, 핸들 증가 0 | PENDING_MANUAL |

시작부터 첫 화면까지의 시간은 기록에서 읽는다.

```powershell
$logs = "$env:LOCALAPPDATA\SystemBG\logs"   # 포터블이면 배포본의 data\logs
$start = $null
Get-ChildItem $logs -Filter systembg-*.log | Sort-Object LastWriteTime | Get-Content -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json } | ForEach-Object {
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
New-Item -ItemType Directory -Force "$env:TEMP\sbg-dumps" | Out-Null
$env:DOTNET_DbgEnableMiniDump = '1'
$env:DOTNET_DbgMiniDumpType = '1'
$env:DOTNET_DbgMiniDumpName = "$env:TEMP\sbg-dumps\systembg-%p.dmp"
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
| .NET이 없는 깨끗한 Windows 11에서 배포본 실행과 제거 | 위의 "배포본 시험". 끝난 뒤 폴더, 자동 시작 항목, 배경 잔상이 남지 않아야 함 |
| Windows 11 23H2(Legacy 바탕화면 구조) | 가상 머신에서 2·4단계 절차 |

## main 병합 전 점검표

저장소에는 아직 `main` 브랜치가 없다. `feat/phase6-release`가 앞선 단계의 브랜치를 모두 포함하므로, 점검을 마친 뒤 `git branch main feat/phase6-release`로 만들면 된다.

- [ ] `build`와 `test`가 경고 0, 오류 0, 실패 0, 건너뜀 0
- [ ] `--self-test`가 WebGL2와 `--no-webgl` 모두 종료 코드 0
- [ ] 5단계 절차 1~14를 실제 바탕화면에서 확인(15는 노트북이 있을 때)
- [ ] 바탕화면의 기본 조작이 그대로인지 다시 확인: 왼쪽 끌기, Ctrl+휠, 우클릭 메뉴, 아이콘 이동
- [ ] `measure-app.ps1 -Minutes 10` 합격
- [ ] 실제 클릭 1,000회에서 놓친 클릭 0
- [ ] 배포본을 다른 폴더에 풀어 실행하고 기록에 `icons.map`이 있는지 확인. 이어서 자동 시작 켜고 끄기, `Restore-Desktop.cmd`, `Remove-SystemBG.cmd` 확인
- [ ] `git log --oneline`에 의도하지 않은 커밋이 없음
- [ ] 비밀 값, 개인 경로, 데이터 파일이 커밋에 없음(`git ls-files`)

공개 배포에는 다음이 더 필요하다.

- [ ] 24시간 측정 합격
- [ ] 전체 시드 DB를 만들고 `-RequireSeed`로 배포본 생성. JPL 자료 이용 정책 재확인
- [ ] 서명. 하지 않으면 그 사실과 해시 확인 방법 안내
- [ ] 깨끗한 가상 머신(23H2, 25H2) 시험
- [ ] `Directory.Build.props`의 버전과 태그 일치

## 알려진 제한

| 항목 | 지금 동작 |
|---|---|
| 다른 창이 바탕화면을 모두 가렸을 때 멈추기 | 가려져도 1분에 한 번 그린다. 전체 화면, 잠금, 화면 꺼짐, 원격 접속에서는 멈춘다 |
| 배경 그림을 바꾸는 정적 스냅샷 모드 | 없다. 화면이 거듭 죽으면 레이어 창이 마지막 화면을 그리고, 결합하지 못하면 원래 바탕화면을 그대로 둔다 |
| 다른 라이브 배경화면 앱 감지 | 없다. 함께 쓰지 않는다 |
| 서랍형 패널, 텍스트로 복사, 궤도 다이어그램 | 카드형 패널과 수치만 있다 |
| 품질 등급, 앰비언트 모션, 타임 머신 북마크, 데이터 "지금 갱신", 카탈로그 탭 | 없다 |
| 설치 프로그램, 자동 업데이트, ARM64 | 없다. 포터블 ZIP뿐이다 |
| 배포본 크기 | 141MB로 목표 120MB를 넘는다 |
| Guardian의 Native AOT | 일반 .NET 프로그램이라 메모리 목표 5MB를 넘을 수 있다 |
| 출처를 찾지 못한 값 | 오르쿠스, 콰오아, 공공, 세드나의 반지름과 질량, 별자리 35개의 국문 이름, 위성 7개의 위치는 비워 둔다 |
