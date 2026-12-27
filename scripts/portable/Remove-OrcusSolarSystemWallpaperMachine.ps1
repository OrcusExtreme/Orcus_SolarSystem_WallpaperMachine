<#
.SYNOPSIS
  Orcus SolarSystem WallpaperMachine을 제거할 준비를 한다: 프로그램 끝내기, 바탕화면 복원, 자동 시작 항목과 사용자 자료 정리.
.DESCRIPTION
  무엇이 남아 있는지 먼저 보여 준다. 자동 시작 항목과 자료는 옵션을 줄 때만, 하나씩 물어보고 지운다.
  프로그램 폴더는 지우지 않는다. 끝난 뒤 폴더째 지우면 된다.
.PARAMETER RemoveAutostart
  HKCU\Software\Microsoft\Windows\CurrentVersion\Run의 OrcusSolarSystemWallpaperMachine 값을 지운다.
.PARAMETER RemoveData
  설정, 받아 둔 위치 자료, 기록을 지운다. 되돌릴 수 없다.
.EXAMPLE
  .\Remove-OrcusSolarSystemWallpaperMachine.ps1 -WhatIf -RemoveAutostart -RemoveData   # 무엇을 할지 보기만 함
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param([switch]$RemoveAutostart, [switch]$RemoveData, [string]$App)
$ErrorActionPreference = 'Stop'
if (-not $App) { $App = Join-Path $PSScriptRoot 'OrcusSolarSystemWallpaperMachine.App.exe' }

'1. 프로그램을 끝내고 바탕화면을 되돌립니다.'
& (Join-Path $PSScriptRoot 'Restore-Desktop.ps1') -App $App -WhatIf:$WhatIfPreference -Confirm:$false

''
'2. 자동 시작'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$approved = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$entry = Get-ItemProperty $run -Name OrcusSolarSystemWallpaperMachine -ErrorAction SilentlyContinue
if (-not $entry) { '   등록되어 있지 않습니다.' }
else {
  "   등록된 명령: $($entry.OrcusSolarSystemWallpaperMachine)"
  if ("$($entry.OrcusSolarSystemWallpaperMachine)".IndexOf($App, [StringComparison]::OrdinalIgnoreCase) -lt 0) { Write-Warning '이 폴더가 아닌 다른 위치의 Orcus SolarSystem WallpaperMachine이 등록되어 있습니다.' }
  if (-not $RemoveAutostart) { '   지우려면 -RemoveAutostart를 붙이십시오. 프로그램의 설정 > 일반에서 꺼도 됩니다.' }
  elseif ($PSCmdlet.ShouldProcess("$run 의 OrcusSolarSystemWallpaperMachine 값", '삭제')) {
    Remove-ItemProperty $run -Name OrcusSolarSystemWallpaperMachine -Confirm:$false
    # 작업 관리자에서 켜고 끈 기록
    if (Get-ItemProperty $approved -Name OrcusSolarSystemWallpaperMachine -ErrorAction SilentlyContinue) { Remove-ItemProperty $approved -Name OrcusSolarSystemWallpaperMachine -Confirm:$false }
    '   지웠습니다.'
  }
}

''
'3. 사용자 자료'
$folders = @(Join-Path $env:LOCALAPPDATA 'OrcusSolarSystemWallpaperMachine')
$base = Split-Path $App # 아래의 경로는 -LiteralPath로 다룬다. 폴더 이름의 [ ]가 와일드카드로 읽히면 자료를 찾지 못한다.
if (Test-Path -LiteralPath (Join-Path $base 'portable.flag')) { $folders += Join-Path $base 'data' }
$found = @($folders | Where-Object { Test-Path -LiteralPath $_ })
if (-not $found) { '   없습니다.' }
foreach ($folder in $found) {
  $size = (Get-ChildItem -LiteralPath $folder -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum / 1MB
  '   {0} ({1:N0}MB)' -f $folder, $size
  if (-not $RemoveData) { '   지우려면 -RemoveData를 붙이십시오. 설정과 받아 둔 위치 자료가 함께 지워집니다.' }
  elseif ($PSCmdlet.ShouldProcess($folder, '폴더와 그 안의 모든 파일 삭제')) {
    # 화면 프로세스는 프로그램이 끝난 뒤 몇 초 더 파일을 쥐고 있다.
    for ($i = 0; (Test-Path -LiteralPath $folder) -and $i -lt 10; $i++) {
      if ($i) { Start-Sleep -Seconds 1 }
      Remove-Item -LiteralPath $folder -Recurse -Force -Confirm:$false -ErrorAction SilentlyContinue
    }
    if (Test-Path -LiteralPath $folder) { Write-Warning "$folder 의 일부를 지우지 못했습니다. 잠시 뒤 다시 실행하십시오." } else { '   지웠습니다.' }
  }
}

''
"4. 프로그램 폴더는 직접 지우십시오: $base"
