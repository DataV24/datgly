# Shared by install.ps1, uninstall.ps1 and publish.ps1. Dot-source it; it does nothing on its own.
# Keep this file ASCII: Windows PowerShell 5.1 reads scripts without a BOM as ANSI.

$AmRoot = Join-Path $env:USERPROFILE '.attemptmemory'
$AmServerRoot = Join-Path $AmRoot 'server'
$AmProjectsFile = Join-Path $AmRoot 'projects.json'
$AmUtf8 = New-Object System.Text.UTF8Encoding $false
$AmHookEvents = 'UserPromptSubmit', 'PostToolUseFailure', 'Stop'
$AmStart = '<!-- attemptmemory:start -->'
$AmEnd = '<!-- attemptmemory:end -->'
# The same rule as this repo's CLAUDE.md (test-scripts.ps1 checks that they match).
$AmRule = @(
    'Lines from AttemptMemory about earlier attempts may appear in your context:'
    'use them. Call mcp__attempts__find_attempts only to search for something'
    'specific. If something took 2 or more tries, call'
    'mcp__attempts__log_attempt when done. If they are not in your tool'
    'list, load them with tool search by name.'
)

# ---------- the language of the records ----------

$AmDefaultLanguage = 'en'
$AmLanguageNames = @{ de = 'German'; en = 'English'; es = 'Spanish'; fr = 'French'; it = 'Italian'; pt = 'Portuguese' }

function Get-LanguageRule([string]$language) {
    $name = $AmLanguageNames[$language]
    if (-not $name) { $name = "the language with code '$language'" }
    return @(
        "For AttemptMemory, write goal, attempt, cause and search text in $name."
        'Never translate error messages.'
    )
}

# The language saved in a project, or $null.
function Get-ProjectLanguage([string]$directory) {
    $path = Join-Path $directory '.attempts\config.json'
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    try { return ([System.IO.File]::ReadAllText($path) | ConvertFrom-Json).language }
    catch { return $null }
}

function Set-ProjectLanguage([string]$directory, [string]$language) {
    $folder = Join-Path $directory '.attempts'
    New-Item -ItemType Directory -Force $folder | Out-Null
    $json = ConvertTo-PrettyJson ([pscustomobject]@{ language = $language })
    [System.IO.File]::WriteAllText((Join-Path $folder 'config.json'), $json + "`n", $AmUtf8)
}

# ---------- programs ----------

# Runs a program with an argument string (no PowerShell argument parsing, which eats "--" in 5.1).
function Invoke-Program([string]$file, [string]$arguments, [string]$stdin = $null, [string]$directory) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $file
    $info.Arguments = $arguments
    $info.WorkingDirectory = $directory
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $AmUtf8
    $info.StandardErrorEncoding = $AmUtf8
    $process = [System.Diagnostics.Process]::Start($info)
    if ($stdin) { $process.StandardInput.Write($stdin) }
    $process.StandardInput.Close()
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit(30000)) {
        $process.Kill()
        return [pscustomobject]@{ ExitCode = -1; Stdout = ''; Stderr = 'timed out after 30 seconds' }
    }
    return [pscustomobject]@{ ExitCode = $process.ExitCode; Stdout = $stdout.Result; Stderr = $stderr.Result }
}

function Get-ClaudePath {
    $command = Get-Command claude -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    return $null
}

# The local scope of claude mcp depends on the folder it runs from, so every call passes one.
function Invoke-Claude([string]$arguments, [string]$directory) {
    $claude = Get-ClaudePath
    if ($claude -match '\.(cmd|bat)$') {
        return Invoke-Program 'cmd.exe' ('/d /s /c ""{0}" {1}"' -f $claude, $arguments) $null $directory
    }
    return Invoke-Program $claude $arguments $null $directory
}

# The command of the local-scope "attempts" server for a folder, or $null.
function Get-LocalMcpCommand([string]$directory) {
    $r = Invoke-Claude 'mcp get attempts' $directory
    if ($r.ExitCode -ne 0 -or $r.Stdout -notmatch 'Scope:\s*Local') { return $null }
    if ($r.Stdout -match '(?m)^\s*Command:\s*(.+?)\s*$') { return $Matches[1] }
    return ''
}

function Get-McpAddArguments([string]$exe, [string]$directory) {
    return 'mcp add --transport stdio attempts -s local -- "{0}" --project "{1}"' -f $exe, $directory
}

# Removes and adds the local "attempts" server. Returns $null, or the error text.
function Register-Mcp([string]$exe, [string]$directory) {
    Invoke-Claude 'mcp remove attempts -s local' $directory | Out-Null
    $r = Invoke-Claude (Get-McpAddArguments $exe $directory) $directory
    if ($r.ExitCode -ne 0) { return ($r.Stderr + $r.Stdout).Trim() }
    return $null
}

# The newest published server, or $null.
function Get-LatestServer {
    if (-not (Test-Path -LiteralPath $AmServerRoot)) { return $null }
    $latest = Get-ChildItem -LiteralPath $AmServerRoot -Directory |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'AttemptMemory.Server.exe') } |
        Sort-Object @{ Expression = { if ($_.Name -match '-(\d{14})$') { $Matches[1] } else { $_.CreationTime.ToString('yyyyMMddHHmmss') } } } |
        Select-Object -Last 1
    if ($latest) { return Join-Path $latest.FullName 'AttemptMemory.Server.exe' }
    return $null
}

# ---------- files ----------

function Read-Bytes([string]$path) {
    if (Test-Path -LiteralPath $path) { return , [System.IO.File]::ReadAllBytes($path) }
    return $null
}

function ConvertTo-Base64($bytes) {
    if ($null -eq $bytes) { return $null }
    return [Convert]::ToBase64String([byte[]]$bytes)
}

# An encoding that gives back the same bytes after decoding and encoding (BOM included).
function Get-ByteEncoding($bytes) {
    if ($bytes -and $bytes.Length -ge 2) {
        if ($bytes[0] -eq 0xFF -and $bytes[1] -eq 0xFE) { return [System.Text.Encoding]::Unicode }
        if ($bytes[0] -eq 0xFE -and $bytes[1] -eq 0xFF) { return [System.Text.Encoding]::BigEndianUnicode }
    }
    # Latin-1 maps every byte to one char, so UTF-8 and ANSI files survive untouched.
    return [System.Text.Encoding]::GetEncoding(28591)
}

function New-FileRecord([string]$path, [bool]$alreadyHasOurs) {
    $bytes = Read-Bytes $path
    return [pscustomobject]@{
        existed    = ($null -ne $bytes)
        before     = ConvertTo-Base64 $bytes
        after      = $null
        restorable = (-not $alreadyHasOurs)
    }
}

# Writes a file and remembers what was written, as long as nobody else edited it in between.
function Set-TrackedFile($record, [string]$path, [byte[]]$new) {
    $current = ConvertTo-Base64 (Read-Bytes $path)
    $expected = $record.after
    if ($null -eq $expected) { $expected = $record.before }
    if ($current -cne $expected) { $record.restorable = $false }
    $next = ConvertTo-Base64 $new
    if ($current -cne $next) {
        New-Item -ItemType Directory -Force (Split-Path -Parent $path) | Out-Null
        [System.IO.File]::WriteAllBytes($path, $new)
    }
    $record.after = $next
}

# Puts the original bytes back if the file is still what we left. Returns $false if it is not.
function Restore-TrackedFile($record, [string]$path) {
    if (-not $record.restorable) { return $false }
    # Never written: there is nothing of ours to undo.
    if ($null -eq $record.after) { return $false }
    if ((ConvertTo-Base64 (Read-Bytes $path)) -cne $record.after) { return $false }
    if ($record.existed) { [System.IO.File]::WriteAllBytes($path, [Convert]::FromBase64String($record.before)) }
    else { Remove-Item -LiteralPath $path -Force }
    return $true
}

# ---------- JSON ----------

function ConvertTo-JsonString([string]$value) {
    $escaped = [regex]::Replace($value, '[\x00-\x1f"\\]', {
            param($m)
            switch ([int][char]$m.Value) {
                34 { '\"' }
                92 { '\\' }
                8 { '\b' }
                9 { '\t' }
                10 { '\n' }
                12 { '\f' }
                13 { '\r' }
                default { '\u{0:x4}' -f $_ }
            }
        })
    return '"' + $escaped + '"'
}

# Windows PowerShell's ConvertTo-Json indents badly and escapes < > ' &, so write it ourselves.
function ConvertTo-PrettyJson($value, [string]$indent = '') {
    if ($null -eq $value) { return 'null' }
    if ($value -is [string]) { return ConvertTo-JsonString $value }
    if ($value -is [bool]) { return $value.ToString().ToLowerInvariant() }
    if ($value -is [datetime]) { return ConvertTo-JsonString $value.ToString('o') }
    $inner = $indent + '  '
    if ($value -is [System.Collections.IList]) {
        if ($value.Count -eq 0) { return '[]' }
        $items = foreach ($item in $value) { $inner + (ConvertTo-PrettyJson $item $inner) }
        return "[`n" + ($items -join ",`n") + "`n$indent]"
    }
    if ($value -is [System.Management.Automation.PSCustomObject]) {
        $items = foreach ($p in $value.PSObject.Properties) {
            $inner + (ConvertTo-JsonString $p.Name) + ': ' + (ConvertTo-PrettyJson $p.Value $inner)
        }
        if (-not $items) { return '{}' }
        return "{`n" + ($items -join ",`n") + "`n$indent}"
    }
    return [Convert]::ToString($value, [System.Globalization.CultureInfo]::InvariantCulture)
}

# ---------- the list of installed projects ----------

function Read-Projects {
    if (-not (Test-Path -LiteralPath $AmProjectsFile)) { return }
    $data = [System.IO.File]::ReadAllText($AmProjectsFile) | ConvertFrom-Json
    foreach ($entry in $data.projects) { if ($entry) { $entry } }
}

function Save-Projects($entries) {
    New-Item -ItemType Directory -Force $AmRoot | Out-Null
    $data = [pscustomobject]@{ projects = @($entries) }
    $temp = "$AmProjectsFile.tmp"
    [System.IO.File]::WriteAllText($temp, (ConvertTo-PrettyJson $data) + "`n", $AmUtf8)
    Move-Item -LiteralPath $temp -Destination $AmProjectsFile -Force
}

function Resolve-ProjectPath([string]$path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path)
    return [System.IO.Path]::GetFullPath($full).TrimEnd('\')
}

# ---------- hooks in settings.local.json ----------

# Returns the settings object; throws if the file is not a JSON object.
function Read-Settings([string]$path) {
    $text = ''
    if (Test-Path -LiteralPath $path) { $text = [System.IO.File]::ReadAllText($path) }
    if (-not $text.Trim()) { return [pscustomobject]@{} }
    try { $settings = ConvertFrom-Json -InputObject $text }
    catch { throw "$path is not valid JSON: $($_.Exception.Message)" }
    if ($text.TrimStart()[0] -ne '{') { throw "$path does not hold a JSON object." }
    if ($settings.hooks -and $settings.hooks -isnot [System.Management.Automation.PSCustomObject]) {
        throw "$path has a 'hooks' value that is not an object."
    }
    return $settings
}

function ConvertTo-SettingsBytes($settings) {
    return , $AmUtf8.GetBytes((ConvertTo-PrettyJson $settings) + "`n")
}

function Test-OurHook($hook) {
    return ($hook.command -like '*AttemptMemory.Server.exe') -and (@($hook.args) -contains '--hook')
}

function Test-HasOurHooks($settings) {
    foreach ($name in $AmHookEvents) {
        foreach ($group in @($settings.hooks.$name)) {
            foreach ($hook in @($group.hooks)) { if ($hook -and (Test-OurHook $hook)) { return $true } }
        }
    }
    return $false
}

# Adds both hooks, or updates them in place if they are already there.
function Add-OurHooks($settings, [string]$exe, [string]$directory) {
    if (-not $settings.hooks) {
        $settings | Add-Member -NotePropertyName hooks -NotePropertyValue ([pscustomobject]@{}) -Force
    }
    foreach ($name in $AmHookEvents) {
        $found = $false
        foreach ($group in @($settings.hooks.$name)) {
            foreach ($hook in @($group.hooks)) {
                if ($hook -and (Test-OurHook $hook)) {
                    $hook.command = $exe
                    $hook.args = @('--hook', '--project', $directory)
                    $found = $true
                }
            }
        }
        if ($found) { continue }
        $hook = [pscustomobject]@{ type = 'command'; command = $exe; args = @('--hook', '--project', $directory); timeout = 5 }
        $group = [pscustomobject]@{ hooks = @($hook) }
        if ($name -eq 'PostToolUseFailure') {
            $group = [pscustomobject]@{ matcher = 'Bash|PowerShell'; hooks = @($hook) }
        }
        $groups = @(@($settings.hooks.$name) | Where-Object { $null -ne $_ }) + $group
        $settings.hooks | Add-Member -NotePropertyName $name -NotePropertyValue $groups -Force
    }
}

# Removes only our hooks, and only the containers that this leaves empty.
function Remove-OurHooks($settings) {
    foreach ($name in $AmHookEvents) {
        if (-not $settings.hooks.$name) { continue }
        $removed = $false
        $groups = @(foreach ($group in @($settings.hooks.$name)) {
                $all = @($group.hooks)
                $keep = @($all | Where-Object { -not ($_ -and (Test-OurHook $_)) })
                if ($keep.Count -eq $all.Count) { $group; continue }
                $removed = $true
                if ($keep.Count -gt 0) { $group.hooks = $keep; $group }
            })
        if (-not $removed) { continue }
        if ($groups.Count -gt 0) { $settings.hooks.$name = $groups }
        else { $settings.hooks.PSObject.Properties.Remove($name) }
    }
    if ($settings.hooks -and @($settings.hooks.PSObject.Properties).Count -eq 0) {
        $settings.PSObject.Properties.Remove('hooks')
    }
}

# ---------- the rule in CLAUDE.md ----------

# True if the file already has the block, or the rule written by hand.
function Test-HasRule([string]$text) {
    if ($text.Contains($AmStart)) { return $true }
    $flat = [regex]::Replace($text, '\s+', ' ')
    return $flat.Contains(($AmRule -join ' '))
}

# The block goes in CLAUDE.local.md: installing is personal, and the CLAUDE.md in git stays as it is.
$AmLocalFile = 'CLAUDE.local.md'
$AmAgentsImport = '@AGENTS.md'

function Read-Text([string]$path) {
    $bytes = Read-Bytes $path
    if ($null -eq $bytes) { return '' }
    return (Get-ByteEncoding $bytes).GetString($bytes)
}

# True if an instruction file that Claude Code already reads has the rule written by hand.
function Test-RuleElsewhere([string]$directory) {
    $files = @('CLAUDE.md', '.claude\CLAUDE.md' | ForEach-Object { Join-Path $directory $_ } | Where-Object { Test-Path -LiteralPath $_ })
    # Claude Code reads AGENTS.md only where there is no CLAUDE.md.
    if ($files.Count -eq 0) { $files = @(Join-Path $directory 'AGENTS.md') }
    foreach ($file in $files) {
        $text = Read-Text $file
        $block = [regex]::Match($text, [regex]::Escape($AmStart) + '[\s\S]*?' + [regex]::Escape($AmEnd))
        if ($block.Success) { $text = $text.Remove($block.Index, $block.Length) }
        if ($text -and (Test-HasRule $text)) { return $true }
    }
    return $false
}

# Claude Code stops reading AGENTS.md as soon as a CLAUDE.local.md exists, unless a CLAUDE.md exists
# already. True if the folder has AGENTS.md and no CLAUDE.md, .claude\CLAUDE.md or CLAUDE.local.md
# in it or in a parent up to the repository root.
function Test-NeedsAgentsImport([string]$directory, [string]$gitRoot) {
    if (-not (Test-Path -LiteralPath (Join-Path $directory 'AGENTS.md'))) { return $false }
    $folder = $directory
    while ($folder) {
        foreach ($name in 'CLAUDE.md', '.claude\CLAUDE.md', $AmLocalFile) {
            if (Test-Path -LiteralPath (Join-Path $folder $name)) { return $false }
        }
        if (-not $gitRoot -or $folder -eq $gitRoot) { break }
        $parent = Split-Path -Parent $folder
        if (-not $parent -or $parent -eq $folder) { break }
        $folder = $parent.TrimEnd('\')
    }
    return $true
}

# The new bytes of CLAUDE.local.md: the block, and the AGENTS.md import when the file is new and needs it.
function Get-LocalTextWithRule([string]$directory, [string]$gitRoot, [string]$language) {
    $path = Join-Path $directory $AmLocalFile
    $bytes = Read-Bytes $path
    $elsewhere = Test-RuleElsewhere $directory
    $new = Get-TextWithRule $bytes $language $elsewhere
    if ($null -eq $bytes -and $null -ne $new -and (Test-NeedsAgentsImport $directory $gitRoot)) {
        $new = Get-TextWithRule ($AmUtf8.GetBytes($AmAgentsImport + "`r`n")) $language $elsewhere
    }
    return , $new
}

# Takes out the block that earlier versions wrote in CLAUDE.md. Returns $true if it did.
function Remove-LegacyRule($entry, [string]$directory) {
    $path = Join-Path $directory 'CLAUDE.md'
    $record = $null
    if ($entry -and $entry.PSObject.Properties['claudeMd']) {
        $record = $entry.claudeMd
        $entry.PSObject.Properties.Remove('claudeMd')
    }
    if ($record -and (Restore-TrackedFile $record $path)) { return $true }
    if (-not (Remove-Rule $path)) { return $false }
    if ($record -and -not $record.existed -and -not (Read-Text $path).Trim()) {
        Remove-Item -LiteralPath $path -Force
    }
    return $true
}

# Writes the block: appends it, or rewrites the one already there. Every other byte stays.
# Next to a hand-written rule the block only names the language, and English needs no block.
function Get-TextWithRule($bytes, [string]$language = $AmDefaultLanguage, [bool]$ruleElsewhere = $false) {
    $encoding = Get-ByteEncoding $bytes
    $text = ''
    if ($bytes) { $text = $encoding.GetString($bytes) }
    $eol = "`r`n"
    if ($text.Contains("`n") -and -not $text.Contains("`r`n")) { $eol = "`n" }
    $block = [regex]::Match($text, [regex]::Escape($AmStart) + '[\s\S]*?' + [regex]::Escape($AmEnd))
    $outside = $text
    if ($block.Success) { $outside = $text.Remove($block.Index, $block.Length) }
    $byHand = $ruleElsewhere -or (Test-HasRule $outside)
    $lines = @(Get-LanguageRule $language)
    if (-not $byHand) { $lines = @($AmRule) + $lines }
    $add = (@($AmStart) + $lines + @($AmEnd)) -join $eol
    if ($block.Success) {
        if (($block.Value -replace "`r", '') -ceq ($add -replace "`r", '')) { return , [byte[]]$bytes }
        return , [byte[]]$encoding.GetBytes($text.Remove($block.Index, $block.Length).Insert($block.Index, $add))
    }
    if ($byHand -and $language -eq $AmDefaultLanguage) { return , [byte[]]$bytes }
    $add += $eol
    if ($text) {
        if (-not $text.EndsWith("`n")) { $add = $eol + $add }
        $add = $eol + $add
    }
    return , [byte[]]$encoding.GetBytes($text + $add)
}

function Remove-Rule([string]$path) {
    $bytes = Read-Bytes $path
    if ($null -eq $bytes) { return $false }
    $encoding = Get-ByteEncoding $bytes
    $text = $encoding.GetString($bytes)
    $pattern = '(?:(?<=\n)\r?\n)?' + [regex]::Escape($AmStart) + '[\s\S]*?' + [regex]::Escape($AmEnd) + '(?:\r?\n)?'
    $new = [regex]::Replace($text, $pattern, '')
    if ($new -ceq $text) { return $false }
    [System.IO.File]::WriteAllBytes($path, $encoding.GetBytes($new))
    return $true
}

# ---------- .git\info\exclude ----------

# $null if the folder is not in a git work tree (or git is missing).
function Get-GitContext([string]$directory) {
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return $null }
    $r = Invoke-Program 'git' 'rev-parse --show-toplevel --show-prefix --git-path info/exclude' $null $directory
    if ($r.ExitCode -ne 0) { return $null }
    $lines = $r.Stdout -split "`n"
    $exclude = $lines[2].Trim()
    if (-not [System.IO.Path]::IsPathRooted($exclude)) { $exclude = Join-Path $directory $exclude }
    $prefix = $lines[1].Trim()
    $settingsLine = '.claude/settings.local.json'
    $localLine = $AmLocalFile
    if ($prefix) {
        $settingsLine = '/' + $prefix + $settingsLine
        $localLine = '/' + $prefix + $localLine
    }
    return [pscustomobject]@{
        Root    = Resolve-ProjectPath $lines[0].Trim()
        Prefix  = $prefix
        Exclude = [System.IO.Path]::GetFullPath($exclude)
        Lines   = @('.attempts/', $settingsLine, $localLine)
    }
}

function Get-MissingLines($bytes, $lines) {
    $text = ''
    if ($bytes) { $text = $AmUtf8.GetString($bytes) }
    $have = @($text -split "`r?`n" | ForEach-Object { $_.Trim() })
    foreach ($line in $lines) { if ($have -cnotcontains $line) { $line } }
}

function Get-BytesWithLines($bytes, $lines) {
    $encoding = [System.Text.Encoding]::GetEncoding(28591)
    $text = ''
    if ($bytes) { $text = $encoding.GetString($bytes) }
    if ($lines) {
        if ($text -and -not $text.EndsWith("`n")) { $text += "`n" }
        foreach ($line in $lines) { $text += $encoding.GetString($AmUtf8.GetBytes($line)) + "`n" }
    }
    return , [byte[]]$encoding.GetBytes($text)
}

function Remove-Lines([string]$path, $lines) {
    $bytes = Read-Bytes $path
    if ($null -eq $bytes -or -not $lines) { return }
    $encoding = [System.Text.Encoding]::GetEncoding(28591)
    $text = $encoding.GetString($bytes)
    foreach ($line in $lines) {
        $raw = $encoding.GetString($AmUtf8.GetBytes($line))
        $text = [regex]::Replace($text, '(?m)^' + [regex]::Escape($raw) + '\r?(\n|\z)', '')
    }
    [System.IO.File]::WriteAllBytes($path, $encoding.GetBytes($text))
}

# ---------- publish ----------

# Points the hooks and the MCP server of one folder at a new .exe. Used by publish.ps1.
function Update-Project([string]$directory, [string]$exe, $entry) {
    $settings = Join-Path $directory '.claude\settings.local.json'
    if (Test-Path -LiteralPath $settings) {
        # A text replacement, so the rest of the file keeps its format.
        $encoding = [System.Text.Encoding]::GetEncoding(28591)
        $text = $encoding.GetString([System.IO.File]::ReadAllBytes($settings))
        $jsonExe = $encoding.GetString($AmUtf8.GetBytes($exe.Replace('\', '\\')))
        $pattern = '("command"\s*:\s*")[^"]*AttemptMemory\.Server\.exe(")'
        $count = [regex]::Matches($text, $pattern).Count
        $text = [regex]::Replace($text, $pattern, { param($m) $m.Groups[1].Value + $jsonExe + $m.Groups[2].Value })
        $new = $encoding.GetBytes($text)
        if ($entry -and $entry.settings.restorable -and
            (ConvertTo-Base64 (Read-Bytes $settings)) -ceq $entry.settings.after) {
            $entry.settings.after = ConvertTo-Base64 $new
        }
        [System.IO.File]::WriteAllBytes($settings, $new)
        Write-Host "Updated $count hook command(s) in $settings"
        if ($count -lt 3) { Write-Host "warning: expected 3 hook commands (UserPromptSubmit, PostToolUseFailure and Stop); run scripts/install.ps1 -Project `"$directory`"." -ForegroundColor Yellow }
    }
    else {
        Write-Host "warning: $settings does not exist; run scripts/install.ps1 -Project `"$directory`"." -ForegroundColor Yellow
    }

    if (Get-ClaudePath) {
        $failure = Register-Mcp $exe $directory
        if (-not $failure) {
            Write-Host "Registered the MCP server 'attempts' (local scope) for $directory"
            return
        }
        Write-Host "claude mcp add failed: $failure" -ForegroundColor Red
    }
    else {
        Write-Host "claude was not found." -ForegroundColor Yellow
    }
    Write-Host "Run these from $directory, in Git Bash, cmd or PowerShell 7:"
    Write-Host 'claude mcp remove attempts -s local'
    Write-Host ('claude ' + (Get-McpAddArguments $exe $directory))
}

# Updates every folder in projects.json, plus $alsoUpdate. Returns the folders visited.
function Update-AllProjects([string]$exe, [string]$alsoUpdate) {
    $entries = @(Read-Projects)
    $done = @()
    if ($alsoUpdate -and -not ($entries | Where-Object { $_.path -eq $alsoUpdate })) {
        Update-Project $alsoUpdate $exe $null
        $done += $alsoUpdate
    }
    foreach ($entry in $entries) {
        if (-not (Test-Path -LiteralPath $entry.path)) {
            Write-Host "warning: skipped $($entry.path): the folder does not exist." -ForegroundColor Yellow
            continue
        }
        # One project that cannot be updated must not stop the others.
        try { Update-Project $entry.path $exe $entry }
        catch { Write-Host "warning: could not update $($entry.path): $($_.Exception.Message)" -ForegroundColor Yellow }
        $done += $entry.path
    }
    if ($entries.Count -gt 0) { Save-Projects $entries }
    $script:AmUpdated = $done
}
