# Run directly in Windows PowerShell 5.1 or PowerShell 7. No game or SDK needed.
$ErrorActionPreference = 'Stop'
$temp = [System.IO.Path]::GetTempPath()
$name = 'MagicEditionInstallTests-' + [guid]::NewGuid().ToString('N')
$root = Join-Path $temp $name
$source = Join-Path $root 'package'
$installer = Join-Path $source 'install.ps1'
$hostRoot = Join-Path $root 'test host [1]'
$dx = Join-Path $hostRoot 'DotNETPvZ_DX_PC\bin\Release\net10.0-windows'
$gl = Join-Path $hostRoot 'DotNETPvZ_GL_PC\bin\Release\net10.0'
$modName = -join ([char]0x9B54, [char]0x6CD5, [char]0x7248)
$dest = Join-Path $dx (Join-Path 'Mods' $modName)
$otherDest = Join-Path $gl (Join-Path 'Mods' $modName)
$script:checks = 0

# Keep the mock in this script's scope, visible only to the copied installer.
function dotnet {
    if ($args[0] -ne 'build' -or $args[1] -ne (Join-Path $source 'PlantsVsZombies.NET-MagicEdition.sln')) {
        throw 'Unexpected invocation of dotnet'
    }
    Set-Variable -Name LASTEXITCODE -Value 0 -Scope 1
}

function Write-TestContent {
    param([string]$Directory, [string]$Relative, [string]$Text)
    $filePath = Join-Path $Directory $Relative
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($filePath)) | Out-Null
    [System.IO.File]::WriteAllText($filePath, $Text)
}

function Assert-TestContent {
    param([string]$Directory, [string]$Relative, [string]$Expected)
    $filePath = Join-Path $Directory $Relative
    if ([System.IO.File]::ReadAllText($filePath) -cne $Expected) { throw "Unexpected content in $filePath" }
    $script:checks++
}

function Set-TestPackage {
    param([string]$Version)
    foreach ($file in @('mod.json', 'spells.json', 'loc.json', 'art/images/card.png', 'bin/Release/MagicLib.dll', 'bin/Release/MagicEdition.dll')) {
        Write-TestContent $source $file $Version
    }
}

try {
    [System.IO.Directory]::CreateDirectory($source) | Out-Null
    [System.IO.File]::Copy((Join-Path $PSScriptRoot '..\install.ps1'), $installer)
    foreach ($game in @($dx, $gl)) {
        Write-TestContent $game 'LAWN.exe' 'placeholder'
        Write-TestContent $game 'LAWN.dll' 'compile reference'
    }

    Set-TestPackage 'v1'
    & $installer -GameRoot $dx
    Assert-TestContent $source 'refs/LAWN.dll' 'compile reference'
    Assert-TestContent $dest 'spells.json' 'v1'
    Assert-TestContent $dest 'art/images/card.png' 'v1'
    Assert-TestContent $dest 'MagicLib.dll' 'v1'
    if (Test-Path -LiteralPath $otherDest) { throw 'Explicit DX deployment touched GL' }

    Set-TestPackage 'v2'
    & $installer -GameRoot $dx
    Assert-TestContent $dest 'loc.json' 'v2'
    Assert-TestContent $dest 'art/images/card.png' 'v2'
    Assert-TestContent $dest 'MagicEdition.dll' 'v2'

    # Local overrides in a managed installation and in a legacy one without hashes.
    foreach ($gameDest in @($dest, $otherDest)) {
        Write-TestContent $gameDest 'spells.json' 'custom spells'
        Write-TestContent $gameDest 'art/images/card.png' 'custom card'
        Write-TestContent $gameDest 'art/images/extra.png' 'extra asset'
        Write-TestContent $gameDest 'custom.json' 'extra file'
    }
    Write-TestContent $dest 'loc.json' 'custom text'
    Write-TestContent $otherDest 'mod.json' 'custom metadata'
    foreach ($v in @('v3', 'v4')) {
        Set-TestPackage $v
        & $installer -GameRoot $hostRoot
        foreach ($gameDest in @($dest, $otherDest)) {
            Assert-TestContent $gameDest 'spells.json' 'custom spells'
            Assert-TestContent $gameDest 'art/images/card.png' 'custom card'
            Assert-TestContent $gameDest 'art/images/extra.png' 'extra asset'
            Assert-TestContent $gameDest 'custom.json' 'extra file'
            Assert-TestContent $gameDest 'MagicEdition.dll' $v
        }
        Assert-TestContent $dest 'loc.json' 'custom text'
        Assert-TestContent $dest 'mod.json' $v
        Assert-TestContent $otherDest 'mod.json' 'custom metadata'
        Assert-TestContent $otherDest 'loc.json' $v
    }

    & $installer -GameRoot $dx -OverwriteContent
    $backups = @(Get-ChildItem -LiteralPath (Join-Path $dx 'MagicEdition-backups') -Directory)
    if ($backups.Count -ne 1) { throw 'Expected one overwrite backup' }
    $backup = $backups[0].FullName
    Assert-TestContent $backup 'spells.json' 'custom spells'
    Assert-TestContent $backup 'loc.json' 'custom text'
    Assert-TestContent $backup 'art/images/card.png' 'custom card'
    Assert-TestContent $dest 'spells.json' 'v4'
    Assert-TestContent $dest 'loc.json' 'v4'
    Assert-TestContent $dest 'art/images/card.png' 'v4'
    Assert-TestContent $dest 'art/images/extra.png' 'extra asset'
    Assert-TestContent $dest 'custom.json' 'extra file'
    Assert-TestContent $otherDest 'spells.json' 'custom spells'

    Set-TestPackage 'v5'
    & $installer -GameRoot $dx
    Assert-TestContent $dest 'spells.json' 'v5'
    Assert-TestContent $dest 'art/images/card.png' 'v5'
    Assert-TestContent $backup 'spells.json' 'custom spells'
    Write-Host "PASS: $script:checks file checks plus target isolation and backup count"
} finally {
    if (Test-Path -LiteralPath $root -PathType Container) {
        $resolved = (Resolve-Path -LiteralPath $root).ProviderPath
        $expected = [System.IO.Path]::Combine((Resolve-Path -LiteralPath $temp).ProviderPath, $name)
        if ($resolved -ne $expected -or $name -notmatch '^MagicEditionInstallTests-[a-f0-9]{32}$') {
            throw "Refusing cleanup outside the temporary test directory: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
