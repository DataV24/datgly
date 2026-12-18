# Undoes what install.ps1 did in a project folder. Keeps .attempts\: those are the user's records.
# Run: powershell -ExecutionPolicy Bypass -File scripts/uninstall.ps1 -Project <folder>
param([Parameter(Mandatory = $true)][string]$Project)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

$directory = Resolve-ProjectPath $Project
$entries = @(Read-Projects)
$entry = $entries | Where-Object { $_.path -eq $directory } | Select-Object -First 1
if (-not $entry) {
    Write-Host "$directory is not in $AmProjectsFile, so install.ps1 did not install it. Nothing was changed."
    exit 0
}
$others = @($entries | Where-Object { $_.path -ne $directory })

if (-not (Test-Path -LiteralPath $directory)) {
    Save-Projects $others
    Write-Host "$directory no longer exists; removed it from the list."
    Write-Host "Its MCP entry may remain in Claude Code's configuration."
    exit 0
}
if (-not (Get-ClaudePath)) {
    Write-Host "claude was not found in PATH. Nothing was changed." -ForegroundColor Red
    exit 1
}

# 1. MCP server.
$command = Get-LocalMcpCommand $directory
if ($command -like '*AttemptMemory.Server.exe') {
    # Folders of one repository share the local scope: hand it to another installed one, if any.
    $sibling = $others | Where-Object { $entry.gitRoot -and $_.gitRoot -eq $entry.gitRoot -and (Test-Path -LiteralPath $_.path) } |
        Select-Object -First 1
    if ($sibling) {
        $failure = Register-Mcp $command $sibling.path
        if ($failure) { Write-Host "warning: claude mcp add failed for $($sibling.path): $failure" -ForegroundColor Yellow }
        else { Write-Host "The MCP server 'attempts' now points to $($sibling.path), in the same repository" }
    }
    else {
        $r = Invoke-Claude 'mcp remove attempts -s local' $directory
        if ($r.ExitCode -ne 0) {
            Write-Host "claude mcp remove failed: $(($r.Stderr + $r.Stdout).Trim()) Nothing was changed." -ForegroundColor Red
            exit 1
        }
        Write-Host "Removed the MCP server 'attempts'"
    }
}

$problem = $false

# 2. Hooks.
$settingsPath = Join-Path $directory '.claude\settings.local.json'
if (Restore-TrackedFile $entry.settings $settingsPath) {
    if ($entry.settings.existed) { Write-Host "Restored $settingsPath" } else { Write-Host "Deleted $settingsPath" }
}
elseif (Test-Path -LiteralPath $settingsPath) {
    try {
        $settings = Read-Settings $settingsPath
        if (Test-HasOurHooks $settings) {
            Remove-OurHooks $settings
            if (-not $entry.settings.existed -and @($settings.PSObject.Properties).Count -eq 0) {
                Remove-Item -LiteralPath $settingsPath -Force
            }
            else { [System.IO.File]::WriteAllBytes($settingsPath, (ConvertTo-SettingsBytes $settings)) }
            Write-Host "Removed the hooks from $settingsPath"
        }
    }
    catch {
        Write-Host "warning: $($_.Exception.Message) Remove the AttemptMemory hooks by hand." -ForegroundColor Yellow
        $problem = $true
    }
}
$claudeDir = Split-Path -Parent $settingsPath
if ($entry.createdClaudeDir -and (Test-Path -LiteralPath $claudeDir) -and -not (Get-ChildItem -LiteralPath $claudeDir -Force)) {
    Remove-Item -LiteralPath $claudeDir -Force
}

# 3. git exclude. Lines another installed project of the same repository needs stay.
if ($entry.exclude) {
    $sharing = @($others | Where-Object { $_.exclude -and $_.exclude.path -eq $entry.exclude.path })
    $needed = @($sharing | ForEach-Object { $_.exclude.lines })
    $remove = @($entry.exclude.added | Where-Object { $needed -cnotcontains $_ })
    foreach ($line in @($entry.exclude.added | Where-Object { $needed -ccontains $_ })) {
        $heir = $sharing | Where-Object { @($_.exclude.lines) -ccontains $line } | Select-Object -First 1
        $heir.exclude.added = @(@($heir.exclude.added) + $line | Select-Object -Unique)
        $heir.exclude.restorable = $false
    }
    $kept = @($entry.exclude.added).Count - $remove.Count
    if ($kept -gt 0 -or -not (Restore-TrackedFile $entry.exclude $entry.exclude.path)) {
        Remove-Lines $entry.exclude.path $remove
    }
    if ($remove.Count -gt 0) { Write-Host "Removed $($remove -join ', ') from $($entry.exclude.path)" }
}

# The language setting is ours; the records are not. An .attempts folder left empty goes too.
$attempts = Join-Path $directory '.attempts'
Remove-Item -LiteralPath (Join-Path $attempts 'config.json') -Force -ErrorAction SilentlyContinue
if ((Test-Path -LiteralPath $attempts) -and -not (Get-ChildItem -LiteralPath $attempts -Force)) {
    Remove-Item -LiteralPath $attempts -Force
}

# 4. CLAUDE.local.md, and the block that an earlier version wrote in CLAUDE.md.
$localPath = Join-Path $directory $AmLocalFile
$local = $null
if ($entry.PSObject.Properties['claudeLocal']) { $local = $entry.claudeLocal }
if ($local -and (Restore-TrackedFile $local $localPath)) {
    if ($local.existed) { Write-Host "Restored $localPath" } else { Write-Host "Deleted $localPath" }
}
elseif (Remove-Rule $localPath) {
    # Left with nothing, or with only the AGENTS.md import it was created with, a file we created goes.
    $rest = (Read-Text $localPath).Trim()
    if ($local -and -not $local.existed -and (-not $rest -or $rest -ceq $AmAgentsImport)) {
        Remove-Item -LiteralPath $localPath -Force
    }
    Write-Host "Removed the usage rule from $localPath"
}
if (Remove-LegacyRule $entry $directory) {
    Write-Host "Removed the usage rule that an earlier version wrote in $(Join-Path $directory 'CLAUDE.md')"
}

Save-Projects $others
Write-Host ""
Write-Host "Uninstalled from $directory. Its records in .attempts\ were kept."
if ($problem) { exit 1 }
