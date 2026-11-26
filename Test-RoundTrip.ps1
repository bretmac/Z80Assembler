<#
.SYNOPSIS
    Checks that Z80Assembler recreates a binary exactly: disassemble -> assemble -> compare.

.EXAMPLE
    ./Test-RoundTrip.ps1 game.bin
.EXAMPLE
    ./Test-RoundTrip.ps1 game.bin -Org 0x8000 -KeepFiles
#>
param(
    [Parameter(Mandatory)] [string] $Binary,
    # Load address. Use 0x8000 or 8000h: in PowerShell an unquoted $8000 is a variable.
    [string] $Org = "0",
    # Keep the generated .asm/.lst/.bin in the work folder instead of deleting them.
    [switch] $KeepFiles,
    # Skip --labels (labels exercise forward references and symbol handling, so they are on by default).
    [switch] $NoLabels
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$binaryPath = (Resolve-Path $Binary).Path

dotnet build "$root/Z80Disassembler/Z80Disassembler" -nologo -v q | Out-Null
if ($LASTEXITCODE) { throw "Z80Disassembler build failed" }
dotnet build "$root/Z80Assembler/Z80Assembler" -nologo -v q | Out-Null
if ($LASTEXITCODE) { throw "Z80Assembler build failed" }

$work = Join-Path ([IO.Path]::GetTempPath()) ("z80-roundtrip-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory $work | Out-Null
$asm = Join-Path $work "roundtrip.asm"
$out = Join-Path $work "roundtrip.bin"
$lst = Join-Path $work "roundtrip.lst"

try {
    $disArgs = @($binaryPath, "--org", $Org, "--asm", "--out", $asm)
    if (-not $NoLabels) { $disArgs += "--labels" }
    dotnet run --project "$root/Z80Disassembler/Z80Disassembler" --no-build -- @disArgs
    if ($LASTEXITCODE) { throw "Disassembly failed" }

    dotnet run --project "$root/Z80Assembler/Z80Assembler" --no-build -- $asm -o $out -l $lst
    if ($LASTEXITCODE) { throw "Assembly failed (source: $asm)" }

    $original = [IO.File]::ReadAllBytes($binaryPath)
    $rebuilt = [IO.File]::ReadAllBytes($out)
    $orgValue = if ($Org -match '^(0x|\$|#)(.+)$') { [Convert]::ToInt32($Matches[2], 16) }
                elseif ($Org -match '^(.+)[hH]$') { [Convert]::ToInt32($Matches[1], 16) }
                else { [int]$Org }

    $count = [Math]::Min($original.Length, $rebuilt.Length)
    $diffs = @(0..($count - 1) | Where-Object { $original[$_] -ne $rebuilt[$_] } | Select-Object -First 10)

    if ($original.Length -eq $rebuilt.Length -and $diffs.Count -eq 0) {
        Write-Host "PASS: $($original.Length) bytes reassembled identically." -ForegroundColor Green
        exit 0
    }

    $KeepFiles = $true
    Write-Host "FAIL: original $($original.Length) bytes, rebuilt $($rebuilt.Length) bytes." -ForegroundColor Red
    foreach ($i in $diffs) {
        "  offset {0:X4} (address {1:X4}): original {2:X2}, rebuilt {3:X2}" -f $i, (($orgValue + $i) -band 0xFFFF), $original[$i], $rebuilt[$i]
    }
    exit 1
}
finally {
    if ($KeepFiles) { Write-Host "Work files kept in $work" }
    else { Remove-Item -Recurse -Force $work }
}
