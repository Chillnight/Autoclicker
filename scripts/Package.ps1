param(
    [string]$CompilerPath = $env:INNO_SETUP_COMPILER,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectRoot 'src\Autoclicker\Autoclicker.csproj'
$project = [xml](Get-Content -LiteralPath $projectFile -Raw)
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw 'Expected a numeric product version in the application project.' }

if (-not $CompilerPath) {
    $compilerCommand = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    $CompilerPath = $compilerCommand.Source
}
if (-not $CompilerPath -or -not (Test-Path -LiteralPath $CompilerPath -PathType Leaf)) {
    throw 'Set -CompilerPath or INNO_SETUP_COMPILER to the Inno Setup 7 ISCC.exe.'
}
$compiler = (Resolve-Path -LiteralPath $CompilerPath).Path

$outputRoot = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $projectRoot 'artifacts' }
New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null
# A new directory prevents older builds or local settings from entering the payload.
$releaseDirectory = Join-Path $outputRoot "release-$version"
New-Item -ItemType Directory -Path $releaseDirectory | Out-Null
$publishDirectory = Join-Path $releaseDirectory 'Autoclicker-win-x64'
& (Join-Path $PSScriptRoot 'Build.ps1') -OutputDirectory $publishDirectory

$app = Get-Item -LiteralPath (Join-Path $publishDirectory 'Autoclicker.exe')
if ($app.VersionInfo.ProductVersion -ne $version) { throw 'The published executable has the wrong version.' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination $publishDirectory

# Copy notices from the exact runtimes in this publish, including custom NuGet cache locations.
$dependencies = Get-Content -LiteralPath (Join-Path $publishDirectory 'Autoclicker.deps.json') -Raw | ConvertFrom-Json
$restore = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $projectFile) 'obj\project.assets.json') -Raw | ConvertFrom-Json
$cacheFolders = $restore.packageFolders.PSObject.Properties.Name
$notices = Join-Path $publishDirectory 'licenses'
New-Item -ItemType Directory -Path $notices | Out-Null
foreach ($packName in @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
    $runtimeLibrary = $dependencies.libraries.PSObject.Properties.Name |
        Where-Object { $_ -like "runtimepack.$packName/*" } | Select-Object -First 1
    if (-not $runtimeLibrary) { throw "Published runtime pack entry is missing: $packName" }
    $runtimeVersion = ($runtimeLibrary -split '/')[1]
    $packPath = $cacheFolders | ForEach-Object { Join-Path $_ "$($packName.ToLowerInvariant())\$runtimeVersion" } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (-not $packPath) { throw "Restored runtime pack not found: $packName $runtimeVersion" }
    $packNotices = @(Get-ChildItem -LiteralPath $packPath -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.TXT)?$' })
    if ($packNotices.Count -eq 0) { throw "Runtime notices not found: $packName" }
    foreach ($notice in $packNotices) {
        Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $notices "$packName-$($notice.Name)")
    }
}

$portablePath = Join-Path $releaseDirectory "Autoclicker-$version-win-x64.zip"
Compress-Archive -LiteralPath $publishDirectory -DestinationPath $portablePath

$setupScript = Join-Path $projectRoot 'installer\Autoclicker.iss'
& $compiler '/Qp' "/DAppSourceDir=$publishDirectory" "/DPackageOutputDir=$releaseDirectory" "/DAppVersion=$version" $setupScript
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }

$setupPath = Join-Path $releaseDirectory "Autoclicker-Setup-$version-win-x64.exe"
$setup = Get-Item -LiteralPath $setupPath
if ($setup.VersionInfo.ProductVersion.Trim() -ne $version) { throw 'The installer has the wrong version.' }
Get-FileHash -LiteralPath $portablePath,$setupPath -Algorithm SHA256 |
    ForEach-Object { '{0}  {1}' -f $_.Hash.ToLowerInvariant(), (Split-Path -Leaf $_.Path) } |
    Set-Content -LiteralPath (Join-Path $releaseDirectory 'SHA256SUMS.txt') -Encoding ascii
Write-Output "Packages: $releaseDirectory"
