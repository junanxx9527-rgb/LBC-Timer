$ErrorActionPreference = 'Stop'
$shortcutPath = Join-Path ([Environment]::GetFolderPath('Startup')) 'LBC Timer.lnk'
if (Test-Path -LiteralPath $shortcutPath) {
    Remove-Item -LiteralPath $shortcutPath
    Write-Host 'LBC Timer autostart shortcut removed.' -ForegroundColor Green
} else {
    Write-Host 'LBC Timer autostart shortcut was not found.'
}
