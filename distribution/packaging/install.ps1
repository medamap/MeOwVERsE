$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne [System.Runtime.InteropServices.Architecture]::X64) {
    throw 'This installer requires Windows x64.'
}
if ((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'RID') -Raw).Trim() -ne 'win-x64') {
    throw 'Use the win-x64 release package.'
}
$bin = Join-Path $HOME '.local/bin'
$destination = Join-Path $bin 'meowverse'
$stage = Join-Path $bin ('.meowverse-install.' + [guid]::NewGuid().ToString('N'))
$entries = @('cli', 'host', 'skill-pack', 'docs', 'distribution', 'README.md', 'LICENSE', 'RID')
New-Item -ItemType Directory -Path $stage -Force | Out-Null
try {
    foreach ($entry in $entries) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $entry) -Destination $stage -Recurse -Force
    }
    if (Test-Path -LiteralPath $destination) {
        Remove-Item -LiteralPath $destination -Recurse -Force
    }
    New-Item -ItemType Directory -Path $destination | Out-Null
    foreach ($entry in $entries) {
        Move-Item -LiteralPath (Join-Path $stage $entry) -Destination $destination
    }
    # A cmd launcher works in both PowerShell and cmd, preserving the app's exit code.
    $launcher = "@echo off`r`n`"%~dp0meowverse\cli\MeOwVERsE.Cli.exe`" %*`r`nexit /b %errorlevel%`r`n"
    Set-Content -LiteralPath (Join-Path $bin 'kk.cmd') -Value $launcher -Encoding Ascii
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
Write-Host "Installed: $bin\kk.cmd"
Write-Host "Add $bin to PATH, then run: kk version"
