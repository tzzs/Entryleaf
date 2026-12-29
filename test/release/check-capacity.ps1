# Never take a device number, name or path from the caller.
param([switch]$OfflineGuest)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([Environment]::OSVersion.Platform -ne 'Win32NT' -or ![Environment]::Is64BitProcess) { throw 'Windows x64 only' }
if ($OfflineGuest) {
    $media = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($PSScriptRoot))
    if ([Environment]::MachineName -cne 'ENTRYLEAF-QA' -or $media.DriveType -ne 'CDRom' -or
        $media.VolumeLabel -cne 'ENTRYLEAF_QA' -or (Get-CimInstance Win32_ComputerSystem).Manufacturer -notlike 'VMware*') {
        throw 'Requires the isolated VMware test guest and read-only test media'
    }
    $check = (Resolve-Path -LiteralPath "$PSScriptRoot\Entryleaf.StorageChecks.exe").Path
    $root = Get-Item -LiteralPath ([IO.Path]::GetTempPath())
} else {
    if (!$env:RUNNER_TEMP -or $env:GITHUB_ACTIONS -ne 'true' -or
        $env:RUNNER_OS -ne 'Windows' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
        throw 'Requires a disposable hosted Windows x64 runner'
    }
    $check = (Resolve-Path -LiteralPath "$PSScriptRoot\bin\Release\net10.0-windows\Entryleaf.StorageChecks.dll").Path
    $root = Get-Item -LiteralPath $env:RUNNER_TEMP
}
if (!$root.PSIsContainer -or ($root.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unsafe temp path' }
$image = Join-Path $root.FullName "entryleaf-$([guid]::NewGuid().ToString('N')).vhdx"
if (Test-Path -LiteralPath $image) { throw 'Existing disk image' }
$existing = @(Get-Disk | Select-Object -ExpandProperty Number)
if (!$existing.Count) { throw 'Cannot enumerate disks' }

# Use the supported Windows virtual disk API even when Hyper-V cmdlets aren't installed.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class EntryleafTestDisk {
    [StructLayout(LayoutKind.Sequential)]
    struct StorageType { public uint Device; public Guid Vendor; }
    [StructLayout(LayoutKind.Sequential)]
    struct Options {
        public uint Version, Padding;
        public Guid Id;
        public ulong Size;
        public uint BlockSize, SectorSize, PhysicalSectorSize;
        public IntPtr Parent, Source;
        public uint OpenFlags;
        public StorageType ParentType, SourceType;
        public Guid Resiliency;
    }
    [DllImport("virtdisk.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    static extern int CreateVirtualDisk(ref StorageType type, string path, uint access, IntPtr security,
        uint flags, uint providerFlags, ref Options parameters, IntPtr overlapped, out SafeFileHandle handle);
    public static void Create(string file) {
        // The version 2 union starts on an 8-byte boundary on x64.
        if (Marshal.OffsetOf<Options>("Id").ToInt32() != 8) throw new InvalidOperationException();
        var type = new StorageType { Device = 3, Vendor = new Guid("EC984AEC-A0F9-47E9-901F-71415A66345B") };
        var options = new Options { Version=2, Id=Guid.NewGuid(), Size=96UL*1024*1024 };
        SafeFileHandle handle;
        int error = CreateVirtualDisk(ref type, file, 0, IntPtr.Zero, 0, 0, ref options, IntPtr.Zero, out handle);
        using (handle) { if (error != 0) throw new Win32Exception(error); }
    }
}
'@
[EntryleafTestDisk]::Create($image)
$attached = $false
try {
    Mount-DiskImage -ImagePath $image -StorageType VHDX -Access ReadWrite -NoDriveLetter | Out-Null
    $attached = $true
    $mounted = Get-DiskImage -ImagePath $image
    $disk = @($mounted | Get-Disk)
    if (!$mounted.Attached -or $mounted.ImagePath -ine $image -or $disk.Count -ne 1 -or
        $existing -contains $disk[0].Number -or $disk[0].Number -ne $mounted.Number -or
        $disk[0].BusType -ne 'File Backed Virtual' -or $disk[0].Size -ne 96MB -or
        $disk[0].IsBoot -or $disk[0].IsSystem -or $disk[0].PartitionStyle -ne 'RAW' -or
        $disk[0].NumberOfPartitions -ne 0) { throw 'Not the new blank file-backed test image' }
    $fresh = Initialize-Disk -InputObject $disk[0] -PartitionStyle MBR -PassThru
    $partition = $fresh | New-Partition -UseMaximumSize -AssignDriveLetter
    $bound = Get-DiskImage -ImagePath $image | Get-Disk
    if ($bound.Number -ne $disk[0].Number -or $bound.Path -ne $disk[0].Path -or
        $partition.DiskNumber -ne $bound.Number -or $partition.Size -gt 96MB -or
        $partition.IsBoot -or $partition.IsSystem -or $partition.DriveLetter -notmatch '^[A-Za-z]$') {
        throw 'Partition identity mismatch'
    }
    Format-Volume -Partition $partition -FileSystem NTFS -NewFileSystemLabel EntryleafQA -Confirm:$false | Out-Null
    $drive = "$($partition.DriveLetter):\"
    if ($OfflineGuest) { & $check capacity $drive } else { dotnet $check capacity $drive }
    if ($LASTEXITCODE) { throw 'Failed the disk exhaustion checks' }
} finally {
    if ($attached) { Dismount-DiskImage -ImagePath $image | Out-Null }
    if (!(Get-DiskImage -ImagePath $image).Attached) { [IO.File]::Delete($image) }
}
