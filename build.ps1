# Builds Khorshid.exe with the C# compiler included in Windows (.NET Framework 4.x).
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Set-Location $PSScriptRoot
$oauthResource = @()
$embeddedConfig = $null
try {
    if ($env:KHORSHID_GOOGLE_OAUTH_JSON) {
        $oauthFile = (Resolve-Path -LiteralPath $env:KHORSHID_GOOGLE_OAUTH_JSON -ErrorAction Stop).Path
        $desktopClient = (Get-Content -Raw -LiteralPath $oauthFile | ConvertFrom-Json -ErrorAction Stop).installed
        if ($desktopClient.client_id -notlike '*.apps.googleusercontent.com' -or
            [string]::IsNullOrWhiteSpace($desktopClient.client_secret)) {
            throw 'KHORSHID_GOOGLE_OAUTH_JSON must point to a Google OAuth Desktop app client JSON file.'
        }
        $embeddedConfig = Join-Path ([System.IO.Path]::GetTempPath()) "Khorshid-OAuth-$([guid]::NewGuid()).json"
        $client = @{ installed = @{ client_id = $desktopClient.client_id; client_secret = $desktopClient.client_secret } }
        [System.IO.File]::WriteAllText($embeddedConfig, ($client | ConvertTo-Json -Compress))
        $oauthResource = @("/resource:$embeddedConfig,Khorshid.GoogleOAuth")
    }
    & $csc /nologo /target:winexe /codepage:65001 /optimize+ /out:Khorshid.exe /win32icon:assets\Khorshid.ico `
        /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.dll `
        /r:System.Web.Extensions.dll /r:System.Security.dll @oauthResource Khorshid.cs GoogleCalendar.cs CalendarAgenda.cs
} finally {
    if ($embeddedConfig) { Remove-Item -LiteralPath $embeddedConfig }
}
