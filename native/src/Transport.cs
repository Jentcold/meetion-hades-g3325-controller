// HID transport for the Hades config interface (MI_02). Port of transport.py.
// Feature reports are 9 bytes (report ID 0 + 8), output reports 33 bytes (ID 0 + 32).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Hades;

public class DeviceGone : Exception { public DeviceGone(string m) : base(m) { } }

public interface ITransport : IDisposable
{
    void SendFeature(byte[] b8);
    void WriteOutput(byte[] b32);
    byte[] GetFeature();
}

public sealed class HidTransport : ITransport
{
    public const string VidPidMi = "vid_04d9&pid_a09f&mi_02";
    SafeFileHandle _h;

    HidTransport(SafeFileHandle h) { _h = h; }

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr res; }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(ref Guid g, string e, IntPtr hwnd, int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr dev, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int need, IntPtr devInfo);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, int share, IntPtr sec, int disp, int flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, byte[] buf, int len, out int written, IntPtr ov);

    public static List<string> FindPaths(string match = VidPidMi)
    {
        var o = new List<string>();
        HidD_GetHidGuid(out var g);
        var set = SetupDiGetClassDevsW(ref g, null, IntPtr.Zero, 0x12);       // PRESENT | DEVICEINTERFACE
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return o;
        try
        {
            for (int i = 0; ; i++)
            {
                var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                SetupDiGetDeviceInterfaceDetailW(set, ref d, IntPtr.Zero, 0, out int need, IntPtr.Zero);
                if (need <= 0) continue;
                var buf = Marshal.AllocHGlobal(need);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetailW(set, ref d, buf, need, out _, IntPtr.Zero))
                    {
                        var p = Marshal.PtrToStringUni(buf + 4);
                        if (p != null && p.ToLowerInvariant().Contains(match)) o.Add(p);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return o;
    }

    public static bool IsPresent()
    {
        try { return FindPaths().Count > 0; }
        catch (Exception) { return false; }
    }

    public static ITransport Open()
    {
        var paths = FindPaths();
        if (paths.Count == 0) throw new DeviceGone("Hades mouse not found");
        var h = CreateFileW(paths[0], 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);  // R/W, share R/W, OPEN_EXISTING
        if (h.IsInvalid) throw new DeviceGone($"cannot open mouse (error {Marshal.GetLastWin32Error()})");
        return new HidTransport(h);
    }

    public void SendFeature(byte[] b8)
    {
        var buf = new byte[9];
        Array.Copy(b8, 0, buf, 1, 8);
        if (!HidD_SetFeature(_h, buf, 9)) throw new DeviceGone($"SET_FEATURE failed (error {Marshal.GetLastWin32Error()})");
    }

    public void WriteOutput(byte[] b32)
    {
        var buf = new byte[33];
        Array.Copy(b32, 0, buf, 1, Math.Min(32, b32.Length));
        if (!WriteFile(_h, buf, 33, out int n, IntPtr.Zero) || n != 33)
            throw new DeviceGone($"output report failed (error {Marshal.GetLastWin32Error()})");
    }

    public byte[] GetFeature()
    {
        var buf = new byte[9];
        if (!HidD_GetFeature(_h, buf, 9)) throw new DeviceGone($"GET_FEATURE failed (error {Marshal.GetLastWin32Error()})");
        var o = new byte[8];
        Array.Copy(buf, 1, o, 0, 8);
        return o;
    }

    public void Dispose() { _h?.Dispose(); _h = null; }
}
