[CmdletBinding()]
param(
    [switch]$Yes,
    [switch]$Quiet,
    [switch]$ImportFunctionsOnly
)

$ErrorActionPreference = "Stop"

function Get-DotnetToolsPath {
    $homeDir = if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        $env:USERPROFILE
    } elseif (-not [string]::IsNullOrWhiteSpace($HOME)) {
        $HOME
    } else {
        $null
    }

    if ([string]::IsNullOrWhiteSpace($homeDir)) {
        return $null
    }
    return (Join-Path (Join-Path $homeDir ".dotnet") "tools")
}

function Add-DotnetToolsToPath {
    $toolsDir = Get-DotnetToolsPath
    if ([string]::IsNullOrWhiteSpace($toolsDir) -or -not (Test-Path -LiteralPath $toolsDir -PathType Container)) {
        return
    }

    $sep = [System.IO.Path]::PathSeparator
    $entries = @($env:PATH -split [regex]::Escape([string]$sep))
    $alreadyPresent = $false
    foreach ($entry in $entries) {
        if ($entry.TrimEnd('\', '/') -ieq $toolsDir.TrimEnd('\', '/')) {
            $alreadyPresent = $true
            break
        }
    }
    if (-not $alreadyPresent) {
        $env:PATH = "$toolsDir$sep$env:PATH"
    }
}

function Find-TcliCommand {
    Add-DotnetToolsToPath
    $cmd = Get-Command tcli -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }
    return $null
}

function Ensure-TcliInstalled {
    param(
        [switch]$AutoInstall,
        [switch]$Quiet
    )

    $existing = Find-TcliCommand
    if ($existing) {
        if (-not $Quiet) {
            Write-Host "Found tcli: $existing" -ForegroundColor DarkGray
        }
        return $existing
    }

    $isCi = ($env:CI -eq "true") -or ($env:GITHUB_ACTIONS -eq "true")
    $shouldInstall = $AutoInstall.IsPresent -or $isCi

    if (-not $shouldInstall) {
        if (-not [Environment]::UserInteractive) {
            throw "Thunderstore CLI ('tcli') is not installed. Run 'dotnet tool install -g tcli' or pass -AutoInstallTcli."
        }

        Write-Host "Thunderstore CLI ('tcli') is not installed." -ForegroundColor Yellow
        $answer = Read-Host "Install official Thunderstore CLI now via 'dotnet tool install -g tcli'? [Y/n]"
        if ([string]::IsNullOrWhiteSpace($answer) -or $answer.Trim() -match '^(?i)y(es)?$') {
            $shouldInstall = $true
        } else {
            throw "Thunderstore CLI ('tcli') is required to publish. Install it with: dotnet tool install -g tcli"
        }
    }

    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw ".NET SDK ('dotnet') is required to install tcli. Install .NET 8 SDK from https://dotnet.microsoft.com/download and retry."
    }

    Write-Host "Installing official Thunderstore CLI (tcli)..." -ForegroundColor Cyan
    & dotnet tool install -g tcli
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Install returned exit code $LASTEXITCODE; attempting 'dotnet tool update -g tcli'..." -ForegroundColor Yellow
        & dotnet tool update -g tcli
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to install/update tcli (exit code $LASTEXITCODE). Try running 'dotnet tool install -g tcli' manually."
        }
    }

    Add-DotnetToolsToPath
    $installed = Find-TcliCommand
    if (-not $installed) {
        $toolsDir = Get-DotnetToolsPath
        throw "tcli was installed, but could not be found on PATH. Ensure '$toolsDir' is in your PATH."
    }

    Write-Host "Installed tcli: $installed" -ForegroundColor Green
    return $installed
}

if (-not $ImportFunctionsOnly) {
    $null = Ensure-TcliInstalled -AutoInstall:$Yes -Quiet:$Quiet
}
