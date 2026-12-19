param(
    [Parameter(Position = 0)]
    [string]$Command = "help",
    [Parameter(ValueFromRemainingArguments = $true)]
    [object[]]$RemainingArgs
)

$ErrorActionPreference = "Stop"
$repoRoot = $PSScriptRoot
$scriptsDir = Join-Path $repoRoot "scripts"

. (Join-Path $scriptsDir "mod-common.ps1")

function Resolve-ModTargets {
    param(
        [hashtable]$Named,
        [System.Collections.Generic.List[object]]$Positional,
        [string]$DefaultMod = $null,
        [string]$ExampleCommand = "build ValheimRAFT"
    )

    $rawTargets = New-Object System.Collections.Generic.List[string]
    if ($Named.ContainsKey("ModFolder")) {
        foreach ($item in @($Named["ModFolder"])) {
            if (-not [string]::IsNullOrWhiteSpace([string]$item)) {
                $rawTargets.Add([string]$item)
            }
        }
    }
    foreach ($p in $Positional) {
        if (-not [string]::IsNullOrWhiteSpace([string]$p)) {
            $rawTargets.Add([string]$p)
        }
    }

    if ($rawTargets.Count -eq 0) {
        if ($DefaultMod) {
            $rawTargets.Add($DefaultMod)
        } else {
            throw "Missing mod name. Example: .\mod.ps1 $ExampleCommand"
        }
    }

    $seen = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    $resolved = New-Object System.Collections.Generic.List[string]
    foreach ($t in $rawTargets) {
        if ($t -ieq "all" -or $t -eq "*") {
            foreach ($m in (Get-RepoMods -RepoRoot $repoRoot)) {
                if ($seen.Add($m.Folder)) { $resolved.Add($m.Folder) }
            }
        } else {
            $m = Resolve-ValheimMod -InputMod $t -RepoRoot $repoRoot
            if ($seen.Add($m.Folder)) { $resolved.Add($m.Folder) }
        }
    }
    return @($resolved)
}

function Parse-CliArgs {
    param(
        [object[]]$RawArgs,
        [string[]]$SwitchNames,
        [string[]]$PassThroughFlags = @()
    )

    $switchSet = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($s in $SwitchNames) { [void]$switchSet.Add($s) }

    $passSet = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($p in $PassThroughFlags) { [void]$passSet.Add($p) }

    $named = @{}
    $positional = New-Object System.Collections.Generic.List[object]
    $passthrough = New-Object System.Collections.Generic.List[string]

    $i = 0
    while ($i -lt $RawArgs.Count) {
        $tok = $RawArgs[$i]
        if ($tok -is [string] -and $passSet.Contains($tok)) {
            $passthrough.Add($tok)
            $i++
            continue
        }

        if ($tok -is [string] -and $tok -match '^-([A-Za-z][A-Za-z0-9_-]*)(:?)$') {
            $paramName = $Matches[1]
            $hasColon = ($Matches[2] -eq ":")

            if ($hasColon) {
                if (($i + 1) -ge $RawArgs.Count) {
                    throw "Missing value after '$tok'."
                }
                $named[$paramName] = $RawArgs[$i + 1]
                $i += 2
                continue
            }

            if ($switchSet.Contains($paramName)) {
                $named[$paramName] = $true
                $i++
                continue
            }

            if (($i + 1) -ge $RawArgs.Count) {
                throw "Missing value for parameter '-$paramName'."
            }
            $named[$paramName] = $RawArgs[$i + 1]
            $i += 2
            continue
        }

        $positional.Add($tok)
        $i++
    }

    return [PSCustomObject]@{
        Named       = $named
        Positional  = $positional.ToArray()
        PassThrough = $passthrough.ToArray()
    }
}

function Show-Help {
    Write-Host @"
ValheimMods CLI (.\mod.ps1)

Usage:
  .\mod.ps1 <command> [mod] [options]

Commands:
  list                 List mods in src/, versions, ModSync targets, and Nexus config status (aliases: ls, status)
                       Options: -All (include non-mod/library folders under src/)
  test         [proj]  Run centralized NUnit tests with Coverlet coverage & changed-file coverage gate (aliases: t, tests)
                       Options: -Filter <expr>, -Configuration <Debug|Release>, -ChangedOnly, -BaseRef <ref>,
                                -MinCoverage <pct>, -TargetCoverage <pct>, -EnforceGlobal, -CoverageDetails,
                                -FileFilter <name>, -IncludeZero, -ShowBuildWarnings, -NoCoverage, -NoRestore, -ManagedDataPath <dir>
  build        <mod>   Compile mod & build release archive(s) via ModSync (aliases: b, archive)
                       Options: -Bump <patch|minor|major>, -Version <ver>, -Channel <ch>,
                                -BuildType <All|Nexus|Thunderstore>, -Target <modSyncTarget>,
                                -Configuration <Release|Debug>, -Prod, -SkipCompile, -NoArchive, -DryRun
  deploy       <mod>   Sync built mod files to client/server/vm via ModSync (aliases: d, sync)
                       Options: -Scope <client|server|vm|all>, -Target <modSyncTarget>,
                                -Configuration <Debug|Release>, -Release (-Prod), -DryRun (-WhatIf)
  build-deploy <mod>   Compile mod & sync via ModSync (alias: bd)
                       Options: accepts build + deploy options (e.g. -Bump, -Scope, -Configuration, -Prod)
  bump         <mod>   Bump or set mod version across build/*_version.props, .csproj, and Thunderstore manifests
                       Options: -Bump <patch|minor|major> (or positional patch|minor|major), -Version <ver>, -Channel <ch>
  release      <mod>   Update changelog, build ModSync archive(s), tag, & publish GitHub Release via gh CLI (aliases: r, publish)
                       Options: -Bump <patch|minor|major>, -Version <ver>, -Channel <ch>,
                                --dry-run (-DryRun), --force-update (-ForceUpdate), -SkipBuild, -SkipCompile
  thunderstore <mod>   Build & publish a mod archive to Thunderstore via tcli (aliases: ts, publish-thunderstore)
                       Options: --dry-run (-DryRun), -SkipBuild, -SkipCompile, -Version <ver>, -Channel <ch>,
                                -Namespace / -Team <team>, -PackageName <name>, -Repository <url>, -Communities <slugs>,
                                -Categories <slugs>, -ArchivePath <zip>, -ConfigPath <toml>, -Nsfw, -AutoInstallTcli, -Token <tok>
  nexus        <mod>   Build & publish a mod archive to Nexus Mods via Upload API v3 (ValheimRAFT; aliases: publish-nexus, nm)
                       Options: --dry-run (-DryRun), -SkipBuild, -SkipCompile, -DescriptionOnly, -NoSyncDescription,
                                -NoSyncChangelog, -Version, -Channel, -Category, -ArchivePath,
                                -NoArchiveOld, -NoUpdateModVersion, -NotesFile, -ApiKey
  nexus-desc   <mod>   Convert src/<mod>/README.md into clean Nexus Mods BBCode (aliases: bbcode, nd)
                       Options: -OutputPath <file>, -Branch <name>, -RepoUrl <url>,
                                -IncludeChangelog, -NoRepoBanner, -Copy
  changelog    <mod>   Update folder-scoped Git changelog in src/<mod>/CHANGELOG.md (or README.md)
                       Options: -Version <ver>, -TargetFile <path>, -MaxCommits <n>
  pr                   Create or update a GitHub PR with local AI summary & risk table
                       Options: --base <branch>, --target <branch>, -u / --update, --model <name>,
                                --title <text>, --draft, --auto-merge, --squash, --skip-summary, --dry-run
  translations         Audit, prune, and sync mod translation JSON files via Ollama (aliases: i18n, l10n, sync-translations)
                       Options: --help (or help), --verbose (-v), --context, --only <lang1,lang2>, --fix, --verify, --prune-only,
                                --no-prune, --model <name>, --languages <l1,l2>, --export-missing <file>, --import-file <file>, --batch-size <n>
  hooks                Configure Git core.hooksPath to .githooks (enables AI commit hooks)
  help                 Show this help message

Examples:
  .\mod.ps1 list
  .\mod.ps1 test
  .\mod.ps1 test -CoverageDetails -BaseRef origin/main
  .\mod.ps1 build ValheimRAFT
  .\mod.ps1 build ValheimRAFT -Bump patch
  .\mod.ps1 deploy ValheimRAFT -Scope client
  .\mod.ps1 build-deploy Eldritch.Valheim -Scope client
  .\mod.ps1 bump ValheimRAFT patch
  .\mod.ps1 release ValheimRAFT --dry-run
  .\mod.ps1 thunderstore ValheimRAFT --dry-run
  .\mod.ps1 thunderstore ValheimRAFT -Channel beta --dry-run
  .\mod.ps1 nexus ValheimRAFT --dry-run
  .\mod.ps1 nexus-desc ValheimRAFT -Copy
  .\mod.ps1 changelog ValheimRAFT
  .\mod.ps1 translations
  .\mod.ps1 translations --fix
  .\mod.ps1 hooks
"@
}

$cmd = if ($Command) { $Command.ToLowerInvariant() } else { "help" }

switch ($cmd) {
    { $_ -in @("help", "-help", "--help", "-h", "-?") } {
        Show-Help
        return
    }

    { $_ -in @("list", "ls", "status") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @("All")
        $includeAll = $parsed.Named.ContainsKey("All")
        $mods = Get-RepoMods -RepoRoot $repoRoot -IncludeAllSrc:$includeAll
        if ($mods.Count -eq 0) {
            Write-Host "No mods found under '$repoRoot\src'." -ForegroundColor Yellow
            return
        }

        $rows = foreach ($m in $mods) {
            $archList = if ($m.ArchiveTargets.Count -gt 0) {
                (@($m.ArchiveTargets | ForEach-Object { $_.Name }) -join ", ")
            } else { "-" }

            $syncList = if ($m.SyncTargets.Count -gt 0) {
                (@($m.SyncTargets | ForEach-Object { $_.Name }) -join ", ")
            } else { "-" }

            [PSCustomObject]@{
                Folder         = $m.Folder
                ModName        = $m.ModName
                Version        = "$($m.FullVersion) ($($m.VersionSource))"
                ArchiveTargets = $archList
                SyncTargets    = $syncList
                Nexus          = if ($m.HasNexusConfig) { "yes" } else { "-" }
            }
        }

        $rows | Format-Table -AutoSize
        return
    }

    { $_ -in @("build", "b", "archive") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "Prod", "Production", "SkipCompile", "NoArchive", "DryRun", "Verbose", "Debug"
        )
        $targets = Resolve-ModTargets -Named $parsed.Named -Positional $parsed.Positional -ExampleCommand "build ValheimRAFT"
        foreach ($modFolder in $targets) {
            $params = @{}
            foreach ($k in $parsed.Named.Keys) { $params[$k] = $parsed.Named[$k] }
            $params["ModFolder"] = $modFolder
            & (Join-Path $scriptsDir "build-mod.ps1") @params
        }
        return
    }

    { $_ -in @("deploy", "d", "sync") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "Release", "Prod", "Production", "DryRun", "WhatIf", "Verbose", "Debug"
        )
        $targets = Resolve-ModTargets -Named $parsed.Named -Positional $parsed.Positional -ExampleCommand "deploy ValheimRAFT"
        foreach ($modFolder in $targets) {
            $params = @{}
            foreach ($k in $parsed.Named.Keys) { $params[$k] = $parsed.Named[$k] }
            $params["ModFolder"] = $modFolder
            & (Join-Path $scriptsDir "deploy-mod.ps1") @params
        }
        return
    }

    { $_ -in @("build-deploy", "bd") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "Release", "Prod", "Production", "SkipCompile", "DryRun", "WhatIf", "Verbose", "Debug"
        )
        $all = $parsed.Named
        $targets = Resolve-ModTargets -Named $all -Positional $parsed.Positional -ExampleCommand "build-deploy ValheimRAFT"

        $buildKeys = @("Version", "Channel", "Bump", "Configuration", "Prod", "Production", "SkipCompile", "DryRun")
        $deployKeys = @("Scope", "Target", "Configuration", "Release", "Prod", "Production", "DryRun", "WhatIf")

        foreach ($modFolder in $targets) {
            $buildParams = @{ ModFolder = $modFolder; NoArchive = $true }
            $deployParams = @{ ModFolder = $modFolder }

            # Default build-deploy to Debug unless Release/Prod/Configuration is specified
            if (-not $all.ContainsKey("Configuration") -and -not $all.ContainsKey("Release") -and -not $all.ContainsKey("Prod") -and -not $all.ContainsKey("Production")) {
                $buildParams["Configuration"] = "Debug"
                $deployParams["Configuration"] = "Debug"
            }

            foreach ($k in $all.Keys) {
                if ($k -ieq "ModFolder") { continue }
                $matchedBuild = @($buildKeys | Where-Object { $_ -ieq $k })
                $matchedDeploy = @($deployKeys | Where-Object { $_ -ieq $k })
                if ($matchedBuild.Count -eq 0 -and $matchedDeploy.Count -eq 0) {
                    throw "Unknown option '-$k' for 'build-deploy'."
                }
                if ($matchedBuild.Count -gt 0) { $buildParams[$matchedBuild[0]] = $all[$k] }
                if ($matchedDeploy.Count -gt 0) { $deployParams[$matchedDeploy[0]] = $all[$k] }
            }

            & (Join-Path $scriptsDir "build-mod.ps1") @buildParams
            & (Join-Path $scriptsDir "deploy-mod.ps1") @deployParams
        }
        return
    }

    { $_ -in @("bump", "version") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @("DryRun")
        $modArg = if ($parsed.Named.ContainsKey("ModFolder")) { [string]$parsed.Named["ModFolder"] } elseif ($parsed.Positional.Count -ge 1) { [string]$parsed.Positional[0] } else { $null }
        if (-not $modArg) {
            throw "Missing mod name. Example: .\mod.ps1 bump ValheimRAFT patch"
        }
        $mod = Resolve-ValheimMod -InputMod $modArg -RepoRoot $repoRoot

        $bumpType = if ($parsed.Named.ContainsKey("Bump")) { [string]$parsed.Named["Bump"] } elseif ($parsed.Positional.Count -ge 2 -and ([string]$parsed.Positional[1]) -in @("patch", "minor", "major")) { [string]$parsed.Positional[1] } else { "" }
        $explicitVer = if ($parsed.Named.ContainsKey("Version")) { [string]$parsed.Named["Version"] } elseif ($parsed.Positional.Count -ge 2 -and -not $bumpType) { [string]$parsed.Positional[1] } else { "" }
        $channel = if ($parsed.Named.ContainsKey("Channel")) { [string]$parsed.Named["Channel"] } else { $mod.Channel }

        if (-not $bumpType -and -not $explicitVer) {
            Write-Host "$($mod.ModName) ($($mod.RelPath)): v$($mod.FullVersion) [source: $($mod.VersionSource)]" -ForegroundColor Cyan
            return
        }

        $targetVer = if ($bumpType) {
            Get-BumpedVersion -CurrentVersion $mod.Version -Bump $bumpType
        } else {
            $explicitVer
        }

        if ($parsed.Named.ContainsKey("DryRun")) {
            Write-Host "[DRY-RUN] Would update $($mod.ModName): $($mod.FullVersion) -> $targetVer (channel: $channel)" -ForegroundColor DarkCyan
            return
        }

        $res = Set-ModVersion -ModInfo $mod -NewVersion $targetVer -Channel $channel
        Write-Host "Updated $($mod.ModName): $($mod.FullVersion) -> $($res.FullVersion)" -ForegroundColor Green
        foreach ($f in $res.UpdatedFiles) {
            Write-Host "  - $f" -ForegroundColor DarkGray
        }
        return
    }

    { $_ -in @("release", "r", "publish") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs `
            -SwitchNames @("ForceUpdate", "DryRun", "SkipBuild", "SkipCompile", "Verbose", "Debug") `
            -PassThroughFlags @("--force-update", "-force-update", "--dry-run", "-dry-run", "--skip-build", "--skip-compile")
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 release ValheimRAFT --dry-run"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        $extra = $parsed.PassThrough
        if ($extra.Count -gt 0) {
            & (Join-Path $scriptsDir "publish-release.ps1") @params @extra
        } else {
            & (Join-Path $scriptsDir "publish-release.ps1") @params
        }
        return
    }

    { $_ -in @("thunderstore", "ts", "publish-thunderstore") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs `
            -SwitchNames @("DryRun", "SkipBuild", "SkipCompile", "Nsfw", "AutoInstallTcli", "Verbose", "Debug") `
            -PassThroughFlags @("--dry-run", "-dry-run", "--skip-build", "--skip-compile", "--yes", "-y")
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 thunderstore ValheimRAFT --dry-run"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        $extra = $parsed.PassThrough
        if ($extra.Count -gt 0) {
            & (Join-Path $scriptsDir "publish-thunderstore.ps1") @params @extra
        } else {
            & (Join-Path $scriptsDir "publish-thunderstore.ps1") @params
        }
        return
    }

    { $_ -in @("nexus", "publish-nexus", "nm") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs `
            -SwitchNames @("DryRun", "SkipBuild", "SkipCompile", "NoArchiveOld", "NoUpdateModVersion", "NoSyncDescription", "NoSyncChangelog", "DescriptionOnly", "Verbose", "Debug") `
            -PassThroughFlags @("--dry-run", "-dry-run", "--skip-build", "--skip-compile", "--no-archive-old", "--no-update-mod-version")
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 nexus ValheimRAFT --dry-run"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        $extra = $parsed.PassThrough
        if ($extra.Count -gt 0) {
            & (Join-Path $scriptsDir "publish-nexus.ps1") @params @extra
        } else {
            & (Join-Path $scriptsDir "publish-nexus.ps1") @params
        }
        return
    }

    { $_ -in @("nexus-desc", "bbcode", "nd") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "IncludeChangelog", "NoRepoBanner", "Copy", "PassThru", "Verbose", "Debug"
        )
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 nexus-desc ValheimRAFT"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        & (Join-Path $scriptsDir "export-nexus-description.ps1") @params
        return
    }

    "changelog" {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @("Verbose", "Debug")
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 changelog ValheimRAFT"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        & (Join-Path $scriptsDir "update-changelog.ps1") @params
        return
    }

    "pr" {
        $prScript = Join-Path $scriptsDir "create-pr.ts"
        if ($RemainingArgs -and $RemainingArgs.Count -gt 0) {
            $prArgs = @($RemainingArgs | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
            & node $prScript @prArgs
        } else {
            & node $prScript
        }
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        return
    }

    { $_ -in @("test", "tests", "t") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "ChangedOnly", "EnforceGlobal", "CoverageDetails", "IncludeZero", "ShowBuildWarnings", "NoCoverage", "NoRestore", "Verbose", "Debug"
        )
        $params = $parsed.Named
        if (-not $params.ContainsKey("Project") -and $parsed.Positional.Count -gt 0) {
            $params["Project"] = [string]$parsed.Positional[0]
        }
        & (Join-Path $scriptsDir "test-mods.ps1") @params
        return
    }

    { $_ -in @("translations", "i18n", "l10n", "sync-translations") } {
        $pythonCmd = Get-Command python3 -ErrorAction SilentlyContinue
        if (-not $pythonCmd) {
            $pythonCmd = Get-Command python -ErrorAction SilentlyContinue
        }
        if (-not $pythonCmd) {
            throw "Python 3 not found on PATH. Install python3 to run translation sync."
        }
        $scriptPath = Join-Path (Join-Path $scriptsDir "translations") "sync-translations.py"
        $pyArgs = @($scriptPath)
        if ($RemainingArgs -and $RemainingArgs.Count -gt 0) {
            $forwarded = @($RemainingArgs | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
            if ($forwarded.Count -eq 1 -and $forwarded[0] -ieq "help") {
                $forwarded = @("--help")
            }
            $pyArgs += $forwarded
        }
        & $pythonCmd.Source @pyArgs
        if ($LASTEXITCODE -ne 0) {
            exit $LASTEXITCODE
        }
        return
    }

    "hooks" {
        Push-Location $repoRoot
        try {
            & git config core.hooksPath .githooks
            if ($LASTEXITCODE -ne 0) { throw "Failed to set git core.hooksPath." }
            $configured = (& git config --get core.hooksPath).Trim()
            Write-Host "Git hooks enabled: core.hooksPath = $configured" -ForegroundColor Green
            Write-Host "  - pre-commit / prepare-commit-msg / post-commit (AI commit messages via Ollama)" -ForegroundColor DarkGray
            Write-Host "  - Bypass on any commit with: git commit -n  (or AI_COMMIT_SKIP=1)" -ForegroundColor DarkGray
        } finally {
            Pop-Location
        }
        return
    }

    default {
        Write-Host "Unknown command '$Command'." -ForegroundColor Red
        Write-Host ""
        Show-Help
        exit 1
    }
}
