using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vapt.Core;

/// <summary>PC de empresa ou escola (domínio ou Azure AD): o Vapt não oferece instalar driver.</summary>
public static class DomainMachine
{
    public static bool IsManaged
    {
        get
        {
            try
            {
                using var join = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo");
                if (join?.SubKeyCount > 0)
                {
                    return true;
                }

                if (NetGetJoinInformation(null, out var name, out var status) != 0)
                {
                    return true; // na dúvida, não oferece
                }

                NetApiBufferFree(name);
                return status == 3; // NetSetupDomainName
            }
            catch (Exception ex) when (ex is DllNotFoundException or System.Security.SecurityException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }

    public static bool IsVirtual
    {
        get
        {
            try
            {
                using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                var text = $"{bios?.GetValue("SystemManufacturer")} {bios?.GetValue("SystemProductName")}";
                return new[] { "Virtual Machine", "VMware", "VirtualBox", "QEMU", "KVM" }.Any(v => text.Contains(v, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return true;
            }
        }
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetGetJoinInformation(string? server, out nint name, out int status);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(nint buffer);
}
