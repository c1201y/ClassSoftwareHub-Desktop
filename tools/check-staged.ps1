# Export exactly the index Git supplies, including partial commits.
$ErrorActionPreference = 'Stop'
$dir = [IO.Directory]::CreateTempSubdirectory('csh-index-')
try {
    $prefix = $dir.FullName.Replace('\','/') + '/'
    git checkout-index --all "--prefix=$prefix"
    if ($LASTEXITCODE) { throw 'Could not export the staged snapshot.' }
    foreach ($key in (git rev-parse --local-env-vars)) {
        [Environment]::SetEnvironmentVariable($key, $null, 'Process')
    }
    Set-Location $dir.FullName
    $env:MSBUILDDISABLENODEREUSE='1'
    $env:DOTNET_CLI_USE_MSBUILD_SERVER='0'
    $env:UseSharedCompilation='false'
    $env:TEMP=$env:TMP=$dir.FullName
    foreach ($file in 'tools/verify-refactor.ps1','tools/source-audit/test.ps1','tools/test-templates.ps1') {
        if (!(Test-Path $file)) { throw "Missing staged check: $file. Include the infrastructure and its prerequisites." }
    }
    & ./tools/verify-refactor.ps1 -LocalOutput
    & ./tools/source-audit/test.ps1
    & ./tools/test-templates.ps1
} finally {
    Set-Location $PSScriptRoot
    $dir.Delete($true)
}
