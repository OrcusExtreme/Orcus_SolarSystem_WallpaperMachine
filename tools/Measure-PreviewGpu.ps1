# 미리보기를 숨은 창으로 돌리면서 GPU 사용률과 그래픽 메모리를 잰다(계획서 V-16). 약 1분 걸린다.
# 사용법: .\tools\Measure-PreviewGpu.ps1 <결과 폴더> [-NoWebGl]
# 이 스크립트가 띄운 미리보기와 그 자식 프로세스만 잰다. 다른 프로그램은 건드리지 않는다.
param(
  [Parameter(Mandatory)][string]$OutDir,
  [switch]$NoWebGl
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$exe = Join-Path $repo 'src\OrcusSolarSystemWallpaperMachine.Preview\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.Preview.exe'
if (-not (Test-Path $exe)) { throw '먼저 .\.dotnet\dotnet.exe build -c Release 로 빌드하십시오.' }
$env:DOTNET_ROOT = Join-Path $repo '.dotnet'
$OutDir = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).Path, $OutDir))
New-Item -ItemType Directory -Force $OutDir | Out-Null

$arguments = @(if ($NoWebGl) { '--no-webgl' }) + @('--perf', "`"$OutDir`"")
$app = Start-Process $exe -ArgumentList $arguments -PassThru
$null = $app.Handle

# WebView2의 GPU 프로세스는 미리보기의 손자다.
$gpu = $null
for ($i = 0; $i -lt 40 -and -not $gpu -and -not $app.HasExited; $i++) {
  Start-Sleep -Milliseconds 250
  $browser = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($app.Id) AND Name='msedgewebview2.exe'" | Select-Object -First 1
  if ($browser) {
    $gpu = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($browser.ProcessId) AND Name='msedgewebview2.exe'" |
      Where-Object CommandLine -match '--type=gpu-process' | Select-Object -First 1
  }
}
if (-not $gpu) { throw 'WebView2의 GPU 프로세스를 찾지 못했습니다.' }

$samples = New-Object Collections.Generic.List[object]
while (-not $app.HasExited) {
  $like = "Name LIKE 'pid_$($gpu.ProcessId)_%'"
  $engines = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter $like)
  $memory = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -Filter $like)
  $byType = $engines | Group-Object { ($_.Name -split 'engtype_')[-1] } | ForEach-Object { ($_.Group | Measure-Object UtilizationPercentage -Sum).Sum }
  $samples.Add([pscustomobject]@{
      At = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
      Gpu = [double]($byType | Measure-Object -Maximum).Maximum # 작업 관리자처럼 가장 바쁜 엔진
      MemoryMb = [Math]::Round((($memory | Measure-Object DedicatedUsage -Sum).Sum) / 1MB, 1)
    })
  Start-Sleep -Milliseconds 300
}
$app.WaitForExit()

$perf = Get-Content (Join-Path $OutDir 'perf.json') -Raw -Encoding utf8 | ConvertFrom-Json
if ($perf.failure) { throw "측정 실패: $($perf.failure)" }
'그래픽 장치: ' + ((Get-CimInstance Win32_VideoController | Where-Object { $_.AdapterRAM -gt 0 }).Name -join ', ')
$result = foreach ($phase in $perf.phases) {
  # 단계가 바뀐 직후의 표본에는 앞 단계의 값이 섞이므로 1초를 뺀다.
  $in = @($samples | Where-Object { $_.At -gt $phase.StartUtcMs + 1000 -and $_.At -le $phase.EndUtcMs })
  $gpuValues = $in | Measure-Object Gpu -Average -Maximum
  [pscustomobject]@{
    단계 = $phase.Name; 표본 = $in.Count; GPU평균 = [Math]::Round($gpuValues.Average, 1); GPU최대 = $gpuValues.Maximum
    VRAM_MB = ($in | Measure-Object MemoryMb -Maximum).Maximum; 그린프레임 = $phase.DrawnFrames; FPS = $phase.Fps; P95_ms = $phase.P95Ms; 최악_ms = $phase.WorstMs
  }
}
$result | Format-Table -AutoSize | Out-String -Width 200
$result | ConvertTo-Json | Set-Content (Join-Path $OutDir 'gpu.json') -Encoding utf8
