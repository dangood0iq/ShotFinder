param([switch]$Test)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '64-bit .NET Framework 4.8 is required.' }
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$references = @('/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Web.Extensions.dll',
    '/r:System.Runtime.dll', '/r:System.Runtime.WindowsRuntime.dll')
$references += 'Windows.Media', 'Windows.Globalization', 'Windows.Storage', 'Windows.Graphics', 'Windows.Foundation' |
    ForEach-Object { '/r:' + (Join-Path $metadata ($_ + '.winmd')) }

Push-Location -LiteralPath $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path dist | Out-Null
    $sources = 'App.cs', 'Library.cs', 'Ocr.cs'
    & $compiler /nologo /codepage:65001 /platform:x64 /target:winexe /out:dist/ShotFinder.exe @references @sources
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    if ($Test) {
        & $compiler /nologo /codepage:65001 /platform:x64 /target:exe /main:ShotFinder.Tests /out:dist/ShotFinder.Tests.exe @references @sources Tests.cs
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        & ./dist/ShotFinder.Tests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
}
finally { Pop-Location }
