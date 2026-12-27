<#
.SYNOPSIS
  바탕화면을 원래대로 되돌린다. Orcus SolarSystem WallpaperMachine이 실행 중이면 끝낸다. 여러 번 실행해도 된다.
.DESCRIPTION
  먼저 OrcusSolarSystemWallpaperMachine.App.exe --restore를 부른다. 프로그램이 없거나 실패하면 Windows에 배경 그림을 다시 읽으라고 직접 요청한다.
  배경 그림 설정과 레지스트리는 바꾸지 않는다.
.PARAMETER ReapplyWallpaper
  등록된 배경 그림도 다시 읽게 한다. 되돌린 뒤에도 태양계가 남아 보일 때 쓴다.
.PARAMETER App
  OrcusSolarSystemWallpaperMachine.App.exe의 위치. 기본은 이 스크립트 옆.
#>
[CmdletBinding(SupportsShouldProcess)]
param([switch]$ReapplyWallpaper, [string]$App)
$ErrorActionPreference = 'Stop'
if (-not $App) { $App = Join-Path $PSScriptRoot 'OrcusSolarSystemWallpaperMachine.App.exe' }

$restored = $false
if (Test-Path -LiteralPath $App) { # 폴더 이름의 [ ]를 와일드카드로 읽지 않게 한다
  $arguments = @('--restore') + @(if ($ReapplyWallpaper) { '--reapply-wallpaper' })
  if (-not $PSCmdlet.ShouldProcess("$App $arguments", '실행')) { return }
  & $App @arguments | Out-Host
  $restored = $LASTEXITCODE -eq 0
  if (-not $restored) { Write-Warning "프로그램이 복원을 마치지 못했습니다(종료 코드 $LASTEXITCODE)." }
}
else {
  Write-Warning "$App 이 없습니다."
  if (-not $PSCmdlet.ShouldProcess('등록된 배경 그림', '다시 읽기')) { return }
}

if (-not $restored) {
  $running = @(Get-Process OrcusSolarSystemWallpaperMachine.App -ErrorAction SilentlyContinue)
  if ($running) { Write-Warning '아직 실행 중입니다. 작업 관리자에서 Orcus SolarSystem WallpaperMachine을 끝낸 뒤 다시 실행하십시오.' }
  # 레이어 창은 프로그램이 끝나면 Windows가 없앤다. 남은 일은 배경을 다시 그리게 하는 것이다.
  $native = Add-Type -PassThru -Name Wallpaper -Namespace OrcusSolarSystemWallpaperMachine -MemberDefinition '[System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)] public static extern bool SystemParametersInfo(uint action, uint param, System.IntPtr value, uint flags);'
  $setDesktopWallpaper = 0x14
  if ($native::SystemParametersInfo($setDesktopWallpaper, 0, [IntPtr]::Zero, 0)) { 'Windows에 배경 그림을 다시 읽도록 요청했습니다.' }
  '그래도 남아 있으면 설정 > 개인 설정 > 배경에서 배경을 다시 고르거나, 로그아웃한 뒤 다시 로그인하십시오.'
}
if (-not $restored) { exit 1 }
