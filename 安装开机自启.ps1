$ErrorActionPreference = 'Stop'
$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$executable = Join-Path $projectDir 'dist\LBC Timer.exe'
if (-not (Test-Path -LiteralPath $executable)) {
    throw 'dist\LBC Timer.exe was not found. Run build.ps1 first.'
}
$startupDir = [Environment]::GetFolderPath('Startup')
$shortcutPath = Join-Path $startupDir 'LBC Timer.lnk'
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $executable
$shortcut.Arguments = '--background'
$shortcut.WorkingDirectory = $projectDir
$shortcut.Description = 'Start LBC Timer automatically after sign-in'
$shortcut.Save()
Write-Host "Autostart shortcut installed: $shortcutPath" -ForegroundColor Green
