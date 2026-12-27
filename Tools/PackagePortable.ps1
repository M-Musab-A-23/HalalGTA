param([string]$Player = 'Builds/MargallaDrive')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$player = Join-Path $root $Player
if (!(Test-Path (Join-Path $player 'MargallaDrive.exe'))) { throw 'Build the Windows player first.' }
$destination = Join-Path $root 'Builds/Portable'
New-Item -ItemType Directory -Force $destination | Out-Null
$stage = Join-Path $root ('Temp/Portable-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $stage | Out-Null
$zip = Join-Path $stage 'WindowsPlayer.zip'
$executable = Join-Path $stage 'MargallaDrive.exe'
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($player,$zip)
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$executable" "/resource:$zip,WindowsPlayer.zip" /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'PortablePlayer.cs')
    if ($LASTEXITCODE) { throw 'Portable launcher compilation failed.' }
    Copy-Item -LiteralPath $executable -Destination $destination -Force
} finally {
    foreach ($file in @($zip,$executable)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($stage)
}
