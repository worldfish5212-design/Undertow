# Builds Undertow.Core.dll directly from source using Windows .NET Framework 4.x csc (C# 5).
# Usage:
#   powershell -ExecutionPolicy Bypass -File build-core.ps1 [-GameDir "<Nuclear Option folder>"] [-OutDir "<output folder>"]
param(
    [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option',
    [string]$OutDir = ''
)
$ErrorActionPreference = 'Stop'

$repo = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $repo 'dist\Undertow' }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw "csc.exe not found at $csc" }

$managed = Join-Path $GameDir 'NuclearOption_Data\Managed'
$core    = Join-Path $GameDir 'BepInEx\core'
if (-not (Test-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -PathType Leaf)) {
    throw "Nuclear Option game assemblies not found under $managed. Pass -GameDir <path>."
}
if (-not (Test-Path -LiteralPath (Join-Path $core 'BepInEx.dll') -PathType Leaf)) {
    throw "BepInEx 5 assemblies not found under $core. Install BepInEx 5 first."
}

$refs = @(
    (Join-Path $managed 'mscorlib.dll'),
    (Join-Path $managed 'System.dll'),
    (Join-Path $managed 'System.Core.dll'),
    (Join-Path $managed 'netstandard.dll'),
    (Join-Path $managed 'Assembly-CSharp.dll'),
    (Join-Path $managed 'Mirage.dll'),
    (Join-Path $managed 'Mirage.SocketLayer.dll'),
    (Join-Path $managed 'Newtonsoft.Json.dll'),
    (Join-Path $managed 'Rewired_Core.dll'),
    (Join-Path $managed 'Unity.TextMeshPro.dll'),
    (Join-Path $managed 'com.rlabrecque.steamworks.net.dll'),
    (Join-Path $core 'BepInEx.dll'),
    (Join-Path $core '0Harmony.dll')
)
$refs += Get-ChildItem -LiteralPath $managed -Filter 'UnityEngine*.dll' -File | ForEach-Object { $_.FullName }
$bpDll = Get-ChildItem -LiteralPath (Join-Path $GameDir 'BepInEx\plugins') -Filter 'Blueprinter*.dll' -File -Recurse -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
if ($bpDll) { $refs += $bpDll.FullName }

$assets = [ordered]@{
    'Undertow.Missions.01_silent_hunt.json'         = Join-Path $repo 'missions\01_silent_hunt.json'
    'Undertow.Missions.02_undertow_strike.json'     = Join-Path $repo 'missions\02_undertow_strike.json'
    'Undertow.Missions.03_escalation_undertow.json' = Join-Path $repo 'missions\03_escalation_undertow.json'
    'Undertow.Missions.04_abyssal_lance.json'       = Join-Path $repo 'missions\04_abyssal_lance.json'
}
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repo 'resources') -File | Sort-Object Name) {
    $assets[$file.Name] = $file.FullName
}
$hudDir = Join-Path $repo 'resources\hud_damage'
if (Test-Path -LiteralPath $hudDir) {
    foreach ($file in Get-ChildItem -LiteralPath $hudDir -Filter '*.png' -Recurse -File | Sort-Object Name) {
        $assets[$file.Name] = $file.FullName
    }
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$outDll = Join-Path $OutDir 'Undertow.Core.dll'
$srcFiles = @(
    (Join-Path $repo 'unity\com.undertow.tools\Editor\AircraftStorePrices.cs')
) + (Get-ChildItem -LiteralPath (Join-Path $repo 'src\Undertow.Core') -Filter '*.cs' -Recurse -File | ForEach-Object { $_.FullName })

$cscArgs = @(
    '/nologo',
    '/nostdlib+',
    '/target:library',
    '/langversion:5',
    '/optimize+',
    '/debug-',
    '/warn:3',
    '/warnaserror+',
    '/nowarn:1701,1702',
    "/out:$outDll"
)
foreach ($r in $refs) { $cscArgs += "/reference:$r" }
foreach ($entry in $assets.GetEnumerator()) { $cscArgs += "/resource:$($entry.Value),$($entry.Key)" }
$cscArgs += $srcFiles

$rsp = [IO.Path]::GetTempFileName()
try {
    [string[]]$lines = $cscArgs | ForEach-Object { '"' + $_ + '"' }
    [IO.File]::WriteAllLines($rsp, $lines, [Text.Encoding]::UTF8)
    & $csc /noconfig ('@' + $rsp)
    if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
} finally {
    Remove-Item -LiteralPath $rsp -Force -ErrorAction SilentlyContinue
}

$asm = [System.Reflection.AssemblyName]::GetAssemblyName($outDll)
$hash = (Get-FileHash -LiteralPath $outDll -Algorithm SHA256).Hash
Write-Host ("Built {0} v{1} ({2:N0} bytes) SHA256={3}" -f $outDll, $asm.Version, (Get-Item -LiteralPath $outDll).Length, $hash)
