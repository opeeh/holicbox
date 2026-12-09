# Buduje dist\SongRequest.exe kompilatorem wbudowanym w Windows (.NET Framework 4.x) i instalator (Inno Setup 6).
# Nazwa widoczna dla uzytkownika jest tylko w nazwa.txt. Nazwa pliku exe, folderu danych i klucza autostartu
# celowo zostaje "SongRequest", zeby zmiana nazwy nie gubila logowania ani ustawien.
$ErrorActionPreference = 'Stop'
$k = $PSScriptRoot
$wersja = '0.1.0'
$nazwa = (Get-Content "$k\nazwa.txt" -Encoding UTF8 -TotalCount 1).Trim()
if ($nazwa -notmatch '^[\p{L}\p{Nd} ._-]{1,40}$') { throw "nazwa.txt: litery, cyfry, spacje, . _ - (do 40 znakow)" }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force "$k\dist" | Out-Null
@"
using System.Reflection;
[assembly: AssemblyTitle("$nazwa")]
[assembly: AssemblyProduct("$nazwa")]
[assembly: AssemblyVersion("$wersja.0")]
namespace SongRequest { static class Nazwa { public const string Produkt = "$nazwa"; } }
"@ | Set-Content "$k\dist\Nazwa.cs" -Encoding UTF8
$zrzuty = Get-ChildItem "$k\instrukcja\*.jpg" | ForEach-Object { "/resource:$($_.FullName),instrukcja/$($_.Name)" }
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /out:"$k\dist\SongRequest.exe" /win32icon:"$k\ikona.ico" `
    /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    /resource:"$k\src\panel.html,panel.html" /resource:"$k\src\instrukcja.html,instrukcja.html" /resource:"$k\streamerbot\song-request.cs,akcja-sb.cs" $zrzuty /resource:"$k\ikona.ico,ikona.ico" "$k\src\SongRequest.cs" "$k\src\Twitch.cs" "$k\src\Aktualizacje.cs" "$k\dist\Nazwa.cs"
if ($LASTEXITCODE -ne 0) { throw "Kompilacja nieudana ($LASTEXITCODE)" }
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { Write-Warning "Brak Inno Setup 6: zbudowany tylko sam program."; return }
& $iscc /Q "/DNazwa=$nazwa" "/DWersja=$wersja" "$k\instalator.iss"
if ($LASTEXITCODE -ne 0) { throw "Instalator nieudany ($LASTEXITCODE)" }
Get-Item "$k\dist\SongRequest.exe", "$k\dist\$nazwa-Setup.exe" | Select-Object Name, Length
