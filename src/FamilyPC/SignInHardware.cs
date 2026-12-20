using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FamilyPC;

// SetupAPI enumerates present device nodes by class only. We never open a
// camera, receive frames or query biometric data. An imaging device may be a
// scanner, and the Sensor class covers devices other than presence sensors.
[SupportedOSPlatform("windows")]
internal static class SignInHardware
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public uint Size;
        public Guid Class;
        public uint Instance;
        public IntPtr Reserved;
    }
    [DllImport("setupapi.dll", SetLastError=true, ExactSpelling=true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid category, IntPtr enumerator, IntPtr window, uint flags);
    [DllImport("setupapi.dll", SetLastError=true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr list, uint index, ref DeviceInfo device);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);

    private static int Count(Guid category)
    {
        const uint Present = 2;
        var list = SetupDiGetClassDevsW(ref category, IntPtr.Zero, IntPtr.Zero, Present);
        if (list == new IntPtr(-1)) throw new Win32Exception();
        try
        {
            var info = new DeviceInfo { Size = (uint)Marshal.SizeOf<DeviceInfo>() };
            for (uint i = 0; ; i++)
            {
                if (SetupDiEnumDeviceInfo(list, i, ref info)) continue;
                int code = Marshal.GetLastWin32Error();
                if (code == 259) return checked((int)i); // ERROR_NO_MORE_ITEMS
                throw new Win32Exception(code);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(list); }
    }

    internal static string Summary()
    {
        int cameras = Count(new Guid("ca3e7ab9-b4c3-4ae6-8251-579ef933890f"));
        int imaging = Count(new Guid("6bdd1fc6-810f-11d0-bec7-08002be2092f"));
        int sensors = Count(new Guid("5175d334-c371-4806-b3ba-71fd53c9258d"));
        return $"{cameras} camera(s) · {imaging} imaging device(s) · {sensors} sensor(s) · Hello support unverified";
    }
}
