$ErrorActionPreference = 'Stop'
$projectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $projectDir 'build.ps1')
$app = Join-Path $projectDir 'dist\LBC Timer.exe'

function Assert-Contains([string[]]$lines, [string]$expected) {
    if (-not (($lines -join "`n").Contains($expected))) {
        throw "Expected probe output was not found: $expected"
    }
}

function Run-Probe([string]$argument) {
    $probeOutput = [IO.Path]::GetTempFileName()
    try {
        Start-Process -FilePath $app -ArgumentList $argument -Wait -NoNewWindow -RedirectStandardOutput $probeOutput
        return @(Get-Content -LiteralPath $probeOutput)
    } finally {
        Remove-Item -LiteralPath $probeOutput -ErrorAction SilentlyContinue
    }
}

$ignore = @(Run-Probe '--ignore-probe')
if ($ignore.Count -ne 4 -or $ignore[0] -notmatch 'ignored=True$' -or $ignore[1] -notmatch 'ignored=True$' -or $ignore[2] -notmatch 'ignored=True$' -or $ignore[3] -notmatch 'ignored=False$') { throw 'Ignore probe failed.' }

$classification = @(Run-Probe '--classification-probe')
if ($classification.Count -ne 5 -or $classification[1] -notmatch '^drama=.+\|.+' -or $classification[3] -notmatch '^notes=.+\|.+') { throw 'Classification probe failed.' }

$week = @(Run-Probe '--week-aggregation-probe')
Assert-Contains $week 'valid_count=1'
if ($week[1] -notmatch '\|20.+\|.+2$') { throw 'Week aggregation probe failed.' }

$categoryToggle = @(Run-Probe '--category-toggle-probe')
Assert-Contains $categoryToggle 'select_active=True select_category=True'
Assert-Contains $categoryToggle 'clear_active=False clear_empty=True'
Assert-Contains $categoryToggle 'all_active=True all_empty=True'
Assert-Contains $categoryToggle 'all_clear_active=False all_clear_empty=True'

$rollingWeek = @(Run-Probe '--rolling-week-probe')
Assert-Contains $rollingWeek 'start=2026-08-18 end=2026-08-24 days=6 today_index=6'

$sessionBridge = @(Run-Probe '--session-bridge-probe')
Assert-Contains $sessionBridge 'items=3'
Assert-Contains $sessionBridge 'first_minutes=31 gaps=1 gap_seconds=90'
Assert-Contains $sessionBridge 'last_minutes=11'

$switchDensity = @(Run-Probe '--switch-density-probe')
Assert-Contains $switchDensity 'brief_interrupt_switches=0'
Assert-Contains $switchDensity 'long_interrupt_switches=2'

$follow = @(Run-Probe '--timeline-follow-probe')
Assert-Contains $follow 'line_y=300 center=300'

$gap = @(Run-Probe '--gap-probe')
Assert-Contains $gap 'gap=True cutoff=10:00:02'

$hourDistribution = @(Run-Probe '--hour-distribution-probe')
Assert-Contains $hourDistribution '10=600 11=1200'

$trendFilter = @(Run-Probe '--trend-filter-probe')
Assert-Contains $trendFilter 'all=3,3 learning=2,3 axis=8'

$markdownRender = @(Run-Probe '--markdown-render-probe')
Assert-Contains $markdownRender 'text=True bold=True'

$focusBaseline = @(Run-Probe '--focus-baseline-probe')
if ($focusBaseline.Count -ne 2 -or $focusBaseline[0] -notmatch '^days=\d+ blocks=\d+ median=\d+ p75=\d+$' -or $focusBaseline[1] -notmatch '^plan=\d+\+\d+ long=\d+ every=\d+$') { throw 'Focus baseline probe failed.' }

$focusLogic = @(Run-Probe '--focus-logic-probe')
Assert-Contains $focusLogic 'Break seconds=420 completed=1'
Assert-Contains $focusLogic 'Ready completed=1'

$focusPersistence = @(Run-Probe '--focus-persistence-probe')
Assert-Contains $focusPersistence 'persisted=True adaptive=True next=Break break_seconds=420'

$focusAdaptation = @(Run-Probe '--focus-adaptation-probe')
Assert-Contains $focusAdaptation 'high=85+10 ready=True'
Assert-Contains $focusAdaptation 'fragile=45+7'
Assert-Contains $focusAdaptation 'rested=45+5'
Assert-Contains $focusAdaptation 'skipped_breaks=45+7'
Assert-Contains $focusAdaptation 'pending=7 ready=False'
Assert-Contains $focusAdaptation 'backlog_latest=45+5'

$focusAutoApply = @(Run-Probe '--focus-auto-apply-probe')
Assert-Contains $focusAutoApply 'applied=True persisted=True plan=45+7 cycle=1 audited=True'

$navigationFocus = @(Run-Probe '--navigation-focus-probe')
Assert-Contains $navigationFocus 'record_selected=False record_focused=False focus_selected=True focus_focused=True'

$pendingJournal = @(Run-Probe '--pending-journal-probe')
Assert-Contains $pendingJournal 'queued=True recovered=True'

$quality = @(Run-Probe '--data-quality-probe')
Assert-Contains $quality 'noise=0 invalid=0 foreground_overlaps=0'

$recorderHealth = @(Run-Probe '--recorder-health-probe')
Assert-Contains $recorderHealth 'healthy=False'
Assert-Contains $recorderHealth 'blind=True'
Assert-Contains $recorderHealth 'stale=True'

Write-Host 'All LBC Timer regression probes passed.' -ForegroundColor Green
