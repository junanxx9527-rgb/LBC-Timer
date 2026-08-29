param(
    [Parameter(Mandatory = $true)][string]$RequestPath,
    [Parameter(Mandatory = $true)][string]$ExecutablePath,
    [Parameter(Mandatory = $true)][string]$Token
)

$ErrorActionPreference = 'Stop'
$deadline = [DateTime]::Now.AddSeconds(30)

while ([DateTime]::Now -lt $deadline) {
    if ((Test-Path -LiteralPath $RequestPath -PathType Leaf) -and (Test-Path -LiteralPath $ExecutablePath -PathType Leaf)) {
        $request = Get-Content -LiteralPath $RequestPath -Raw -ErrorAction SilentlyContinue
        if ($request -and $request.Contains('ready=' + $Token)) {
            Start-Sleep -Milliseconds 250
            Start-Process -FilePath $ExecutablePath -ArgumentList '--background' -WindowStyle Hidden
            Remove-Item -LiteralPath $RequestPath -ErrorAction SilentlyContinue
            exit 0
        }
    }
    Start-Sleep -Milliseconds 200
}

exit 1
