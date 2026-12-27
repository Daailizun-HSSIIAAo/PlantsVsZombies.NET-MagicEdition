# Build and deploy the standalone Magic Edition MOD into a PlantsVsZombies.NET host.
# Usage:
#   .\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET'
#   .\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\net10.0-windows'
# Without -GameRoot, a sibling PlantsVsZombies.NET checkout is auto-detected.
# -OverwriteContent backs up local JSON/art edits before replacing shipped files.
param(
    [string]$GameRoot = '',
    [switch]$OverwriteContent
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
        $seeds += $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Root)
    } else {
        $seeds += (Join-Path $here '..\PlantsVsZombies.NET-MOD')
        $seeds += (Join-Path $here '..\PlantsVsZombies.NET')
        $seeds += (Join-Path $here '..\..\PlantsVsZombies.NET')
        $seeds += (Get-Location).Path
    }
    $found = @()
    foreach ($seed in $seeds) {
        $cur = [System.IO.Path]::GetFullPath($seed)
        for ($i = 0; $i -lt 5 -and $cur; $i++) {
            foreach ($sub in @(
                (Join-Path $cur 'DotNETPvZ_DX_PC\bin\Release\net10.0-windows'),
                (Join-Path $cur 'DotNETPvZ_GL_PC\bin\Release\net10.0'),
                $cur
            )) {
                if ((Test-Path -LiteralPath (Join-Path $sub $exeName) -PathType Leaf) -and ($found -notcontains $sub)) {
                    $found += $sub
                }
            }
            # An explicit destination must not deploy into other checkouts higher up.
            if (-not [string]::IsNullOrWhiteSpace($Root)) { break }
            $parent = Split-Path $cur -Parent
            if ($parent -eq $cur) { break }
            $cur = $parent
        }
    }
    return $found
}

function Get-MagicContentHash {
    param([string]$FilePath)
    return (Get-FileHash -LiteralPath $FilePath -Algorithm SHA256).Hash
}

function Publish-MagicContentFile {
    param([string]$Destination, [byte[]]$Bytes)
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($Destination)) | Out-Null
    $temporary = $Destination + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [System.IO.File]::WriteAllBytes($temporary, $Bytes)
        if ([System.IO.File]::Exists($Destination)) {
            [System.IO.File]::Replace($temporary, $Destination, [System.Management.Automation.Language.NullString]::Value)
        } else {
            [System.IO.File]::Move($temporary, $Destination)
        }
    } finally {
        if ([System.IO.File]::Exists($temporary)) { [System.IO.File]::Delete($temporary) }
    }
}

function Install-MagicContent {
    param([string]$HostDir, [string]$Destination)
    $manifest = Join-Path $Destination '.magic-edition-content.json'
    $previous = @{}
    if ([System.IO.File]::Exists($manifest)) {
        $state = [System.IO.File]::ReadAllText($manifest) | ConvertFrom-Json
        if ($state.version -ne 1) { throw "Unsupported install manifest: $manifest" }
        foreach ($file in $state.files) { $previous[$file.path] = $file.sha256 }
    }

    $backup = Join-Path (Join-Path $HostDir 'MagicEdition-backups') ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N'))
    $paths = @('mod.json', 'spells.json', 'loc.json')
    $art = Join-Path $here 'art'
    if (Test-Path -LiteralPath $art -PathType Container) {
        $paths += @(Get-ChildItem -LiteralPath $art -Recurse -File -Force | ForEach-Object {
            $_.FullName.Substring($here.Length + 1).Replace('\', '/')
        })
    }

    # Only paths in the current distribution can be written. Manifest paths are
    # used for hash lookups only. Extra files and retired assets are left alone.
    $installed = @()
    foreach ($relative in $paths) {
        $source = Join-Path $here $relative
        $target = Join-Path $Destination $relative
        $hash = Get-MagicContentHash $source
        $current = if ([System.IO.File]::Exists($target)) { Get-MagicContentHash $target } else { $null }
        if ($current -and $current -ne $hash -and $current -ne $previous[$relative]) {
            if (-not $OverwriteContent) {
                Write-Host "Preserved local content -> $target"
                if ($previous.ContainsKey($relative)) {
                    $installed += [ordered]@{ path = $relative; sha256 = $previous[$relative] }
                }
                continue
            }
            $saved = Join-Path $backup $relative
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($saved)) | Out-Null
            [System.IO.File]::Copy($target, $saved, $false)
            if ((Get-MagicContentHash $saved) -ne $current) { throw "Backup verification failed: $saved" }
            Write-Host "Backed up local content -> $saved"
        }
        if ($current -ne $hash) {
            Publish-MagicContentFile $target ([System.IO.File]::ReadAllBytes($source))
            if ((Get-MagicContentHash $target) -ne $hash) { throw "Copy verification failed: $target" }
        }
        $installed += [ordered]@{ path = $relative; sha256 = $hash }
    }
    $json = [ordered]@{ version = 1; files = $installed } | ConvertTo-Json -Depth 4
    Publish-MagicContentFile $manifest ([System.Text.Encoding]::UTF8.GetBytes($json))
}

$targets = @(Resolve-HostDirs -Root $GameRoot)
if ($targets.Count -eq 0) {
    throw 'Host execution directory (containing LAWN.exe) not found. Pass -GameRoot pointing to the host root or its bin\Release\net10.0 folder.'
}

# Prefer the platform-neutral compile reference. Refresh stale pre-upgrade refs.
$compileTarget = @($targets | Where-Object { $_ -match 'DotNETPvZ_GL_PC' }) | Select-Object -First 1
if (-not $compileTarget) { $compileTarget = $targets[0] }
$srcDll = Join-Path $compileTarget 'LAWN.dll'
if (-not (Test-Path -LiteralPath $srcDll -PathType Leaf)) { throw "Missing compile reference: $srcDll" }
[void][System.IO.Directory]::CreateDirectory($refsDir)
if (-not (Test-Path -LiteralPath $refsDll) -or
    (Get-FileHash -LiteralPath $srcDll).Hash -ne (Get-FileHash -LiteralPath $refsDll).Hash) {
    Publish-MagicContentFile $refsDll ([System.IO.File]::ReadAllBytes($srcDll))
    Write-Host "Prepared compile reference -> $refsDll"
}

dotnet build (Join-Path $here 'PlantsVsZombies.NET-MagicEdition.sln') -c Release -v q -m:1 -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'MagicEdition build failed' }
$out = Join-Path $here 'bin\Release'
foreach ($t in $targets) {
    $dest = Join-Path $t (Join-Path 'Mods' $modDirName)
    [System.IO.Directory]::CreateDirectory($dest) | Out-Null
    Install-MagicContent -HostDir $t -Destination $dest
    foreach ($name in @('MagicLib.dll', 'MagicEdition.dll', 'MagicLib.pdb', 'MagicEdition.pdb', 'MagicEdition.deps.json')) {
        $binary = Join-Path $out $name
        if ($name.EndsWith('.dll') -or (Test-Path -LiteralPath $binary -PathType Leaf)) {
            Copy-Item -LiteralPath $binary -Destination $dest -Force
        }
    }
    Write-Host "Deployed -> $dest"
}
