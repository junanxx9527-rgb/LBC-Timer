& (Join-Path $PSScriptRoot 'build.ps1')
if ($Host.Name -eq 'ConsoleHost') {
    Write-Host 'Press Enter to close this window...'
    [void](Read-Host)
}
