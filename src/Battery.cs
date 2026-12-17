// Headset battery through the Yealink BT51: feature report 0x9A of HID collection 0xFF99.
// Reply: 9A 41 00 01 20 00 05 0A 00 00 00 <percent>; byte 11 confirmed on 2026-12-18 against Yealink USB Connect (95%).
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace YealinkTray
{
    static class Battery
    {
        const ushort VendorId = 0x6993;
        const ushort ProductId = 0xB204;
        const ushort UsagePage = 0xFF99;
        const byte ReportId = 0x9A;
        const int PercentOffset = 11;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr r; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, Version; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputLen, OutputLen, FeatureLen;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
        }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS caps);
        [DllImport("hid.dll")] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int req, IntPtr dev);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);

        // Percent 0-100, or null when the dongle is absent or the reply is not valid.
        public static int? ReadPercent()
        {
            Guid hid;
            HidD_GetHidGuid(out hid);
            IntPtr set = SetupDiGetClassDevs(ref hid, null, IntPtr.Zero, 0x12);
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref d)) return null;
                    string path = InterfacePath(set, ref d);
                    if (path == null) continue;
                    int? percent = TryRead(path);
                    if (percent.HasValue) return percent;
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
        }

        static string InterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d)
        {
            int req;
            SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
            IntPtr buf = Marshal.AllocHGlobal(req);
            try
            {
                Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                return SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)
                    ? Marshal.PtrToStringUni(buf + 4) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        static int? TryRead(string path)
        {
            // Opened without read/write access: attributes, caps and feature requests do not need it.
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                if (!HidD_GetAttributes(h, ref attr) || attr.VendorID != VendorId || attr.ProductID != ProductId) return null;
                IntPtr pp;
                if (!HidD_GetPreparsedData(h, out pp)) return null;
                HIDP_CAPS caps;
                HidP_GetCaps(pp, out caps);
                HidD_FreePreparsedData(pp);
                if (caps.UsagePage != UsagePage || caps.FeatureLen <= PercentOffset) return null;
                var buf = new byte[caps.FeatureLen];
                buf[0] = ReportId;
                if (!HidD_GetFeature(h, buf, buf.Length) || buf[0] != ReportId) return null;
                int v = buf[PercentOffset];
                return v <= 100 ? (int?)v : null;
            }
        }
    }
}
