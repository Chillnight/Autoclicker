param(
    [switch]$FrameworkDependent,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$projectRoot = Split-Path -Parent $PSScriptRoot
$outputName = if ($FrameworkDependent) { 'Autoclicker-framework-dependent-win-x64' } else { 'Autoclicker-win-x64' }
$outputPath = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $projectRoot "artifacts\$outputName" }
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

dotnet publish (Join-Path $projectRoot 'src\Autoclicker\Autoclicker.csproj') `
    -c Release -r win-x64 --self-contained $selfContained `
    -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false `
    -p:NuGetAudit=false -p:MSBuildEnableWorkloadResolver=false -p:UseSharedCompilation=false `
    -m:1 -nr:false -o $outputPath
if ($LASTEXITCODE -ne 0) { throw 'Release publication failed.' }
Write-Output "Release: $outputPath\Autoclicker.exe"
