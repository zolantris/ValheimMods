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

            if ($paramName -in @("PeerCharacters", "Characters", "Admins")) {
                $values = New-Object System.Collections.Generic.List[string]
                $i++
                while ($i -lt $RawArgs.Count -and
                    -not (($RawArgs[$i] -is [string]) -and $RawArgs[$i] -match '^-')) {
                    $rawValue = $RawArgs[$i]
                    foreach ($value in @($rawValue)) {
                        foreach ($part in ([string]$value).Split(',')) {
                            if (-not [string]::IsNullOrWhiteSpace($part)) {
                                $values.Add($part.Trim())
                            }
                        }
                    }
                    $i++
                }
                if ($values.Count -eq 0) {
                    throw "Missing value for parameter '-$paramName'."
                }
                $named[$paramName] = ($values -join ',')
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
                       Options: -Filter <expr>, -Configuration <Debug|Release|All>, -Release (-Prod), -AllConfigurations,
                                -CI (mirrors GitHub Actions: All configs + CoverageDetails + branch diff vs origin/main),
                                -UncommittedOnly, -DefineConstants <sym1,sym2>, -ChangedOnly, -BaseRef <ref>,
                                -MinCoverage <pct>, -TargetCoverage <pct>, -EnforceGlobal, -CoverageDetails,
                                -FileFilter <name>, -IncludeZero, -ShowBuildWarnings, -NoCoverage, -NoRestore, -NoCache, -ManagedDataPath <dir>
  build        <mod>   Compile mod & build release archive(s) via ModSync (aliases: b, archive)
                       Options: -Bump <patch|minor|major>, -Version <ver>, -Channel <ch>,
                                -BuildType <All|Nexus|Thunderstore>, -Target <modSyncTarget>,
                                -Configuration <Release|Debug>, -Prod, -SkipCompile, -NoArchive, -ShowBuildWarnings, -DryRun
  deploy       <mod>   Sync built mod files to client/server/vm via ModSync (aliases: d, sync)
                       Options: -Scope <all|client|server|vm> (default: all), -Target <modSyncTarget>,
                                -Configuration <Debug|Release>, -Release (-Prod), -DryRun (-WhatIf), help
  build-deploy <mod>   Compile mod & sync everywhere via ModSync (alias: bd; run '.\mod.ps1 build-deploy help' for all options)
                       Options: -Scope <all|client|server|vm> (default: all), -Target <targets>,
                                -Configuration <Debug|Release> (default: Debug), -Release/-Prod, -Bump, -Version,
                                -Channel, -SkipCompile, -ShowBuildWarnings, -DryRun,
                                -Launch <singleplayer|clientHost|clientServer|clientDedicated|multipeer> + launcher options
  launch       <mode>  Launch singleplayer, clientHost (LAN host + peer), clientServer, clientDedicated, or multipeer
                       Options: -Config <path>, -Profile <name>, -HostMode <lan|dedicated|external>, -Peers <n>,
                                -SaveSource <path>, -Host <ip>, -Port <n>, -ServerSaveDir <path>,
                                -World <name>, -ServerName <name>, -PeerCharacters <peer1,peer2,...>,
                                -Peer1Character <name>, -Peer2Character <name>, -IncludeOriginal,
                                -OriginalCharacter <name>, -AllowCreateWorld, -FollowLogs,
                                -SkipAutostart,
                                -Admins <peer1,...>, -PlatformId <steamId>,
                                -ReadyTimeoutSeconds 60, -PeerLaunchDelaySeconds 5,
                                -DryRun, -NoLaunch, -Recreate
                                Subcommands: .\mod.ps1 launch stop, .\mod.ps1 launch status, .\mod.ps1 launch logs,
                                         .\mod.ps1 launch verify
  bump         <mod>   Bump or set mod version across build/*_version.props, .csproj, and Thunderstore manifests
                       Options: -Bump <patch|minor|major> (or positional patch|minor|major), -Version <ver>, -Channel <ch>
  release      <mod>   Update changelog, build ModSync archive(s), tag, & publish GitHub Release via gh CLI (aliases: r, publish)
                       Options: -Bump <patch|minor|major>, -Version <ver>, -Channel <ch>,
                                --dry-run (-DryRun), --force-update (-ForceUpdate), -SkipBuild, -SkipCompile
  release-suite        Plan, bump, pack, or dry-run the modular ValheimVehicles suite release
                       Options: -All (--all), -ChangedOnly (--changed-only), -Bump <patch|minor|major>,
                                -DryRun (--dry-run), -Apply (--apply), -Pack (--pack), -Beta (--beta),
                                -Flavor <modular|all-in-one|lite|beta>, -OutputDir <dir>, -Output <file>,
                                -IncludePlanned (--include-planned), -BaseRef <ref>
  thunderstore <mod>   Build & publish a mod archive to Thunderstore via tcli (aliases: ts, publish-thunderstore)
                       Options: --dry-run (-DryRun), -SkipBuild, -SkipCompile, -Version <ver>, -Channel <ch>,
                                -Namespace / -Team <team>, -PackageName <name>, -Repository <url>, -Communities <slugs>,
                                -Categories <slugs>, -ArchivePath <zip>, -ConfigPath <toml>, -Nsfw, -AutoInstallTcli, -Token <tok>
  hexium       <mod>   Publish a GitHub release archive to Hexium.gg (aliases: hx, publish-hexium)
                       Options: --dry-run (-DryRun), -Version <ver>, -Channel <ch>, -ReleaseTag <tag>,
                                -AuthorName / -Namespace / -Team <team>, -PackageName <name>, -ApiBaseUrl <url>,
                                -Communities <slugs>, -Categories <slugs>, -CommunityCategoriesJson <json>,
                                -ArchivePath <zip>, -Nsfw, -Token <tok>
  nexus        <mod>   Build & publish a mod archive to Nexus Mods via Upload API v3 (ValheimRAFT; aliases: publish-nexus, nm)
                       Options: --dry-run (-DryRun), -SkipBuild, -SkipCompile, -DescriptionOnly, -NoSyncDescription,
                                -NoSyncChangelog, -Version, -Channel, -Category, -ArchivePath,
                                -NoArchiveOld, -NoUpdateModVersion, -NotesFile, -ApiKey
  nexus-desc   <mod>   Convert src/<mod>/README.md into clean Nexus Mods BBCode (aliases: bbcode, nd)
                       Options: -OutputPath <file>, -Branch <name>, -RepoUrl <url>,
                                -IncludeChangelog, -NoRepoBanner, -Copy
  changelog    <mod>   Update folder-scoped Git changelog in src/<mod>/CHANGELOG.md (or README.md)
                       Options: -Version <ver>, -TargetFile <path>, -MaxCommits <n>
  ai                   Unified AI agents CLI passthrough (alias: agents) — status, workers, wake, prime, load, unload, egpu, stats, commit, pr, changelog
                       Examples: .\mod.ps1 ai status --gpu | .\mod.ps1 ai wake mac-studio --wait | .\mod.ps1 ai prime | .\mod.ps1 ai egpu status
  commit               Generate an AI semantic commit message from staged changes and commit (alias: c)
                       Options: -AllGPU / --all-gpu, -Verbose / --verbose, -DryRun / --dry-run (print message only)
  pr                   Create or update a GitHub PR with local AI summary & risk table
                       Options: --base <branch>, --target <branch>, -u / --update, --model <name>, --agent, --max-steps <n>,
                                --title <text>, --draft, --auto-merge, --squash, --allow-dirty, --use-squash-msg, --use-pr-summary, --use-last-run, --skip-summary, --full-diff, --no-cache, --dry-run
  egpu                 Shortcut for `.\mod.ps1 ai egpu` — manage secondary Ollama server pinned to secondary discrete GPU / eGPU (port 11435)
                       Subcommands: start (default), restart, status, stop, stats [reset], help
                       Options: -Status, -Stop, -Port <n>, -Backend <auto|cuda|vulkan>, -GpuFilter <regex>, -CudaDevice <id|uuid>, -VulkanIndex <n>, -FlashAttention, -Foreground, -Help
  translations         Audit, prune, and sync mod translation JSON files via Ollama (aliases: i18n, l10n, sync-translations)
                       Options: --help (or help), --verbose (-v), --context, --only <lang1,lang2>, --fix, --verify, --fix-verify, --verify-file <file>,
                                --prune-only, --prune-unused, --dry-run, --no-prune, --model <name>, --languages <l1,l2>, --export-missing <file>, --import-file <file>, --batch-size <n>
  hooks                Configure Git core.hooksPath to .githooks (enables AI commit hooks)
  awake                Keep Windows awake via SetThreadExecutionState until Ctrl+C or timer (aliases: keep-awake, caffeinate)
                       Options: -Hours <n>, -Minutes <n>, -Seconds <n>, -KeepDisplay, -DryRun, -Help
  help                 Show this help message

Examples:
  .\mod.ps1 list
  .\mod.ps1 test
  .\mod.ps1 test -CoverageDetails -BaseRef origin/main
  .\mod.ps1 build ValheimRAFT
  .\mod.ps1 build ValheimRAFT -Bump patch
  .\mod.ps1 deploy ValheimRAFT
  .\mod.ps1 deploy ValheimRAFT -Scope server
  .\mod.ps1 build-deploy ValheimRAFT
  .\mod.ps1 build-deploy ValheimRAFT -Launch clientServer
  .\mod.ps1 build-deploy help
  .\mod.ps1 launch singleplayer -World zolraft -AllowCreateWorld
  .\mod.ps1 launch clientHost -World zolraft -AllowCreateWorld
  .\mod.ps1 launch multipeer -HostMode dedicated -Peers 3 -Character Zol
  .\mod.ps1 launch multipeer -World zolraft -AllowCreateWorld
  .\mod.ps1 bump ValheimRAFT patch
  .\mod.ps1 release ValheimRAFT --dry-run
  .\mod.ps1 thunderstore ValheimRAFT --dry-run
  .\mod.ps1 thunderstore ValheimRAFT -Channel beta --dry-run
  .\mod.ps1 hexium ValheimRAFT --dry-run
  .\mod.ps1 nexus ValheimRAFT --dry-run
  .\mod.ps1 nexus-desc ValheimRAFT -Copy
  .\mod.ps1 changelog ValheimRAFT
  .\mod.ps1 ai status --gpu
  .\mod.ps1 ai prime
  .\mod.ps1 ai wake mac-studio --wait
  .\mod.ps1 ai egpu status
  .\mod.ps1 translations
  .\mod.ps1 translations --fix
  .\mod.ps1 hooks
  .\mod.ps1 awake
  .\mod.ps1 awake -Hours 4
"@
}

function Flatten-CliArgs {
    param([object[]]$RawArgs)
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($arg in @($RawArgs)) {
        if ($arg -is [System.Array] -and $arg -isnot [string]) {
            foreach ($nestedArg in $arg) {
                if ($null -ne $nestedArg) { $list.Add([string]$nestedArg) }
            }
        } elseif ($null -ne $arg) {
            $list.Add([string]$arg)
        }
    }
    return , $list.ToArray()
}

function Show-DeployHelp {
    Write-Host @"
ValheimMods Deploy CLI

Usage:
  .\mod.ps1 deploy <mod|all> [options]    (aliases: d, sync)

Defaults:
  -Scope all          Deploys to every configured ModSync target (client, server, vm)
  -Configuration Debug

Options:
  -Scope <all|client|server|vm>   Filter ModSync targets / plugin roots by scope (default: all)
  -Target <name1,name2>           Explicit ModSync target name(s) (overrides -Scope)
  -Modular                        Deploy ValheimVehiclesFull as separate Thunderstore package folders
  -KeepModules                    Keep other modular suite folders when deploying a single package (default: isolate)
  -Configuration <Debug|Release>  Build configuration folder to sync (default: Debug)
  -Release / -Prod / -Production  Shortcut for -Configuration Release
  -DryRun / -WhatIf               Preview sync without copying files

Examples:
  .\mod.ps1 deploy ValheimVehiclesFull           # single folder: zolantris-ValheimVehiclesFull
  .\mod.ps1 deploy ValheimVehiclesFull -Modular  # separate Thunderstore folders per package
  .\mod.ps1 deploy ValheimRAFT                   # isolated: ModUtils, VehicleCore, ValheimRAFT (prunes other suite add-ons)
  .\mod.ps1 deploy ValheimRAFT -KeepModules      # updates only ModUtils, VehicleCore, ValheimRAFT in place
  .\mod.ps1 deploy ValheimRAFT -Scope server
  .\mod.ps1 deploy ValheimRAFT -DryRun
"@
}

function Show-BuildDeployHelp {
    Write-Host @"
ValheimMods Build & Deploy CLI

Usage:
  .\mod.ps1 build-deploy <mod|all> [options]    (alias: bd)

Defaults:
  -Scope all            Deploys to all ModSync targets (client, server, vm)
  -Configuration Debug  Compiles & deploys Debug unless -Release/-Prod/-Configuration is passed

Build Options:
  -Configuration <Debug|Release>  Build configuration (default: Debug)
  -Release / -Prod / -Production  Build & deploy Release
  -Bump <patch|minor|major>       Bump mod version before building
  -Version <ver>                  Set explicit mod version
  -Channel <ch>                   Version channel (e.g. beta)
  -SkipCompile                    Skip dotnet build and deploy existing binaries
  -ShowBuildWarnings              Show MSBuild compiler warnings
  -DryRun / -WhatIf               Preview build & sync without writing files

Deploy Options:
  -Scope <all|client|server|vm>   Filter ModSync targets / plugin roots (default: all)
  -Target <name1,name2>           Explicit ModSync target(s), e.g. localClient,server
  -Modular                        Deploy ValheimVehiclesFull as separate Thunderstore package folders
  -KeepModules                    Keep other modular suite folders when deploying a single package (default: isolate)

Launch Options (optional — also builds/deploys DirectWorld and starts Valheim):
  -Launch <singleplayer|clientHost|clientServer|clientDedicated|multipeer>
  -HostMode <lan|dedicated|external>
  -Profile <name>                 r2modman profile name
  -World <name>                   World name
  -Character <name>               Character name
  -Peers <n>                      Number of peers (multipeer)
  -PeerCharacters <c1,c2,...>     Peer character list
  -Host <ip> / -Port <n>          Server address and port
  -ServerName <name> / -Password <pw>
  -Config <path>                  Path to .valheim-launcher.json
  -FollowLogs / -NoLaunch / -Recreate / -IncludeOriginal / -AllowCreateWorld
  -SkipAutostart               Skip DirectWorld automatic startup

Examples:
  .\mod.ps1 build-deploy ValheimVehiclesFull           # single folder: zolantris-ValheimVehiclesFull
  .\mod.ps1 build-deploy ValheimVehiclesFull -Modular  # separate Thunderstore folders per package
  .\mod.ps1 build-deploy ValheimRAFT                   # isolated: ModUtils, VehicleCore, ValheimRAFT
  .\mod.ps1 build-deploy ValheimRAFT -KeepModules      # keep sibling modular add-on folders
  .\mod.ps1 build-deploy ValheimRAFT -Launch singleplayer -World zolraft -AllowCreateWorld
  .\mod.ps1 build-deploy ValheimRAFT -Launch clientHost -World zolraft -AllowCreateWorld
  .\mod.ps1 build-deploy ValheimRAFT -Launch clientServer
  .\mod.ps1 build-deploy ValheimRAFT -Scope server
  .\mod.ps1 build-deploy ValheimRAFT -Target localClient,server -Release
  .\mod.ps1 build-deploy ValheimRAFT -DryRun
"@
}

function Test-IsHelpRequest {
    param([object[]]$RawArgs)
    if (-not $RawArgs -or $RawArgs.Count -eq 0) { return $false }
    foreach ($arg in $RawArgs) {
        if ($arg -is [string] -and $arg.ToLowerInvariant() -in @("help", "-help", "--help", "-h", "-?")) {
            return $true
        }
    }
    return $false
}

$cmd = if ($Command) { $Command.ToLowerInvariant() } else { "help" }

switch ($cmd) {
    { $_ -in @("help", "-help", "--help", "-h", "-?") } {
        if ($RemainingArgs -and $RemainingArgs.Count -gt 0) {
            $topic = [string]$RemainingArgs[0]
            switch ($topic.ToLowerInvariant()) {
                { $_ -in @("build-deploy", "bd") } { Show-BuildDeployHelp; return }
                { $_ -in @("deploy", "d", "sync") } { Show-DeployHelp; return }
                { $_ -in @("ai", "agents") } {
                    & node (Join-Path $scriptsDir "ai-agents.ts") "help"
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                    return
                }
                "egpu" {
                    & node (Join-Path $scriptsDir "ai-agents.ts") "egpu" "help"
                    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
                    return
                }
            }
        }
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
            "Prod", "Production", "SkipCompile", "SkipTests", "NoArchive", "NoRestore", "ShowBuildWarnings", "DryRun", "Verbose", "Debug"
        )
        $targets = Resolve-ModTargets -Named $parsed.Named -Positional $parsed.Positional -ExampleCommand "build ValheimRAFT"
        foreach ($modFolder in $targets) {
            if ($modFolder -ieq "NUnity") {
                $nunityParams = @{}
                foreach ($k in @("Configuration", "ManagedDataPath", "OutputDir", "Version", "Bump", "SkipTests", "SkipCompile", "NoRestore", "DryRun")) {
                    if ($parsed.Named.ContainsKey($k)) { $nunityParams[$k] = $parsed.Named[$k] }
                }
                & (Join-Path $scriptsDir "pack-nunity.ps1") @nunityParams
                continue
            }
            $params = @{}
            foreach ($k in $parsed.Named.Keys) { $params[$k] = $parsed.Named[$k] }
            $params["ModFolder"] = $modFolder
            & (Join-Path $scriptsDir "build-mod.ps1") @params
        }
        return
    }

    { $_ -in @("deploy", "d", "sync") } {
        if (Test-IsHelpRequest -RawArgs $RemainingArgs) {
            Show-DeployHelp
            return
        }
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "Modular", "KeepModules", "Release", "Prod", "Production", "DryRun", "WhatIf", "Verbose", "Debug"
        )
        $targets = Resolve-ModTargets -Named $parsed.Named -Positional $parsed.Positional -ExampleCommand "deploy ValheimRAFT"
        $scope = if ($parsed.Named.ContainsKey("Scope")) { [string]$parsed.Named["Scope"] } else { "all" }
        $explicitTarget = if ($parsed.Named.ContainsKey("Target")) { [string]$parsed.Named["Target"] } else { "" }
        $deploysServer = if (-not [string]::IsNullOrWhiteSpace($explicitTarget)) {
            $explicitTarget -match '(?i)\bserver'
        } else {
            $scope -ieq "server" -or $scope -ieq "all"
        }
        if ($deploysServer -and -not $parsed.Named.ContainsKey("DryRun") -and -not $parsed.Named.ContainsKey("WhatIf")) {
            & node (Join-Path $scriptsDir "launcher\valheim-launcher.ts") "stop"
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        foreach ($modFolder in $targets) {
            $params = @{}
            foreach ($k in $parsed.Named.Keys) { $params[$k] = $parsed.Named[$k] }
            $params["ModFolder"] = $modFolder
            & (Join-Path $scriptsDir "deploy-mod.ps1") @params
        }
        return
    }

    { $_ -in @("build-deploy", "bd") } {
        if (Test-IsHelpRequest -RawArgs $RemainingArgs) {
            Show-BuildDeployHelp
            return
        }
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "Modular", "KeepModules", "Release", "Prod", "Production", "SkipCompile", "ShowBuildWarnings", "DryRun", "WhatIf", "Verbose", "Debug",
            "NoLaunch", "Recreate", "SkipAutostart", "AllowCreateWorld", "FollowLogs", "IncludeOriginal"
        )
        $all = $parsed.Named
        $targets = Resolve-ModTargets -Named $all -Positional $parsed.Positional -ExampleCommand "build-deploy ValheimRAFT"

        $buildKeys = @("Version", "Channel", "Bump", "Configuration", "Prod", "Production", "SkipCompile", "ShowBuildWarnings", "DryRun")
        $deployKeys = @("Scope", "Target", "Modular", "KeepModules", "Configuration", "Release", "Prod", "Production", "DryRun", "WhatIf")
        $launchKeys = @(
            "Launch", "HostMode", "Peers", "Profile", "ProfileRoot", "GamePath", "ServerPath",
            "SaveSource", "ServerSaveDir", "Host", "Port", "World", "Character",
            "OriginalCharacter", "Characters", "PeerCharacters", "Password",
            "TimeoutSeconds", "ServerName", "Config", "IncludeOriginal", "AllowCreateWorld", "FollowLogs", "NoLaunch",
            "SkipAutostart",
            "Admins", "PlatformId", "ReadyTimeoutSeconds",
            "PeerLaunchDelaySeconds",
            "Recreate", "DryRun"
        )

        $launchMode = if ($all.ContainsKey("Launch")) { [string]$all["Launch"] } else { $null }
        $scope = if ($all.ContainsKey("Scope")) { [string]$all["Scope"] } else { "all" }
        $explicitTarget = if ($all.ContainsKey("Target")) { [string]$all["Target"] } else { "" }
        $deploysServer = if (-not [string]::IsNullOrWhiteSpace($explicitTarget)) {
            $explicitTarget -match '(?i)\bserver'
        } else {
            $scope -ieq "server" -or $scope -ieq "all"
        }
        $mustStopServer = $launchMode -or $deploysServer
        if ($mustStopServer -and -not $all.ContainsKey("DryRun") -and -not $all.ContainsKey("WhatIf")) {
            $stopArgs = @("stop")
            & node (Join-Path $scriptsDir "launcher\valheim-launcher.ts") @stopArgs
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }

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
                $matchedLaunch = @($launchKeys | Where-Object { $_ -ieq $k })
                if ($matchedLaunch.Count -eq 0 -and $k -match '^Peer\d+Character$') {
                    $matchedLaunch = @($k)
                }
                if ($matchedBuild.Count -eq 0 -and $matchedDeploy.Count -eq 0 -and $matchedLaunch.Count -eq 0) {
                    throw "Unknown option '-$k' for 'build-deploy'."
                }
                if ($matchedBuild.Count -gt 0) { $buildParams[$matchedBuild[0]] = $all[$k] }
                if ($matchedDeploy.Count -gt 0) { $deployParams[$matchedDeploy[0]] = $all[$k] }
            }

            & (Join-Path $scriptsDir "build-mod.ps1") @buildParams
            & (Join-Path $scriptsDir "deploy-mod.ps1") @deployParams
        }
        if ($launchMode) {
            $directWorldBuildParams = @{
                ModFolder = "DirectWorld"
                NoArchive = $true
            }
            $directWorldDeployParams = @{ ModFolder = "DirectWorld" }
            foreach ($k in @($all.Keys)) {
                $matchedBuild = @($buildKeys | Where-Object { $_ -ieq $k })
                $matchedDeploy = @($deployKeys | Where-Object { $_ -ieq $k })
                if ($matchedBuild.Count -gt 0) {
                    $directWorldBuildParams[$matchedBuild[0]] = $all[$k]
                }
                if ($matchedDeploy.Count -gt 0) {
                    $directWorldDeployParams[$matchedDeploy[0]] = $all[$k]
                }
            }
            if (-not $all.ContainsKey("Configuration") -and
                -not $all.ContainsKey("Release") -and
                -not $all.ContainsKey("Prod") -and
                -not $all.ContainsKey("Production")) {
                $directWorldBuildParams["Configuration"] = "Debug"
                $directWorldDeployParams["Configuration"] = "Debug"
            }
            & (Join-Path $scriptsDir "build-mod.ps1") @directWorldBuildParams
            & (Join-Path $scriptsDir "deploy-mod.ps1") @directWorldDeployParams
            if ($launchMode -ieq "multipeer") {
                $multiPeerBuildParams = $directWorldBuildParams.Clone()
                $multiPeerBuildParams["ModFolder"] = "MultiPeer"
                $multiPeerDeployParams = $directWorldDeployParams.Clone()
                $multiPeerDeployParams["ModFolder"] = "MultiPeer"
                & (Join-Path $scriptsDir "build-mod.ps1") @multiPeerBuildParams
                & (Join-Path $scriptsDir "deploy-mod.ps1") @multiPeerDeployParams
            }
        }
        if ($launchMode) {
            $launcherArgs = @("launch", $launchMode)
            foreach ($k in $all.Keys) {
                if ($k -ieq "Launch") { continue }
                $matchedLaunch = @($launchKeys | Where-Object { $_ -ieq $k })
                if ($matchedLaunch.Count -eq 0 -and $k -match '^Peer\d+Character$') {
                    $matchedLaunch = @($k)
                }
                if ($matchedLaunch.Count -eq 0) { continue }
                if ($all[$k] -eq $true) {
                    $launcherArgs += "-$($matchedLaunch[0])"
                } else {
                    $launcherArgs += @("-$($matchedLaunch[0])", [string]$all[$k])
                }
            }
            & node (Join-Path $scriptsDir "launcher\valheim-launcher.ts") @launcherArgs
            if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        }
        return
    }

    { $_ -in @("launch", "run") } {
        $launcherArgs = @(
            foreach ($arg in $RemainingArgs) {
                if ($arg -is [System.Array] -and $arg -isnot [string]) {
                    foreach ($nestedArg in $arg) {
                        if ($null -ne $nestedArg) { [string]$nestedArg }
                    }
                } elseif ($null -ne $arg) {
                    [string]$arg
                }
            }
        )
        if ($launcherArgs.Count -eq 0) {
            $launcherArgs = @("launch", "normal")
        } elseif ($launcherArgs[0] -notin @("launch", "stop", "status", "logs", "verify")) {
            $launcherArgs = @("launch") + $launcherArgs
        }
        & node (Join-Path $scriptsDir "launcher\valheim-launcher.ts") @launcherArgs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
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
            -SwitchNames @("ForceUpdate", "DryRun", "SkipBuild", "SkipCompile", "SkipTests", "Verbose", "Debug") `
            -PassThroughFlags @("--force-update", "-force-update", "--dry-run", "-dry-run", "--skip-build", "--skip-compile", "--skip-tests")
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 release ValheimRAFT --dry-run"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        $extra = $parsed.PassThrough
        if ([string]$params["ModFolder"] -ieq "NUnity") {
            $nunityParams = @{}
            foreach ($k in @("Version", "Bump", "OutputDir", "ForceUpdate", "DryRun", "SkipBuild", "SkipCompile", "SkipTests")) {
                if ($params.ContainsKey($k)) { $nunityParams[$k] = $params[$k] }
            }
            if ($extra.Count -gt 0) {
                & (Join-Path $scriptsDir "release-nunity.ps1") @nunityParams @extra
            } else {
                & (Join-Path $scriptsDir "release-nunity.ps1") @nunityParams
            }
            return
        }
        if ($extra.Count -gt 0) {
            & (Join-Path $scriptsDir "publish-release.ps1") @params @extra
        } else {
            & (Join-Path $scriptsDir "publish-release.ps1") @params
        }
        return
    }

    { $_ -in @("release-suite") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs `
            -SwitchNames @("All", "ChangedOnly", "DryRun", "Apply", "Pack", "Beta", "IncludePlanned") `
            -PassThroughFlags @("--all", "--changed-only", "--dry-run", "--apply", "--pack", "--beta", "--include-planned")
        $params = $parsed.Named
        $extra = $parsed.PassThrough
        if ($extra.Count -gt 0) {
            & (Join-Path $scriptsDir "release-suite.ps1") @params @extra
        } else {
            & (Join-Path $scriptsDir "release-suite.ps1") @params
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

    { $_ -in @("hexium", "hx", "publish-hexium") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs `
            -SwitchNames @("DryRun", "Nsfw", "Verbose", "Debug") `
            -PassThroughFlags @("--dry-run", "-dry-run")
        $params = $parsed.Named
        if (-not $params.ContainsKey("ModFolder")) {
            if ($parsed.Positional.Count -lt 1) {
                throw "Missing mod name. Example: .\mod.ps1 hexium ValheimRAFT --dry-run"
            }
            $params["ModFolder"] = [string]$parsed.Positional[0]
        }
        $extra = $parsed.PassThrough
        if ($extra.Count -gt 0) {
            & (Join-Path $scriptsDir "publish-hexium.ps1") @params @extra
        } else {
            & (Join-Path $scriptsDir "publish-hexium.ps1") @params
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

    { $_ -in @("commit", "c") } {
        $commitScript = Join-Path $scriptsDir "ai-commit-msg.ts"
        $isDryRun = $false
        $forwardArgs = New-Object System.Collections.Generic.List[string]
        foreach ($arg in @($RemainingArgs)) {
            if ($null -eq $arg) { continue }
            $s = [string]$arg
            if ($s -ieq "--dry-run" -or $s -ieq "-DryRun") {
                $isDryRun = $true
                continue
            }
            $forwardArgs.Add($s)
        }
        if (-not $isDryRun) {
            $forwardArgs.Add("--commit")
        }
        & node $commitScript @($forwardArgs.ToArray())
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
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

    { $_ -in @("ai", "agents") } {
        $aiAgentsScript = Join-Path $scriptsDir "ai-agents.ts"
        $aiArgs = @(Flatten-CliArgs -RawArgs $RemainingArgs)
        if ($aiArgs.Count -gt 0) {
            & node $aiAgentsScript @aiArgs
        } else {
            & node $aiAgentsScript
        }
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        return
    }

    "egpu" {
        $aiAgentsScript = Join-Path $scriptsDir "ai-agents.ts"
        $egpuArgs = @("egpu") + @(Flatten-CliArgs -RawArgs $RemainingArgs)
        & node $aiAgentsScript @egpuArgs
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        return
    }

    { $_ -in @("test", "tests", "t") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @(
            "Release", "Prod", "AllConfigurations", "CI", "UncommittedOnly", "ChangedOnly", "EnforceGlobal", "CoverageDetails", "IncludeZero", "ShowBuildWarnings", "NoCoverage", "NoRestore", "NoCache", "Verbose", "Debug"
        )
        $params = $parsed.Named
        if (-not $params.ContainsKey("Project") -and $parsed.Positional.Count -gt 0) {
            $params["Project"] = [string]$parsed.Positional[0]
        }
        & (Join-Path $scriptsDir "test-mods.ps1") @params
        return
    }

    { $_ -in @("translations", "i18n", "l10n", "sync-translations") } {
        $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
        if (-not $nodeCmd) {
            throw "Node.js not found on PATH. Install Node.js (see .node-version) to run translation sync."
        }
        $scriptPath = Join-Path (Join-Path $scriptsDir "translations") "sync-translations.ts"
        $nodeArgs = @($scriptPath)
        if ($RemainingArgs -and $RemainingArgs.Count -gt 0) {
            $forwarded = @($RemainingArgs | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ })
            if ($forwarded.Count -eq 1 -and $forwarded[0] -ieq "help") {
                $forwarded = @("--help")
            }
            $nodeArgs += $forwarded
        }
        & $nodeCmd.Source @nodeArgs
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

    { $_ -in @("awake", "keep-awake", "caffeinate") } {
        $parsed = Parse-CliArgs -RawArgs $RemainingArgs -SwitchNames @("KeepDisplay", "DryRun", "Help")
        $params = $parsed.Named
        if ($parsed.Positional.Count -gt 0 -and ([string]$parsed.Positional[0]) -ieq "help") {
            $params["Help"] = $true
        }
        & (Join-Path $scriptsDir "keep-awake.ps1") @params
        return
    }

    default {
        Write-Host "Unknown command '$Command'." -ForegroundColor Red
        Write-Host ""
        Show-Help
        exit 1
    }
}
