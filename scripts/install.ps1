# Installs AttemptMemory in a project folder. Running it again changes nothing.
# Run: powershell -ExecutionPolicy Bypass -File scripts/install.ps1 -Project <folder>
param(
    [Parameter(Mandatory = $true)][string]$Project,
    # Language of goal, attempt and cause, such as es or en. Without it, the saved one is kept (en the first time).
    [string]$Language
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

function Fail([string]$message) {
    Write-Host $message -ForegroundColor Red
    exit 1
}

# 1. Check everything before changing anything.
$directory = Resolve-ProjectPath $Project
if (-not (Test-Path -LiteralPath $directory -PathType Container)) { Fail "Folder not found: $directory" }
if ($directory -match '^[A-Za-z]:$') { Fail "Choose a project folder, not the root of a drive." }
if (-not (Get-ClaudePath)) { Fail "claude was not found in PATH. Nothing was changed." }

if (-not $Language) { $Language = Get-ProjectLanguage $directory }
if (-not $Language) { $Language = $AmDefaultLanguage }
$Language = $Language.ToLowerInvariant()
if ($Language -notmatch '^[a-z]{2,3}$') { Fail "-Language takes a language code such as es or en, not '$Language'. Nothing was changed." }
$settingsPath = Join-Path $directory '.claude\settings.local.json'
$localPath = Join-Path $directory $AmLocalFile
try { $settings = Read-Settings $settingsPath }
catch { Fail "$($_.Exception.Message) Nothing was changed." }

$command = Get-LocalMcpCommand $directory
if ($null -ne $command -and $command -notlike '*AttemptMemory.Server.exe') {
    Fail "There is already an MCP server named 'attempts' here that is not AttemptMemory ($command). Nothing was changed."
}

$entries = @(Read-Projects)
$entry = $entries | Where-Object { $_.path -eq $directory } | Select-Object -First 1
$git = Get-GitContext $directory

# 2. The newest published server; publish one if there is none.
$exe = Get-LatestServer
if (-not $exe) {
    Write-Host "No published server yet; running publish.ps1..."
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'publish.ps1')
    $exe = Get-LatestServer
    if ($LASTEXITCODE -ne 0 -or -not $exe) { Fail "publish.ps1 failed. Nothing was installed." }
}

# 3. Remember how things were, before touching them.
if (-not $entry) {
    $entry = [pscustomobject]@{
        path             = $directory
        gitRoot          = $null
        createdClaudeDir = -not (Test-Path -LiteralPath (Split-Path -Parent $settingsPath))
        settings         = New-FileRecord $settingsPath (Test-HasOurHooks $settings)
        exclude          = $null
    }
    $entries += $entry
}
# Earlier versions wrote the rule in CLAUDE.md and recorded no CLAUDE.local.md.
if (-not $entry.PSObject.Properties['claudeLocal']) {
    $entry | Add-Member claudeLocal (New-FileRecord $localPath (Read-Text $localPath).Contains($AmStart))
}
if ($git) {
    $entry.gitRoot = $git.Root
    if ($entry.exclude) { $entry.exclude.lines = @($git.Lines) }
    else {
        $record = New-FileRecord $git.Exclude $false
        $record | Add-Member path $git.Exclude
        $record | Add-Member lines @($git.Lines)
        $record | Add-Member added @()
        $entry.exclude = $record
    }
}

# 4. MCP server, local scope. First, because it is the step most likely to fail.
$failure = Register-Mcp $exe $directory
if ($failure) { Fail "claude mcp add failed: $failure`nNo files were changed." }
Write-Host "Registered the MCP server 'attempts' (local scope) with --project `"$directory`""
Save-Projects $entries

# 5. Hooks.
Add-OurHooks $settings $exe $directory
$new = ConvertTo-SettingsBytes $settings
$current = Read-Bytes $settingsPath
# Leave the file alone, whatever its format, if the hooks are already as wanted.
if ($null -eq $current -or (ConvertTo-PrettyJson (Read-Settings $settingsPath)) -cne (ConvertTo-PrettyJson $settings)) {
    Set-TrackedFile $entry.settings $settingsPath $new
    Write-Host "Added the UserPromptSubmit, PostToolUseFailure and Stop hooks to $settingsPath"
}
else { Write-Host "Hooks already in $settingsPath" }

# 6. git exclude.
if ($git) {
    $bytes = Read-Bytes $git.Exclude
    $missing = @(Get-MissingLines $bytes $git.Lines)
    if ($missing.Count -gt 0) {
        $entry.exclude.added = @(@($entry.exclude.added) + $missing | Select-Object -Unique)
        Save-Projects $entries
        Set-TrackedFile $entry.exclude $git.Exclude (Get-BytesWithLines $bytes $missing)
        Write-Host "Added $($missing -join ', ') to $($git.Exclude)"
    }
    else { Write-Host "$($git.Exclude) already excludes them" }
}

# 7. The rule in CLAUDE.local.md. A block that an earlier version left in CLAUDE.md goes first.
if (Remove-LegacyRule $entry $directory) {
    Write-Host "Removed the usage rule that an earlier version wrote in $(Join-Path $directory 'CLAUDE.md')"
}
Save-Projects $entries
$bytes = Read-Bytes $localPath
$new = Get-LocalTextWithRule $directory $entry.gitRoot $Language
if ((ConvertTo-Base64 $new) -cne (ConvertTo-Base64 $bytes)) {
    Set-TrackedFile $entry.claudeLocal $localPath $new
    if ($null -eq $bytes -and (Read-Text $localPath).StartsWith($AmAgentsImport)) {
        Write-Host "Wrote the usage rule in $localPath, after an import of AGENTS.md so Claude Code keeps reading it"
    }
    else { Write-Host "Wrote the usage rule in $localPath" }
}
elseif (Test-RuleElsewhere $directory) { Write-Host "The usage rule is already in the project's instructions" }
else { Write-Host "The usage rule is already in $localPath" }
Save-Projects $entries

# 8. The language of the records.
if ((Get-ProjectLanguage $directory) -cne $Language) {
    Set-ProjectLanguage $directory $Language
}
Write-Host "Records are written in '$Language' (.attempts\config.json)"

if (-not $git) {
    Write-Host "warning: $directory has no git (or git was not found): records will have no commit and no author." -ForegroundColor Yellow
}
elseif ($git.Prefix) {
    Write-Host "warning: this folder is inside the git repository $($git.Root). Claude Code keeps local MCP servers per repository, so 'attempts' applies to all of it, with --project pointing here." -ForegroundColor Yellow
}
Write-Host ""
Write-Host "Open a new session in $directory to load it."
