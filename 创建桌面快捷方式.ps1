$ErrorActionPreference = 'Stop'

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$executable = Join-Path $projectDir 'dist\LBC Timer.exe'
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$shortcutPath = Join-Path $desktop 'LBC 时间账本.lnk'

if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw '未找到 dist\LBC Timer.exe，请先运行“构建工具.ps1”。'
}
if (-not (Test-Path -LiteralPath $desktop -PathType Container)) {
    throw "Windows 桌面目录不存在：$desktop"
}

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $executable
$shortcut.WorkingDirectory = $projectDir
$shortcut.IconLocation = "$executable,0"
$shortcut.Description = '打开 LBC Timer 时间记录与数据分析界面'
$shortcut.Save()

Write-Host "桌面快捷方式已创建：$shortcutPath" -ForegroundColor Green
