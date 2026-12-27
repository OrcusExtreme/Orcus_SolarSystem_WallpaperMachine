<#
.SYNOPSIS
  실행 중인 Orcus SolarSystem WallpaperMachine의 CPU, 메모리, GPU, 핸들을 재서 목표(구현 계획서 8.1절)와 비교한다. 읽기만 한다.
.DESCRIPTION
  상주 프로그램, 감시 프로그램, WebView2 프로세스를 모두 더한다. 메모리는 작업 관리자와 같은 전용 작업 집합이다.
  유휴 값을 재려면 바탕화면이 보이게 두고 마우스를 움직이지 않는다.
.PARAMETER Minutes
  재는 시간. 기본 1분. 유휴 CPU의 공식 기준은 10분, 누수는 1440분(24시간)이다.
.PARAMETER IntervalSeconds
  표본 간격. 기본은 시간에 맞춰 5~60초.
.PARAMETER ProcessId
  OrcusSolarSystemWallpaperMachine.App의 프로세스 ID. 하나만 실행 중이면 생략한다.
.PARAMETER Csv
  표본을 저장할 파일. 잴 때마다 한 줄씩 더하므로, 오래 재다가 끊겨도 그때까지의 값이 남는다. 이미 있으면 새로 쓴다.
.EXAMPLE
  .\scripts\measure-app.ps1 -Minutes 10
.EXAMPLE
  .\scripts\measure-app.ps1 -Minutes 1440 -Csv artifacts\soak.csv
#>
[CmdletBinding()]
param([ValidateRange(0.2, 10080)][double]$Minutes = 1, [int]$IntervalSeconds, [int]$ProcessId, [string]$Csv)
$ErrorActionPreference = 'Stop'
if (-not $IntervalSeconds) { $IntervalSeconds = [Math]::Max(5, [Math]::Min(60, [int]($Minutes * 60 / 60))) }
$apps = @(if ($ProcessId) { Get-Process -Id $ProcessId } else { Get-Process OrcusSolarSystemWallpaperMachine.App -ErrorAction SilentlyContinue })
if ($apps.Count -ne 1) { throw "OrcusSolarSystemWallpaperMachine.App이 $($apps.Count)개 실행 중입니다. 하나만 실행하거나 -ProcessId로 지정하십시오." }
$app = $apps[0]
$native = Add-Type -PassThru -Name Gui -Namespace OrcusSolarSystemWallpaperMachineMeasure -MemberDefinition '[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetGuiResources(System.IntPtr process, uint kind);'
$cores = [Environment]::ProcessorCount
$save = $null; $missed = $false
if ($Csv) {
  $Csv = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).Path, $Csv))
  [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Csv))
  if (Test-Path -LiteralPath $Csv) { Remove-Item -LiteralPath $Csv }
  $save = @{ LiteralPath = $Csv; NoTypeInformation = $true; Encoding = 'UTF8' }
}

# 상주 프로그램이 띄운 프로세스를 모두 찾는다. 번호는 다시 쓰이므로 부모보다 먼저 시작한 것은 남이다.
function Get-Family {
  $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name, CreationDate
  $root = $all | Where-Object ProcessId -eq $app.Id
  if (-not $root) { throw '재는 동안 Orcus SolarSystem WallpaperMachine이 끝났습니다.' }
  $found = @{ [int]$app.Id = 'Host' }
  $queue = New-Object Collections.Queue
  $queue.Enqueue($root)
  while ($queue.Count) {
    $parent = $queue.Dequeue()
    foreach ($child in $all | Where-Object { $_.ParentProcessId -eq $parent.ProcessId -and $_.CreationDate -ge $parent.CreationDate -and -not $found.ContainsKey([int]$_.ProcessId) }) {
      $found[[int]$child.ProcessId] = switch ($child.Name) { 'OrcusSolarSystemWallpaperMachine.Guardian.exe' { 'Guardian' } 'msedgewebview2.exe' { 'WebView2' } default { 'Other' } }
      $queue.Enqueue($child)
    }
  }
  # 감시 프로그램이 다시 시작한 경우에는 부모와 자식이 뒤바뀐다.
  $guardian = $all | Where-Object { $_.ProcessId -eq $root.ParentProcessId -and $_.Name -eq 'OrcusSolarSystemWallpaperMachine.Guardian.exe' }
  if ($guardian) { $found[[int]$guardian.ProcessId] = 'Guardian' }
  $found
}

function Get-CpuSeconds($family) {
  $times = @{}
  foreach ($p in Get-Process -Id @($family.Keys) -ErrorAction SilentlyContinue) { try { $times[$p.Id] = $p.TotalProcessorTime.TotalSeconds } catch { } }
  $times
}

function Get-Sample {
  $family = Get-Family
  $kind = @{ Host = 0.0; Guardian = 0.0; WebView2 = 0.0; Other = 0.0 }
  foreach ($m in Get-CimInstance Win32_PerfRawData_PerfProc_Process -Property IDProcess, WorkingSetPrivate) {
    if ($family.ContainsKey([int]$m.IDProcess)) { $kind[$family[[int]$m.IDProcess]] += $m.WorkingSetPrivate / 1MB }
  }
  $gpu = 0.0; $vram = 0.0
  foreach ($e in Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter "Name LIKE '%engtype_3D'" -ErrorAction SilentlyContinue) {
    if ($e.Name -match '^pid_(\d+)_' -and $family.ContainsKey([int]$Matches[1])) { $gpu += $e.UtilizationPercentage }
  }
  foreach ($e in Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -ErrorAction SilentlyContinue) {
    if ($e.Name -match '^pid_(\d+)_' -and $family.ContainsKey([int]$Matches[1])) { $vram += $e.DedicatedUsage / 1MB }
  }
  $app.Refresh()
  [pscustomobject]@{
    Time = (Get-Date).ToString('s'); Cpu = 0.0; Gpu = $gpu; Vram = $vram
    Total = $kind.Host + $kind.Guardian + $kind.WebView2 + $kind.Other; Host = $kind.Host; Guardian = $kind.Guardian; WebView2 = $kind.WebView2
    Handles = $app.HandleCount; Threads = $app.Threads.Count; Gdi = $native::GetGuiResources($app.Handle, 0); User = $native::GetGuiResources($app.Handle, 1)
    Processes = $family.Count; Family = $family
  }
}

"측정 대상: $($app.ProcessName) $($app.Id), $Minutes 분, $IntervalSeconds 초 간격. 유휴 값을 재려면 마우스를 움직이지 마십시오."
$null = Get-Sample # 처음 한 번은 성능 카운터를 여느라 느리고 GPU 값이 비어 있다
$samples = New-Object Collections.Generic.List[object]
$clock = [Diagnostics.Stopwatch]::StartNew()
$family = Get-Family
$cpu = Get-CpuSeconds $family
$at = $clock.Elapsed.TotalSeconds
$spent = 0.0; $started = $at
while ($clock.Elapsed.TotalMinutes -lt $Minutes) {
  Start-Sleep -Seconds $IntervalSeconds
  $sample = Get-Sample
  $next = Get-CpuSeconds $sample.Family
  $now = $clock.Elapsed.TotalSeconds
  $used = 0.0
  foreach ($id in $next.Keys) { $used += $next[$id] - $(if ($cpu.ContainsKey($id)) { $cpu[$id] } else { 0 }) }
  $sample.Cpu = 100 * $used / ($now - $at) / $cores
  $spent += $used
  ($cpu, $at) = ($next, $now)
  $row = $sample | Select-Object * -ExcludeProperty Family
  $samples.Add($row)
  # 다른 프로그램이 파일을 열어 둔 동안에는 쓰지 못한다. 재는 일은 계속하고 끝에서 모두 다시 쓴다.
  if ($save) { try { $row | Export-Csv @save -Append } catch { $missed = $true } }
}
if ($missed) { try { $samples | Export-Csv @save } catch { Write-Warning "표본을 저장하지 못했습니다: $($_.Exception.Message)" } }

function Get-Middle($values) { $sorted = @($values | Sort-Object); $sorted[[int][Math]::Floor(($sorted.Count - 1) / 2)] }
function New-Row($item, $value, $unit, $limit) {
  [pscustomobject]@{ 항목 = $item; 측정 = '{0:0.##}{1}' -f $value, $unit; 목표 = "$limit$unit 이하"; 판정 = if ($value -le $limit) { '합격' } else { '초과' } }
}
$rows = @(
  New-Row 'CPU(전체 코어 기준 평균)' (100 * $spent / ($at - $started) / $cores) '%' 0.3
  New-Row 'GPU 3D(평균)' ($samples | Measure-Object Gpu -Average).Average '%' 1
  New-Row '그래픽 메모리(최대)' ($samples | Measure-Object Vram -Maximum).Maximum 'MB' 320
  New-Row '메모리 합계(중앙값)' (Get-Middle $samples.Total) 'MB' 320
  New-Row '  상주 프로그램' (Get-Middle $samples.Host) 'MB' 60
  New-Row '  감시 프로그램' (Get-Middle $samples.Guardian) 'MB' 5
  New-Row '  WebView2' (Get-Middle $samples.WebView2) 'MB' 255
  New-Row '스레드(최대)' ($samples | Measure-Object Threads -Maximum).Maximum '' 25
  New-Row 'GDI(최대)' ($samples | Measure-Object Gdi -Maximum).Maximum '' 50
  New-Row 'USER(최대)' ($samples | Measure-Object User -Maximum).Maximum '' 60
)
if ($samples.Count -ge 20) {
  # 앞뒤 10%의 중앙값을 견준다. 짧게 재면 우연한 오르내림이 크므로 24시간 기준으로만 판정한다.
  $part = [Math]::Max(2, [int]($samples.Count / 10))
  $first = $samples | Select-Object -First $part; $last = $samples | Select-Object -Last $part
  $rows += New-Row '메모리 증가' (100 * ((Get-Middle $last.Total) / (Get-Middle $first.Total) - 1)) '%' 5
  $rows += New-Row '핸들 증가' ((Get-Middle $last.Handles) - (Get-Middle $first.Handles)) '' 0
  $rows += New-Row 'GDI + USER 증가' (((Get-Middle $last.Gdi) + (Get-Middle $last.User)) - ((Get-Middle $first.Gdi) + (Get-Middle $first.User))) '' 0
}
$rows | Format-Table -AutoSize | Out-String -Width 120
"표본 $($samples.Count)개, 프로세스 $(($samples | Select-Object -Last 1).Processes)개"
'목표는 유휴 상태(바탕화면이 보이고 패널과 설정 창이 닫힘)의 값입니다. 공식 판정: CPU는 10분, 증가는 24시간.'
