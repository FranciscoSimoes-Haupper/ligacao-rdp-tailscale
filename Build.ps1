param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'LigacaoRDP.exe')
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path ([System.Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}

$sources = @('Program.cs', 'MainWindow.cs', 'Pt.cs', 'Profiles.cs', 'RustDeskClient.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$manifest = Join-Path $PSScriptRoot 'app.manifest'
$icon = Join-Path $PSScriptRoot 'LigacaoRDP.ico'
$options = @('/nologo', '/target:winexe', '/warnaserror+', '/optimize+', '/codepage:65001',
    "/out:$OutputPath", "/win32manifest:$manifest", "/win32icon:$icon", '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll', '/reference:System.Xml.dll')
& $compiler $options $sources
if ($LASTEXITCODE -ne 0) {
    throw "A compilação falhou (código $LASTEXITCODE)."
}
