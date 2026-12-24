[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Version = "",
    [ValidateSet("", "patch", "minor", "major")]
    [string]$Bump = "",
    [string]$OutputDir = "",
    [switch]$ForceUpdate,
    [switch]$DryRun,
    [switch]$SkipBuild,
    [switch]$SkipCompile,
    [switch]$SkipTests,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "mod-common.ps1")

if ($ExtraArgs) {
    foreach ($arg in $ExtraArgs) {
        switch ($arg.ToLowerInvariant()) {
            "--force-update" { $ForceUpdate = $true }
            "-force-update"  { $ForceUpdate = $true }
            "-u"             { $ForceUpdate = $true }
            "--update"       { $ForceUpdate = $true }
            "--dry-run"      { $DryRun = $true }
            "-dry-run"       { $DryRun = $true }
            "--skip-build"   { $SkipBuild = $true }
            "--skip-compile" { $SkipCompile = $true }
            "--skip-tests"   { $SkipTests = $true }
            default          { throw "Unknown argument: '$arg'" }
        }
    }
}

$repoRoot = Get-ValheimRepoRoot -AnchorDir $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\nuget"
}

if (-not $DryRun -and -not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "GitHub CLI ('gh') is required to publish releases. Install it from https://cli.github.com/ and run 'gh auth login'."
}

$nunityProject = Join-Path $repoRoot "src\NUnity\NUnity.csproj"
[xml]$csprojXml = Get-Content -LiteralPath $nunityProject -Raw
$versionNode = $csprojXml.Project.PropertyGroup | ForEach-Object { $_.SelectSingleNode("Version") } | Where-Object { $_ -ne $null } | Select-Object -First 1
if (-not $versionNode) {
    throw "Could not find <Version> element in '$nunityProject'."
}

$currentVersion = $versionNode.InnerText.Trim()
$effVersion = if (-not [string]::IsNullOrWhiteSpace($Version)) { $Version.Trim() } else { $currentVersion }
if (-not [string]::IsNullOrWhiteSpace($Bump)) {
    $effVersion = Get-BumpedVersion -CurrentVersion $effVersion -Bump $Bump
}

$tagName = "NUnity-v$effVersion"
$isPrerelease = $effVersion -match '-'
$nupkgPath = Join-Path $OutputDir "NUnity.$effVersion.nupkg"
$snupkgPath = Join-Path $OutputDir "NUnity.$effVersion.snupkg"
$zipPath = Join-Path $OutputDir "NUnity-v$effVersion.zip"

if (-not $SkipBuild -and -not $DryRun) {
    $packParams = @{
        Configuration = "Release"
        OutputDir     = $OutputDir
        Version       = $effVersion
    }
    if ($SkipTests) { $packParams["SkipTests"] = $true }
    if ($SkipCompile) { $packParams["SkipCompile"] = $true }
    & (Join-Path $PSScriptRoot "pack-nunity.ps1") @packParams
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

$assets = New-Object System.Collections.Generic.List[string]
if (Test-Path -LiteralPath $nupkgPath -PathType Leaf) { $assets.Add($nupkgPath) }
if (Test-Path -LiteralPath $snupkgPath -PathType Leaf) { $assets.Add($snupkgPath) }
if (Test-Path -LiteralPath $zipPath -PathType Leaf) { $assets.Add($zipPath) }

if (-not $DryRun -and -not (Test-Path -LiteralPath $nupkgPath -PathType Leaf)) {
    throw "Expected NuGet package not found: $nupkgPath. Run '.\mod.ps1 archive NUnity' or omit -SkipBuild."
}

Push-Location $repoRoot
$notesFile = Join-Path ([System.IO.Path]::GetTempPath()) "nunity-release-notes-$([guid]::NewGuid().ToString('N')).md"
try {
    $ghRepo = Get-GitHubRepoSlug -RepoRoot $repoRoot
    if ([string]::IsNullOrWhiteSpace($ghRepo) -and -not [string]::IsNullOrWhiteSpace($env:GITHUB_REPOSITORY)) {
        $ghRepo = $env:GITHUB_REPOSITORY.Trim()
    }
    $ghRepoArgs = if ($ghRepo) { @("--repo", $ghRepo) } else { @() }

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        $localTag = git tag -l $tagName 2>$null
        $remoteTag = git ls-remote --tags origin "refs/tags/$tagName" 2>$null
        if ($LASTEXITCODE -ne 0) { $remoteTag = $null }
        $releaseExists = $false
        if (Get-Command gh -ErrorAction SilentlyContinue) {
            $null = gh release view $tagName @ghRepoArgs 2>$null
            $releaseExists = ($LASTEXITCODE -eq 0)
        }
    } finally {
        $ErrorActionPreference = $prevEap
    }

    if (($localTag -or $remoteTag -or $releaseExists) -and -not $ForceUpdate -and -not $DryRun) {
        throw "Release or tag '$tagName' already exists (local=$([bool]$localTag), remote=$([bool]$remoteTag), release=$releaseExists). Pass -ForceUpdate / --force-update to replace it, or bump the version with -Bump patch."
    }

    $releaseNotesNode = $csprojXml.Project.PropertyGroup | ForEach-Object { $_.SelectSingleNode("PackageReleaseNotes") } | Where-Object { $_ -ne $null } | Select-Object -First 1
    $notesBody = if ($releaseNotesNode -and -not [string]::IsNullOrWhiteSpace($releaseNotesNode.InnerText)) {
        $releaseNotesNode.InnerText.Trim()
    } else {
        "NUnity v$effVersion release."
    }
    $notes = @(
        "## NUnity v$effVersion"
        ""
        $notesBody
        ""
        "### Assets"
        "- ``NUnity-v$effVersion.zip`` (standalone DLLs + StubGen tool for direct use without NuGet)"
        "- ``NUnity.$effVersion.nupkg`` (NuGet package)"
        "- ``NUnity.$effVersion.snupkg`` (NuGet symbols)"
    ) -join "`n"

    $dirtyCsproj = @(git status --porcelain -- "src/NUnity/NUnity.csproj" 2>$null | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

    if ($DryRun) {
        Write-Host "`n================ [DRY-RUN NUNITY RELEASE PREVIEW] ================" -ForegroundColor Cyan
        Write-Host "Package      : NUnity v$effVersion"
        Write-Host "Tag Name     : $tagName"
        Write-Host "Release Title: NUnity v$effVersion"
        Write-Host "Prerelease   : $isPrerelease"
        Write-Host "Asset .nupkg : $nupkgPath (Exists: $(Test-Path -LiteralPath $nupkgPath -PathType Leaf))"
        Write-Host "Asset .snupkg: $snupkgPath (Exists: $(Test-Path -LiteralPath $snupkgPath -PathType Leaf))"
        Write-Host "Asset .zip   : $zipPath (Exists: $(Test-Path -LiteralPath $zipPath -PathType Leaf))"
        Write-Host "Tag Exists   : local=$([bool]$localTag), remote=$([bool]$remoteTag), release=$releaseExists (ForceUpdate=$ForceUpdate)"
        Write-Host "NuGet Push   : $(if (-not [string]::IsNullOrWhiteSpace($env:NUGET_API_KEY)) { 'Local push via NUGET_API_KEY' } else { 'GitHub Actions Trusted Publishing (publish-nunity.yml)' })"
        Write-Host "--- Release Notes ---" -ForegroundColor DarkGray
        Write-Host $notes
        Write-Host "==================================================================`n" -ForegroundColor Cyan
        return
    }

    $isGitHubActions = ($env:GITHUB_ACTIONS -eq "true")
    if ($dirtyCsproj.Count -gt 0 -and -not $isGitHubActions) {
        Write-Host "Committing updated src/NUnity/NUnity.csproj for v$effVersion..." -ForegroundColor Cyan
        git add -- "src/NUnity/NUnity.csproj"
        git commit --no-verify -m "chore(release): bump NUnity to v$effVersion"
        git push
    }

    if ($ForceUpdate) {
        if ($releaseExists) {
            Write-Host "Deleting existing GitHub release '$tagName'..." -ForegroundColor Yellow
            gh release delete $tagName @ghRepoArgs --yes --cleanup-tag
            if ($localTag) { git tag -d $tagName *> $null }
        } elseif ($remoteTag -or $localTag) {
            Write-Host "Removing existing tag '$tagName'..." -ForegroundColor Yellow
            if ($localTag) { git tag -d $tagName *> $null }
            if ($remoteTag) { git push origin ":refs/tags/$tagName" *> $null }
        }
    }

    Set-Content -LiteralPath $notesFile -Value $notes -Encoding UTF8

    $ghArgs = New-Object System.Collections.Generic.List[string]
    $ghArgs.Add("release")
    $ghArgs.Add("create")
    $ghArgs.Add($tagName)
    if ($ghRepo) {
        $ghArgs.Add("--repo")
        $ghArgs.Add($ghRepo)
    }
    foreach ($asset in $assets) {
        $ghArgs.Add($asset)
    }
    $ghArgs.Add("--title")
    $ghArgs.Add("NUnity v$effVersion")
    $ghArgs.Add("--notes-file")
    $ghArgs.Add($notesFile)

    if ($isGitHubActions) {
        $targetSha = (git rev-parse HEAD).Trim()
        $ghArgs.Add("--target")
        $ghArgs.Add($targetSha)
    } else {
        git tag -a $tagName -m "Release $tagName"
        git push origin $tagName
    }
    if ($isPrerelease) {
        $ghArgs.Add("--prerelease")
    }

    & gh @ghArgs
    if ($LASTEXITCODE -ne 0) {
        throw "gh release create failed with exit code $LASTEXITCODE"
    }

    Write-Host "Published GitHub release '$tagName' with $($assets.Count) NuGet asset(s)." -ForegroundColor Green

    if (-not [string]::IsNullOrWhiteSpace($env:NUGET_API_KEY)) {
        Write-Host "NUGET_API_KEY detected locally; pushing '$nupkgPath' to NuGet.org..." -ForegroundColor Cyan
        dotnet nuget push $nupkgPath --api-key $env:NUGET_API_KEY --source https://api.nuget.org/v3/index.json --skip-duplicate
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet nuget push failed with exit code $LASTEXITCODE"
        }
        Write-Host "Pushed NUnity v$effVersion to NuGet.org." -ForegroundColor Green
    } else {
        Write-Host ""
        Write-Host "NuGet Publishing (Trusted Publishing / OIDC):" -ForegroundColor Yellow
        Write-Host "  Local NuGet push is skipped because NUGET_API_KEY is not set (Trusted Publishing runs in GitHub Actions)." -ForegroundColor Yellow
        Write-Host "  The 'Publish NUnity to NuGet' workflow (publish-nunity.yml) triggers automatically on this published release" -ForegroundColor Cyan
        Write-Host "  and uploads the exact release asset(s) from '$tagName' to NuGet.org." -ForegroundColor Cyan
        Write-Host "  If you need to re-run it manually:" -ForegroundColor DarkGray
        Write-Host "    gh workflow run publish-nunity.yml -f release_tag=$tagName" -ForegroundColor DarkGray
    }
} finally {
    if (Test-Path -LiteralPath $notesFile) { Remove-Item -LiteralPath $notesFile -Force -ErrorAction SilentlyContinue }
    Pop-Location
}
