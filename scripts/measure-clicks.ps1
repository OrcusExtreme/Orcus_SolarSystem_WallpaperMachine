<#
.SYNOPSIS
  실제 바탕화면에서 클릭을 1,000번 보내고, 실행 중인 Orcus SolarSystem WallpaperMachine이 하나도 놓치지 않았는지 기록으로 확인한다(V-06).
.DESCRIPTION
  실제 마우스 클릭을 보내므로 -Interactive 없이는 아무것도 하지 않는다. 커서가 놓인 자리만 누르고 커서는 옮기지 않는다.
  다음 경우에는 바로 멈춘다: Esc를 누름, 커서가 움직임, 커서 밑이 바탕화면이 아님, 커서 밑에 아이콘이 있음.
  클릭 수는 프로그램의 기록(input.off)에서 읽는다. 기록은 시점 조절 모드에 들어갈 때 남는다.
.PARAMETER Count
  보낼 클릭 수.
.PARAMETER IntervalMs
  클릭 사이의 간격.
.PARAMETER LogDir
  Orcus SolarSystem WallpaperMachine의 기록 폴더. 기본은 실행 중인 프로그램의 위치로 알아낸다.
.EXAMPLE
  .\scripts\measure-clicks.ps1 -Interactive
#>
[CmdletBinding()]
param([switch]$Interactive, [ValidateRange(1, 10000)][int]$Count = 1000, [ValidateRange(20, 2000)][int]$IntervalMs = 60, [string]$LogDir)
$ErrorActionPreference = 'Stop'

$apps = @(Get-Process OrcusSolarSystemWallpaperMachine.App -ErrorAction SilentlyContinue)
if (-not $LogDir -and $apps.Count -eq 1) {
  $folder = Split-Path $apps[0].Path
  $LogDir = if (Test-Path -LiteralPath (Join-Path $folder 'portable.flag')) { Join-Path $folder 'data\logs' } else { Join-Path $env:LOCALAPPDATA 'OrcusSolarSystemWallpaperMachine\logs' }
}

if (-not $Interactive) {
  "실제 마우스 클릭을 $Count 번 보내는 시험입니다. 직접 실행하려면 -Interactive를 붙이십시오."
  "실행 중인 Orcus SolarSystem WallpaperMachine: $($apps.Count)개, 기록 폴더: $LogDir"
  exit 2
}
if ($apps.Count -ne 1) { throw "OrcusSolarSystemWallpaperMachine.App이 $($apps.Count)개 실행 중입니다. 하나만 실행한 뒤 다시 시작하십시오." }
if (-not $LogDir -or -not (Test-Path -LiteralPath $LogDir)) { throw '기록 폴더를 찾지 못했습니다. -LogDir로 지정하십시오.' }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
$native = Add-Type -PassThru -Name Mouse -Namespace OrcusSolarSystemWallpaperMachineClicks -UsingNamespace System.Text -MemberDefinition @"
[StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
[StructLayout(LayoutKind.Sequential)] public struct MouseInput { public int Dx, Dy, Data, Flags, Time; public IntPtr Extra; }
[StructLayout(LayoutKind.Sequential)] public struct Input { public int Type; public MouseInput Mouse; }
[DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, Input[] inputs, int size);
[DllImport("user32.dll")] public static extern bool GetCursorPos(out Point at);
[DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point at);
[DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window, uint kind);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr window, StringBuilder name, int size);
[DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
public static Point Cursor() { Point p; GetCursorPos(out p); return p; }
public static string RootClass(Point at) { var name = new StringBuilder(64); GetClassName(GetAncestor(WindowFromPoint(at), 2), name, 64); return name.ToString(); }
public static bool Button(bool down) {
  var one = new[] { new Input { Mouse = new MouseInput { Flags = down ? 2 : 4 } } };
  return SendInput(1, one, Marshal.SizeOf(typeof(Input))) == 1;
}
"@ | Where-Object Name -eq 'Mouse'
[void]$native::SetProcessDPIAware()

# 프로그램이 쓰고 있는 파일이므로 함께 읽는 방식으로 연다.
function Read-InputEvents {
  foreach ($file in Get-ChildItem -LiteralPath $LogDir -Filter 'orcussolarsystemwallpapermachine-*.log' | Sort-Object LastWriteTime | Select-Object -Last 2) {
    $reader = New-Object IO.StreamReader((New-Object IO.FileStream($file.FullName, 'Open', 'Read', 'ReadWrite')))
    try { $lines = $reader.ReadToEnd() -split "`n" } finally { $reader.Dispose() }
    $lines | Where-Object { $_ -match '"evt":"input\.(on|off)"' } | ForEach-Object { $_ | ConvertFrom-Json }
  }
}
function Wait-InputEvent($name, $after, $what) {
  $clock = [Diagnostics.Stopwatch]::StartNew()
  while ($clock.Elapsed.TotalSeconds -lt 180) {
    $found = @(Read-InputEvents | Select-Object -Skip $after | Where-Object evt -eq $name)
    if ($found) { return $found[-1] }
    Start-Sleep -Milliseconds 300
  }
  throw "3분 동안 $what 하지 않아 끝냅니다."
}

$seen = @(Read-InputEvents).Count
'1. 바탕화면이 보이게 한 뒤(Win+D) Ctrl+Alt+Z를 두 번 누르십시오. 시점 조절 모드에 들어갔다 나오면서 클릭 집계가 0이 됩니다.'
'   그 뒤로는 시험이 끝날 때까지 마우스 단추를 누르지 마십시오.'
$null = Wait-InputEvent 'input.off' $seen '시점 조절 모드에 들어가지'
$null = Wait-InputEvent 'input.on' $seen '시점 조절 모드에서 나오지'
$seen = @(Read-InputEvents).Count
'2. 10초 안에 커서를 천체 위(아이콘이 없는 자리)에 놓고 손을 떼십시오. Esc를 누르거나 커서를 움직이면 멈춥니다.'
Start-Sleep -Seconds 10

$start = $native::Cursor()
$element = [Windows.Automation.AutomationElement]::FromPoint((New-Object Windows.Point($start.X, $start.Y)))
if ($element -and $element.Current.ControlType -eq [Windows.Automation.ControlType]::ListItem) { throw '커서 밑에 아이콘이 있습니다. 아이콘을 거듭 누르면 열리므로 시작하지 않습니다.' }
$sent = 0; $why = ''
while ($sent -lt $Count) {
  $at = $native::Cursor()
  if ($native::GetAsyncKeyState(0x1B) -band 0x8000) { $why = 'Esc를 눌러 멈췄습니다.'; break }
  if ([Math]::Abs($at.X - $start.X) + [Math]::Abs($at.Y - $start.Y) -gt 2) { $why = '커서가 움직여 멈췄습니다.'; break }
  $class = $native::RootClass($at)
  if ($class -ne 'Progman' -and $class -ne 'WorkerW') { $why = "커서 밑이 바탕화면이 아니라서 멈췄습니다($class)."; break }
  if (-not $native::Button($true)) { $why = '클릭을 보내지 못했습니다.'; break }
  Start-Sleep -Milliseconds 10
  [void]$native::Button($false)
  $sent++
  Start-Sleep -Milliseconds $IntervalMs
}
if ($why) { $why }
"3. $sent 번 보냈습니다. Ctrl+Alt+Z를 한 번 누르면 집계를 읽습니다. 단추는 아직 누르지 마십시오."
$total = Wait-InputEvent 'input.off' $seen '시점 조절 모드에 들어가지'
$ok = $sent -eq $Count -and $total.presses -eq $sent -and $total.releases -eq $sent -and $total.handled -eq $sent
"보냄 $sent, 받은 누름 $($total.presses), 받은 뗌 $($total.releases), 처리 $($total.handled): $(if ($ok) { '합격(놓친 클릭 0)' } elseif ($sent -eq $Count) { '불합격' } else { '끝까지 보내지 못해 판정하지 않음' })"
if ($total.presses -gt $sent) { '보낸 것보다 많습니다. 시험하는 동안 마우스 단추를 누른 것이 섞였습니다.' }
'Esc를 눌러 시점 조절 모드를 끝내십시오.'
if (-not $ok) { exit 1 }
