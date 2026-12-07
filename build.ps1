param(
    [ValidateSet('Debug', 'Release')][string] $Configuration = 'Release',
    [ValidateSet('win-x64', 'win-arm64')][string] $Runtime = 'win-x64',
    [string] $OutputDirectory = (Join-Path $PSScriptRoot 'dist\app'),
    [switch] $BuildOnly
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$candidates = @('dotnet.exe', (Join-Path $env:LOCALAPPDATA 'QuotaRail\dotnet\dotnet.exe'))
$sdk = $candidates | Where-Object {
    (Get-Command $_ -ErrorAction SilentlyContinue) -and (@(& $_ --list-sdks) -match '^10\.0\.')
} | Select-Object -First 1
if (!$sdk) { throw 'Install the .NET 10 SDK and retry. https://dotnet.microsoft.com/download/dotnet/10.0' }

$project = Join-Path $PSScriptRoot 'src\QuotaRail.csproj'
if ($BuildOnly) {
    & $sdk build $project -c $Configuration --nologo
} else {
    & $sdk publish $project -c $Configuration -r $Runtime --self-contained true -o $OutputDirectory --nologo `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false `
        -p:EnableCompressionInSingleFile=true -p:DebugType=embedded
}
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if (!$BuildOnly) { Get-Item -LiteralPath (Join-Path $OutputDirectory 'QuotaRail.exe') }
