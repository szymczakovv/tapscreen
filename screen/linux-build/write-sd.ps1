# Writes the SD image to a microSD card and verifies it. ERASES THE WHOLE CARD. Needs an elevated PowerShell.
#   write-sd.ps1 -Disk 4 -ExpectSize 63864569856     both values from: Get-Disk
#   write-sd.ps1 -SelfTest                           copies to a temporary file instead of a disk
param([int]$Disk = -1, [long]$ExpectSize = 0, [string]$Image = "$PSScriptRoot\out\bqcc-sd.img", [string]$Log = "$PSScriptRoot\out\write-sd.log", [switch]$SelfTest)
$ErrorActionPreference = 'Stop'
$MB = 1MB
function Write-Line($t) { Write-Host $t; Add-Content -Path $Log -Value $t -Encoding utf8 }
function Get-Hash($s, [long]$len) {
    $sha = [Security.Cryptography.SHA256]::Create(); $buf = New-Object byte[] $MB; $left = $len
    while ($left -gt 0) {
        $n = $s.Read($buf, 0, [int][Math]::Min($MB, $left)); if ($n -le 0) { throw 'Read ended early' }
        [void]$sha.TransformBlock($buf, 0, $n, $null, 0); $left -= $n
    }
    [void]$sha.TransformFinalBlock($buf, 0, 0); return [BitConverter]::ToString($sha.Hash).Replace('-', '')
}
function Copy-Range($src, $dst, [long]$from, [long]$to) {
    $buf = New-Object byte[] $MB; [void]$src.Seek($from, 'Begin'); [void]$dst.Seek($from, 'Begin'); $pos = $from
    while ($pos -lt $to) {
        $n = $src.Read($buf, 0, [int][Math]::Min($MB, $to - $pos)); if ($n -le 0) { throw 'Image ended early' }
        $dst.Write($buf, 0, $n); $pos += $n
    }
}
Set-Content -Path $Log -Value "start $(Get-Date -Format s)" -Encoding utf8
$src = $null; $dst = $null
try {
    $len = (Get-Item -LiteralPath $Image).Length
    if ($len % 512 -ne 0 -or $len -lt 8MB) { throw "Unexpected image size $len" }
    if ($SelfTest) { $path = [IO.Path]::GetTempFileName(); $dst = [IO.File]::Open($path, 'Open', 'ReadWrite', 'ReadWrite') }
    else {
        $d = Get-Disk -Number $Disk
        if ($d.IsBoot -or $d.IsSystem) { throw "Disk $Disk is a Windows disk, refusing" }
        if ($d.BusType -notin 'USB', 'SD', 'MMC') { throw "Disk $Disk is on $($d.BusType), not a card reader, refusing" }
        if ($d.Size -lt $len -or $d.Size -gt 140GB) { throw "Disk $Disk size $($d.Size) does not look like the card, refusing" }
        if ($ExpectSize -le 0 -or $d.Size -ne $ExpectSize) { throw "Disk $Disk is $($d.Size) bytes, expected $ExpectSize, refusing" }
        Write-Line "target: disk $Disk, $($d.FriendlyName), $($d.Size) bytes"
        if ($d.PartitionStyle -ne 'RAW') { Clear-Disk -Number $Disk -RemoveData -RemoveOEM -Confirm:$false }
        $dst = New-Object IO.FileStream("\\.\PhysicalDrive$Disk", [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::ReadWrite, $MB)
    }
    $src = [IO.File]::OpenRead($Image)
    $want = Get-Hash $src $len
    Copy-Range $src $dst $MB $len          # partition table goes last, so Windows does not mount half a card
    Copy-Range $src $dst 0 $MB
    $dst.Flush($true)
    [void]$dst.Seek(0, 'Begin')
    $got = Get-Hash $dst $len
    if ($got -ne $want) { throw "VERIFY FAILED: $got, expected $want" }
    Write-Line "VERIFY OK $want"
    $rc = 0
} catch { Write-Line "ERROR: $($_.Exception.Message)"; $rc = 1 }
finally { if ($src) { $src.Dispose() }; if ($dst) { $dst.Dispose() }; if ($SelfTest -and $path) { Remove-Item -LiteralPath $path } }
exit $rc
