param(
    [string]$ScenariosRoot = 'D:\Scenarios',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$pluginDest = Join-Path $ScenariosRoot 'Plugins\LCF100-DT'
$mapDest = Join-Path $ScenariosRoot 'BveEx.Samples\Maps\Basic\Samples\LCF100Test'
$e217 = Join-Path $ScenariosRoot 'BveEx.Samples\Vehicles\E217r'
$panelOverlayDir = Join-Path $e217 'Panel\LCF100'
$utf8NoBom = New-Object Text.UTF8Encoding($false)

Write-Host '=== 1. Build ==='
& dotnet build (Join-Path $repo 'LCF100-DT.slnx') -c $Configuration -v minimal --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed' }

$mapDll = Join-Path $repo "LCF100-DT.Map\bin\$Configuration\LCF100-DT.Map.dll"
$vehDll = Join-Path $repo "LCF100-DT\bin\$Configuration\LCF100-DT.dll"
$exampleDll = Join-Path $repo "LCF100-DT.VehicleExample\bin\$Configuration\LCF100-DT.VehicleExample.dll"
if (-not (Test-Path $mapDll) -or -not (Test-Path $vehDll) -or -not (Test-Path $exampleDll)) {
    throw 'plugin DLLs not found'
}

Write-Host '=== 2. Deploy plugins and configs ==='
New-Item -ItemType Directory -Force -Path $pluginDest | Out-Null
Copy-Item $mapDll, $vehDll, $exampleDll $pluginDest -Force
foreach ($name in @('LCF100-DT.Map.pdb', 'LCF100-DT.pdb', 'LCF100-DT.VehicleExample.pdb')) {
    $pdb = Join-Path $repo (($name -replace '\.pdb$', '') + "\bin\$Configuration\$name")
    Copy-Item $pdb $pluginDest -Force -ErrorAction SilentlyContinue
}
Copy-Item (Join-Path $repo 'Config\LCF100-DT.ini') $pluginDest -Force
Copy-Item (Join-Path $repo 'Config\LCF100MapConfig.ini') $pluginDest -Force
Copy-Item (Join-Path $repo 'Config\LCF100VehicleExample.ini') $pluginDest -Force

Write-Host '=== 3. Deploy test route ==='
if (Test-Path $mapDest) { Remove-Item $mapDest -Recurse -Force }
New-Item -ItemType Directory -Force -Path $mapDest | Out-Null
Copy-Item (Join-Path $repo 'TestScenario\LCF100Test\*') $mapDest -Recurse -Force

Write-Host '=== 4. Deploy scenario and test vehicle definition ==='
Copy-Item (Join-Path $repo 'TestScenario\LCF100Test.txt') (Join-Path $ScenariosRoot 'LCF100Test.txt') -Force
Copy-Item (Join-Path $repo 'TestScenario\Vehicle_LCF100Test.txt') $e217 -Force
Copy-Item (Join-Path $repo 'TestScenario\Vehicle_LCF100Test.VehiclePluginUsing.xml') $e217 -Force
Copy-Item (Join-Path $repo 'Assets\LCF100Buzzer.wav') $e217 -Force

Write-Host '=== 5. Deploy LCF100-DT device overlay on original E217 panel ==='
# Always start from the pristine E217 panel, then append our generated overlay
# block. This keeps the original E217 cab and removes any older experiments.
$panelFile = Join-Path $e217 'Panel\Panel.txt'
$pristinePanel = Join-Path $repo 'Assets\Reference\E217_Panel_original.txt'
$overlayBlock = Join-Path $repo 'Assets\Device\overlay_panel.txt'
if (-not (Test-Path $pristinePanel)) { throw "Missing pristine E217 panel: $pristinePanel" }
if (-not (Test-Path $overlayBlock)) { throw "Missing device overlay block: $overlayBlock" }
if (Test-Path $panelOverlayDir) { Remove-Item $panelOverlayDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $panelOverlayDir | Out-Null
Copy-Item (Join-Path $repo 'Assets\Device\*') $panelOverlayDir -Force
Copy-Item $pristinePanel $panelFile -Force
$panelText = [IO.File]::ReadAllText($panelFile, [Text.Encoding]::UTF8)
$overlayText = [IO.File]::ReadAllText($overlayBlock, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($panelFile, $panelText.TrimEnd() + "`r`n`r`n" + $overlayText, $utf8NoBom)
Write-Host 'E217 original panel restored and LCF100-DT device overlay appended'

Write-Host '=== 6. Deploy E217 ATS sounds ==='
$soundFile = Join-Path $e217 'Sound.cfg'
$soundText = [IO.File]::ReadAllText($soundFile, [Text.Encoding]::UTF8)
if ($soundText -notmatch 'LCF100Buzzer\.wav') {
    $soundText = $soundText.Replace("1 = AtsCnt.wav", "1 = AtsCnt.wav`r`n30 = LCF100Buzzer.wav")
    [IO.File]::WriteAllText($soundFile, $soundText, $utf8NoBom)
    Write-Host 'Added [Ats] 30 = LCF100Buzzer.wav'
} else {
    Write-Host 'E217 Sound.cfg already maps LCF100Buzzer.wav'
}
foreach ($pair in @(
    @('16', 'Sound\UrbalisButtonPress.wav'),
    @('17', 'Sound\UrbalisButtonRelease.wav'),
    @('18', 'Sound\UrbalisKeyOn.wav'),
    @('19', 'Sound\UrbalisKeyOff.wav'),
    @('20', 'Sound\UrbalisSwitchOn.wav'),
    @('21', 'Sound\UrbalisSwitchOff.wav')
)) {
    $rel = $pair[1]
    $wavName = Split-Path -Leaf $pair[1]
    if ($soundText -notmatch ("(?m)^\s*" + $pair[0] + "\s*=\s*" + [regex]::Escape($rel))) {
        Write-Warning "E217 Sound.cfg is missing [Ats] $($pair[0]) = $rel"
    }
    if (-not (Test-Path (Join-Path $e217 $pair[1]))) {
        Write-Warning "E217 sound file missing: $wavName"
    }
}

Write-Host ''
Write-Host 'Deployment complete:'
Write-Host "  plugins:  $pluginDest"
Write-Host "  route:    $mapDest"
Write-Host "  scenario: $(Join-Path $ScenariosRoot 'LCF100Test.txt')"
Write-Host "  vehicle:  $e217\Vehicle_LCF100Test.txt"
Write-Host "  device:   $panelOverlayDir\device_base.png"
