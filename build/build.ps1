<#
.SYNOPSIS
  Restores, builds (warnings as errors) and tests the solution.
.PARAMETER Configuration
  Debug or Release.
.PARAMETER Locked
  Fail if packages.lock.json is out of date (CI).
.PARAMETER NoTest
  Build only.
.PARAMETER Coverage
  Collect code coverage into TestResults/.
#>
param(
  [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Release',
  [switch] $Locked,
  [switch] $NoTest,
  [switch] $Coverage
)
$ErrorActionPreference = 'Stop'

# The first run of the .NET CLI can add a tools directory to the user PATH and install a dev certificate.
# This repository must not change the machine configuration, so both are turned off.
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$root = Split-Path -Parent $PSScriptRoot
$local = Join-Path $root '.dotnet\dotnet.exe'
if (Test-Path $local) {
  $dotnet = $local
  $env:DOTNET_ROOT = Split-Path -Parent $local
  $env:DOTNET_MULTILEVEL_LOOKUP = '0'
}
else {
  $dotnet = (Get-Command dotnet -ErrorAction Stop).Source
}

function Invoke-DotNet {
  & $dotnet @args
  if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE" }
}

Push-Location $root
try {
  $restore = @('restore', 'OrcusSolarSystemWallpaperMachine.sln')
  if ($Locked) { $restore += '--locked-mode' }
  Invoke-DotNet @restore
  Invoke-DotNet build OrcusSolarSystemWallpaperMachine.sln -c $Configuration --no-restore
  if (-not $NoTest) {
    $test = @('test', 'OrcusSolarSystemWallpaperMachine.sln', '-c', $Configuration, '--no-build')
    if ($Coverage) { $test += @('--collect', 'XPlat Code Coverage', '--results-directory', 'TestResults') }
    Invoke-DotNet @test
  }
}
finally {
  Pop-Location
}
