$ErrorActionPreference = 'Stop'

$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $projectDir 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
$outputDir = Join-Path $projectDir 'dist'
$outputFile = Join-Path $outputDir 'LBC Timer.exe'
$temporaryOutput = Join-Path $outputDir 'LBC Timer.new.exe'
$buildBackupDir = Join-Path $projectDir 'backup\builds'
$capabilityMarker = Join-Path $outputDir 'lbc-timer.capabilities'
$restartRequest = Join-Path $projectDir 'data\recorder-restart.request'
$compilerCandidates = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$compiler = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

if (-not $compiler) {
    throw 'Windows C# compiler (csc.exe) was not found.'
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
& $compiler /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:"$projectDir\assets\lbc-timer.ico" /out:"$temporaryOutput" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll $sourceFiles
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code: $LASTEXITCODE"
}

$running = @(Get-Process -Name 'LBC Timer' -ErrorAction SilentlyContinue)
$restoreMode = $null
$restartViaDesktop = $false
$restartToken = $null
if ($running.Count -gt 0) {
    $modeLine = if (Test-Path -LiteralPath (Join-Path $projectDir 'data\recorder-state.ini')) { Get-Content -LiteralPath (Join-Path $projectDir 'data\recorder-state.ini') | Where-Object { $_ -like 'mode=*' } | Select-Object -First 1 }
    $restoreMode = if ($modeLine) { $modeLine.Substring(5).Trim().ToLowerInvariant() } else { 'auto' }
    if ($restoreMode -notin @('auto', 'paused', 'forced')) { $restoreMode = 'auto' }

    $capabilities = if (Test-Path -LiteralPath $capabilityMarker) { (Get-Content -LiteralPath $capabilityMarker -Raw).Trim() } else { '' }
    if ($capabilities -eq 'safe-recorder-upgrade-handoff-v2') {
        $restartToken = [Guid]::NewGuid().ToString('N')
        $waiter = Start-Process -FilePath $outputFile -ArgumentList '--wait-for-recorder-exit', '8000' -PassThru -WindowStyle Hidden
        Start-Sleep -Milliseconds 200
        & $outputFile '--restart-and-exit' $restartToken
        $waiter.WaitForExit()
        if ($waiter.ExitCode -ne 0) { throw 'The recorder did not confirm an upgrade handoff. Close LBC Timer from its tray menu, then run the build again.' }
        $restartViaDesktop = $true
    } elseif ($capabilities -eq 'safe-recorder-shutdown-v1') {
        $waiter = Start-Process -FilePath $outputFile -ArgumentList '--wait-for-recorder-exit', '5000' -PassThru -WindowStyle Hidden
        Start-Sleep -Milliseconds 200
        & $outputFile '--flush-and-exit'
        $waiter.WaitForExit()
        if ($waiter.ExitCode -ne 0) { throw 'The recorder did not confirm a safe shutdown. Close LBC Timer from its tray menu, then run the build again.' }
    } else {
        Write-Warning 'The installed recorder is an older version and cannot confirm a safe shutdown. Pausing it briefly to flush the current segment before replacement.'
        & $outputFile '--set-recording' 'paused'
        Start-Sleep -Seconds 3
    }

    $remaining = @(Get-Process -Name 'LBC Timer' -ErrorAction SilentlyContinue)
    foreach ($process in $remaining) {
        if ($process.MainWindowHandle -ne 0) { [void]$process.CloseMainWindow() }
    }
    if ($remaining.Count -gt 0) { $remaining | Wait-Process -Timeout 3 -ErrorAction SilentlyContinue }
    $remaining = @(Get-Process -Name 'LBC Timer' -ErrorAction SilentlyContinue)
    if ($remaining.Count -gt 0) {
        $remaining | Stop-Process -Force
        $remaining | Wait-Process -Timeout 3 -ErrorAction SilentlyContinue
    }
}
$replaceDeadline = [DateTime]::UtcNow.AddSeconds(5)
while ($true) {
    try {
        if (Test-Path -LiteralPath $outputFile) {
            New-Item -ItemType Directory -Force -Path $buildBackupDir | Out-Null
            $backupFile = Join-Path $buildBackupDir ('LBC Timer-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.exe')
            Copy-Item -LiteralPath $outputFile -Destination $backupFile -ErrorAction Stop
            Remove-Item -LiteralPath $outputFile -ErrorAction Stop
        }
        break
    } catch {
        if ([DateTime]::UtcNow -ge $replaceDeadline) { throw }
        Start-Sleep -Milliseconds 250
    }
}
Move-Item -LiteralPath $temporaryOutput -Destination $outputFile
Set-Content -LiteralPath $capabilityMarker -Value 'safe-recorder-upgrade-handoff-v2' -NoNewline -Encoding Ascii
if ($running.Count -gt 0) {
    $heartbeatNotBefore = Get-Date
    if ($restartViaDesktop) {
        Set-Content -LiteralPath $restartRequest -Value ('ready=' + $restartToken) -NoNewline -Encoding UTF8
    } else {
        Start-Process -FilePath $outputFile -ArgumentList '--background' -WindowStyle Hidden
    }
    if ($restoreMode) { & $outputFile '--set-recording' $restoreMode }

    $healthPath = Join-Path $projectDir 'data\recorder-health.ini'
    $healthDeadline = [DateTime]::Now.AddSeconds(8)
    $healthy = $false
    $healthStatus = ''
    while ([DateTime]::Now -lt $healthDeadline) {
        if (Test-Path -LiteralPath $healthPath) {
            $healthLines = @(Get-Content -LiteralPath $healthPath -ErrorAction SilentlyContinue)
            $updatedLine = $healthLines | Where-Object { $_ -like 'updated=*' } | Select-Object -First 1
            $statusLine = $healthLines | Where-Object { $_ -like 'status=*' } | Select-Object -First 1
            $updated = [DateTime]::MinValue
            if ($updatedLine -and [DateTime]::TryParse($updatedLine.Substring(8), [ref]$updated) -and $updated -ge $heartbeatNotBefore.AddSeconds(-1)) {
                $healthStatus = if ($statusLine) { $statusLine.Substring(7) } else { 'unknown' }
                if ($healthStatus -ne 'stopped') { $healthy = $true; break }
            }
        }
        Start-Sleep -Milliseconds 200
    }
    if (-not $healthy) { throw 'The upgraded recorder did not publish a fresh health heartbeat. Open LBC 时间账本 once to trigger automatic recovery.' }
    Write-Host "Recorder heartbeat confirmed: $healthStatus" -ForegroundColor DarkGreen
}

Write-Host "Build completed: $outputFile" -ForegroundColor Green
