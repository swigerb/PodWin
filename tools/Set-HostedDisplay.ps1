[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateRange(1, 10000)][int] $Width,
    [Parameter(Mandatory)][ValidateRange(1, 10000)][int] $Height
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not ('PodWinHostedDisplay.NativeMethods' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace PodWinHostedDisplay
{
    public static class NativeMethods
    {
        public const int SmCxScreen = 0;
        public const int SmCyScreen = 1;
        public const int EnumCurrentSettings = -1;
        public const int DisplayChangeSuccessful = 0;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DevMode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmDisplayFlags;
            public int dmDisplayFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumDisplaySettings(
            string deviceName, int modeNumber, ref DevMode mode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int ChangeDisplaySettings(ref DevMode mode, int flags);
    }
}
'@
}

$native = [PodWinHostedDisplay.NativeMethods]
$currentWidth = $native::GetSystemMetrics($native::SmCxScreen)
$currentHeight = $native::GetSystemMetrics($native::SmCyScreen)
Write-Output "Hosted display before: ${currentWidth}x${currentHeight}"
if ($currentWidth -ge $Width -and $currentHeight -ge $Height) {
    Write-Output "Hosted display already meets ${Width}x${Height}."
    return
}

$mode = [PodWinHostedDisplay.NativeMethods+DevMode]::new()
$mode.dmSize = [short][Runtime.InteropServices.Marshal]::SizeOf($mode)
if (-not $native::EnumDisplaySettings(
        $null, $native::EnumCurrentSettings, [ref]$mode)) {
    throw 'Could not read the current hosted display mode.'
}
$mode.dmPelsWidth = $Width
$mode.dmPelsHeight = $Height
$mode.dmFields = 0x00080000 -bor 0x00100000
$result = $native::ChangeDisplaySettings([ref]$mode, 0)
if ($result -ne $native::DisplayChangeSuccessful) {
    throw "Windows could not set the hosted display to ${Width}x${Height}; DISP_CHANGE code $result."
}

$deadline = [DateTime]::UtcNow.AddSeconds(15)
do {
    Start-Sleep -Milliseconds 250
    $currentWidth = $native::GetSystemMetrics($native::SmCxScreen)
    $currentHeight = $native::GetSystemMetrics($native::SmCyScreen)
} while (($currentWidth -lt $Width -or $currentHeight -lt $Height) -and
         [DateTime]::UtcNow -lt $deadline)

if ($currentWidth -lt $Width -or $currentHeight -lt $Height) {
    throw "Hosted display stayed at ${currentWidth}x${currentHeight}; expected at least ${Width}x${Height}."
}
Write-Output "Hosted display ready: ${currentWidth}x${currentHeight}"
