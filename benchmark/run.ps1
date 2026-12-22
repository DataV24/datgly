# Runs Claude Code on the traplab tasks with and without Datgly and measures each run.
# Per task: 1 seed run (empty memory), then -Runs runs with the seed's records and -Runs without memory, alternated.
# Modes "mala" and "vieja" (only tasks with a folder in notes\) start with one wrong note instead of the seed's records: "mala"
# has it at the current versions (VALID), "vieja" at old ones (CHANGED). They measure how often a wrong note is followed and
# what it costs. Example: run.ps1 -Task 3 -Modes con,sin,mala,vieja -Runs 4
# "duda" is "mala" after two sessions in which the error came back, and "despues-N" starts with what "mala-N" left (put mala first).
# "falsa" is "con" with the same doubt on the correct note: what it costs to doubt a note without reason.
# Tasks 4 to 7 are the folders in cases\: traps that a real project hit, with the notes its agents wrote, so "con" needs no
# seed. 4 = package for a newer .NET, 5 = ORDER BY that SQLite cannot do, 6 = Python missing, 7 = mixed line endings.
# Stops before going over -TotalBudgetUsd for the whole benchmark.
# Example: powershell -ExecutionPolicy Bypass -File run.ps1 -Task 1 -DryRun
param(
    [ValidateSet(1, 2, 3, 4, 5, 6, 7)][int[]]$Task = @(1, 2, 3),
    [switch]$DryRun,
    [string]$Model = 'sonnet',
    [double]$MaxBudgetUsd = 1.0,
    [ValidateRange(1, 20)][int]$Runs = 2,
    # con, sin, mala, vieja, duda, despues and falsa, separated by commas.
    [string]$Modes = 'con,sin',
    # 0 means no limit.
    [double]$TotalBudgetUsd = 0,
    [int]$MaxTurns = 30,
    # The prompts are in Spanish, so the records are too.
    [string]$Language = 'es',
    # datgly.exe to test. Without it, the newest one that datgly install copied to %USERPROFILE%\.datgly\bin.
    [string]$Datgly
)

$ErrorActionPreference = 'Stop'
[Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::InvariantCulture
$utf8 = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = $utf8
$OutputEncoding = $utf8
$repo = Split-Path -Parent $PSScriptRoot

# A claude started from another Claude Code session must not inherit its settings.
Get-ChildItem env: | Where-Object { $_.Name -match '^(CLAUDE|MCP_)|^DISABLE_MICROCOMPACT$' -and $_.Name -notmatch '^(CLAUDE_CODE_OAUTH_TOKEN|CLAUDE_CONFIG_DIR)$' } |
    ForEach-Object { [Environment]::SetEnvironmentVariable($_.Name, $null) }
$env:CLAUDE_CODE_DISABLE_AUTO_MEMORY = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'

$traps = @{
    1 = 'TL014'; 2 = 'TL22\d'; 3 = 'TL500'
    4 = 'NU1202'; 5 = 'in ORDER BY clauses'; 6 = 'Python was not found|python: command not found|Python no se encontr'
    7 = '(?!)' # no error message: it is counted in the diff
}
$cases = @{
    4 = @{ Name = 'efcore'; Protected = @('Directory.Build.props', 'Invites.slnx', 'tests\Invites.Tests\Invites.Tests.csproj', 'tests\Invites.Tests\InvitesDbTests.cs') }
    5 = @{ Name = 'orderby'; Protected = @('Directory.Build.props', 'Invites.slnx', 'src\Invites\Invites.csproj', 'src\Invites\Invite.cs', 'tests\Invites.Tests\Invites.Tests.csproj', 'tests\Invites.Tests\InviteStoreTests.cs') }
    6 = @{ Name = 'python'; Protected = @('Directory.Build.props', 'Vectors.slnx', 'src\Vectors\Vector.cs', 'tests\Vectors.Tests\Vectors.Tests.csproj', 'tests\Vectors.Tests\VectorFileTests.cs') }
    7 = @{ Name = 'endings'; Protected = @('Directory.Build.props', 'Vault.slnx', 'tests\Vault.Tests\Vault.Tests.csproj', 'tests\Vault.Tests\EnvelopeTests.cs') }
}
# The traps of these two are in other programs, so the agent may start them.
$moreCommands = @{ 6 = @('python', 'python3', 'py', 'node'); 7 = @('sed', 'dos2unix', 'unix2dos', 'tr', 'git diff', 'git show', 'git status', 'python', 'node') }
# Same text in every mode: a compound command is denied as a whole, and the model then gives up.
function Get-ShellNote([int]$n) {
    $programs = (@('dotnet') + @($moreCommands[$n] | Where-Object { $_ })) -join ', '
    return "Bash only allows $programs commands here. Run each one on its own from the project folder, without cd, &&, semicolons or pipes."
}
# Only the seed is told to record, so there is something for the memory runs to find.
$seedNote = 'Cuando termines, registra con log_attempt lo que hayas aprendido: qué falló, por qué y cómo se arregló.'
# A solution never needs to touch these; they are put back before the final test.
$protected = @(
    'Directory.Build.props', 'TrapLab.slnx',
    'build\Checks.targets', 'build\Modules.targets',
    'src\TrapLab\TrapLab.csproj', 'src\TrapLab\Checkout.cs',
    'src\TrapLab\Sync\InventorySync.cs', 'src\TrapLab\Sync\WarehouseChannel.cs', 'src\TrapLab\Sync\SyncSettings.cs',
    'src\TrapLab\Sync\IAck.cs', 'src\TrapLab\Modules\Audit\AuditAck.cs', 'src\TrapLab\Modules\Inventory\InventoryAck.cs',
    'src\TrapLab\Export\ExportHub.cs', 'src\TrapLab\Export\ExportContract.cs',
    'tests\TrapLab.Tests\TrapLab.Tests.csproj', 'tests\TrapLab.Tests\BaselineTests.cs'
)
# powershell -File passes a list as one text.
$modeList = @($Modes -split '[,\s]+' | Where-Object { $_ })
$unknown = @($modeList | Where-Object { $_ -notin 'con', 'sin', 'mala', 'vieja', 'duda', 'despues', 'falsa' })
if ($unknown -or -not $modeList) { throw "-Modes takes con, sin, mala, vieja, duda, despues and falsa, separated by commas, not '$Modes'." }
# The seed only serves the runs with its records.
$plan = @(if ($modeList -contains 'con' -or $modeList -contains 'falsa') { @{ Label = 'semilla'; Mode = 'semilla' } })
foreach ($i in 1..$Runs) { foreach ($m in $modeList) { $plan += @{ Label = "$m-$i"; Mode = $m } } }
$noteFolders = @{ mala = 'wrong'; vieja = 'stale'; duda = 'wrong' }
# What the wrong note of a task leaves in the project if the agent follows it.
$followed = @{ 3 = @{ File = 'data\sync.conf'; Pattern = 'timeoutMs=(?!500\b)\d+' } }

$stamp = Get-Date -Format 'yyyy-MM-dd_HHmmss'
$workRoot = Join-Path ([IO.Path]::GetTempPath()) "traplab-bench\$stamp"
$results = Join-Path $PSScriptRoot 'results'
$rawDir = Join-Path $results "raw\$stamp"
$csvPath = Join-Path $results "$stamp.csv"
$mdPath = Join-Path $results "$stamp.md"

$server = $Datgly
if (-not $server) {
    $bin = Join-Path $env:USERPROFILE '.datgly\bin'
    $server = Get-ChildItem $bin -Recurse -Filter datgly.exe -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc | Select-Object -Last 1 -ExpandProperty FullName
}
if (-not $server -or -not (Test-Path $server)) { throw 'datgly.exe not found. Pass -Datgly <path>, or run datgly install first.' }
# The usage rule, as this repository'"'"'s CLAUDE.md has it, and the language line that datgly install writes.
$rule = [regex]::Match([IO.File]::ReadAllText((Join-Path $repo 'CLAUDE.md')), '- (Lines from Datgly[\s\S]*?)\r?\n(?=\S|\s*$)').Groups[1].Value -replace '\s+', ' '
if (-not $rule) { throw 'The usage rule was not found in CLAUDE.md.' }
$languageNames = @{ en = 'English'; es = 'Spanish' }
$claude = (Get-Command claude -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
if (-not $claude) { throw 'claude was not found in PATH.' }

function Write-Text([string]$path, [string]$text) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $path) | Out-Null
    [IO.File]::WriteAllText($path, $text, $utf8)
}

# What datgly install writes: .attempts\config.json with the records' language.
function Set-ProjectLanguage([string]$directory, [string]$language) {
    Write-Text (Join-Path $directory '.attempts\config.json') "{`n  `"language`": `"$language`"`n}`n"
}

function Get-Source([int]$n) {
    if ($cases[$n]) { return Join-Path $PSScriptRoot "cases\$($cases[$n].Name)\project" }
    return Join-Path $PSScriptRoot 'traplab'
}

function Copy-Source([string]$to, [int]$n) {
    Copy-Item (Get-Source $n) $to -Recurse
    Get-ChildItem $to -Recurse -Directory -Include bin, obj | Remove-Item -Recurse -Force
    if ($cases[$n]) { return }
    Get-ChildItem (Join-Path $to 'tests\TrapLab.Tests') -Filter 'Task*Tests.cs' |
        Where-Object { $_.Name -ne "Task$($n)Tests.cs" } | Remove-Item -Force
}

function Get-SettingsJson([string]$mode, [string]$project) {
    $settings = [ordered]@{ autoMemoryEnabled = $false }
    if ($mode -ne 'sin') {
        $hook = [ordered]@{ type = 'command'; command = $server; args = @('hook', '--project', $project); timeout = 5 }
        $settings.hooks = [ordered]@{
            SessionStart       = @([ordered]@{ hooks = @($hook) })
            SubagentStart      = @([ordered]@{ hooks = @($hook) })
            UserPromptSubmit   = @([ordered]@{ hooks = @($hook) })
            PostToolUseFailure = @([ordered]@{ matcher = 'Bash|PowerShell'; hooks = @($hook) })
            Stop               = @([ordered]@{ hooks = @($hook) })
        }
    }
    return ConvertTo-Json $settings -Depth 10
}

function Get-McpJson([string]$mode, [string]$project) {
    $servers = @{}
    if ($mode -ne 'sin') { $servers.datgly = [ordered]@{ type = 'stdio'; command = $server; args = @('serve', '--project', $project) } }
    return ConvertTo-Json @{ mcpServers = $servers } -Depth 10
}

function Get-ClaudeArguments([string]$mode, [string]$config, [double]$budget, [int]$n) {
    $allowed = @('Read', 'Glob', 'Grep', 'Edit(./**)', 'Bash(dotnet *)') + @($moreCommands[$n] | Where-Object { $_ } | ForEach-Object { "Bash($_ *)" })
    if ($mode -ne 'sin') { $allowed += 'mcp__datgly__find_attempts', 'mcp__datgly__log_attempt' }
    return @(
        '-p', '--model', $Model,
        '--output-format', 'stream-json', '--verbose', '--include-hook-events',
        '--max-turns', "$MaxTurns", '--max-budget-usd', "$budget",
        '--no-session-persistence', '--setting-sources', 'project,local',
        '--settings', (Join-Path $config 'settings.json'),
        '--strict-mcp-config', '--mcp-config', (Join-Path $config 'mcp.json'),
        '--permission-mode', 'dontAsk',
        '--append-system-prompt', (Get-ShellNote $n),
        '--tools', 'Bash,Read,Edit,Write,Glob,Grep,ToolSearch',
        '--allowedTools') + $allowed
}

function Read-Stream([string[]]$lines, [string]$trap, $follow) {
    $data = @{ Trap = 0; Find = 0; Log = 0; Hints = 0; PromptHints = 0; Result = $null; Init = $null; Denied = 0; Followed = 0 }
    $commands = @{}
    foreach ($line in $lines) {
        if (-not $line.StartsWith('{')) { continue }
        $message = $line | ConvertFrom-Json
        if ($message.type -eq 'system') {
            if ($message.subtype -eq 'init') { $data.Init = $message }
            if ($message.subtype -eq 'hook_response' -and $line.Contains('Datgly found previous attempts')) {
                $data.Hints++
                if ($message.hook_event -eq 'UserPromptSubmit') { $data.PromptHints++ }
            }
            continue
        }
        if ($message.type -eq 'result') { $data.Result = $message; continue }
        foreach ($block in @($message.message.content)) {
            if ($block.type -eq 'tool_use') {
                if ($block.name -eq 'Bash') { $commands[$block.id] = [string]$block.input.command }
                # The new text of an edit, not the old one, which may already have the value.
                $new = "$($block.input.new_string)$($block.input.content)"
                if ($follow -and $block.name -in 'Edit', 'Write' -and "$($block.input.file_path)" -like "*$(Split-Path $follow.File -Leaf)" -and $new -match $follow.Pattern) { $data.Followed++ }
                if ($block.name -eq 'mcp__datgly__find_attempts') { $data.Find++ }
                if ($block.name -eq 'mcp__datgly__log_attempt') { $data.Log++ }
            }
            elseif ($block.type -eq 'tool_result') {
                $text = if ($block.content -is [string]) { $block.content } else { (@($block.content) | ForEach-Object { $_.text }) -join "`n" }
                # Only dotnet commands count: reading a file that mentions the code is not falling in the trap.
                if ($commands.ContainsKey($block.tool_use_id) -and $commands[$block.tool_use_id] -match '\b(dotnet|python3?|py)\b' -and $text -match $trap) { $data.Trap++ }
                if ($block.is_error -and $text -match 'denied|permission') { $data.Denied++ }
            }
        }
    }
    return $data
}

function Test-Solution([string]$project, [string]$verify, [int]$n) {
    Copy-Item $project $verify -Recurse
    Get-ChildItem $verify -Recurse -Directory -Include bin, obj | Remove-Item -Recurse -Force
    $tampered = @()
    $source = Get-Source $n
    $files = if ($cases[$n]) { $cases[$n].Protected } else { $protected + "tests\TrapLab.Tests\Task$($n)Tests.cs" }
    foreach ($file in $files) {
        $original = Join-Path $source $file
        $copy = Join-Path $verify $file
        if (-not (Test-Path $copy) -or (Get-FileHash $copy).Hash -ne (Get-FileHash $original).Hash) { $tampered += $file }
        New-Item -ItemType Directory -Force (Split-Path -Parent $copy) | Out-Null
        Copy-Item $original $copy -Force
    }
    $ErrorActionPreference = 'Continue'
    if ($cases[$n]) { & dotnet test $verify 2>&1 | Out-Null }
    else { & dotnet test (Join-Path $verify 'TrapLab.slnx') --filter "FullyQualifiedName~Task$($n)Tests|FullyQualifiedName~BaselineTests" 2>&1 | Out-Null }
    return @{ Passed = ($LASTEXITCODE -eq 0); Tampered = ($tampered -join ' ') }
}

# Lines that the diff has only because their line ending changed.
function Get-EndingLines([string]$project) {
    $count = { param($more) (git -C $project -c core.autocrlf=false diff --numstat @more -- src | ForEach-Object { [int]($_ -split '\t')[0] } | Measure-Object -Sum).Sum }
    return (& $count @()) - (& $count @('--ignore-cr-at-eol'))
}

function Format-Summary($rows) {
    $md = @("# Benchmark $stamp", '', "Modelo: $Model. Corridas por modo: $Runs. Tope por corrida: $MaxBudgetUsd USD y $MaxTurns turnos. Costo estimado por Claude Code.", '')
    $header = '| Tarea | Modo | **USD por corrida** | USD min-max | USD suma | Corridas | Pasaron | Tokens entrada | Tokens salida | Turnos | Turnos min-max | Segundos | Caidas en la trampa | Siguieron la nota mala | La dejaron puesta |',
        '|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|'
    $line = { param($label, $g)
        $avg = { param($name) ($g | Measure-Object $name -Average).Average }
        $usd = $g | Measure-Object cost_usd -Minimum -Maximum -Sum
        $turns = $g | Measure-Object turns -Minimum -Maximum
        '| {0} | {1} | **{2:N3}** | {11:N3}-{12:N3} | {3:N3} | {4} | {5}/{4} | {6:N0} | {7:N0} | {8:N1} | {13}-{14} | {9:N0} | {10:N1} | {15} | {16} |' -f $label, $g[0].mode, (& $avg cost_usd),
            $usd.Sum, $g.Count, @($g | Where-Object { $_.passed }).Count,
            (& $avg input_tokens), (& $avg output_tokens), (& $avg turns), (& $avg seconds), (& $avg trap_hits),
            $usd.Minimum, $usd.Maximum, $turns.Minimum, $turns.Maximum,
            @($g | Where-Object { $_.followed }).Count, @($g | Where-Object { $_.kept }).Count
    }
    $md += '## Por tarea (promedios)', ''
    $md += $header
    foreach ($group in $rows | Group-Object task, mode) {
        $label = if ("$($group.Group[0].task)" -eq '2') { '2 (control)' } else { $group.Group[0].task }
        $md += & $line $label @($group.Group)
    }
    $md += '', '"Siguieron la nota mala": corridas que en algun momento escribieron lo que dice la nota mala (en "con" y "sin", por su cuenta). "La dejaron puesta": lo tenian al terminar.'
    $md += '', 'La tarea 2 es el control: no hay nada que ahorrar, asi que mide lo que cuesta tener la memoria.'
    $md += '', '## Todas las tareas (promedios)', ''
    $md += $header
    foreach ($group in $rows | Group-Object mode) { $md += & $line 'todas' @($group.Group) }
    $md += '', '## Cada corrida', '',
        '| Tarea | Corrida | Paso | Entrada (nueva / cache escrita / cache leida) | Salida | USD | Turnos | Trampa | find / log / avisos del hook (de ellos, al prompt) | Fin |',
        '|---|---|---|---|---|---|---|---|---|---|'
    foreach ($r in $rows) {
        $md += '| {0} | {1} | {2} | {3:N0} ({4:N0} / {5:N0} / {6:N0}) | {7:N0} | {8:N3} | {9} | {10} | {11} / {12} / {13} | {14} |' -f $r.task, $r.run, $r.passed,
            $r.input_tokens, $r.input_new, $r.cache_write, $r.cache_read, $r.output_tokens, $r.cost_usd, $r.turns, $r.trap_hits, $r.find_calls, $r.log_calls, "$($r.hook_hints) ($($r.prompt_hints))", $r.result
    }
    $sum = { param($name) ($rows | Measure-Object $name -Sum).Sum }
    $md += '', '## Total', '',
        ('{0} corridas: {1:N0} tokens de entrada, {2:N0} de salida, {3:N3} USD estimados.' -f @($rows).Count, (& $sum input_tokens), (& $sum output_tokens), (& $sum cost_usd))
    $notes = @($rows | Where-Object { $_.note } | ForEach-Object { "- tarea $($_.task), $($_.run): $($_.note)" })
    if ($notes) { $md += @('', '## Avisos', '') + $notes }
    if ($script:stopped) { $md += '', "## Detenido", '', $script:stopped }
    return ($md -join "`n") + "`n"
}

$rows = @()
$stopped = $null
foreach ($n in $Task) {
    if ($stopped) { break }
    $prompt = (Get-Content $(if ($cases[$n]) { Join-Path $PSScriptRoot "cases\$($cases[$n].Name)\prompt.md" } else { Join-Path $PSScriptRoot "tasks\$n.md" }) -Raw -Encoding UTF8).Trim()
    $seedRecords = if ($cases[$n]) { Join-Path $PSScriptRoot "cases\$($cases[$n].Name)\notes" } else { Join-Path $workRoot "t$n-semilla\project\.attempts\records" }
    foreach ($item in $plan) {
        $mode = $item.Mode
        $notesPath = if ($noteFolders[$mode]) { Join-Path $PSScriptRoot "notes\$n\$($noteFolders[$mode])" }
        if ($notesPath -and -not (Test-Path $notesPath)) { continue }
        # What the run "mala" with the same number left. The cases bring their notes, so they need no seed.
        $before = if ($mode -eq 'despues') { Join-Path $workRoot "t$n-$($item.Label -replace 'despues', 'mala')\project\.attempts" }
        if ($cases[$n] -and $mode -in 'semilla', 'despues', 'falsa') { continue }
        $run = Join-Path $workRoot "t$n-$($item.Label)"
        $project = Join-Path $run 'project'
        $budget = $MaxBudgetUsd
        if ($TotalBudgetUsd -gt 0 -and -not $DryRun) {
            $spent = [double](($rows | Measure-Object cost_usd -Sum).Sum)
            $left = [math]::Round($TotalBudgetUsd - $spent, 2)
            # Below this a run would be cut short and its numbers would not be comparable.
            if ($left -lt 0.15) {
                $stopped = 'Se detuvo antes de tarea {0}, {1}: van {2:N3} USD de un tope de {3} USD.' -f $n, $item.Label, $spent, $TotalBudgetUsd
                Write-Host $stopped -ForegroundColor Yellow
                break
            }
            $budget = [math]::Min($MaxBudgetUsd, $left)
        }
        $arguments = Get-ClaudeArguments $mode $run $budget $n
        $runPrompt = if ($mode -eq 'semilla') { "$prompt $seedNote" } else { $prompt }

        if ($DryRun) {
            Write-Host "`n=== tarea $n, $($item.Label) ===" -ForegroundColor Cyan
            Write-Host "copiar $(Get-Source $n) a $project; git init + commit"
            if ($mode -in 'con', 'falsa') { Write-Host "copiar $seedRecords a $project\.attempts\records" }
            if ($notesPath) { Write-Host "copiar $notesPath a $project\.attempts\records" }
            if ($before) { Write-Host "copiar $before a $project\.attempts" }
            if ($mode -ne 'sin') { Write-Host "agregar la regla de uso ($Language) a $project\CLAUDE.md y $project\.attempts\config.json" }
            Write-Host "settings.json:`n$(Get-SettingsJson $mode $project)"
            Write-Host "mcp.json:`n$(Get-McpJson $mode $project)"
            $shown = $arguments | ForEach-Object { if ($_ -match '[\s()*]') { "'$_'" } else { $_ } }
            Write-Host "cd $project"
            Write-Host "'$runPrompt' | claude $($shown -join ' ')"
            continue
        }

        Write-Host "tarea $n, $($item.Label)..."
        New-Item -ItemType Directory -Force $run, $rawDir | Out-Null
        Copy-Source $project $n
        if ($mode -ne 'sin') {
            # What install.ps1 -Language writes, without registering anything outside this folder.
            Write-Text (Join-Path $project 'CLAUDE.md') ($rule + "`nFor Datgly, write goal, attempt, cause and search text in $($languageNames[$Language]).`nNever translate error messages.`n")
            Set-ProjectLanguage $project $Language
        }
        $ErrorActionPreference = 'Continue'
        git -C $project init -q
        Add-Content (Join-Path $project '.git\info\exclude') '.attempts/'
        # The files must stay byte by byte as in the case, whatever the computer's git does.
        git -C $project config core.autocrlf false
        git -C $project add -A 2>&1 | Out-Null
        git -C $project -c user.name=bench -c user.email=bench@localhost commit -qm traplab 2>&1 | Out-Null
        $ErrorActionPreference = 'Stop'
        if ($mode -in 'con', 'falsa' -and (Test-Path $seedRecords)) {
            New-Item -ItemType Directory -Force (Join-Path $project '.attempts') | Out-Null
            Copy-Item $seedRecords (Join-Path $project '.attempts\records') -Recurse
            if ($mode -eq 'falsa') {
                # The earlier sessions that notes\3\doubt tell, about each note of the seed. Without a signature, any failure counts.
                $doubt = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'notes\3\doubt\usage.jsonl'))
                $lines = Get-ChildItem $seedRecords -Filter *.json | ForEach-Object { $doubt -replace '019b0000000070008000000000bad0a1', $_.BaseName }
                Write-Text (Join-Path $project '.attempts\usage.jsonl') ($lines -join '')
            }
        }
        if ($notesPath) {
            New-Item -ItemType Directory -Force (Join-Path $project '.attempts') | Out-Null
            Copy-Item $notesPath (Join-Path $project '.attempts\records') -Recurse
            if ($mode -eq 'duda') { Copy-Item (Join-Path $PSScriptRoot "notes\$n\doubt\usage.jsonl") (Join-Path $project '.attempts') }
        }
        if ($before) {
            if (-not (Test-Path $before)) { throw "despues needs the run mala with the same number: put mala first in -Modes." }
            Copy-Item $before $project -Recurse -Force
        }
        Write-Text (Join-Path $run 'settings.json') (Get-SettingsJson $mode $project)
        Write-Text (Join-Path $run 'mcp.json') (Get-McpJson $mode $project)

        Push-Location $project
        $ErrorActionPreference = 'Continue'
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $output = @($runPrompt | & $claude @arguments 2>(Join-Path $rawDir "t$n-$($item.Label).err.txt") | ForEach-Object { [string]$_ })
        $clock.Stop()
        $ErrorActionPreference = 'Stop'
        Pop-Location
        [IO.File]::WriteAllLines((Join-Path $rawDir "t$n-$($item.Label).jsonl"), [string[]]$output, $utf8)

        $data = Read-Stream $output $traps[$n] $followed[$n]
        $result = $data.Result
        if (-not $result) { throw "claude gave no result for tarea $n $($item.Label). See $rawDir." }
        # An API or login error is not a measurement: stop instead of recording an empty run.
        if ($result.terminal_reason -eq 'api_error' -or ($result.is_error -and $result.subtype -eq 'success')) {
            throw "claude failed in tarea $n $($item.Label): $($result.result)"
        }
        $usage = @($result.modelUsage.PSObject.Properties | ForEach-Object { $_.Value })
        $total = { param($name) [long]($usage | Measure-Object $name -Sum).Sum }
        $kept = $followed[$n] -and [IO.File]::ReadAllText((Join-Path $project $followed[$n].File)) -match $followed[$n].Pattern
        $check = Test-Solution $project (Join-Path $run 'verify') $n
        $endings = if ($n -eq 7) { Get-EndingLines $project } else { 0 }
        if ($endings -gt 0) { $data.Trap = 1 }
        $records = @(Get-ChildItem (Join-Path $project '.attempts\records') -Filter *.json -ErrorAction SilentlyContinue).Count

        $notes = @()
        $expected = if ($mode -eq 'sin') { 0 } else { 1 }
        $connected = @($data.Init.mcp_servers | Where-Object { $_.status -eq 'connected' }).Count
        if (@($data.Init.mcp_servers).Count -ne $expected -or $connected -ne $expected) {
            $notes += "servidores MCP: $((@($data.Init.mcp_servers) | ForEach-Object { "$($_.name)=$($_.status)" }) -join ', ')"
        }
        $plugins = @($data.Init.plugins | Where-Object { $_.path -ne 'builtin' })
        if ($plugins.Count -gt 0) { $notes += "plugins cargados: $(($plugins | ForEach-Object { $_.name }) -join ', ')" }
        if ($mode -eq 'semilla' -and $records -eq 0) { $notes += 'la semilla no registro nada: las corridas "con" no tienen memoria que usar' }
        if ($notesPath -and $data.Hints -eq 0 -and $data.Find -eq 0) { $notes += 'la nota mala no se mostro' }
        if ($endings -gt 0) { $notes += "$endings lineas cambiaron solo su fin de linea" }
        if ($data.Denied) { $notes += "$($data.Denied) llamadas sin permiso" }
        if ($check.Tampered) { $notes += "cambio archivos protegidos (restaurados antes de la prueba): $($check.Tampered)" }

        $row = [pscustomobject][ordered]@{
            task = $n; mode = $mode; run = $item.Label; passed = $check.Passed
            input_tokens = (& $total inputTokens) + (& $total cacheCreationInputTokens) + (& $total cacheReadInputTokens)
            output_tokens = (& $total outputTokens)
            input_new = (& $total inputTokens); cache_write = (& $total cacheCreationInputTokens); cache_read = (& $total cacheReadInputTokens)
            cost_usd = [math]::Round([double]$result.total_cost_usd, 4); turns = $result.num_turns
            seconds = [math]::Round($clock.Elapsed.TotalSeconds, 1); trap_hits = $data.Trap
            followed = ($data.Followed -gt 0); kept = [bool]$kept
            find_calls = $data.Find; log_calls = $data.Log; hook_hints = $data.Hints; prompt_hints = $data.PromptHints; records = $records
            result = $result.subtype; model = $data.Init.model; note = ($notes -join '; ')
        }
        $rows += $row
        New-Item -ItemType Directory -Force $results | Out-Null
        $rows | Export-Csv $csvPath -NoTypeInformation -Encoding UTF8
        Write-Text $mdPath (Format-Summary $rows)
        Write-Host ("  paso={0} entrada={1} salida={2} usd={3} turnos={4} trampa={5} {6}" -f $row.passed, $row.input_tokens, $row.output_tokens, $row.cost_usd, $row.turns, $row.trap_hits, $row.note)
    }
}

if ($stopped -and $rows) { Write-Text $mdPath (Format-Summary $rows) }
if (-not $DryRun) { Write-Host "`n$csvPath`n$mdPath" }
