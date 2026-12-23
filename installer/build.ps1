# Packs a published Knobwave folder into one setup program: .\build.ps1 <folder> <Knobwave-Setup.exe>
param([Parameter(Mandatory)][string]$Folder, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $zip = Join-Path ([IO.Path]::GetTempPath()) "knobwave-$([guid]::NewGuid().ToString('N')).zip"
Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path $Folder).Path, $zip, 'Optimal', $false)
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize /codepage:65001 "/win32manifest:$here\app.manifest" "/win32icon:$here\knobwave.ico" "/resource:$zip,payload.zip" /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll "/out:$Out" "$here\Installer.cs"
    if ($LASTEXITCODE) { throw "the compiler stopped with $LASTEXITCODE" }
} finally { Remove-Item $zip }
