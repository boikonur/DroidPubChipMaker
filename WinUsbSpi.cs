using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ChipMaker
{
    // Use only an existing WinUSB binding. Never install or switch drivers.
    internal sealed class WinUsbSpi : Programmer.ISpi
    {
        const string Device = @"USB\VID_1A86&PID_5512";
        const string EnumRoot = @"SYSTEM\CurrentControlSet\Enum\";
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
        static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid type, string id, [Out] char[] paths, uint size, uint flags);

        internal static string Find()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(EnumRoot + Device))
            {
                if (key == null) return null;
                string id = null;
                foreach (string instance in key.GetSubKeyNames())
                {
                    uint node;
                    string candidate = Device + "\\" + instance;
                    int result = CM_Locate_DevNodeW(out node, candidate, 0);
                    if (result == 13) continue; // CR_NO_SUCH_DEVNODE
                    if (result != 0) throw new IOException("Unable to enumerate CH341A adapters.");
                    if (id != null) throw new IOException("Connect only one CH341A programmer.");
                    id = candidate;
                }
                if (id == null) return null;
                string root = @"HKEY_LOCAL_MACHINE\" + EnumRoot + id;
                if (!String.Equals(Registry.GetValue(root,"Service",null) as string,"WinUSB",
                                   StringComparison.OrdinalIgnoreCase)) return null;
                var guids = Registry.GetValue(root + @"\Device Parameters","DeviceInterfaceGUIDs",null) as string[];
                foreach (string value in guids ?? new string[0])
                {
                    Guid type;
                    if (!Guid.TryParse(value, out type)) continue;
                    char[] paths = new char[4096];
                    if (CM_Get_Device_Interface_ListW(ref type,id,paths,(uint)paths.Length,0) != 0) continue;
                    foreach (string path in new string(paths).Split('\0'))
                        if (path.StartsWith(@"\\?\usb#vid_1a86&pid_5512#",StringComparison.OrdinalIgnoreCase))
                            return path;
                }
                throw new IOException("CH341A uses WinUSB but exposes no accessible device interface.");
            }
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
        [DllImport("winusb.dll")] static extern bool WinUsb_Initialize(SafeFileHandle file,out IntPtr usb);
        [DllImport("winusb.dll")] static extern bool WinUsb_Free(IntPtr usb);
        [DllImport("winusb.dll")] static extern bool WinUsb_SetPipePolicy(IntPtr usb,byte pipe,uint policy,uint length,ref uint value);
        [DllImport("winusb.dll")] static extern bool WinUsb_ReadPipe(IntPtr usb,byte pipe,[Out] byte[] bytes,uint size,out uint done,IntPtr overlapped);
        [DllImport("winusb.dll")] static extern bool WinUsb_WritePipe(IntPtr usb,byte pipe,byte[] bytes,uint size,out uint done,IntPtr overlapped);
        const byte Input = 0x82, Output = 0x02;
        SafeFileHandle file;
        IntPtr usb;

        internal WinUsbSpi(string path)
        {
            file = CreateFileW(path,0xc0000000,0,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
            try
            {
                uint timeout = 5000;
                if (file.IsInvalid || !WinUsb_Initialize(file,out usb) ||
                    !WinUsb_SetPipePolicy(usb,Input,3,4,ref timeout) ||
                    !WinUsb_SetPipePolicy(usb,Output,3,4,ref timeout))
                    throw new IOException("Cannot open CH341A exclusively with WinUSB.");
                Send(new byte[]{0xaa,0x61,0});
                Send(Idle);
            }
            catch { Dispose(); throw; }
        }

        static readonly byte[] Idle = {0xab,0xb7,0x7f,0x20};
        void Send(byte[] packet)
        {
            uint done;
            if (!WinUsb_WritePipe(usb,Output,packet,(uint)packet.Length,out done,IntPtr.Zero) || done != packet.Length)
                throw new IOException("Incomplete CH341A USB write.");
        }
        byte[] Receive(int size)
        {
            byte[] data = new byte[size];
            uint done;
            if (!WinUsb_ReadPipe(usb,Input,data,(uint)size,out done,IntPtr.Zero) || done != size)
                throw new IOException("Incomplete CH341A USB read.");
            return data;
        }

        static byte Reverse(int n)
        {
            n = ((n & 85) << 1) | ((n >> 1) & 85);
            n = ((n & 51) << 2) | ((n >> 2) & 51);
            return (byte)((n << 4) | (n >> 4));
        }

        internal static void Exchange(byte[] data, Action<byte[]> send, Func<int,byte[]> receive)
        {
            // CS0 must remain asserted across every USB chunk of a single SPI command.
            try
            {
                send(new byte[]{0xab,0xb6,0x7f,0x20});
                for (int offset=0; offset<data.Length; offset+=31)
                {
                    int count = Math.Min(31,data.Length-offset);
                    var packet = new byte[count+1];
                    packet[0] = 0xa8;
                    for (int i=0;i<count;i++) packet[i+1] = Reverse(data[offset+i]);
                    send(packet);
                    var reply = receive(count);
                    for (int i=0;i<count;i++) data[offset+i] = Reverse(reply[i]);
                }
            }
            finally { send(Idle); }
        }
        public void Transfer(byte[] data) { Exchange(data,Send,Receive); }
        public void Dispose()
        {
            if (usb != IntPtr.Zero) { WinUsb_Free(usb); usb = IntPtr.Zero; }
            file.Dispose();
        }
    }
}
