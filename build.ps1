[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$Package
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or -not [Environment]::Is64BitProcess) {
    throw 'Use 64-bit PowerShell on Windows x64.'
}

function Get-GuardWindowsMetadata {
    # Windows desktops ship split WinRT metadata. Some hosted runners only
    # contain the reference metadata from the installed Windows SDK.
    $system = Join-Path $env:WINDIR 'System32\WinMetadata'
    $split = @('Foundation', 'Globalization', 'Media', 'Graphics', 'Storage') |
        ForEach-Object { Join-Path $system "Windows.$_.winmd" }
    if (@($split | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) }).Count -eq 0) {
        return $split
    }

    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
    $union = Join-Path $kits 'UnionMetadata'
    if (Test-Path -LiteralPath $union -PathType Container) {
        $versions = Get-ChildItem -LiteralPath $union -Directory |
            Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' } |
            Sort-Object { [version]$_.Name } -Descending
        foreach ($version in $versions) {
            $file = Join-Path $version.FullName 'Windows.winmd'
            if (Test-Path -LiteralPath $file -PathType Leaf) { return $file }
        }
        $file = Join-Path $union 'Windows.winmd'
        if (Test-Path -LiteralPath $file -PathType Leaf) { return $file }
    }
    throw 'Windows Runtime metadata is missing. Install a Windows 10 or 11 SDK with UnionMetadata and retry.'
}

function Write-GuardPackage {
    # Keep the archive independent of local files such as logs, tests and old builds.
    $files = [ordered]@{
        'LeiTimeGuard.exe' = 'bin\LeiTimeGuard.exe'
        'README.md'        = 'README.md'
        'README.en.md'     = 'README.en.md'
        'LICENSE'          = 'LICENSE'
        'CHANGELOG.md'     = 'CHANGELOG.md'
        'DISCLAIMER.md'    = 'DISCLAIMER.md'
        'PRIVACY.md'       = 'PRIVACY.md'
        'SECURITY.md'      = 'SECURITY.md'
        'docs/preview.png' = 'docs\preview.png'
        'docs/demo.gif'    = 'docs\demo.gif'
    }
    foreach ($item in $files.Values) {
        if (-not (Test-Path -LiteralPath $item -PathType Leaf)) { throw "Missing package input: $item" }
    }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = Join-Path $PSScriptRoot 'bin\LeiTimeGuard-Windows-x64.zip'
    $stream = [System.IO.File]::Open($archive, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    try {
        $zip = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($pair in $files.GetEnumerator()) {
                $inputPath = Join-Path $PSScriptRoot $pair.Value
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $zip, $inputPath, $pair.Key, [System.IO.Compression.CompressionLevel]::Optimal)
            }
        } finally {
            $zip.Dispose()
        }
    } finally {
        $stream.Dispose()
    }
    # A ZIP cannot contain a checksum of itself. Publish both hashes alongside it.
    $hashes = foreach ($file in @('bin\LeiTimeGuard.exe', $archive)) {
        $sha = Get-FileHash -LiteralPath $file -Algorithm SHA256
        '{0}  {1}' -f $sha.Hash.ToLowerInvariant(), [System.IO.Path]::GetFileName($sha.Path)
    }
    $hashes | Set-Content -LiteralPath 'bin\SHA256SUMS.txt' -Encoding Ascii
    Write-Output $hashes
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
        throw 'The .NET Framework x64 C# compiler was not found.'
    }
    $sources = @(Get-ChildItem -LiteralPath 'src' -File -Filter '*.cs' |
        Sort-Object Name | ForEach-Object { $_.FullName })
    if ($sources.Count -eq 0) { throw 'No C# sources found under src.' }

    $references = @(Get-GuardWindowsMetadata | ForEach-Object { "/reference:$_" })
    foreach ($assembly in @('System.Runtime.InteropServices.WindowsRuntime', 'System.Runtime.WindowsRuntime',
                             'System.Runtime', 'System.Web.Extensions')) {
        $references += "/reference:$framework\$assembly.dll"
    }
    $common = @('/nologo', '/codepage:65001', '/platform:x64', '/optimize+', '/main:Guard')
    New-Item -ItemType Directory -Force -Path 'bin' | Out-Null
    & $compiler @references @common /target:winexe /win32manifest:src\guard.manifest /win32icon:src\guard.ico /out:bin\LeiTimeGuard.exe @sources
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }

    if ($Test) {
        & $compiler @references @common /define:TEST /target:exe /win32icon:src\guard.ico /out:bin\Tests.exe @sources
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        & .\bin\Tests.exe
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    if ($Package) { Write-GuardPackage }
} finally {
    Pop-Location
}
