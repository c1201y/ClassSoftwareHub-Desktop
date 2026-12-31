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
} finally {
    Pop-Location
    $fixture.Delete($true)
}
