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
    & $dotnet run `
        --project '.\tests\WinUpdateGuard.ReadOnlyChecks\WinUpdateGuard.ReadOnlyChecks.csproj' `
        --configuration Debug
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
