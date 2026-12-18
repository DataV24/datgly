# Publishes AttemptMemory.Server (Release, framework-dependent) to its own folder:
#   %USERPROFILE%\.attemptmemory\server\<short commit>-<yyyyMMddHHmmss>\
# then tests it, points the hooks in .claude/settings.local.json and the "attempts" MCP server at it,
# and deletes older versions except the 2 newest. Claude Code can stay open: a running server keeps
# using its own folder, and a new session loads the new one.
# Run: powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\AttemptMemory.Server\AttemptMemory.Server.csproj'
$settings = Join-Path $repo '.claude\settings.local.json'
$serverRoot = Join-Path $env:USERPROFILE '.attemptmemory\server'
$utf8 = New-Object System.Text.UTF8Encoding $false

# Runs a program with an argument string (no PowerShell argument parsing, which eats "--" in 5.1).
function Invoke-Program([string]$file, [string]$arguments, [string]$stdin = $null) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $file
    $info.Arguments = $arguments
    $info.WorkingDirectory = $repo
    $info.UseShellExecute = $false
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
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
$test = Invoke-Program $exe ('--hook --project "{0}"' -f $repo) '{}'
if ($test.ExitCode -ne 0 -or $test.Stdout.Trim().Length -ne 0) {
    Remove-Item $output -Recurse -Force -ErrorAction SilentlyContinue
    Fail ("The new server failed the hook test (exit {0}, stdout '{1}', stderr '{2}'). Nothing else was changed." -f $test.ExitCode, $test.Stdout.Trim(), $test.Stderr.Trim())
}

# 3. Point both hooks in .claude/settings.local.json at the new .exe.
$jsonExe = $exe.Replace('\', '\\')
$jsonRepo = $repo.Replace('\', '\\')
if (Test-Path $settings) {
    $text = [System.IO.File]::ReadAllText($settings)
    $pattern = '("command"\s*:\s*")[^"]*AttemptMemory\.Server\.exe(")'
    $count = [regex]::Matches($text, $pattern).Count
    $text = [regex]::Replace($text, $pattern, { param($m) $m.Groups[1].Value + $jsonExe + $m.Groups[2].Value })
    [System.IO.File]::WriteAllText($settings, $text, $utf8)
    Write-Host "Updated $count hook command(s) in $settings"
    if ($count -lt 2) { Write-Host "warning: expected 2 hook commands (PostToolUseFailure and Stop); see README, 'Consultas automaticas'." -ForegroundColor Yellow }
}
else {
    $hook = '{{ "type": "command", "command": "{0}", "args": ["--hook", "--project", "{1}"], "timeout": 5 }}' -f $jsonExe, $jsonRepo
    $text = @"
{
  "hooks": {
    "PostToolUseFailure": [
      { "matcher": "Bash|PowerShell", "hooks": [$hook] }
    ],
    "Stop": [
      { "hooks": [$hook] }
    ]
  }
}
"@
    New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
    [System.IO.File]::WriteAllText($settings, $text, $utf8)
    Write-Host "Created $settings with both hooks"
}

# 4. Register the MCP server again with the new path: same name, local scope, same arguments.
$remove = 'claude mcp remove attempts -s local'
$add = 'claude mcp add --transport stdio attempts -s local -- "{0}" --project "{1}"' -f $exe, $repo
if (Get-Command claude -ErrorAction SilentlyContinue) {
    # Through cmd so that claude.cmd shims work too and "--" reaches claude untouched.
    $r = Invoke-Program 'cmd.exe' ('/d /s /c "{0}"' -f $remove)
    if ($r.ExitCode -ne 0) { Write-Host ("note: {0}" -f ($r.Stderr + $r.Stdout).Trim()) }
    $r = Invoke-Program 'cmd.exe' ('/d /s /c "{0}"' -f $add)
    if ($r.ExitCode -ne 0) {
        Write-Host ("claude mcp add failed: {0}" -f ($r.Stderr + $r.Stdout).Trim()) -ForegroundColor Red
        Write-Host "Run it yourself from Git Bash, cmd or PowerShell 7:"
        Write-Host $add
    }
    else {
        Write-Host "Registered the MCP server 'attempts' (local scope) with the new path."
    }
}
else {
    Write-Host "claude was not found. Run these two commands from Git Bash, cmd or PowerShell 7:" -ForegroundColor Yellow
    Write-Host $remove
    Write-Host $add
}

# 5. Delete older versions, keeping the 2 newest. A version in use (an open session's server) is skipped.
$old = Get-ChildItem $serverRoot -Directory | Sort-Object CreationTimeUtc -Descending | Select-Object -Skip 2
foreach ($dir in $old) {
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
