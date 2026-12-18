# Publishes AttemptMemory.Server (Release, framework-dependent) to its own folder:
#   %USERPROFILE%\.attemptmemory\server\<short commit>-<yyyyMMddHHmmss>\
# then tests it, points the hooks and the "attempts" MCP server of this repo and of every project in
# %USERPROFILE%\.attemptmemory\projects.json at it, and deletes older versions except the 2 newest
# and any a project still uses. Claude Code can stay open: a running server keeps using its own
# folder, and a new session loads the new one.
# Run: powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\AttemptMemory.Server\AttemptMemory.Server.csproj'
$settings = Join-Path $repo '.claude\settings.local.json'
. (Join-Path $PSScriptRoot 'common.ps1')
$serverRoot = $AmServerRoot

function Fail([string]$message) {
    Write-Host $message -ForegroundColor Red
    exit 1
}

# 1. Publish into a new folder.
$commit = (& git -C $repo rev-parse --short HEAD).Trim()
if (-not $commit) { $commit = 'nocommit' }
$version = '{0}-{1}' -f $commit, (Get-Date -Format 'yyyyMMddHHmmss')
$output = Join-Path $serverRoot $version
$exe = Join-Path $output 'AttemptMemory.Server.exe'

dotnet publish $project -c Release --self-contained false -o $output --nologo
if ($LASTEXITCODE -ne 0) {
    if (Test-Path $output) { Remove-Item $output -Recurse -Force }
    Fail "dotnet publish failed (exit $LASTEXITCODE). Nothing else was changed."
}

# 2. Test the new .exe as a hook: '{}' must exit 0 and print nothing on stdout.
$test = Invoke-Program $exe ('--hook --project "{0}"' -f $repo) '{}' $repo
if ($test.ExitCode -ne 0 -or $test.Stdout.Trim().Length -ne 0) {
    Remove-Item $output -Recurse -Force -ErrorAction SilentlyContinue
    Fail ("The new server failed the hook test (exit {0}, stdout '{1}', stderr '{2}'). Nothing else was changed." -f $test.ExitCode, $test.Stdout.Trim(), $test.Stderr.Trim())
}

# 3. A repo without hooks gets them; then every installed project is pointed at the new .exe.
if (-not (Test-Path $settings)) {
    $new = [pscustomobject]@{}
    Add-OurHooks $new $exe $repo
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    [System.IO.File]::WriteAllBytes($settings, (ConvertTo-SettingsBytes $new))
}
Update-AllProjects $exe $repo

# A version some project still points at (its update failed) must not be deleted.
$inUse = @(foreach ($folder in $AmUpdated) {
        $file = Join-Path $folder '.claude\settings.local.json'
        if (Test-Path -LiteralPath $file) { [System.IO.File]::ReadAllText($file) }
    }) -join "`n"

# 4. Delete older versions, keeping the 2 newest. A version in use (an open session's server) is skipped.
$old = Get-ChildItem $serverRoot -Directory | Sort-Object CreationTimeUtc -Descending | Select-Object -Skip 2
foreach ($dir in $old) {
    if ($inUse.Contains($dir.Name)) { Write-Host "Kept old version $($dir.Name): a project uses it."; continue }
    # Check the .exe first, so a folder in use is not left half deleted.
    $oldExe = Join-Path $dir.FullName 'AttemptMemory.Server.exe'
    if (Test-Path $oldExe) {
        try { [System.IO.File]::Open($oldExe, 'Open', 'ReadWrite', 'None').Close() }
        catch { Write-Host "Kept old version $($dir.Name): it is in use."; continue }
    }
    try {
        Remove-Item $dir.FullName -Recurse -Force -ErrorAction Stop
        Write-Host "Deleted old version $($dir.Name)"
    }
    catch {
        Write-Host "Kept old version $($dir.Name): it is in use."
    }
}

Write-Host ""
Write-Host $exe
Write-Host "Open a new session to load it."
