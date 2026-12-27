<#
.SYNOPSIS
  설치 없이 쓰는 포터블 배포본을 만든다. .NET 런타임까지 들어 있어 WebView2 런타임만 있으면 된다.
.DESCRIPTION
  결과: <OutDir>\OrcusSolarSystemWallpaperMachine-<버전>-win-x64\ 폴더, 같은 이름의 zip, 기호 파일 zip, SHA256SUMS.txt
  기본은 미서명이다. 서명하려면 -SignScript를 준다(docs\RELEASE_CHECKLIST.md 참고).
.PARAMETER OutDir
  결과 폴더. 기본 artifacts\publish.
.PARAMETER SignScript
  서명할 파일 경로 배열을 -Files로 받는 스크립트. 준 경우 모든 파일의 서명이 유효해야 성공한다.
.PARAMETER IncludeSeed
  1900~2100년 전체 시드 DB(seed\README.md)를 함께 넣는다. 없거나 온전하지 않으면 실패한다. 기본은 넣지 않는다.
.PARAMETER SelfTest
  만든 배포본을 저장소 밖의 임시 폴더에 복사해 화면 밖 자체 점검을 돌린다(약 40초). 실제 바탕화면과 입력은 쓰지 않는다.
.PARAMETER NoZip
  폴더만 만든다.
.EXAMPLE
  .\scripts\publish-portable.ps1 -SelfTest
#>
[CmdletBinding()]
param([string]$OutDir, [string]$SignScript, [switch]$IncludeSeed, [switch]$SelfTest, [switch]$NoZip)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $repo 'artifacts\publish' }
$OutDir = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).Path, $OutDir))
if ("$repo$OutDir" -match '[\[\]]') { throw '저장소와 결과 폴더의 이름에는 [ ]를 쓸 수 없습니다. PowerShell이 와일드카드로 읽습니다.' }
$version = ([xml](Get-Content (Join-Path $repo 'Directory.Build.props') -Raw -Encoding UTF8)).Project.PropertyGroup.Version
$name = "OrcusSolarSystemWallpaperMachine-$version-win-x64"
$package = Join-Path $OutDir $name

# 배포본을 그 자리에서 실행했다면 data 폴더에 설정과 받은 자료가 있다. 지우지 않는다.
if (Test-Path (Join-Path $package 'data')) { throw "$package 에 사용 중인 data 폴더가 있습니다. 다른 곳으로 옮기거나 -OutDir로 다른 폴더를 지정하십시오." }
if ((Test-Path $package) -and -not (Test-Path (Join-Path $package 'portable.flag'))) { throw "$package 는 이 스크립트가 만든 폴더가 아닙니다." }

$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$dotnet = Join-Path $repo '.dotnet\dotnet.exe'
if (Test-Path $dotnet) { $env:DOTNET_ROOT = Split-Path $dotnet } else { $dotnet = (Get-Command dotnet).Source }

"1/6 게시: $name"
if (Test-Path $package) { Remove-Item $package -Recurse -Force }
$setup = Join-Path $OutDir "$name-Setup.exe" # 앞선 배포본으로 만든 설치 프로그램이 새 배포본과 섞이지 않게 한다
if (Test-Path $setup) { Remove-Item $setup }
$build = Join-Path $repo 'artifacts\build' # 개발용 bin, obj와 섞이지 않게 따로 짓는다
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
& $dotnet publish (Join-Path $repo 'src\OrcusSolarSystemWallpaperMachine.App') -c Release -r win-x64 --self-contained true --artifacts-path $build -o $package `
  -p:RestoreLockedMode=true -p:PublishReadyToRun=true "-p:PathMap=$repo=/_" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "게시 실패($LASTEXITCODE)" }

'2/6 배포용 파일'
$symbols = Join-Path $build 'symbols'
New-Item -ItemType Directory -Force $symbols | Out-Null
Get-ChildItem $package -Filter *.pdb | Move-Item -Destination $symbols
Get-ChildItem $package -Filter *.xml | Remove-Item
Set-Content (Join-Path $package 'portable.flag') '이 파일이 있으면 설정과 자료를 옆의 data 폴더에 저장합니다.' -Encoding UTF8
Copy-Item (Join-Path $PSScriptRoot 'portable\*') $package
$licenses = New-Item -ItemType Directory -Force (Join-Path $package 'licenses')
Copy-Item (Join-Path $repo 'docs\ASSETS_ATTRIBUTION.md') $licenses
Copy-Item (Join-Path $repo 'docs\licenses\*') $licenses

# 함께 넣은 패키지의 라이선스. 잠금 파일에 적힌 것과 런타임을 모두 적고, 패키지에 든 원문을 복사한다.
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$used = @{}
$lock = Get-Content (Join-Path $repo 'src\OrcusSolarSystemWallpaperMachine.App\packages.lock.json') -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($target in $lock.dependencies.PSObject.Properties) {
  foreach ($p in $target.Value.PSObject.Properties) { if ($p.Value.type -ne 'Project') { $used[$p.Name] = $p.Value.resolved } }
}
$runtime = (Get-Content (Join-Path $package 'OrcusSolarSystemWallpaperMachine.App.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
foreach ($f in $runtime) { $used["$($f.name).Runtime.win-x64"] = $f.version }
$list = foreach ($id in ($used.Keys | Sort-Object)) {
  $dir = Join-Path $cache "$($id.ToLowerInvariant())\$($used[$id])"
  $meta = ([xml](Get-Content (Get-ChildItem $dir -Filter *.nuspec).FullName -Raw -Encoding UTF8)).package.metadata
  $texts = Get-ChildItem $dir -File | Where-Object Name -match '^(LICENSE|NOTICE|THIRD-PARTY-NOTICES)(\.txt)?$'
  foreach ($t in $texts) { Copy-Item $t.FullName (Join-Path $licenses "$id-$($t.BaseName).txt") }
  $license = if ($meta.license.type -eq 'expression') { $meta.license.'#text' } else { "$id-LICENSE.txt" }
  '{0} {1}: {2}{3}' -f $id, $used[$id], $license, $(if ($meta.copyright) { ", $($meta.copyright)" })
}
Set-Content (Join-Path $licenses 'PACKAGES.txt') (@('이 배포본에 든 외부 구성 요소', '') + $list) -Encoding UTF8

'3/6 시드 DB'
if ($IncludeSeed) {
  $seed = Join-Path $repo 'seed\seed.db'; $about = Join-Path $repo 'seed\seed.json'
  if (-not (Test-Path $seed) -or -not (Test-Path $about)) { throw '전체 시드 DB가 없습니다(seed\README.md).' }
  $manifest = Get-Content $about -Raw -Encoding UTF8 | ConvertFrom-Json
  if ($manifest.scope -ne 'full') { throw '일부 천체만 든 시드라 넣지 않습니다.' }
  if ((Get-FileHash $seed -Algorithm SHA256).Hash -ne $manifest.sha256) { throw 'seed.db가 seed.json의 해시와 다릅니다.' }
  New-Item -ItemType Directory -Force (Join-Path $package 'seed') | Out-Null
  Copy-Item $seed, $about (Join-Path $package 'seed')
  '    넣음'
}
else { '    넣지 않음. 받아 둔 구간 밖의 시각은 근사 위치로 표시됩니다.' }

'4/6 서명'
if ($SignScript) {
  $files = @(Get-ChildItem $package -File | Where-Object { $_.Name -match '^OrcusSolarSystemWallpaperMachine.*\.(exe|dll)$' -or $_.Extension -eq '.ps1' } | ForEach-Object FullName)
  & $SignScript -Files $files
  $bad = @($files | Where-Object { (Get-AuthenticodeSignature $_).Status -ne 'Valid' })
  if ($bad) { throw "서명이 유효하지 않습니다: $($bad -join ', ')" }
  "    $($files.Count)개 확인"
}
else { '    서명하지 않음. 처음 실행할 때 SmartScreen 경고가 나올 수 있습니다.' }

'5/6 검사'
$errors = New-Object Collections.Generic.List[string]
foreach ($f in 'OrcusSolarSystemWallpaperMachine.App.exe', 'OrcusSolarSystemWallpaperMachine.Guardian.exe', 'OrcusSolarSystemWallpaperMachine.exe', 'coreclr.dll', 'e_sqlite3.dll', 'runtimes\win-x64\native\WebView2Loader.dll', 'portable.flag',
  'UIAutomationClient.dll', 'UIAutomationTypes.dll', 'UIAutomationProvider.dll', 'UIAutomationClientSideProviders.dll', 'WindowsBase.dll', 'PresentationCore.dll', 'DirectWriteForwarder.dll', 'PresentationNative_cor3.dll',
  'ui\layer.html', 'ui\panel.html', 'ui\settings.html', 'ui\js\layer.js', 'ui\textures\earth.jpg', 'catalog\core.catalog.json', 'catalog\link_allowlist.json',
  'README.txt', 'Restore-Desktop.cmd', 'Restore-Desktop.ps1', 'Remove-OrcusSolarSystemWallpaperMachine.cmd', 'Remove-OrcusSolarSystemWallpaperMachine.ps1', 'licenses\PACKAGES.txt', 'licenses\ASSETS_ATTRIBUTION.md') {
  if (-not (Test-Path (Join-Path $package $f))) { $errors.Add("빠진 파일: $f") }
}
# Windows 10/11 선언이 없으면 Windows가 아이콘 뒤의 레이어를 합성하지 않는다. 자체 점검은 가짜 바탕화면을 쓰므로 이것을 알아채지 못한다.
$manifest = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $package 'OrcusSolarSystemWallpaperMachine.App.exe')))
foreach ($part in '{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}', 'PerMonitorV2') { if (-not $manifest.Contains($part)) { $errors.Add("OrcusSolarSystemWallpaperMachine.App.exe의 매니페스트에 없음: $part") } }
$all = Get-ChildItem $package -Recurse -File
$all | Where-Object { $_.Extension -in '.pdb', '.log', '.dmp' -or ($_.Extension -eq '.db' -and $_.Name -ne 'seed.db') -or $_.Name -match 'Tests|xunit|PresentationFramework' } |
  ForEach-Object { $errors.Add("들어가면 안 되는 파일: $($_.Name)") }
foreach ($f in ($all | Where-Object { $_.Name -match '^OrcusSolarSystemWallpaperMachine.*\.(exe|dll)$' })) {
  # 빌드한 PC의 폴더 이름이 배포본에 남지 않아야 한다.
  $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($f.FullName))
  if ($text.IndexOf($repo, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $text.IndexOf($env:USERPROFILE, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $errors.Add("빌드 경로가 남음: $($f.Name)") }
  if ($f.VersionInfo.FileVersion -notlike "$version*") { $errors.Add("버전이 다름: $($f.Name) $($f.VersionInfo.FileVersion)") }
}
if ($errors.Count) { throw "배포본 검사 실패`n$($errors -join "`n")" }
'    파일 {0}개, {1:N0}MB' -f $all.Count, (($all | Measure-Object Length -Sum).Sum / 1MB)

if ($SelfTest) {
  $result = Join-Path $build 'self-test'
  # 받는 사람처럼 다른 폴더에 두고 다른 작업 폴더에서 실행한다. 저장소의 파일에 기대면 여기서 드러난다.
  $trial = Join-Path ([IO.Path]::GetTempPath()) "orcussolarsystemwallpapermachine-publish-$PID"
  Copy-Item $package $trial -Recurse
  $root = $env:DOTNET_ROOT; $env:DOTNET_ROOT = $null # 배포본에 든 런타임만으로 떠야 한다
  try {
    $app = Start-Process (Join-Path $trial 'OrcusSolarSystemWallpaperMachine.App.exe') -ArgumentList '--self-test', "`"$result`"" -WorkingDirectory ([IO.Path]::GetTempPath()) -PassThru
    $null = $app.Handle
    if (-not $app.WaitForExit(120000)) { $app.Kill(); $app.WaitForExit(); throw '자체 점검이 2분 안에 끝나지 않았습니다.' }
  }
  finally {
    $env:DOTNET_ROOT = $root
    try { Remove-Item $trial -Recurse -Force -ErrorAction Stop } catch { Write-Warning "임시 폴더를 지우지 못했습니다: $trial" }
  }
  $report = Join-Path $result 'self-test.json'
  if (-not (Test-Path $report)) { throw "자체 점검이 결과를 남기지 못하고 끝났습니다($($app.ExitCode)). 기록: $(Join-Path $result 'data\logs')" }
  $steps = Get-Content $report -Raw -Encoding UTF8 | ConvertFrom-Json
  $failed = @($steps | Where-Object { -not $_.Ok })
  if ($app.ExitCode -ne 0 -or $failed) { throw "자체 점검 실패($($app.ExitCode)): $(($failed | ForEach-Object { "$($_.Name) - $($_.Detail)" }) -join ', ')" }
  "    자체 점검 $(@($steps).Count)개 통과"
}

'6/6 압축'
if ($NoZip) { "    건너뜀. 폴더: $package"; return }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[AppContext]::SetSwitch('Switch.System.IO.Compression.ZipFile.UseBackslash', $false) # 다른 압축 프로그램에서도 폴더로 풀리게
$sums = foreach ($pair in @(@($package, "$name.zip"), @($symbols, "$name-symbols.zip"))) {
  $zip = Join-Path $OutDir $pair[1]
  if (Test-Path $zip) { Remove-Item $zip }
  [IO.Compression.ZipFile]::CreateFromDirectory($pair[0], $zip, [IO.Compression.CompressionLevel]::Optimal, $pair[0] -eq $package)
  '{0}  {1}' -f (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant(), $pair[1]
}
[IO.File]::WriteAllLines((Join-Path $OutDir 'SHA256SUMS.txt'), [string[]]$sums)
$sums | ForEach-Object { "    $_" }
"    {0} ({1:N0}MB)" -f (Join-Path $OutDir "$name.zip"), ((Get-Item (Join-Path $OutDir "$name.zip")).Length / 1MB)
