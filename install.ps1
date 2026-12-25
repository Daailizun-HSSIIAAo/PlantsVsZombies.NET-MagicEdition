# Build and deploy the standalone Magic Edition MOD into a PlantsVsZombies.NET host.
# Usage:
#   .\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET'
#   .\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1'
# Without -GameRoot, a sibling PlantsVsZombies.NET checkout is auto-detected.
param(
    [string]$GameRoot = ''
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$refsDir = Join-Path $here 'refs'
$refsDll = Join-Path $refsDir 'LAWN.dll'
$exeName = if ($IsWindows -or $env:OS -eq 'Windows_NT') { 'LAWN.exe' } else { 'LAWN.dll' }
# Localized mod folder name as code points so this script stays pure ASCII under Windows PowerShell 5.1.
$modDirName = -join ([char]0x9B54, [char]0x6CD5, [char]0x7248)

function Resolve-HostDirs {
    param([string]$Root)
    $seeds = @()
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $seeds += [System.IO.Path]::GetFullPath($Root)
    } else {
        $seeds += (Join-Path $here '..\PlantsVsZombies.NET')
        $seeds += (Join-Path $here '..\..\PlantsVsZombies.NET')
        $seeds += (Get-Location).Path
    }
    $found = @()
    foreach ($seed in $seeds) {
        $cur = $seed
        for ($i = 0; $i -lt 5 -and $cur; $i++) {
            foreach ($sub in @(
                (Join-Path $cur 'DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1'),
                (Join-Path $cur 'DotNETPvZ_GL_PC\bin\Release\netcoreapp3.1'),
                $cur
            )) {
                if ((Test-Path (Join-Path $sub $exeName)) -and ($found -notcontains $sub)) {
                    $found += $sub
                }
            }
            $parent = Split-Path $cur -Parent
            if ($parent -eq $cur) { break }
            $cur = $parent
        }
    }
    return $found
}

$targets = @(Resolve-HostDirs -Root $GameRoot)
if ($targets.Count -eq 0) {
    throw 'Host execution directory (containing LAWN.exe) not found. Pass -GameRoot pointing to the host root or its bin\Release\netcoreapp3.1 folder.'
}

if (-not (Test-Path $refsDll)) {
    New-Item -ItemType Directory -Path $refsDir -Force | Out-Null
    $srcDll = Join-Path $targets[0] 'LAWN.dll'
    if (-not (Test-Path $srcDll)) { throw "Missing compile reference: $srcDll. Copy host LAWN.dll to refs\LAWN.dll manually." }
    Copy-Item $srcDll $refsDll -Force
    Write-Host "Prepared compile reference -> $refsDll"
}

dotnet build (Join-Path $here 'MagicEdition.sln') -c Release -v q -m:1 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'MagicEdition build failed' }
$out = Join-Path $here 'bin\Release'
foreach ($t in $targets) {
    $dest = Join-Path $t (Join-Path 'Mods' $modDirName)
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    Copy-Item (Join-Path $out 'MagicLib.dll') $dest -Force
    Copy-Item (Join-Path $out 'MagicLib.pdb') $dest -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $out 'MagicEdition.dll') $dest -Force
    Copy-Item (Join-Path $out 'MagicEdition.pdb') $dest -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $out 'MagicEdition.deps.json') $dest -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $here 'mod.json') $dest -Force
    Copy-Item (Join-Path $here 'spells.json') $dest -Force
    Copy-Item (Join-Path $here 'loc.json') $dest -Force
    # Art directory: art/images/ice_wall.png is required by selftest A13.
    $artSrc = Join-Path $here 'art'
    if (Test-Path $artSrc)
    {
        $artDest = Join-Path $dest 'art'
        if (Test-Path $artDest) { Remove-Item $artDest -Recurse -Force }
        Copy-Item $artSrc $artDest -Recurse -Force
    }
    Write-Host "Deployed -> $dest"
}
