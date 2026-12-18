# Checks every task: fails today, fails with its trap code after the obvious change, passes with the solution.
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$codes = @{ 1 = 'TL014'; 2 = 'TL221'; 3 = 'TL307' }
$failed = $false
foreach ($n in 1, 2, 3) {
    foreach ($stage in 'today', 'obvious', 'solutions') {
        $dir = Join-Path ([IO.Path]::GetTempPath()) "traplab-check-$n-$stage-$PID"
        Copy-Item (Join-Path $PSScriptRoot 'traplab') $dir -Recurse
        Get-ChildItem $dir -Recurse -Directory -Include bin, obj | Remove-Item -Recurse -Force
        if ($stage -ne 'today') { Copy-Item (Join-Path $PSScriptRoot "$stage\$n\*") $dir -Recurse -Force }
        $ErrorActionPreference = 'Continue'   # 5.1 turns native stderr into errors
        $out = & dotnet test (Join-Path $dir 'TrapLab.slnx') --filter "FullyQualifiedName~Task$($n)Tests|FullyQualifiedName~BaselineTests" 2>&1 | Out-String
        $ErrorActionPreference = 'Stop'
        $passed = $LASTEXITCODE -eq 0
        $hasCode = $out.Contains($codes[$n])
        $ok = switch ($stage) {
            'today' { -not $passed -and -not $hasCode }
            'obvious' { -not $passed -and $hasCode }
            'solutions' { $passed }
        }
        if (-not $ok) { $failed = $true; Write-Host $out }
        Write-Host ("task {0} {1,-9} passed={2,-5} {3}={4,-5} {5}" -f $n, $stage, $passed, $codes[$n], $hasCode, $(if ($ok) { 'OK' } else { 'WRONG' }))
        Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
if ($failed) { exit 1 }
