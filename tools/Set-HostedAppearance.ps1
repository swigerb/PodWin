<#
.SYNOPSIS
    Sets text size and contrast on the desktop of a GitHub-hosted runner before a UI run.
.DESCRIPTION
    Refuses to run anywhere else, so that it never changes somebody's own PC. Apps that start afterward use the new
    settings. Test-Startup.ps1 checks them again with -ExpectTextScale and -ExpectHighContrast.
.PARAMETER Mode
    Light100 changes nothing. Text200 sets 200% text. HighContrast turns on the High Contrast Black theme.
    HighContrastText200 does both.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Light100', 'Text200', 'HighContrast', 'HighContrastText200')]
    [string] $Mode
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted') {
    throw 'This script changes Windows settings and runs only on a GitHub-hosted runner.'
}

if ($Mode -clike '*Text200') {
    $accessibility = 'HKCU:\Software\Microsoft\Accessibility'
    if (-not (Test-Path -LiteralPath $accessibility)) { New-Item -Path $accessibility -Force | Out-Null }
    Set-ItemProperty -LiteralPath $accessibility -Name TextScaleFactor -Type DWord -Value 200
    Write-Output 'Text size is 200%.'
}

if ($Mode -clike 'HighContrast*') {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PodWinHostedAppearance
{
    public static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct HighContrast
        {
            public uint Size;
            public uint Flags;
            public IntPtr DefaultScheme;
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast value, uint update);

        [DllImport("user32.dll")]
        private static extern uint GetSysColor(int index);

        private static HighContrast Read()
        {
            var value = new HighContrast { Size = (uint)Marshal.SizeOf(typeof(HighContrast)) };
            if (!SystemParametersInfo(0x42, value.Size, ref value, 0)) throw new Win32Exception();
            return value;
        }

        public static uint Flags() { return Read().Flags; }

        // 5 is the window background, 8 the text on it. The order of the bytes is blue, green, red.
        public static uint Color(int index) { return GetSysColor(index) & 0xFFFFFF; }

        // The flag changes at once; the colors show that the theme really arrived. Its window is black in Windows 10 and
        // dark gray (32, 32, 32) in Windows 11, with white text in both.
        public static bool IsDarkThemeOn()
        {
            return (Flags() & 1) != 0 && Color(8) == 0xFFFFFF && (Color(5) & 0xC0C0C0) == 0;
        }

        public static void TurnOn()
        {
            var value = Read();
            var scheme = Marshal.StringToHGlobalUni("High Contrast Black");
            try
            {
                value.Flags |= 1;
                value.DefaultScheme = scheme;
                if (!SystemParametersInfo(0x43, value.Size, ref value, 3)) throw new Win32Exception();
            }
            finally { Marshal.FreeHGlobal(scheme); }
        }
    }
}
'@
    # The call first. Where it changes only the flag, the theme file does the rest, as in the test VM.
    $theme = "$env:WINDIR\Resources\Ease of Access Themes\hcblack.theme"
    foreach ($route in 'call', 'theme file') {
        if ($route -eq 'call') { [PodWinHostedAppearance.NativeMethods]::TurnOn() } else { Start-Process -FilePath $theme }
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        do {
            Start-Sleep -Milliseconds 500
            $on = [PodWinHostedAppearance.NativeMethods]::IsDarkThemeOn()
        } until ($on -or [DateTime]::UtcNow -gt $deadline)
        $state = 'flags {0}, window {1:X6}, text {2:X6}' -f [PodWinHostedAppearance.NativeMethods]::Flags(),
            [PodWinHostedAppearance.NativeMethods]::Color(5), [PodWinHostedAppearance.NativeMethods]::Color(8)
        Write-Output "High Contrast Black through the ${route}: on=$on; $state"
        if ($on) { break }
    }
    if (-not $on) { throw "High Contrast Black did not turn on: $state." }
    if ($route -eq 'theme file') {
        # The theme file opens Settings, sometimes after the colors have changed. The window would lie over PodWin.
        $deadline = [DateTime]::UtcNow.AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 500
            $settings = @(Get-Process -Name SystemSettings -ErrorAction SilentlyContinue)
        } until ($settings.Count -gt 0 -or [DateTime]::UtcNow -gt $deadline)
        $settings | ForEach-Object { Stop-Process -Id $_.Id -Force }
    }
}
