param([switch]$IncludeNative)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$projectRoot = Split-Path -Parent $PSScriptRoot
$testProjects = @('Autoclicker.Tests', 'Autoclicker.UiTests', 'Autoclicker.NativeTests')

foreach ($projectName in $testProjects) {
    $projectFile = Join-Path $projectRoot "tests\$projectName\$projectName.csproj"
    dotnet build $projectFile -c Release -m:1 -nr:false -p:UseSharedCompilation=false -p:NuGetAudit=false -p:MSBuildEnableWorkloadResolver=false
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $projectName" }
    $targetFramework = if ($projectName -eq 'Autoclicker.Tests') { 'net10.0' } else { 'net10.0-windows' }
    $executable = Join-Path $projectRoot "tests\$projectName\bin\Release\$targetFramework\$projectName.exe"
    $testArguments = @()
    if ($projectName -eq 'Autoclicker.UiTests') {
        $testArguments += (Join-Path $projectRoot 'artifacts\verification\main-window.png')
        if ($IncludeNative) { $testArguments += '--native-hotkeys' }
    }
    if ($projectName -eq 'Autoclicker.NativeTests' -and -not $IncludeNative) {
        $testArguments += '--keyboard-contract'
    }
    & $executable @testArguments
    if ($LASTEXITCODE -ne 0) { throw "Tests failed: $projectName" }
}
