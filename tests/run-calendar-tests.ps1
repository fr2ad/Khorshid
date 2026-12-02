param([switch]$NotificationSmoke)

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$root = Split-Path $PSScriptRoot
$exe = Join-Path ([System.IO.Path]::GetTempPath()) ("Khorshid.CalendarTests." + [guid]::NewGuid().ToString("N") + ".exe")
try {
    & $csc /nologo /target:exe /codepage:65001 /main:CalendarTests "/out:$exe" `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.dll `
        /r:System.Web.Extensions.dll /r:System.Security.dll `
        (Join-Path $root 'Khorshid.cs') (Join-Path $root 'GoogleCalendar.cs') `
        (Join-Path $root 'CalendarAgenda.cs') (Join-Path $PSScriptRoot 'CalendarTests.cs')
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $testArgs = @()
    if ($NotificationSmoke) { $testArgs += '--notification-smoke' }
    & $exe @testArgs
    exit $LASTEXITCODE
} finally {
    Remove-Item -LiteralPath $exe -ErrorAction SilentlyContinue
}
