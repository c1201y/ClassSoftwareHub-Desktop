# Run after the Release audit build. All fixture files live in a new temporary directory.
$ErrorActionPreference = 'Stop'
$dll = (Resolve-Path "$PSScriptRoot/bin/Release/net10.0/source-audit.dll").Path
$fixture = [IO.Directory]::CreateTempSubdirectory('csh-audit-')
Push-Location $fixture.FullName
try {
    New-Item -ItemType Directory tools/source-audit,dist/nested | Out-Null
    Set-Content ClassSoftwareHub.Desktop.csproj '<Project />'
    Set-Content dist/nested/Generated.cs 'invalid syntax'
    $list = 'tools/source-audit/reviewed.txt'
    [IO.File]::WriteAllText((Join-Path $fixture.FullName $list), '')
    $budget = 'tools/source-audit/governance-baseline.json'
    [IO.File]::WriteAllText((Join-Path $fixture.FullName $budget), '{"Version":1,"FileLines":{},"EmptyCatches":{},"BoundaryImports":[]}')
    function Assert-AuditResult([int]$Code, [string]$Expected) {
        $lines = & dotnet $dll --check 2>&1
        if ($LASTEXITCODE -ne $Code -or ($lines -join " ") -notlike "*$Expected*") {
            throw "Unexpected audit result $LASTEXITCODE $lines"
        }
        Write-Output "PASS $Expected"
    }
    Assert-AuditResult 0 'CS=0'
    Set-Content A.cs 'class A { private void Old() {} }'
    Assert-AuditResult 1 'Needs review: REVIEW A.cs Old'
    Set-Content $list 'REVIEW A.cs Old'
    Assert-AuditResult 0 'PRIVATE_SINGLE=1'
    Set-Content A.cs 'class A {}'
    Assert-AuditResult 1 'Remove stale review: REVIEW A.cs Old'
    [IO.File]::WriteAllText((Join-Path $fixture.FullName $list), '')
    $body = 'int x=0;' + ('x++;' * 16)
    foreach ($name in 'A','B') { Set-Content "$name.cs" "class $name { public void Draw() { $body } }" }
    Assert-AuditResult 1 'Needs review: DUP A.cs Draw | B.cs Draw'

    Remove-Item A.cs,B.cs
    Set-Content C.cs 'class C { public void Run() { try { } catch { } } }'
    Assert-AuditResult 1 'BUDGET EMPTY_CATCH C.cs'
    New-Item -ItemType Directory Core | Out-Null
    Set-Content Core/Legacy.cs 'using System.IO; public class Legacy {}'
    Assert-AuditResult 1 'BUDGET BOUNDARY Core/Legacy.cs | System.IO'
    Set-Content Long.cs (@('public class Long {}') + (1..1001 | ForEach-Object { '// fixture' }))
    Assert-AuditResult 1 'BUDGET LINES Long.cs'

    # Only in this synthetic fixture: capture the initial allowances, then verify growth is denied.
    Copy-Item $budget previous.json
    $snapshot = & dotnet $dll --governance-snapshot
    if ($LASTEXITCODE) { throw 'Could not generate fixture governance snapshot.' }
    [IO.File]::WriteAllText((Join-Path $fixture.FullName $budget), ($snapshot -join "`n"))
    Assert-AuditResult 0 'GOVERNANCE errors=0'
    $growth = & dotnet $dll --governance-compare previous.json 2>&1
    if ($LASTEXITCODE -ne 1 -or ($growth -join ' ') -notlike '*BASELINE GROWTH*') { throw 'Baseline expansion was not detected.' }
    Write-Output 'PASS baseline growth rejected'
    Copy-Item $budget previous.json -Force
    $same = & dotnet $dll --governance-compare previous.json
    if ($LASTEXITCODE) { throw "Expected unchanged baseline to pass: $same" }
    Write-Output 'PASS unchanged baseline'
    Add-Content Long.cs '// adds one line'
    Assert-AuditResult 1 'BUDGET LINES Long.cs'
    Set-Content C.cs 'class C { public void Run() { try { } catch { } try { } catch { /* ignored */ } } }'
    Assert-AuditResult 1 'BUDGET EMPTY_CATCH C.cs'
    Remove-Item Long.cs,C.cs,Core/Legacy.cs
    [IO.File]::WriteAllText((Join-Path $fixture.FullName $budget), '{"Version":1,"FileLines":{},"EmptyCatches":{},"BoundaryImports":[]}')
    $reduced = & dotnet $dll --governance-compare previous.json
    if ($LASTEXITCODE) { throw "Expected reductions to pass: $reduced" }
    Write-Output 'PASS reduced baseline'
    Set-Content Sample.xaml '<Page xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="你好！" Foreground="#abcdef" Margin="3" /></Page>'
    Assert-AuditResult 0 'GOVERNANCE errors=0'
    $report = & dotnet $dll --governance-report
    if ($LASTEXITCODE -or ($report -join ' ') -notlike '*XAML_COLOR advisory=1*' -or ($report -join ' ') -notlike '*XAML_COPY advisory=1*') { throw "Expected advisory warnings: $report" }
    Write-Output 'PASS XAML hints stay advisory'
} finally {
    Pop-Location
    $fixture.Delete($true)
}
