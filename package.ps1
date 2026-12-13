param(
    [ValidateSet('win-x64', 'win-arm64')][string] $Runtime = 'win-x64',
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$project = Join-Path $PSScriptRoot 'src\QuotaRail.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw 'Package version must be a stable three- or four-part version.' }
$tag = "v$version"
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot "dist\$tag" }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$stageRoot = Join-Path $PSScriptRoot 'dist'
New-Item -Path $stageRoot -ItemType Directory -Force | Out-Null
$stageRoot = (Resolve-Path -LiteralPath $stageRoot).ProviderPath
$stage = Join-Path $stageRoot ('.package-' + [guid]::NewGuid().ToString('N'))
New-Item -Path $stage -ItemType Directory | Out-Null
try {
    $app = Join-Path $stage 'app'
    & (Join-Path $PSScriptRoot 'build.ps1') -Runtime $Runtime -OutputDirectory $app
    if ($LASTEXITCODE -ne 0) { throw 'Could not publish QuotaRail.' }
    $exe = Join-Path $app 'QuotaRail.exe'
    if ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -ne $version) {
        throw 'The published executable version does not match the package.'
    }

    $notices = Join-Path $app 'notices'
    New-Item -Path $notices -ItemType Directory | Out-Null
    $assets = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\obj\project.assets.json') -Raw | ConvertFrom-Json
    $runtimeLibraries = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies | Where-Object {
        $_.name -match "^Microsoft\.(NETCore|WindowsDesktop)\.App\.Runtime\.$Runtime$"
    }
    $packageFolders = $assets.packageFolders.PSObject.Properties.Name
    foreach ($library in $runtimeLibraries) {
        $versionText = [regex]::Match($library.version, '\d+\.\d+\.\d+').Value
        $packagePath = Join-Path $library.name.ToLowerInvariant() $versionText
        $root = $packageFolders | ForEach-Object { Join-Path $_ $packagePath } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (!$root) { throw "Missing runtime package $($library.name)." }
        $runtimeNotice = Get-ChildItem -LiteralPath $root -File | Where-Object { $_.Name -match '^(license|third[-_ ]?party[-_ ]?notices)' }
        foreach ($file in $runtimeNotice) {
            $prefix = "$($library.name)-$versionText"
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $notices "$prefix-$($file.Name)")
        }
        if ($library.name -like 'Microsoft.WindowsDesktop*' -and !($runtimeNotice.Name -match '^third')) {
            $wpfNotice = "https://api.github.com/repos/dotnet/wpf/contents/THIRD-PARTY-NOTICES.TXT?ref=v$versionText"
            $wpfNoticePath = Join-Path $notices "$prefix-THIRD-PARTY-NOTICES.TXT"
            Invoke-WebRequest -Uri $wpfNotice -Headers @{ Accept = 'application/vnd.github.raw+json' } -UseBasicParsing -OutFile $wpfNoticePath
        }
    }
    if (@(Get-ChildItem -LiteralPath $notices -File).Count -lt 2) { throw 'The runtime license notices are missing.' }
    foreach ($file in @('LICENSE','NOTICE','README.md','README.en.md','CHANGELOG.md','packaging\Quick-start.txt')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $app
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'examples') -Destination $app -Recurse
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs') -Destination $app -Recurse

    $report = Join-Path $stage 'self-test.txt'
    $preview = Start-Process -FilePath $exe -ArgumentList '--self-test', ('"' + $report + '"') -Wait -PassThru -WindowStyle Hidden
    if ($preview.ExitCode -ne 0) {
        Get-Content -LiteralPath $report
        throw 'The packaged application failed its self-test.'
    }
    $name = "QuotaRail-$tag-$Runtime.zip"
    $zip = Join-Path $stage $name
    [IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    $checksum = "$name.sha256"
    "$((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant())  $name" |
        Set-Content -LiteralPath (Join-Path $stage $checksum) -Encoding ascii
    New-Item -Path $OutputDirectory -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath @($zip, (Join-Path $stage $checksum)) -Destination $OutputDirectory -Force
    Get-Item -LiteralPath @((Join-Path $OutputDirectory $name), (Join-Path $OutputDirectory $checksum))
}
finally {
    $actual = (Resolve-Path -LiteralPath $stage).ProviderPath
    if ($actual -eq $stage -and (Split-Path -Parent $actual) -eq $stageRoot -and
        !((Get-Item -LiteralPath $actual).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $actual -Recurse -Force
    }
}
