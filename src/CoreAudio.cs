// Windows Core Audio: device list, default device, change notifications and setting the default
// device (IPolicyConfig - undocumented, but stable since Vista).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace YealinkTray
{
    enum EDataFlow { Render = 0, Capture = 1 }
    enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid fmtid;
        public int pid;
        public PropertyKey(Guid f, int p) { fmtid = f; pid = p; }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr ptr;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow flow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMNotificationClient
    {
        void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int newState);
        void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string id);
        void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
    }

    // Only SetDefaultEndpoint is used; the methods before it keep the vtable slots in place.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr a, IntPtr b);
        [PreserveSig] int GetDeviceFormat(IntPtr a, int b, IntPtr c);
        [PreserveSig] int ResetDeviceFormat(IntPtr a);
        [PreserveSig] int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
        [PreserveSig] int SetProcessingPeriod(IntPtr a, IntPtr b);
        [PreserveSig] int GetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int SetShareMode(IntPtr a, IntPtr b);
        [PreserveSig] int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, ERole role);
    }

    sealed class AudioDevice
    {
        public string Id;
        public string Name;
        public string ShortName; // for the tooltip: "Yealink BT51", "LEN P24h-20", "PC microphone"
        public string Kind;      // for the popup: "Headset", "Monitor", "PC"
        public string Model;     // and under it: "Yealink BT51", "LEN P24h-20", "Built-in"
        public string Icon;      // a character of the Windows icon font
        public EDataFlow Flow;
        public bool Active;

        public static bool IsYealink(AudioDevice d) { return d != null && d.ShortName.StartsWith("Yealink"); }
    }

    static class CoreAudio
    {
        const int DEVICE_STATE_ACTIVE = 1;
        const int DEVICE_STATE_KNOWN = 1 | 2 | 8; // active, disabled, unplugged (not NOTPRESENT)
        const int STGM_READ = 0;
        const ushort VT_LPWSTR = 31, VT_UI4 = 19;
        const int FORM_SPEAKERS = 1, FORM_HEADPHONES = 3, FORM_MICROPHONE = 4, FORM_HEADSET = 5, FORM_DISPLAY = 9;
        static readonly Guid DeviceProperties = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
        static readonly PropertyKey FriendlyName = new PropertyKey(DeviceProperties, 14);
        static readonly PropertyKey EndpointName = new PropertyKey(DeviceProperties, 2);
        static readonly PropertyKey Bus = new PropertyKey(DeviceProperties, 24);
        static readonly PropertyKey AdapterName = new PropertyKey(new Guid("B3F8FA53-0004-438E-9003-51A46E139BFC"), 6);
        static readonly PropertyKey FormFactor = new PropertyKey(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PropVariant pv);

        public static IMMDeviceEnumerator CreateEnumerator()
        {
            var t = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            return (IMMDeviceEnumerator)Activator.CreateInstance(t);
        }

        public static List<AudioDevice> ActiveDevices(IMMDeviceEnumerator en, EDataFlow flow)
        {
            return Devices(en, flow, DEVICE_STATE_ACTIVE);
        }

        // Includes unplugged devices: a preset may point to a headset that is switched off right now.
        public static List<AudioDevice> KnownDevices(IMMDeviceEnumerator en, EDataFlow flow)
        {
            return Devices(en, flow, DEVICE_STATE_KNOWN);
        }

        static List<AudioDevice> Devices(IMMDeviceEnumerator en, EDataFlow flow, int stateMask)
        {
            var list = new List<AudioDevice>();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(flow, stateMask, out col) != 0) return list;
            int n;
            col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d;
                if (col.Item(i, out d) != 0) continue;
                var ad = ToDevice(d, flow);
                if (ad != null) list.Add(ad);
                Marshal.ReleaseComObject(d);
            }
            Marshal.ReleaseComObject(col);
            return list;
        }

        public static AudioDevice Default(IMMDeviceEnumerator en, EDataFlow flow, ERole role)
        {
            IMMDevice d;
            if (en.GetDefaultAudioEndpoint(flow, role, out d) != 0) return null;
            var ad = ToDevice(d, flow);
            Marshal.ReleaseComObject(d);
            return ad;
        }

        static AudioDevice ToDevice(IMMDevice d, EDataFlow flow)
        {
            string id;
            if (d.GetId(out id) != 0) return null;
            int state;
            d.GetState(out state);
            var ad = new AudioDevice { Id = id, Name = id, ShortName = id, Kind = id, Flow = flow, Active = state == DEVICE_STATE_ACTIVE };
            IPropertyStore ps;
            if (d.OpenPropertyStore(STGM_READ, out ps) == 0)
            {
                Describe(ad, ps);
                Marshal.ReleaseComObject(ps);
            }
            return ad;
        }

        static object Read(IPropertyStore ps, PropertyKey key)
        {
            PropVariant pv;
            if (ps.GetValue(ref key, out pv) != 0) return null;
            object value = null;
            if (pv.vt == VT_LPWSTR) value = Marshal.PtrToStringUni(pv.ptr);
            else if (pv.vt == VT_UI4) value = (int)pv.ptr.ToInt64();
            PropVariantClear(ref pv);
            return value;
        }

        // Windows names built-in devices and monitors after their driver, which says nothing to the user.
        static void Describe(AudioDevice ad, IPropertyStore ps)
        {
            ad.Name = Read(ps, FriendlyName) as string ?? ad.Id;
            var endpoint = Read(ps, EndpointName) as string ?? ad.Name;
            var adapter = Read(ps, AdapterName) as string ?? ad.Name;
            var bus = Read(ps, Bus) as string;
            int form = Read(ps, FormFactor) as int? ?? -1;
            bool builtIn = (bus == "HDAUDIO" || bus == "INTELAUDIO") && !adapter.Contains("Bluetooth");

            if (form == FORM_DISPLAY) Set(ad, endpoint, "Monitor", endpoint, "\uE7F4");
            else if (builtIn && form == FORM_SPEAKERS) Set(ad, "PC speakers", "PC", "Built-in", "\uE7F8");
            else if (builtIn && form == FORM_MICROPHONE) Set(ad, "PC microphone", "PC", "Built-in", "\uE7F8");
            else if (form == FORM_HEADSET) Set(ad, adapter, "Headset", adapter, "\uE95B");
            else if (form == FORM_HEADPHONES) Set(ad, adapter, "Headphones", adapter, "\uE7F6");
            else Set(ad, adapter, adapter, endpoint, ad.Flow == EDataFlow.Render ? "\uE767" : "\uE720");
        }

        static void Set(AudioDevice ad, string shortName, string kind, string model, string icon)
        {
            ad.ShortName = shortName;
            ad.Kind = kind;
            ad.Model = model;
            ad.Icon = icon;
        }

        // Makes the device the default for all three roles: Console, Multimedia and Communications.
        public static void SetDefault(string id)
        {
            var t = Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"));
            var pc = (IPolicyConfig)Activator.CreateInstance(t);
            try
            {
                Marshal.ThrowExceptionForHR(pc.SetDefaultEndpoint(id, ERole.Console));
                Marshal.ThrowExceptionForHR(pc.SetDefaultEndpoint(id, ERole.Multimedia));
                Marshal.ThrowExceptionForHR(pc.SetDefaultEndpoint(id, ERole.Communications));
            }
            finally
            {
                Marshal.ReleaseComObject(pc);
            }
        }
    }
}
