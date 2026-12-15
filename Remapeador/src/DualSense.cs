using System;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace StageTourRemap
{
    // DualSense HID reports: USB 0x01, Bluetooth full 0x31 and Bluetooth simple 0x01.
    sealed class DualSense : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct Attributes { public int Size; public ushort Vendor, Product, Version; }
        [StructLayout(LayoutKind.Sequential)]
        struct Caps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort LinkNodes, InputButtons, InputValues, InputIndices, OutputButtons, OutputValues, OutputIndices, FeatureButtons, FeatureValues, FeatureIndices;
        }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string enumerator, IntPtr parent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, uint size, out uint required, IntPtr device);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        readonly object gate = new object();
        FileStream stream;
        XInput.State state;
        bool connected, hasState;
        DateTime received;
        int reportLength;
        public static string LastError = "DualSense não encontrado entre os dispositivos HID acessíveis.";
        public string Status { get { lock (gate) return hasState ? "Recebendo comandos HID." : "Aguardando o primeiro comando HID..."; } }

        public static DualSense Open()
        {
            LastError = "DualSense não encontrado entre os dispositivos HID acessíveis.";
            Guid guid; HidD_GetHidGuid(out guid);
            IntPtr set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, 0x12);
            if (set == new IntPtr(-1)) return null;
            try
            {
                for (uint i = 0; ; i++)
                {
                    var data = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                    uint size;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out size, IntPtr.Zero);
                    IntPtr detail = Marshal.AllocHGlobal((int)size);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref data, detail, size, out size, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        Caps caps;
                        // Bluetooth device paths do not necessarily contain VID_054C.
                        using (var query = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                        {
                            var attributes = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
                            if (query.IsInvalid || !HidD_GetAttributes(query, ref attributes) || attributes.Vendor != 0x054c ||
                                (attributes.Product != 0x0ce6 && attributes.Product != 0x0df2)) continue;
                            IntPtr preparsed;
                            if (!HidD_GetPreparsedData(query, out preparsed)) continue;
                            try { if (HidP_GetCaps(preparsed, out caps) != 0x00110000) continue; }
                            finally { HidD_FreePreparsedData(preparsed); }
                            if (caps.UsagePage != 1 || (caps.Usage != 4 && caps.Usage != 5) || caps.InputLength < 10) continue;
                        }
                        var handle = CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
                        if (handle.IsInvalid)
                        {
                            LastError = "DualSense encontrado, mas a leitura foi bloqueada: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                            handle.Dispose(); continue;
                        }
                        var pad = new DualSense();
                        try
                        {
                            pad.reportLength = caps.InputLength;
                            // A one-byte FileStream buffer avoids combining HID reports.
                            pad.stream = new FileStream(handle, FileAccess.Read, 1, true);
                            pad.connected = true;
                            pad.received = DateTime.UtcNow;
                            pad.ReadNext();
                            return pad;
                        }
                        catch (Exception ex) { LastError = "Falha ao abrir DualSense: " + ex.Message; pad.Dispose(); handle.Dispose(); }
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return null;
        }

        void ReadNext()
        {
            var buffer = new byte[reportLength];
            var source = stream;
            source.BeginRead(buffer, 0, buffer.Length, ar =>
            {
                try
                {
                    int count = source.EndRead(ar);
                    XInput.State next;
                    if (count == 0) { Dispose(); return; }
                    if (TryParse(buffer, count, out next))
                        lock (gate) { next.Packet = state.Packet + 1; state = next; hasState = true; received = DateTime.UtcNow; }
                    lock (gate) { if (!connected) return; }
                    ReadNext();
                }
                catch (Exception ex) { LastError = "Falha na leitura HID: " + ex.Message; Dispose(); }
            }, null);
        }

        public bool TryGetState(out XInput.State result)
        {
            lock (gate)
            {
                result = state;
                return connected && hasState && (DateTime.UtcNow - received).TotalSeconds < 2;
            }
        }

        public bool IsConnected { get { lock (gate) return connected && (DateTime.UtcNow - received).TotalSeconds < 5; } }

        internal static bool TryParse(byte[] report, int count, out XInput.State s)
        {
            s = new XInput.State();
            if (count < 10 || count > report.Length) return false;
            // Windows may pad Bluetooth simple reports to the HID collection's maximum length.
            bool simple = report[0] == 0x01 && count != 64;
            int offset = report[0] == 0x31 ? 2 : 1;
            if (report[0] != 0x01 && report[0] != 0x31) return false;
            if (!simple && count < offset + 10) return false;
            s.LX = Axis(report[offset], false); s.LY = Axis(report[offset + 1], true);
            s.RX = Axis(report[offset + 2], false); s.RY = Axis(report[offset + 3], true);
            int buttons = simple ? offset + 4 : offset + 7;
            s.LT = report[simple ? offset + 7 : offset + 4];
            s.RT = report[simple ? offset + 8 : offset + 5];
            byte a = report[buttons], b = report[buttons + 1], c = report[buttons + 2];
            int hat = a & 15;
            if (hat == 0 || hat == 1 || hat == 7) s.Buttons |= 1;
            if (hat == 3 || hat == 4 || hat == 5) s.Buttons |= 2;
            if (hat == 5 || hat == 6 || hat == 7) s.Buttons |= 4;
            if (hat == 1 || hat == 2 || hat == 3) s.Buttons |= 8;
            if ((a & 0x10) != 0) s.Buttons |= 0x4000;
            if ((a & 0x20) != 0) s.Buttons |= 0x1000;
            if ((a & 0x40) != 0) s.Buttons |= 0x2000;
            if ((a & 0x80) != 0) s.Buttons |= 0x8000;
            if ((b & 1) != 0) s.Buttons |= 0x100;
            if ((b & 2) != 0) s.Buttons |= 0x200;
            if ((b & 0x10) != 0) s.Buttons |= 0x20;
            if ((b & 0x20) != 0) s.Buttons |= 0x10;
            if ((b & 0x40) != 0) s.Buttons |= 0x40;
            if ((b & 0x80) != 0) s.Buttons |= 0x80;
            if ((c & 1) != 0) s.Buttons |= 0x400;
            return true;
        }

        static short Axis(byte value, bool invert)
        {
            int result = value >= 128 ? (value - 128) * 32767 / 127 : (value - 128) * 256;
            return (short)(invert ? (result == -32768 ? 32767 : -result) : result);
        }

        public void Dispose()
        {
            lock (gate) { connected = false; }
            if (stream != null) stream.Dispose();
        }
    }
}
