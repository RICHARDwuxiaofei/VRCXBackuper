$ErrorActionPreference = 'Stop'

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework compiler was not found.'
}

$output = Join-Path $PSScriptRoot 'VRCXBackuper.exe'
$sources = @(
    Join-Path $PSScriptRoot 'src\Program.cs'
    Join-Path $PSScriptRoot 'src\MainForm.cs'
    Join-Path $PSScriptRoot 'src\BackupService.cs'
    Join-Path $PSScriptRoot 'src\RestoreReview.cs'
    Join-Path $PSScriptRoot 'src\VrcxDatabase.cs'
    Join-Path $PSScriptRoot 'src\DataFolderSettings.cs'
    Join-Path $PSScriptRoot 'src\WindowControls.cs'
)
$references = @('System.Drawing.dll', 'System.Windows.Forms.dll', 'System.IO.Compression.dll')
$compilerReferences = $references | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 "/out:$output" @compilerReferences @sources
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed (exit code $LASTEXITCODE)."
}

Write-Output $output
