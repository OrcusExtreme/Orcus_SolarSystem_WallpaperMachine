<#
.SYNOPSIS
  포터블 배포본으로 Windows 설치 프로그램(Setup.exe)을 만든다. Inno Setup 7이 필요하다.
.DESCRIPTION
  먼저 scripts\publish-portable.ps1로 배포본 폴더를 만들어 둔다. 포터블에만 쓰는 파일(portable.flag, data, README.txt, Remove-OrcusSolarSystemWallpaperMachine)을 빼고
  복사한 폴더로 installer\OrcusSolarSystemWallpaperMachine.iss를 컴파일한다. 만든 설치 프로그램을 실행하지는 않는다.
  결과: <OutDir>\OrcusSolarSystemWallpaperMachine-<버전>-win-x64-Setup.exe. 해시는 같은 폴더의 SHA256SUMS.txt에도 적는다.
.PARAMETER PackageDir
  배포본 폴더. 기본 <OutDir>\OrcusSolarSystemWallpaperMachine-<버전>-win-x64.
.PARAMETER OutDir
  결과 폴더. 기본 artifacts\publish.
.PARAMETER IncludeSeed
  배포본에 든 전체 시드 DB도 넣는다. publish-portable.ps1 -IncludeSeed로 만든 배포본이 필요하다. 기본은 넣지 않는다.
.PARAMETER Iscc
  ISCC.exe의 위치. 기본은 Inno Setup 7의 설치 폴더에서 찾는다.
.PARAMETER SignCommand
  Setup.exe와 제거 프로그램에 서명할 명령. $f는 파일, $q는 큰따옴표로 바뀐다(docs\RELEASE_CHECKLIST.md 참고). 기본은 미서명이다.
.PARAMETER StageOnly
  컴파일하지 않고 설치 프로그램에 넣을 폴더만 만든다. Inno Setup이 없어도 된다.
.EXAMPLE
  .\scripts\publish-portable.ps1 -SelfTest; .\scripts\build-installer.ps1
#>
[CmdletBinding()]
param([string]$PackageDir, [string]$OutDir, [switch]$IncludeSeed, [string]$Iscc, [string]$SignCommand, [switch]$StageOnly)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$here = (Get-Location).ProviderPath
# 경로의 [ ]를 와일드카드로 읽지 않도록 파일은 .NET이나 -LiteralPath로만 다룬다.
$version = ([xml][IO.File]::ReadAllText([IO.Path]::Combine($repo, 'Directory.Build.props'))).Project.PropertyGroup.Version
$name = "OrcusSolarSystemWallpaperMachine-$version-win-x64"
if (-not $OutDir) { $OutDir = [IO.Path]::Combine($repo, 'artifacts\publish') }
$OutDir = [IO.Path]::GetFullPath([IO.Path]::Combine($here, $OutDir)).TrimEnd('\')
if (-not $PackageDir) { $PackageDir = [IO.Path]::Combine($OutDir, $name) }
$PackageDir = [IO.Path]::GetFullPath([IO.Path]::Combine($here, $PackageDir)).TrimEnd('\')
$stage = [IO.Path]::Combine($OutDir, "$name-Setup.stage")

'1/3 넣을 파일'
foreach ($file in 'OrcusSolarSystemWallpaperMachine.App.exe', 'OrcusSolarSystemWallpaperMachine.Guardian.exe', 'portable.flag') {
  if (-not [IO.File]::Exists([IO.Path]::Combine($PackageDir, $file))) { throw "$PackageDir 에 $file 이 없습니다. 먼저 .\scripts\publish-portable.ps1을 실행하십시오." }
}
if ($IncludeSeed -and -not [IO.File]::Exists([IO.Path]::Combine($PackageDir, 'seed\seed.db'))) { throw '배포본에 시드 DB가 없습니다. publish-portable.ps1 -IncludeSeed로 다시 만드십시오.' }
if ([IO.Directory]::Exists($stage)) { [IO.Directory]::Delete($stage, $true) }
$skip = '^(portable\.flag|README\.txt|Remove-OrcusSolarSystemWallpaperMachine\.(cmd|ps1)|data\\.*{0})$' -f $(if (-not $IncludeSeed) { '|seed\\.*' })
$count = 0; $bytes = 0
foreach ($file in [IO.Directory]::GetFiles($PackageDir, '*', 'AllDirectories')) { # 파일만 옮기므로 빈 data 폴더는 생기지 않는다
  $relative = $file.Substring($PackageDir.Length + 1)
  if ($relative -match $skip) { continue }
  if ($relative -match '(^|\\)portable\.flag$|\.(pdb|log|dmp|db-wal|db-shm)$' -or ($relative -match '\.db$' -and $relative -ne 'seed\seed.db')) { throw "들어가면 안 되는 파일: $relative" }
  $to = [IO.Path]::Combine($stage, $relative)
  [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($to))
  [IO.File]::Copy($file, $to)
  $count++; $bytes += ([IO.FileInfo]$to).Length
}
'    파일 {0}개, {1:N0}MB. 시드 DB {2}' -f $count, ($bytes / 1MB), $(if ($IncludeSeed) { '넣음' } else { '넣지 않음' })
if ($StageOnly) { "    컴파일하지 않음. 폴더: $stage"; return }

try {
  '2/3 컴파일'
  $built = [Diagnostics.FileVersionInfo]::GetVersionInfo([IO.Path]::Combine($stage, 'OrcusSolarSystemWallpaperMachine.App.exe'))
  if ($built.FileVersion -notlike "$version*") { throw "배포본의 버전($($built.FileVersion))이 Directory.Build.props($version)와 다릅니다." }
  if (-not $Iscc) {
    $Iscc = @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)}) | ForEach-Object { "$_\Inno Setup 7\ISCC.exe" } | Where-Object { [IO.File]::Exists($_) } | Select-Object -First 1
  }
  if (-not $Iscc -or -not [IO.File]::Exists($Iscc)) { throw 'Inno Setup 7의 ISCC.exe를 찾지 못했습니다. https://jrsoftware.org/isdl.php 에서 설치하거나 -Iscc로 위치를 지정하십시오.' }
  $setup = [IO.Path]::Combine($OutDir, "$name-Setup.exe")
  [IO.File]::Delete($setup)
  $options = @("--define=AppVersion=$version", "--define=StageDir=$stage", "--output-dir=$OutDir", "--output-filename=$name-Setup", '--no-ide-signtools')
  if ($SignCommand) { $options += "--signtool=release=$SignCommand", '--define=SignToolName=release' }
  # ISCC는 경고와 오류를 표준 오류로 보낸다. PowerShell 5.1은 그것을 예외로 바꾸므로 여기서만 풀어 둔다.
  $output = & { $ErrorActionPreference = 'Continue'; & $Iscc @options ([IO.Path]::Combine($repo, 'installer\OrcusSolarSystemWallpaperMachine.iss')) 2>&1 | ForEach-Object { "$_" } }
  $exit = $LASTEXITCODE
  $warnings = @($output | Where-Object { $_ -match '^\s*Warning\b' })
  if ($exit -ne 0 -or $warnings) { throw "컴파일 실패(종료 코드 $exit, 경고 $($warnings.Count)개)`n$(@($warnings) + @($output | Select-Object -Last 10) -join "`n")" }
  $packed = @($output | Where-Object { $_ -match '^\s*(Compressing|Storing): ' }).Count
  if ($packed -ne $count) { throw "설치 프로그램에 든 파일이 ${packed}개로, 넣으려던 ${count}개와 다릅니다." }
  "    Inno Setup $(& $Iscc --version), 경고 0, 오류 0, 파일 ${packed}개"
  "    앱 버전 $($built.ProductVersion)"
}
finally { [IO.Directory]::Delete($stage, $true) }

'3/3 결과'
if ($SignCommand) {
  if ((Get-AuthenticodeSignature -LiteralPath $setup).Status -ne 'Valid') { throw "서명이 유효하지 않습니다: $setup" }
}
else { '    서명하지 않음. 처음 실행할 때 SmartScreen 경고가 나올 수 있습니다.' }
$line = '{0}  {1}' -f (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant(), "$name-Setup.exe"
$sums = [IO.Path]::Combine($OutDir, 'SHA256SUMS.txt')
$others = @(if ([IO.File]::Exists($sums)) { [IO.File]::ReadAllLines($sums) | Where-Object { -not $_.EndsWith("  $name-Setup.exe") } })
[IO.File]::WriteAllLines($sums, [string[]]($others + $line))
"    $line"
'    {0} ({1:N1}MB, {2:N0}바이트)' -f $setup, (([IO.FileInfo]$setup).Length / 1MB), ([IO.FileInfo]$setup).Length
