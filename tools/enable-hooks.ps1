[CmdletBinding()]
param([switch]$Disable)
$ErrorActionPreference='Stop'
Push-Location "$PSScriptRoot/.."
try {
    $current = git config --get core.hooksPath
    if ($LASTEXITCODE -gt 1) { throw 'Cannot read Git configuration.' }
    if ($Disable) {
        if ($current -eq '.githooks') {
            git config --local --unset core.hooksPath
            if ($LASTEXITCODE) { throw 'Could not remove local setting.' }
        }
        return
    }
    if ($current -eq '.githooks') { return }
    if ($current) { throw "Existing hooks path: $current. Integrate manually." }
    $default = git rev-parse --git-path hooks
    if ($LASTEXITCODE) { throw 'Not in a Git repository.' }
    if ((Test-Path $default) -and (Get-ChildItem $default -File -Force | Where-Object Name -NotLike '*.sample')) {
        throw 'Existing hooks found. Integrate manually.'
    }
    Get-Command pwsh,dotnet -ErrorAction Stop | Out-Null
    git config --local core.hooksPath .githooks
    if ($LASTEXITCODE) { throw 'Cannot configure local hooks.' }
} finally { Pop-Location }
