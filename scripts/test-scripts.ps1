# Tests install.ps1, uninstall.ps1 and the project updates of publish.ps1.
# Needs claude and git in PATH. Uses a temporary user profile and Claude configuration,
# so your projects.json, published servers and MCP servers are not touched.
# Run: powershell -ExecutionPolicy Bypass -File scripts/test-scripts.ps1
$ErrorActionPreference = 'Stop'

$sandbox = Join-Path ([System.IO.Path]::GetTempPath()) ('attemptmemory-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$oldProfile = $env:USERPROFILE
$oldConfig = $env:CLAUDE_CONFIG_DIR
$env:USERPROFILE = Join-Path $sandbox 'home'
$env:CLAUDE_CONFIG_DIR = Join-Path $sandbox 'claude'
New-Item -ItemType Directory -Force $env:USERPROFILE, $env:CLAUDE_CONFIG_DIR | Out-Null

. (Join-Path $PSScriptRoot 'common.ps1')

$fakeExe = Join-Path $AmServerRoot 'aaaaaaa-20200101000000\AttemptMemory.Server.exe'
New-Item -ItemType Directory -Force (Split-Path $fakeExe) | Out-Null
[System.IO.File]::WriteAllText($fakeExe, 'not a program')

$script:failures = 0
$script:output = ''

function Assert([bool]$condition, [string]$message) {
    if (-not $condition) {
        $script:failures++
        Write-Host "  FAIL: $message" -ForegroundColor Red
    }
}

function Run-Script([string]$name, [string]$folder) {
    $script:output = (& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot $name) -Project $folder | Out-String)
    return $LASTEXITCODE
}

function New-Folder([string]$name, [switch]$Git) {
    $folder = Join-Path $sandbox $name
    New-Item -ItemType Directory -Force $folder | Out-Null
    if ($Git) { & git init -q $folder }
    return $folder
}

function Write-File([string]$path, [string]$text, [bool]$bom = $false) {
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    [System.IO.File]::WriteAllText($path, $text, (New-Object System.Text.UTF8Encoding $bom))
}

function Get-Snapshot([string]$folder) {
    $files = '.claude\settings.local.json', 'CLAUDE.md', 'CLAUDE.local.md', '.git\info\exclude'
    return ($files | ForEach-Object { "$_=" + (ConvertTo-Base64 (Read-Bytes (Join-Path $folder $_))) }) -join ';'
}

function Count-Text([string]$path, [string]$text) {
    return [regex]::Matches([System.IO.File]::ReadAllText($path), [regex]::Escape($text)).Count
}

$otherHooks = @'
{
    "permissions": { "allow": ["Bash(dotnet test:*)"] },
    "env": { "NOTE": "a <b> & 'c' \"d\" \\ e" },
    "hooks": {
        "PostToolUse": [ { "matcher": "Edit", "hooks": [ { "type": "command", "command": "format.cmd" } ] } ],
        "Stop": [ { "hooks": [ { "type": "command", "command": "notify.cmd", "args": ["only-one"] } ] } ]
    }
}
'@

function Test-Case([string]$name, [scriptblock]$body) {
    Write-Host $name
    try { & $body }
    catch { Assert $false "$($_.Exception.Message) at $($_.InvocationInfo.PositionMessage)" }
}

try {
    Test-Case 'the rule is the one in CLAUDE.md' {
        $md = [System.IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot) 'CLAUDE.md'))
        Assert (Test-HasRule $md) 'the rule in common.ps1 differs from CLAUDE.md'
    }

    Test-Case 'installing twice duplicates nothing' {
        $p = New-Folder 'twice' -Git
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "first install failed: $script:output"
        $first = Get-Snapshot $p
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "second install failed: $script:output"
        Assert ((Get-Snapshot $p) -ceq $first) 'the second install changed a file'
        Assert ($script:output.Contains("Open a new session in $p to load it.")) 'closing message missing'
        $settings = Read-Settings (Join-Path $p '.claude\settings.local.json')
        Assert (@($settings.hooks.Stop).Count -eq 1) 'Stop hook duplicated'
        Assert (@($settings.hooks.PostToolUseFailure).Count -eq 1) 'PostToolUseFailure hook duplicated'
        Assert (@($settings.hooks.UserPromptSubmit).Count -eq 1) 'UserPromptSubmit hook missing or duplicated'
        Assert ((Count-Text (Join-Path $p 'CLAUDE.local.md') $AmStart) -eq 1) 'CLAUDE.local.md block duplicated'
        Assert (-not (Test-Path (Join-Path $p 'CLAUDE.md'))) 'CLAUDE.md was created'
        Assert ((Count-Text (Join-Path $p '.git\info\exclude') '.attempts/') -eq 1) 'exclude line duplicated'
        Assert ((Count-Text (Join-Path $p '.git\info\exclude') 'CLAUDE.local.md') -eq 1) 'CLAUDE.local.md not excluded, or excluded twice'
        $status = & git -C $p status --porcelain --untracked-files=all
        Assert (-not $status) "git sees what the install wrote: $status"
        Assert (@(Read-Projects | Where-Object { $_.path -eq $p }).Count -eq 1) 'project listed twice'
        Assert ((Get-LocalMcpCommand $p) -eq $fakeExe) 'MCP server not registered'
        Assert (-not (Test-Path (Join-Path $p '.gitignore'))) '.gitignore was created'
    }

    Test-Case 'uninstall leaves files as they were, and keeps .attempts' {
        $p = New-Folder 'restore' -Git
        # Unusual formats on purpose: BOM, LF only, no final newline, non-ASCII text.
        Write-File (Join-Path $p '.claude\settings.local.json') "{`"env`":{`"A`":`"1`"}}" $true
        Write-File (Join-Path $p 'CLAUDE.md') ("# Reglas`n`n- Compilaci" + [char]0xF3 + 'n') $true
        Write-File (Join-Path $p '.attempts\records\one.json') '{}'
        $before = Get-Snapshot $p
        $md = ConvertTo-Base64 (Read-Bytes (Join-Path $p 'CLAUDE.md'))
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "second install failed: $script:output"
        Assert ((ConvertTo-Base64 (Read-Bytes (Join-Path $p 'CLAUDE.md'))) -ceq $md) 'the install changed CLAUDE.md'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ((Get-Snapshot $p) -ceq $before) 'files differ from before the install'
        Assert (Test-Path (Join-Path $p '.attempts\records\one.json')) '.attempts was deleted'
        Assert ($null -eq (Get-LocalMcpCommand $p)) 'MCP server still registered'
        Assert (-not (Read-Projects | Where-Object { $_.path -eq $p })) 'project still listed'
    }

    Test-Case 'files that did not exist are removed again' {
        $p = New-Folder 'empty' -Git
        $before = Get-Snapshot $p
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ((Get-Snapshot $p) -ceq $before) 'files differ from before the install'
        Assert (-not (Test-Path (Join-Path $p '.claude'))) '.claude folder was left behind'
    }

    Test-Case 'other hooks are kept' {
        $p = New-Folder 'hooks' -Git
        $file = Join-Path $p '.claude\settings.local.json'
        Write-File $file $otherHooks
        $before = Get-Snapshot $p
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        $settings = Read-Settings $file
        Assert (@($settings.hooks.Stop).Count -eq 2) 'Stop should hold both hooks'
        Assert ($settings.hooks.PostToolUse[0].hooks[0].command -eq 'format.cmd') 'PostToolUse hook lost'
        Assert ($settings.hooks.Stop[0].hooks[0].args -is [array]) 'a one-element array became a value'
        Assert ($settings.env.NOTE -ceq "a <b> & 'c' `"d`" \ e") 'a string value changed'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ((Get-Snapshot $p) -ceq $before) 'files differ from before the install'
    }

    Test-Case 'edits made after installing survive uninstall' {
        $p = New-Folder 'edited' -Git
        $file = Join-Path $p '.claude\settings.local.json'
        $md = Join-Path $p 'CLAUDE.local.md'
        Write-File $file $otherHooks
        Write-File $md "# Mine`r`n"
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        $settings = Read-Settings $file
        $settings | Add-Member -NotePropertyName model -NotePropertyValue 'opus'
        [System.IO.File]::WriteAllBytes($file, (ConvertTo-SettingsBytes $settings))
        [System.IO.File]::AppendAllText($md, "- added later`r`n")
        [System.IO.File]::AppendAllText((Join-Path $p '.git\info\exclude'), "mine.txt`n")
        # A second install must not forget that the user edited the files.
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "second install failed: $script:output"
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        $settings = Read-Settings $file
        Assert ($settings.model -eq 'opus') 'the added setting was lost'
        Assert (-not (Test-HasOurHooks $settings)) 'our hooks are still there'
        Assert (@($settings.hooks.Stop).Count -eq 1) 'the other Stop hook was lost'
        Assert (-not $settings.hooks.PostToolUseFailure) 'an empty event was left behind'
        Assert ([System.IO.File]::ReadAllText($md) -ceq "# Mine`r`n- added later`r`n") 'CLAUDE.local.md is wrong'
        $exclude = [System.IO.File]::ReadAllText((Join-Path $p '.git\info\exclude'))
        Assert ($exclude.Contains('mine.txt')) 'the added exclude line was lost'
        Assert (-not $exclude.Contains('.attempts/')) 'our exclude line is still there'
    }

    Test-Case 'a hand-written rule and an existing exclude line are not duplicated or removed' {
        $p = New-Folder 'manual' -Git
        Write-File (Join-Path $p 'CLAUDE.md') ("- " + ($AmRule -join "`n  ") + "`n")
        [System.IO.File]::AppendAllText((Join-Path $p '.git\info\exclude'), ".attempts/`n")
        $md = Read-Bytes (Join-Path $p 'CLAUDE.md')
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        Assert ((ConvertTo-Base64 (Read-Bytes (Join-Path $p 'CLAUDE.md'))) -ceq (ConvertTo-Base64 $md)) 'CLAUDE.md changed'
        Assert (-not (Test-Path (Join-Path $p 'CLAUDE.local.md'))) 'English next to a hand-written rule needs no CLAUDE.local.md'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ((Count-Text (Join-Path $p '.git\info\exclude') '.attempts/') -eq 1) 'the existing exclude line was removed'
    }

    Test-Case 'installing again replaces an old rule block in CLAUDE.local.md' {
        $p = New-Folder 'old-rule' -Git
        $md = Join-Path $p 'CLAUDE.local.md'
        Write-File $md "# Mine`r`n`r`n$AmStart`r`nan older rule`r`n$AmEnd`r`n- after`r`n"
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        $text = [System.IO.File]::ReadAllText($md)
        Assert ($text.Contains($AmRule[0]) -and -not $text.Contains('an older rule')) 'the old rule is still there'
        Assert ((Count-Text $md $AmStart) -eq 1 -and $text.StartsWith('# Mine') -and $text.EndsWith("- after`r`n")) 'other text changed'
    }

    Test-Case 'the block an earlier version wrote in CLAUDE.md moves to CLAUDE.local.md' {
        $p = New-Folder 'legacy' -Git
        $md = Join-Path $p 'CLAUDE.md'
        $local = Join-Path $p 'CLAUDE.local.md'
        $legacy = "# Mine`r`n`r`n$AmStart`r`nan older rule`r`n$AmEnd`r`n- after`r`n"
        Write-File $md $legacy
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        Assert ([System.IO.File]::ReadAllText($md) -ceq "# Mine`r`n- after`r`n") "CLAUDE.md still has the block: $([System.IO.File]::ReadAllText($md))"
        Assert ([System.IO.File]::ReadAllText($local).Contains($AmRule[0])) 'the rule is not in CLAUDE.local.md'
        # An older install that is still in CLAUDE.md is removed by uninstall too.
        Write-File $md $legacy
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ([System.IO.File]::ReadAllText($md) -ceq "# Mine`r`n- after`r`n") 'uninstall left the old block in CLAUDE.md'
        Assert (-not (Test-Path $local)) 'CLAUDE.local.md was left behind'
    }

    Test-Case 'an older install recorded in projects.json is moved, and restores CLAUDE.md exactly' {
        $p = New-Folder 'legacy-record' -Git
        $md = Join-Path $p 'CLAUDE.md'
        Write-File $md "# Mine`n"
        $original = ConvertTo-Base64 (Read-Bytes $md)
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        # Rewrite the entry the way an earlier version left it: the block in CLAUDE.md, no claudeLocal.
        $entries = @(Read-Projects)
        $entry = $entries | Where-Object { $_.path -eq $p }
        Restore-TrackedFile $entry.claudeLocal (Join-Path $p 'CLAUDE.local.md') | Out-Null
        $entry.PSObject.Properties.Remove('claudeLocal')
        $old = New-FileRecord $md $false
        [System.IO.File]::WriteAllBytes($md, (Get-TextWithRule (Read-Bytes $md) 'en'))
        $old.after = ConvertTo-Base64 (Read-Bytes $md)
        $entry | Add-Member claudeMd $old
        Save-Projects $entries
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install over the old version failed: $script:output"
        Assert ((ConvertTo-Base64 (Read-Bytes $md)) -ceq $original) 'CLAUDE.md was not restored'
        Assert (Test-Path (Join-Path $p 'CLAUDE.local.md')) 'CLAUDE.local.md was not written'
        Assert (-not (Read-Projects | Where-Object { $_.path -eq $p }).PSObject.Properties['claudeMd']) 'the old record was kept'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ((ConvertTo-Base64 (Read-Bytes $md)) -ceq $original -and -not (Test-Path (Join-Path $p 'CLAUDE.local.md'))) 'files differ after uninstall'
    }

    Test-Case 'AGENTS.md is imported when there is no CLAUDE.md' {
        $p = New-Folder 'agents' -Git
        Write-File (Join-Path $p 'AGENTS.md') "# Agents`n"
        $before = Get-Snapshot $p
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        $local = [System.IO.File]::ReadAllText((Join-Path $p 'CLAUDE.local.md'))
        Assert ($local.StartsWith("$AmAgentsImport`r`n")) "CLAUDE.local.md does not start with the import: $local"
        Assert ($local.Contains($AmRule[0])) 'the rule is missing'
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "second install failed: $script:output"
        Assert ((Count-Text (Join-Path $p 'CLAUDE.local.md') $AmAgentsImport) -eq 1) 'the import was duplicated'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert ((Get-Snapshot $p) -ceq $before) 'files differ from before the install'

        $q = New-Folder 'agents-and-claude' -Git
        Write-File (Join-Path $q 'AGENTS.md') "# Agents`n"
        Write-File (Join-Path $q 'CLAUDE.md') "# Claude`n"
        Assert ((Run-Script 'install.ps1' $q) -eq 0) "install failed: $script:output"
        Assert (-not [System.IO.File]::ReadAllText((Join-Path $q 'CLAUDE.local.md')).Contains($AmAgentsImport)) 'AGENTS.md imported next to a CLAUDE.md'

        # A rule written by hand in AGENTS.md counts, since Claude Code reads it through the import.
        $r = New-Folder 'agents-rule' -Git
        Write-File (Join-Path $r 'AGENTS.md') ("- " + ($AmRule -join "`n  ") + "`n")
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'install.ps1') -Project $r -Language es | Out-Null
        $local = [System.IO.File]::ReadAllText((Join-Path $r 'CLAUDE.local.md'))
        Assert ($local.StartsWith($AmAgentsImport) -and $local.Contains('in Spanish.') -and -not $local.Contains($AmRule[0])) "wrong CLAUDE.local.md: $local"
    }

    Test-Case 'the language is saved, written in the rule, and kept' {
        $p = New-Folder 'language' -Git
        $md = Join-Path $p 'CLAUDE.local.md'
        $config = Join-Path $p '.attempts\config.json'
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        Assert ((Get-ProjectLanguage $p) -ceq 'en') 'en is not the default'
        Assert ([System.IO.File]::ReadAllText($md).Contains('in English.')) 'the rule does not name English'
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'install.ps1') -Project $p -Language es | Out-Null
        Assert ((Get-ProjectLanguage $p) -ceq 'es') 'es was not saved'
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "reinstall failed: $script:output"
        Assert ((Get-ProjectLanguage $p) -ceq 'es') 'a reinstall forgot the language'
        Assert ([System.IO.File]::ReadAllText($md).Contains('in Spanish.')) 'the rule does not name Spanish'
        Assert ((Count-Text $md $AmStart) -eq 1) 'CLAUDE.local.md block duplicated'
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'install.ps1') -Project $p -Language 'no such' | Out-Null
        Assert ($LASTEXITCODE -ne 0 -and (Get-ProjectLanguage $p) -ceq 'es') 'a bad code was accepted'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert (-not (Test-Path $config) -and -not (Test-Path $md)) 'something was left behind'
    }

    Test-Case 'next to a hand-written rule only the language is added' {
        $p = New-Folder 'manual-es' -Git
        $md = Join-Path $p 'CLAUDE.md'
        $local = Join-Path $p 'CLAUDE.local.md'
        Write-File $md ("- " + ($AmRule -join "`n  ") + "`n")
        $before = ConvertTo-Base64 (Read-Bytes $md)
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'install.ps1') -Project $p -Language es | Out-Null
        Assert ((ConvertTo-Base64 (Read-Bytes $md)) -ceq $before) 'CLAUDE.md changed'
        Assert ((Count-Text $local $AmRule[0]) -eq 0) 'the rule was duplicated in CLAUDE.local.md'
        Assert ((Count-Text $local 'in Spanish.') -eq 1) 'the language was not added'
    }

    Test-Case 'a folder without git installs with a warning' {
        $p = New-Folder 'plain folder'
        Assert ((Run-Script 'install.ps1' $p) -eq 0) "install failed: $script:output"
        Assert ($script:output.Contains('no commit and no author')) 'no warning about git'
        Assert ((Run-Script 'uninstall.ps1' $p) -eq 0) "uninstall failed: $script:output"
        Assert (@(Get-ChildItem $p -Force).Count -eq 0) 'something was left behind'
    }

    Test-Case 'two folders of one repository' {
        $repo = New-Folder 'mono' -Git
        $a = New-Folder ('mono\a ' + [char]0xF1)
        $b = New-Folder 'mono\b'
        $before = Get-Snapshot $repo
        Assert ((Run-Script 'install.ps1' $a) -eq 0) "install a failed: $script:output"
        Assert ((Run-Script 'install.ps1' $b) -eq 0) "install b failed: $script:output"
        Write-File (Join-Path $a '.attempts\x') 'x'
        $status = & git -C $repo status --porcelain --untracked-files=all
        Assert (-not ($status -match 'attempts/|settings\.local|CLAUDE\.local')) "not excluded: $status"
        Assert ((Run-Script 'uninstall.ps1' $a) -eq 0) "uninstall a failed: $script:output"
        $status = & git -C $repo status --porcelain --untracked-files=all
        Assert (-not ($status -match 'b/\.claude')) "b lost its exclude line: $status"
        Assert ((Get-LocalMcpCommand $b) -eq $fakeExe) 'b lost the MCP server'
        Assert ((Run-Script 'uninstall.ps1' $b) -eq 0) "uninstall b failed: $script:output"
        Assert ((Get-Snapshot $repo) -ceq $before) 'exclude differs from before'
        Assert ($null -eq (Get-LocalMcpCommand $repo)) 'MCP server still registered'
    }

    Test-Case 'it stops before touching anything it cannot handle' {
        $p = New-Folder 'broken' -Git
        Write-File (Join-Path $p '.claude\settings.local.json') '{ not json'
        $before = Get-Snapshot $p
        Assert ((Run-Script 'install.ps1' $p) -ne 0) 'invalid JSON was accepted'
        Assert ((Get-Snapshot $p) -ceq $before) 'files changed'
        Assert ($null -eq (Get-LocalMcpCommand $p)) 'MCP server registered'

        $q = New-Folder 'foreign' -Git
        Invoke-Claude 'mcp add attempts -s local -- other.exe' $q | Out-Null
        Assert ((Run-Script 'install.ps1' $q) -ne 0) 'a foreign MCP server was replaced'
        Assert ((Get-LocalMcpCommand $q) -eq 'other.exe') 'the foreign MCP server changed'
        Assert ((Run-Script 'uninstall.ps1' $q) -eq 0) 'uninstall of a folder not installed failed'
        Assert ((Get-LocalMcpCommand $q) -eq 'other.exe') 'uninstall removed a foreign MCP server'
    }

    Test-Case 'publishing points every installed project at the new .exe' {
        $a = New-Folder 'pub-a' -Git
        $b = New-Folder 'pub-b'
        Write-File (Join-Path $a '.claude\settings.local.json') $otherHooks
        $before = Get-Snapshot $a
        Assert ((Run-Script 'install.ps1' $a) -eq 0) "install a failed: $script:output"
        Assert ((Run-Script 'install.ps1' $b) -eq 0) "install b failed: $script:output"
        $newExe = Join-Path $AmServerRoot 'bbbbbbb-20210101000000\AttemptMemory.Server.exe'
        New-Item -ItemType Directory -Force (Split-Path $newExe) | Out-Null
        [System.IO.File]::WriteAllText($newExe, 'not a program')
        Assert ((Get-LatestServer) -eq $newExe) 'the newest version was not picked'
        Update-AllProjects $newExe $null 6> $null
        foreach ($p in $a, $b) {
            $settings = Read-Settings (Join-Path $p '.claude\settings.local.json')
            Assert ($settings.hooks.PostToolUseFailure[0].hooks[0].command -eq $newExe) "hooks not updated in $p"
            Assert ((Get-LocalMcpCommand $p) -eq $newExe) "MCP server not updated in $p"
        }
        Assert ((Run-Script 'uninstall.ps1' $a) -eq 0) "uninstall a failed: $script:output"
        Assert ((Get-Snapshot $a) -ceq $before) 'files differ from before, after a publish in between'
        Assert ((Run-Script 'uninstall.ps1' $b) -eq 0) "uninstall b failed: $script:output"
    }
}
finally {
    $env:USERPROFILE = $oldProfile
    $env:CLAUDE_CONFIG_DIR = $oldConfig
    Remove-Item -LiteralPath $sandbox -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures -gt 0) {
    Write-Host "$script:failures check(s) failed." -ForegroundColor Red
    exit 1
}
Write-Host 'All script tests passed.' -ForegroundColor Green
