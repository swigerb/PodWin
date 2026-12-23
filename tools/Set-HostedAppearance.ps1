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

        // The flag changes at once; the black window color shows that the theme really arrived.
        public static bool IsBlackThemeOn() { return (Read().Flags & 1) != 0 && GetSysColor(5) == 0; }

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
    [PodWinHostedAppearance.NativeMethods]::TurnOn()
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while (-not [PodWinHostedAppearance.NativeMethods]::IsBlackThemeOn()) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'High Contrast Black did not turn on within 60 seconds.' }
        Start-Sleep -Milliseconds 500
    }
    Write-Output 'High Contrast Black is on.'
}