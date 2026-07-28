param(
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$localDotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) {
    $localDotnet
} else {
    (Get-Command dotnet -ErrorAction Stop).Source
}

Push-Location $root
try {
    & $dotnet restore '.\WinUpdateGuard.slnx'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnet build '.\WinUpdateGuard.slnx' --configuration Release --no-restore
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnet run --project '.\tests\WinUpdateGuard.Tests\WinUpdateGuard.Tests.csproj' `
        --configuration Release --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($Publish) {
        $obsoleteExe = Join-Path $root 'artifacts\win-x64\Win11UpdateTool.exe'
        if (Test-Path -LiteralPath $obsoleteExe) {
            Remove-Item -LiteralPath $obsoleteExe -Force
        }

        & $dotnet publish '.\src\WinUpdateGuard.App\WinUpdateGuard.App.csproj' `
            --configuration Release `
            --runtime win-x64 `
            --self-contained true `
            --output '.\artifacts\win-x64' `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:DebugType=None `
            -p:DebugSymbols=false
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        $publishedExe = Join-Path $root 'artifacts\win-x64\WinUpdateGuard.exe'
        $publishedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $publishedExe).Hash
        "$publishedHash *WinUpdateGuard.exe" | Set-Content `
            -LiteralPath (Join-Path $root 'artifacts\win-x64\SHA256SUMS.txt') `
            -Encoding ascii
    }
} finally {
    Pop-Location
}
