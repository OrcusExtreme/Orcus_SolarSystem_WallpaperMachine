<#
.SYNOPSIS
  Extracts numeric catalog values from downloaded JPL/NAIF/IANA documents into sources/*.csv.
.DESCRIPTION
  Input directory must contain (names as saved):
    approx_pos.html  https://ssd.jpl.nasa.gov/planets/approx_pos.html
    phys_par.html    https://ssd.jpl.nasa.gov/planets/phys_par.html
    sats_elem.html   https://ssd.jpl.nasa.gov/sats/elem/
    sats_phys.html   https://ssd.jpl.nasa.gov/sats/phys_par/
    pck00011.tpc     https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/pck00011.tpc
    gm_de440.tpc     https://naif.jpl.nasa.gov/pub/naif/generic_kernels/pck/gm_de440.tpc
    leap-seconds.list https://data.iana.org/time-zones/data/leap-seconds.list
    sbdb_<n>.json    https://ssd-api.jpl.nasa.gov/sbdb.api?sstr=<n>&phys-par=1&discovery=1
    sat_<n>.json     https://ssd-api.jpl.nasa.gov/sb_sat.api?des=<n>&orb=true&phys-par=true
    chronology.xml   https://nssdc.gsfc.nasa.gov/planetary/chronology.xml
    constellation_data_roman87.dat
                     https://raw.githubusercontent.com/astropy/astropy/main/astropy/coordinates/data/constellation_data_roman87.dat
                     (copy of CDS VI/42; the CDS file itself was not reachable)
  sources/bodies.json, missions.csv, mission_events.csv and constellation_names.csv are edited by hand.
  Values are never typed by hand; every row carries its source.
#>
param(
  [Parameter(Mandatory)] [string] $InputDir,
  [string] $OutputDir
)
$ErrorActionPreference = 'Stop'
if (-not $OutputDir) { $OutputDir = Join-Path $PSScriptRoot 'sources' }
$OutputDir = [IO.Path]::Combine((Get-Location).Path, $OutputDir)
$inv = [Globalization.CultureInfo]::InvariantCulture
$utf8 = New-Object Text.UTF8Encoding $false
function Read-Source([string] $name) { [IO.File]::ReadAllText((Join-Path $InputDir $name), $utf8) }
function Write-Lines([string] $name, $lines) { [IO.File]::WriteAllText((Join-Path $OutputDir $name), (($lines -join "`n") + "`n"), $utf8) }
function Get-Rows([string] $html) {
  foreach ($row in [regex]::Matches($html, '(?s)<tr[^>]*>(.*?)</tr>')) {
    , @([regex]::Matches($row.Groups[1].Value, '(?s)<td[^>]*>(.*?)</td>') | ForEach-Object {
      ((($_.Groups[1].Value -replace '<[^>]+>', ' ') -replace '&[a-z]+;', ' ') -replace '\s+', ' ').Trim() })
  }
}
function Get-Number([string] $cell) { if ($cell -match '^[-+]?[0-9]*\.?[0-9]+') { [decimal]::Parse($Matches[0], $inv) } }
New-Item -ItemType Directory -Force $OutputDir | Out-Null

# --- physical parameters -----------------------------------------------------------------------
$physical = New-Object Collections.Generic.List[string]
$physical.Add('body_id,field,value,source')
function Add-Value([string] $body, [string] $field, $value, [string] $source) {
  if ($null -ne $value) { $physical.Add(('{0},{1},{2},{3}' -f $body, $field, $value.ToString($inv), $source)) }
}
$massExponent = 'e24'
foreach ($cells in (Get-Rows (Read-Source 'phys_par.html'))) {
  if ($cells.Count -ne 11) { continue }
  $id = $cells[0].ToLowerInvariant()
  if ($id -notmatch '^(mercury|venus|earth|mars|jupiter|saturn|uranus|neptune|ceres|pluto|eris|makemake|haumea)$') { continue }
  if ($id -eq 'ceres') { $massExponent = 'e18' }   # dwarf planet table uses 10^18 kg
  $src = 'JPL SSD Planetary Physical Parameters'
  Add-Value $id 'radiusKm' (Get-Number $cells[2]) $src
  Add-Value $id 'massKg' ((Get-Number $cells[3]).ToString($inv) + $massExponent) $src
  Add-Value $id 'densityGcc' (Get-Number $cells[4]) $src
  Add-Value $id 'rotationPeriodH' ((Get-Number $cells[5]) * 24) $src
  Add-Value $id 'orbitalPeriodD' ((Get-Number $cells[6]) * 365.25) $src
  Add-Value $id 'albedo' (Get-Number $cells[8]) $src
  Add-Value $id 'surfaceGravityMs2' (Get-Number $cells[9]) $src
}

$naif = [ordered]@{ sun = 10; mercury = 199; venus = 299; earth = 399; mars = 499; jupiter = 599; saturn = 699; uranus = 799; neptune = 899; pluto = 999; ceres = 2000001
  moon = 301; io = 501; europa = 502; ganymede = 503; callisto = 504; titan = 606; triton = 801; charon = 901 }
$pck = Read-Source 'pck00011.tpc'
$gm = Read-Source 'gm_de440.tpc'
foreach ($id in $naif.Keys) {
  $code = $naif[$id]
  $m = [regex]::Match($gm, "(?m)^\s*BODY${code}_GM\s*=\s*\(\s*(\S+)\s*\)")
  if ($m.Success) { Add-Value $id 'gmKm3S2' ([double]::Parse(($m.Groups[1].Value -replace 'D', 'E'), $inv)) 'NAIF gm_de440.tpc' }
  if ($code % 100 -ne 99 -and $id -notin 'sun', 'ceres') { continue }
  # Superseded values are kept in the kernel as lower-case comments; upper-case ones are current.
  foreach ($axis in 'RA', 'DEC') {
    $m = [regex]::Matches($pck, "(?m)^\s*BODY${code}_POLE_$axis\s*=\s*\(\s*(\S+)") | Select-Object -Last 1
    $field = if ($axis -eq 'RA') { 'pole.raDeg' } else { 'pole.decDeg' }
    Add-Value $id $field (Get-Number $m.Groups[1].Value) 'IAU WGCCRE 2015 (NAIF pck00011.tpc)'
  }
}
$m = [regex]::Match($pck, '(?m)^\s*BODY10_RADII\s*=\s*\(\s*(\S+)')
Add-Value 'sun' 'radiusKm' (Get-Number $m.Groups[1].Value) 'IAU WGCCRE 2015 (NAIF pck00011.tpc)'

foreach ($cells in (Get-Rows (Read-Source 'sats_phys.html'))) {
  if ($cells.Count -lt 6 -or $cells[2] -notmatch '^(301|501|502|503|504|606|801|901)$') { continue }
  $id = $cells[1].ToLowerInvariant()
  $numeric = @($cells | ForEach-Object { $_ })
  $src = 'JPL SSD Planetary Satellite Physical Parameters'
  Add-Value $id 'radiusKm' (Get-Number $numeric[4]) $src
  # The page lists Charon with Pluto's density. A density that contradicts GM and radius of the same row is left out.
  $density = Get-Number $numeric[5]
  $expected = [double](Get-Number $numeric[3]) / 6.6743e-20 / (4 / 3 * [math]::PI * [math]::Pow([double](Get-Number $numeric[4]), 3)) / 1e12
  if ([math]::Abs([double]$density / $expected - 1) -lt 0.02) { Add-Value $id 'densityGcc' $density $src }
  else { Write-Warning ('{0}: listed density {1} contradicts GM and radius ({2:F3}); skipped' -f $id, $density, $expected) }
}

# --- small bodies: rotation and discovery --------------------------------------------------------
$small = [ordered]@{ ceres = 1; pluto = 134340; haumea = 136108; makemake = 136472; eris = 136199; orcus = 90482; quaoar = 50000; gonggong = 225088; sedna = 90377 }
$discovery = New-Object Collections.Generic.List[string]
$discovery.Add('body_id|date|by|site|source')
foreach ($id in $small.Keys) {
  $j = (Read-Source "sbdb_$($small[$id]).json") | ConvertFrom-Json
  $date = [datetime]::ParseExact($j.discovery.date, 'yyyy-MMM-dd', $inv).ToString('yyyy-MM-dd')
  $discovery.Add(('{0}|{1}|{2}|{3}|JPL SBDB' -f $id, $date, $j.discovery.who, $j.discovery.location))
  if ($id -in 'orcus', 'quaoar', 'gonggong', 'sedna') {
    $rot = $j.phys_par | Where-Object name -eq 'rot_per'
    if ($rot) { Add-Value $id 'rotationPeriodH' ([decimal]::Parse($rot.value, $inv)) 'JPL SBDB (LCDB)' }
  }
}
$tnoMoons = @{ 'Vanth' = 'vanth'; 'Dysnomia' = 'dysnomia'; "Hi'iaka" = 'hiiaka'; 'Namaka' = 'namaka'; '' = 'mk2'; 'Weywot' = 'weywot'; 'Xiangliu' = 'xiangliu' }
foreach ($n in 90482, 136199, 136108, 136472, 50000, 225088) {
  foreach ($record in ((Read-Source "sat_$n.json") | ConvertFrom-Json).data) {
    $discovery.Add(('{0}|{1}|||JPL Small-Body Satellites API: {2}' -f $tnoMoons[[string]$record.sat.iau_name], $record.sat.prov_year, $record.sat.ref))
  }
}

# --- moon orbits ---------------------------------------------------------------------------------
$orbits = New-Object Collections.Generic.List[string]
$orbits.Add('body_id,a_km,e,argp_deg,m0_deg,inc_deg,node_deg,period_d,ref_plane,pole_ra_deg,pole_dec_deg,source')
foreach ($cells in (Get-Rows (Read-Source 'sats_elem.html'))) {
  if ($cells.Count -ne 20 -or $cells[3] -notmatch '^(301|501|502|503|504|606|801|901)$') { continue }
  if ($cells[6] -ne '2000-01-01.5') { throw "unexpected epoch: $($cells[6])" }
  $plane = switch ($cells[5]) { 'ecliptic' { 'ecliptic' } 'Laplace' { 'laplace' } 'equatorial' { 'parent_equator' } default { throw "unknown frame: $_" } }
  $values = 7..13 | ForEach-Object { $cells[$_].TrimEnd('.') }
  $orbits.Add((@($cells[2].ToLowerInvariant()) + $values + @($plane, $cells[16], $cells[17], "JPL SSD Planetary Satellite Mean Elements ($($cells[4]))")) -join ',')
}

# --- missions: launch date and agency --------------------------------------------------------------
$launches = New-Object Collections.Generic.List[string]
$launches.Add('mission_id|launch_date|agency|source')
$chronology = [xml](Read-Source 'chronology.xml')
foreach ($line in ([IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'sources\missions.csv'), $utf8) | Select-Object -Skip 1)) {
  $id, $name = ($line -split '\|')[0, 1]
  $entry = @($chronology.DocumentElement.Planetary | Where-Object { $_.Name -eq $name })
  if ($entry.Count -ne 1) { throw "expected one NSSDCA entry for $name, found $($entry.Count)" }
  $launches.Add(('{0}|{1}|{2}|https://nssdc.gsfc.nasa.gov/planetary/chronology.xml' -f $id, $entry[0].Date, $entry[0].Agency))
}

# --- verbatim tables -----------------------------------------------------------------------------
$tables = [regex]::Matches((Read-Source 'approx_pos.html'), '(?s)<pre[^>]*>(.*?)</pre>')
foreach ($t in @(0, 'standish_table1.txt'), @(1, 'standish_table2a.txt'), @(2, 'standish_table2b.txt')) {
  $text = $tables[$t[0]].Groups[1].Value -replace "`r", ''
  Write-Lines $t[1] (($text -split "`n") | ForEach-Object { $_.TrimEnd() } | Where-Object { $_ })
}
Write-Lines 'leap-seconds.list.txt' (((Read-Source 'leap-seconds.list') -replace "`r", '').TrimEnd("`n") -split "`n")
Write-Lines 'constellation_boundaries.txt' (((Read-Source 'constellation_data_roman87.dat') -replace "`r", '') -split "`n" | Where-Object { $_ -and $_[0] -ne '#' })
Write-Lines 'mission_launches.csv' $launches
Write-Lines 'physical.csv' $physical
Write-Lines 'discovery.csv' $discovery
Write-Lines 'moon_orbits.csv' $orbits
