# Generates C# client bindings from the server module.
# Run from anywhere: pwsh scripts/generate-bindings.ps1 (or powershell -File ...).
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$server = Join-Path $repo 'server'

Push-Location $server
try {
    # Bots
    spacetime generate --lang csharp --out-dir ../bots/module_bindings --module-path .
    if ($LASTEXITCODE -ne 0) { throw "spacetime generate (bots) failed with exit code $LASTEXITCODE" }

    # Unity client (namespace SpacetimeDB.Types, the generator's default)
    spacetime generate --lang csharp --out-dir ../client/Assets/Scripts/module_bindings --module-path .
    if ($LASTEXITCODE -ne 0) { throw "spacetime generate (client) failed with exit code $LASTEXITCODE" }
}
finally {
    Pop-Location
}
