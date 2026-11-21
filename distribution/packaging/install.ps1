$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne [System.Runtime.InteropServices.Architecture]::X64) {
    throw 'This installer requires Windows x64.'
}
if ((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'RID') -Raw).Trim() -ne 'win-x64') {
    throw 'Use the win-x64 release package.'
}
$bin = Join-Path $HOME '.local/bin'
$lib = Join-Path $HOME '.local/lib'
$destination = Join-Path $lib 'meowverse'
$legacyDestination = Join-Path $bin 'meowverse'
$stage = Join-Path $lib ('.meowverse-install.' + [guid]::NewGuid().ToString('N'))
$stagedPayload = Join-Path $stage 'meowverse'
$entries = @('cli', 'host', 'skill-pack', 'docs', 'distribution', 'README.md', 'LICENSE', 'RID')
New-Item -ItemType Directory -Path $bin -Force | Out-Null
New-Item -ItemType Directory -Path $stagedPayload -Force | Out-Null
try {
    foreach ($entry in $entries) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $entry) -Destination $stagedPayload -Recurse -Force
    }
    # A cmd launcher works in both PowerShell and cmd, preserving the app's exit code.
    $launcher = "@echo off`r`n`"%~dp0..\lib\meowverse\cli\MeOwVERsE.Cli.exe`" %*`r`nexit /b %errorlevel%`r`n"
    Set-Content -LiteralPath (Join-Path $stage 'kk.cmd') -Value $launcher -Encoding Ascii
    if (Test-Path -LiteralPath $destination) {
        Remove-Item -LiteralPath $destination -Recurse -Force
    }
    Move-Item -LiteralPath $stagedPayload -Destination $destination
    Move-Item -LiteralPath (Join-Path $stage 'kk.cmd') -Destination (Join-Path $bin 'kk.cmd') -Force
    if (Test-Path -LiteralPath $legacyDestination) {
        Remove-Item -LiteralPath $legacyDestination -Recurse -Force
        Write-Host "Removed superseded payload: $legacyDestination"
    }
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
Write-Host "Installed: $bin\kk.cmd"
Write-Host "Payload: $destination"
Write-Host "Add $bin to PATH, then run: kk version"
