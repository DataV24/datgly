# Publishes AttemptMemory.Server (Release, framework-dependent) to %LOCALAPPDATA%\AttemptMemory\server.
# Run: powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\AttemptMemory.Server\AttemptMemory.Server.csproj'
$output = Join-Path $env:LOCALAPPDATA 'AttemptMemory\server'
$exe = Join-Path $output 'AttemptMemory.Server.exe'

# A running server (started by Claude Code) locks the .exe; publishing over it would fail halfway.
if (Test-Path $exe) {
    try {
        $stream = [System.IO.File]::Open($exe, 'Open', 'ReadWrite', 'None')
        $stream.Close()
    }
    catch {
        Write-Host "AttemptMemory.Server.exe is in use. Close Claude Code first, then run this script again." -ForegroundColor Red
        exit 1
    }
}

dotnet publish $project -c Release --self-contained false -o $output --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Host "dotnet publish failed (exit $LASTEXITCODE)." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host ""
Write-Host "Published:"
Write-Host (Resolve-Path $exe).Path
