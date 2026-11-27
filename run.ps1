# Launches ElexonConsole in a maximised Windows Terminal window when `wt` is available (-Fullscreen for true
# full screen); otherwise runs in the current console, which maximises itself under conhost.
param([switch]$Fullscreen, [Parameter(ValueFromRemainingArguments = $true)][string[]]$AppArgs)
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $here 'ElexonConsole\ElexonConsole.csproj'
$run = @('dotnet', 'run', '-c', 'Release', '--project', $proj, '--') + $AppArgs
if (Get-Command wt -ErrorAction SilentlyContinue) {
    $mode = if ($Fullscreen) { '--fullscreen' } else { '--maximized' }
    Start-Process wt -ArgumentList (@($mode, '-d', $here) + $run)
} else {
    & $run[0] $run[1..($run.Length - 1)]
}
