// Headset battery through the Yealink BT51, HID collection 0xFF00 (64-byte reports). The dongle passes a request on
// to the headset, and the headset answers within about 60 ms. Both were recorded from Yealink USB Connect 4.42.
// Request: C8 03 14 00 2E 0E 00 00 00 00 | DA DA DA DA 00 07 <seq> 88 10 00 00 00 00 <xor>
// Reply:   C8 3B 1D 00 3F 00 19 00       | DA DA DA DA 00 12 <seq> 80 10 00 <percent> ...
using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace YealinkTray
{
    // What the headset answers through the dongle.
    sealed class HeadsetStatus
    {
        // No BT51 dongle, or it could not be asked: nothing is known about the headset.
        public static readonly HeadsetStatus Unknown = new HeadsetStatus(null);
        // The dongle is there, but the headset does not answer: switched off or out of range.
        public static readonly HeadsetStatus Off = new HeadsetStatus(null);

        public readonly int? Percent;

        public HeadsetStatus(int? percent) { Percent = percent; }
    }

    static class Battery
    {
        const ushort VendorId = 0x6993;
        const ushort ProductId = 0xB204;
        const ushort UsagePage = 0xFF00;
        const int ReportLength = 64;
        const int TimeoutMs = 1000;
        const uint ReadWrite = 0xC0000000, Overlapped = 0x40000000;

        static byte sequence;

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
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, string e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int req, IntPtr dev);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sec, uint c, uint f, IntPtr t);

        // Can take a second: not for the UI thread.
        public static HeadsetStatus Read()
        {
            Guid hid;
            HidD_GetHidGuid(out hid);
            IntPtr set = SetupDiGetClassDevs(ref hid, null, IntPtr.Zero, 0x12);
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref d)) return HeadsetStatus.Unknown;
                    string path = InterfacePath(set, ref d);
                    if (path == null) continue;
                    var status = TryRead(path);
                    if (status != HeadsetStatus.Unknown) return status;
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

        static HeadsetStatus TryRead(string path)
        {
            // Opened without read/write access: attributes and caps do not need it.
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return HeadsetStatus.Unknown;
                var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                if (!HidD_GetAttributes(h, ref attr) || attr.VendorID != VendorId || attr.ProductID != ProductId) return HeadsetStatus.Unknown;
                IntPtr pp;
                if (!HidD_GetPreparsedData(h, out pp)) return HeadsetStatus.Unknown;
                HIDP_CAPS caps;
                HidP_GetCaps(pp, out caps);
                HidD_FreePreparsedData(pp);
                if (caps.UsagePage != UsagePage || caps.InputLen != ReportLength || caps.OutputLen != ReportLength) return HeadsetStatus.Unknown;
            }
            using (var h = CreateFile(path, ReadWrite, 3, IntPtr.Zero, 3, Overlapped, IntPtr.Zero))
            {
                if (h.IsInvalid) return HeadsetStatus.Unknown;
                try
                {
                    using (var device = new FileStream(h, FileAccess.ReadWrite, ReportLength, true)) return Ask(device);
                }
                // The dongle was unplugged during the request: Windows reports it in one of these three ways.
                catch (IOException) { return HeadsetStatus.Unknown; }
                catch (UnauthorizedAccessException) { return HeadsetStatus.Unknown; }
                catch (OperationCanceledException) { return HeadsetStatus.Unknown; }
            }
        }

        static HeadsetStatus Ask(FileStream device)
        {
            byte seq = ++sequence;
            var request = new byte[ReportLength];
            new byte[]
            {
                0xC8, 0x03, 0x14, 0, 0x2E, 0x0E, 0, 0, 0, 0,
                0xDA, 0xDA, 0xDA, 0xDA, 0, 0x07, seq, 0x88, 0x10, 0, 0, 0, 0, (byte)(0x07 ^ seq ^ 0x88 ^ 0x10)
            }.CopyTo(request, 0);
            var reply = new byte[ReportLength];
            var pending = device.BeginRead(reply, 0, ReportLength, null, null);
            device.Write(request, 0, ReportLength);
            device.Flush();
            var end = DateTime.UtcNow.AddMilliseconds(TimeoutMs);
            while (true)
            {
                int left = (int)(end - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0 || !pending.AsyncWaitHandle.WaitOne(left)) return HeadsetStatus.Off;
                device.EndRead(pending);
                if (IsBatteryReply(reply, seq)) return new HeadsetStatus(reply[18]);
                pending = device.BeginRead(reply, 0, ReportLength, null, null);
            }
        }

        static bool IsBatteryReply(byte[] r, byte seq)
        {
            return r[0] == 0xC8 && r[8] == 0xDA && r[9] == 0xDA && r[10] == 0xDA && r[11] == 0xDA
                && r[14] == seq && r[15] == 0x80 && r[16] == 0x10;
        }
    }
}
