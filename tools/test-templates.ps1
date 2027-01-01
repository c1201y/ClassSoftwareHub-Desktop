$ErrorActionPreference='Stop'
$src="$PSScriptRoot/../templates"
$temp=[IO.Directory]::CreateTempSubdirectory('csh-example-')
try {
    foreach ($entry in 'Pages/SamplePage','Tools/SampleToolPage') {
        [xml]$xml=Get-Content "$src/$entry.xaml.tpl" -Raw
        $type=$xml.DocumentElement.GetAttribute('Class','http://schemas.microsoft.com/winfx/2006/xaml')
        $code=Get-Content "$src/$entry.xaml.cs.tpl" -Raw
        if (!$type -or !$code.Contains("class $($type.Split('.')[-1]) : Page")) { throw "Invalid template $entry" }
    }
    foreach ($file in 'Services/SampleService.cs','Services/SampleFlagConverter.cs','Tests/Program.cs','Tests/Example.csproj') {
        Copy-Item "$src/$file.tpl" (Join-Path $temp.FullName (Split-Path $file -Leaf))
    }
    $member=Get-Content "$src/Settings/AppSettings.cs.tpl" -Raw
    "namespace ClassSoftwareHub.Desktop.Services; public sealed class AppSettings { public int Other { get; set; } = 7;`n$member`n}" | Set-Content "$temp/AppSettings.cs"
    dotnet run --project "$temp/Example.csproj" -c Release -p:ImportDirectoryBuildProps=false
    if ($LASTEXITCODE) { throw "Template regression ($LASTEXITCODE)" }
} finally { $temp.Delete($true) }
