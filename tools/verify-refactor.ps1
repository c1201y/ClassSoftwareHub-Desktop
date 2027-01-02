[CmdletBinding()]
param([switch]$ArchitectureOnly, [switch]$NoRestore, [switch]$LocalOutput, [string]$PreviousGovernanceBaseline)

$ErrorActionPreference = 'Stop'
$oldProps = $env:ImportDirectoryBuildProps
Push-Location (Join-Path $PSScriptRoot '..')
try {
    if ($LocalOutput) { $env:ImportDirectoryBuildProps = 'false' }
    function Read-ProductSource([string]$Path) {
        $source = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
        if ((Split-Path $Path -Leaf) -eq 'InstallLayout.cs') { $source = $source.Replace('"Microsoft.UI.Xaml.dll"', '""') }
        return ($source -replace '(?m)//.*$', '' -replace '(?s)/\*.*?\*/','')
    }
    function Assert-SourceContains([string]$File, [string[]]$Tokens) {
        $source = Read-ProductSource $File
        foreach ($token in $Tokens) {
            if (!$source.Contains($token)) { throw "$File must use $token" }
        }
    }
    $ui = '\b(Microsoft\.UI|Windows\.UI\.Xaml|Desktop\.(Views|Pages|Controls))\b'
    $legacy = Join-Path (Get-Location).Path 'Shared\Net\AnnounceService.cs'
    foreach ($file in Get-ChildItem Shared,Core/Dictionary -Recurse -Filter *.cs -File) {
        $code = Read-ProductSource $file.FullName
        if ($file.FullName -eq $legacy) {
            $code = $code -replace '(?m)^using ClassSoftwareHub\.Desktop\.Views;\r?$',''
        }
        if ($code -match $ui) { throw "UI dependency in $file" }
        if ($file.FullName -match '[\\/]Core[\\/]Dictionary[\\/]' -and $code -match 'Desktop\.Services\b') {
            throw "Service dependency in $file"
        }
    }
    foreach ($file in 'Services/LogArchive.cs','Services/LogBrowser.cs','Services/LogReader.cs') {
        if ((Read-ProductSource $file) -match $ui) { throw "UI dependency in $file" }
    }
    foreach ($file in 'Pages/DictionaryPage.xaml.cs','Views/QuickLookupWindow.xaml.cs') {
        Assert-SourceContains $file @('LookupRules.Submit(', 'LookupRules.Record(', 'LookupRules.BuildCopyText(', 'Controls.LookupFeedback')
    }
    foreach ($file in 'Pages/LogViewerPage.xaml.cs','Views/LogDetailWindow.xaml.cs') {
        Assert-SourceContains $file @('LogBrowser.Export(', '= Sessions()', 'ScanFiles(')
        if ((Read-ProductSource $file) -match 'ZipFile\.|LogHome\.Scan\(|class Log(Session|File)\b') {
            throw "Use LogBrowser in $file"
        }
    }
    Assert-SourceContains 'Services/LogBrowser.cs' @('LogArchive.Write(')
    Assert-SourceContains 'tools/quality-checks/quality-checks.csproj' @('Core/Dictionary/LookupRules.cs','Services/LogArchive.cs')
    foreach ($file in 'Views/Submit/SubmitDraft.cs') {
        Assert-SourceContains $file @('SubmissionRules.Download(')
    }
    foreach ($file in 'Views/Submit/Steps/SubmitReviewPage.xaml.cs') {
        Assert-SourceContains $file @('SubmissionTransport.PostAsync(', 'SubmissionRules.BuildSubmissionFile(', 'new AuthHandler(')
    }
    Assert-SourceContains 'Views/ToolSidebarWindow.Drag.cs' @('SidebarGeometry.Ratio(', 'SidebarGeometry.SampleDrag(')
    Assert-SourceContains 'Views/ToolSidebarWindow.Layout.cs' @('new SidebarGeometry(')
    Assert-SourceContains 'App.xaml.cs' @('StartupRules.Window(')
    Assert-SourceContains 'Services/Updating/UpdateFlow.cs' @('UpdateResume.Decide(', 'UpdateResume.Tray(', 'UpdateSelection.Prepare(', 'UpdateCandidatePicker.IsSlimName(')
    Assert-SourceContains 'Shared/Updating/UpdateService.cs' @('UpdateSelection.Apply(', 'UpdateSelection.Capture(')
    Assert-SourceContains 'Bootstrapper/Program.cs' @('InstallLayout.IsSelfContained(')
    Assert-SourceContains 'Bootstrapper/ClassSoftwareHub.Bootstrapper.csproj' @('Shared\Updating\InstallLayout.cs')
    Assert-SourceContains 'installer/ClassSoftwareHub.iss' @('DirIsSelfContained(', 'MigrateMoveOut(', 'LoadMigrateManifest(')
    foreach ($file in 'Shared/Updating/InstallLayout.cs','Shared/Updating/UpdateCandidatePicker.cs') {
        if ((Read-ProductSource $file) -match $ui) { throw "UI dependency in $file" }
        Assert-SourceContains 'tools/quality-checks/quality-checks.csproj' @($file)
    }
    Assert-SourceContains 'Services/LocalProxy/ProxyHelper/ProxyAccelerationService.cs' @('NetworkRecovery.RecoverHosts(')
    Assert-SourceContains 'Services/LocalProxy/LocalProxySystemProxy.cs' @('NetworkRecovery.WriteVerified(', 'NetworkRecovery.MayRestore(')
    foreach ($file in 'Core/StartupRules.cs','Core/SidebarGeometry.cs','Core/SubmissionRules.cs',
        'Services/Updating/UpdateResume.cs','Services/SubmissionTransport.cs','Services/LocalProxy/NetworkRecovery.cs') {
        if ((Read-ProductSource $file) -match $ui) { throw "UI dependency in $file" }
        Assert-SourceContains 'tools/quality-checks/quality-checks.csproj' @($file)
    }
    foreach ($file in 'Core/MarkdownSyntax.cs','Core/ByteDisplay.cs','Core/NumberDraw.cs') {
        if ((Read-ProductSource $file) -match "$ui|Desktop\.Services\b") { throw "Invalid dependency in $file" }
        Assert-SourceContains 'tools/quality-checks/quality-checks.csproj' @($file)
    }
    foreach ($file in 'Pages/LogViewerPage.xaml.cs','Views/LogDetailWindow.xaml.cs') {
        Assert-SourceContains $file @('LogReader.TryAppend(', 'LogListBehavior.Paint(', '_follow.Stop()')
    }
    foreach ($file in 'Pages/Tools/PickNumberToolPage.xaml.cs','Views/Palette/MiniPickNumber.xaml.cs') {
        Assert-SourceContains $file @('NumberDraw.Draw(')
    }
    Assert-SourceContains 'Pages/SidebarLibraryPage.xaml.cs' @('UnhookTweenFrame()', 'HideGhost()', 'hold.Tick -= OnHoldTick')
    Write-Host 'Architecture checks passed'
    if ($ArchitectureOnly) { return }
    $options = @()
    if ($NoRestore) { $options += '--no-restore' }
    dotnet run --project tools/source-audit -c Release @options -- --check --check-map
    if ($LASTEXITCODE -ne 0) { throw "Source audit failed ($LASTEXITCODE)" }
    function Assert-GovernanceBaseline([string]$Previous) {
        dotnet run --project tools/source-audit -c Release --no-build -- --governance-compare $Previous
        if ($LASTEXITCODE -ne 0) { throw "Governance allowance expanded ($LASTEXITCODE)" }
    }
    if ($PreviousGovernanceBaseline) {
        Assert-GovernanceBaseline $PreviousGovernanceBaseline
    }
    elseif ($env:GITHUB_ACTIONS -eq 'true' -and $env:GITHUB_EVENT_NAME -eq 'pull_request') {
        # checkout 默认是浅克隆；只读取此次 PR 的基准提交，不修改分支、不需要写权限。
        $event = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json
        $base = $event.pull_request.base.sha
        if ($base -notmatch '^[0-9a-fA-F]{40}$') { throw 'Invalid pull request base SHA.' }
        $nativePreference = $PSNativeCommandUseErrorActionPreference
        try {
            $PSNativeCommandUseErrorActionPreference = $false
            git cat-file -e "$base^{commit}" 2>$null
            $hasBase = $LASTEXITCODE -eq 0
        } finally { $PSNativeCommandUseErrorActionPreference = $nativePreference }
        if (!$hasBase) {
            git fetch --no-tags --depth=1 origin $base
            if ($LASTEXITCODE -ne 0) { throw 'Could not read pull request base for governance comparison.' }
        }
        $budgetPath = 'tools/source-audit/governance-baseline.json'
        $oldTree = git ls-tree $base -- $budgetPath
        if ($LASTEXITCODE -ne 0) { throw 'Could not locate base governance budget.' }
        if ($oldTree) {
            $previous = [IO.Path]::GetTempFileName()
            try {
                $oldJson = git show "${base}:$budgetPath"
                if ($LASTEXITCODE -ne 0) { throw 'Could not read the base governance budget.' }
                [IO.File]::WriteAllText($previous, ($oldJson -join "`n"))
                Assert-GovernanceBaseline $previous
            } finally { Remove-Item -LiteralPath $previous -Force }
        } else { Write-Host 'Governance baseline initial adoption (base has no baseline).' }
    }
    foreach ($suite in 'quality-checks','package-tests') {
        dotnet run --project "tools/$suite" -c Release @options
        if ($LASTEXITCODE -ne 0) { throw "$suite failed ($LASTEXITCODE)" }
    }
    dotnet build ClassSoftwareHub.Desktop.csproj -c Debug @options
    if ($LASTEXITCODE -ne 0) { throw "Desktop build failed ($LASTEXITCODE)" }
} finally {
    $env:ImportDirectoryBuildProps = $oldProps
    Pop-Location
}
