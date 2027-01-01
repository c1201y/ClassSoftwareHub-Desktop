# Windows / PowerShell 7. Compile the production migration functions in a no-install harness.
param([string]$Compiler = 'ISCC.exe', [switch]$Published)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$temp = [IO.Directory]::CreateTempSubdirectory('csh !migration! ')
Push-Location $temp.FullName
try {
    $source = Get-Content "$root/installer/ClassSoftwareHub.iss" -Raw
    $vars = [regex]::Match($source,'(?s)#ifdef Slim\s+(var\s+// 完整包.*?)(?=#endif)').Groups[1].Value
    $functions = [regex]::Match($source,'(?s)function HasRuntimeHint.*?(?=#endif)').Value
    if (!$vars -or !$functions) { throw 'Cannot locate migration functions' }
    foreach ($folder in 'full','slim','empty') {
        New-Item -ItemType Directory -Path $folder | Out-Null
    }
    $runtime = 'coreclr.dll','hostfxr.dll','hostpolicy.dll','System.Private.CoreLib.dll','Microsoft.UI.Xaml.dll','Microsoft.WindowsAppRuntime.dll'
    foreach ($file in $runtime) { Set-Content "full/$file" 'test' }
    foreach ($folder in 'full','slim') {
        foreach ($file in 'ClassSoftwareHub.exe','ClassSoftwareHub.dll','ClassSoftwareHub.deps.json') {
            Set-Content "$folder/$file" 'fixture'
        }
        $key = if ($folder -eq 'full') { 'includedFrameworks' } else { 'frameworks' }
        @{runtimeOptions=@{$key=@(@{name='Microsoft.NETCore.App'})}} | ConvertTo-Json -Depth 5 | Set-Content "$folder/ClassSoftwareHub.runtimeconfig.json"
    }
    $generator = "$root/tools/gen-slim-manifest.mjs"
    node $generator full empty invalid.txt 2>$null
    if (!$LASTEXITCODE -or (Test-Path invalid.txt)) { throw 'Accepted empty slim payload' }
    node $generator full slim list.txt
    if ($LASTEXITCODE) { throw 'Generation failed' }
    @"
[Setup]
AppName=MigrationFixture
AppVersion=1
CreateAppDir=no
PrivilegesRequired=lowest
Uninstallable=no
OutputDir=.
OutputBaseFilename=probe
[Code]
$vars
$functions
function InitializeSetup(): Boolean;
var D, Mode, State: String;
begin
  Result := False;
  D := ExpandConstant('{src}\sample');
  Mode := ExpandConstant('{param:mode|none}');
  if not LoadStringsFromFile(ExpandConstant('{src}\list.txt'), MigrateLines) then Exit;
  if not ValidateManifest() then Exit;
  State := IntToStr(LayoutOf(D)) + '-';
  if MigrateMoveOut(D) then begin
    State := State + 'moved';
    if Mode = 'success' then MigrateFinish()
    else if Mode <> 'interrupted' then begin
      if Mode = 'collision' then CreateDir(D + '\coreclr.dll');
      MigrateRestore();
    end;
  end else State := State + 'stopped';
  SaveStringToFile(ExpandConstant('{src}\result.txt'),State,False);
end;
"@ | Set-Content probe.iss -Encoding utf8BOM
    & $Compiler /Q probe.iss
    if ($LASTEXITCODE) { throw 'Compile failed' }
    function Invoke-MigrationCase($mode, $expected) {
        Set-Content result.txt 'no result'
        Start-Process -FilePath "$temp/probe.exe" -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/mode=$mode" -Wait -WindowStyle Hidden
        if ((Get-Content result.txt -Raw) -ne $expected -or (Get-Content sample/user.txt) -ne 'keep') { throw $mode }
        Write-Host "PASS $mode"
    }
    Copy-Item full sample -Recurse
    Set-Content sample/user.txt 'keep'
    Set-Content sample/ClassSoftwareHub.runtimeconfig.json '{}'
    Invoke-MigrationCase restore '1-moved'
    foreach ($name in $runtime) { if ((Get-Content "sample/$name") -ne 'test') { throw 'restore' } }
    Set-Content sample/old-runtime.dll 'unknown'
    Invoke-MigrationCase history '1-stopped'
    Remove-Item sample/old-runtime.dll
    Set-Content sample/coreclr.dll 'changed'
    Invoke-MigrationCase mismatch '1-stopped'
    Copy-Item full/coreclr.dll sample/
    New-Item -ItemType Directory sample/.runtime-backup | Out-Null
    Set-Content sample/.runtime-backup/user.txt 'keep'
    Invoke-MigrationCase existing '1-stopped'
    if ((Get-Content sample/.runtime-backup/user.txt) -ne 'keep') { throw 'unowned data changed' }
    Rename-Item sample/.runtime-backup saved
    Invoke-MigrationCase collision '1-moved'
    if (!(Test-Path sample/.runtime-backup/journal.txt) -or !(Get-ChildItem sample/.runtime-backup/*.bak)) { throw 'backup lost' }
    Rename-Item sample collision-case
    Copy-Item full sample -Recurse
    Set-Content sample/user.txt 'keep'
    Invoke-MigrationCase interrupted '1-moved'
    Invoke-MigrationCase retry '0-stopped'
    if (!(Test-Path sample/.runtime-backup/journal.txt)) { throw 'journal lost' }
    Rename-Item sample interrupted-case
    Copy-Item full sample -Recurse
    Set-Content sample/user.txt 'keep'
    Invoke-MigrationCase success '1-moved'
    if ((Test-Path sample/.runtime-backup) -or (Test-Path sample/coreclr.dll)) { throw 'finish' }

    if ($Published) {
        Rename-Item sample success-case
        Copy-Item "$root/dist/app" sample -Recurse
        Copy-Item "$root/dist/runtime-leftovers.txt" list.txt -Force
        Set-Content sample/user.txt 'keep'
        Invoke-MigrationCase published '1-moved'
        foreach ($row in Get-Content list.txt) {
            if ($row.StartsWith('=')) { continue }
            $hash, $file = $row.Split('|')
            if ((Get-FileHash "sample/$file").Hash -ne $hash) { throw "Restore mismatch $file" }
        }
    }

    # Exercise the actual delayed-expansion command, including ! in executable and result paths.
    $cs = Get-Content "$root/Shared/Updating/UpdateService.cs" -Raw
    $argsLine = [regex]::Match($cs,'var arguments = \$"(/D /V:ON .*)";').Groups[1].Value.Replace('\"','"').Replace('{delay}','ping -n 1 127.0.0.1 >nul')
    if (!$argsLine) { throw 'Missing command' }
    Copy-Item "$env:SystemRoot\System32\cmd.exe" 'fixture!.exe'
    $psi = [Diagnostics.ProcessStartInfo]::new("$env:SystemRoot\System32\cmd.exe",$argsLine)
    $psi.CreateNoWindow = $true
    $psi.UseShellExecute = $false
    $psi.Environment['CSH_COMMAND'] = '"' + $temp.FullName + '\fixture!.exe" /D /C exit 37'
    $psi.Environment['CSH_RESULT'] = Join-Path $temp.FullName "result!.txt"
    $psi.Environment['CSH_ID'] = 'fixture'
    $process = [Diagnostics.Process]::Start($psi)
    $process.WaitForExit()
    if ((Get-Content 'result!.txt' -Raw).Trim() -ne 'fixture 37') { throw 'exit code' }
    Write-Host 'PASS ! path and exit code'
} finally {
    Pop-Location
    $temp.Delete($true)
}