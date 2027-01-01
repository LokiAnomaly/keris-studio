#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public class HidInfo {
    public string Path;
    public int Vid;
    public int Pid;
    public int UsagePage;
    public int Usage;
    public int InLen;
    public int OutLen;
}

public class KerisHid : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                      NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                      NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct OVERLAPPED { public IntPtr Internal; public IntPtr InternalHigh; public int Offset; public int OffsetHigh; public IntPtr hEvent; }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS caps);
    [DllImport("hid.dll")] static extern bool HidD_FlushQueue(SafeFileHandle h);
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int flags);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr di, ref Guid g, int idx, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, int size, out int req, IntPtr di);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, IntPtr buf, uint n, IntPtr written, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr buf, uint n, IntPtr read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out uint n, bool wait);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIo(SafeFileHandle h);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)] static extern IntPtr CreateEvent(IntPtr attr, bool manual, bool initial, string name);
    [DllImport("kernel32.dll")] static extern bool ResetEvent(IntPtr ev);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, FILE_SHARE_RW = 3, OPEN_EXISTING = 3;
    const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    const int ERROR_IO_PENDING = 997;

    SafeFileHandle h;
    public int InLen;
    public int OutLen;

    static int HexAfter(string path, string tag) {
        int i = path.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return -1;
        string s = path.Substring(i + tag.Length, 4);
        int v;
        return int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out v) ? v : -1;
    }

    public static List<HidInfo> Enumerate(int vidFilter) {
        List<HidInfo> result = new List<HidInfo>();
        Guid hidGuid; HidD_GetHidGuid(out hidGuid);
        IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        SP_DEVICE_INTERFACE_DATA d = new SP_DEVICE_INTERFACE_DATA();
        d.cbSize = Marshal.SizeOf(d);
        for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, i, ref d); i++) {
            int req; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out req, IntPtr.Zero);
            IntPtr buf = Marshal.AllocHGlobal(req);
            try {
                Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, req, out req, IntPtr.Zero)) continue;
                string path = Marshal.PtrToStringAuto(IntPtr.Add(buf, 4));
                int vid = HexAfter(path, "vid_");
                if (vid != vidFilter) continue;
                using (SafeFileHandle h = CreateFile(path, 0, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero)) {
                    if (h.IsInvalid) continue;
                    IntPtr pp;
                    if (!HidD_GetPreparsedData(h, out pp)) continue;
                    HIDP_CAPS c; HidP_GetCaps(pp, out c); HidD_FreePreparsedData(pp);
                    HidInfo info = new HidInfo();
                    info.Path = path; info.Vid = vid; info.Pid = HexAfter(path, "pid_");
                    info.UsagePage = c.UsagePage; info.Usage = c.Usage;
                    info.InLen = c.InputReportByteLength; info.OutLen = c.OutputReportByteLength;
                    result.Add(info);
                }
            } finally { Marshal.FreeHGlobal(buf); }
        }
        SetupDiDestroyDeviceInfoList(set);
        return result;
    }

    public static KerisHid Open(HidInfo info) {
        SafeFileHandle h = CreateFile(info.Path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero,
                                      OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid)
            throw new IOException("Could not open the device (Win32 error " + Marshal.GetLastWin32Error() +
                                  "). Close Armoury Crate and try again.");
        KerisHid k = new KerisHid();
        k.h = h; k.InLen = info.InLen; k.OutLen = info.OutLen;
        return k;
    }

    static void FillOverlapped(IntPtr ov, IntPtr ev) {
        OVERLAPPED o = new OVERLAPPED();
        o.hEvent = ev;
        Marshal.StructureToPtr(o, ov, false);
    }

    // Writes one output report and returns the first input report (first byte = report ID) that
    // `match` accepts, or the next one if there is no `match`. Other reports are skipped.
    public byte[] Transfer(byte[] outBuf, int timeoutMs, Func<byte[], bool> match = null) {
        if (outBuf.Length != OutLen) throw new ArgumentException("output buffer must be " + OutLen + " bytes");
        HidD_FlushQueue(h);                      // drop stale input reports
        IntPtr ev = CreateEvent(IntPtr.Zero, true, false, null);
        IntPtr ov = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(OVERLAPPED)));
        IntPtr wbuf = Marshal.AllocHGlobal(OutLen);
        IntPtr rbuf = Marshal.AllocHGlobal(InLen);
        uint n;
        try {
            Marshal.Copy(outBuf, 0, wbuf, OutLen);

            FillOverlapped(ov, ev);
            bool ok = WriteFile(h, wbuf, (uint)OutLen, IntPtr.Zero, ov);
            int err = Marshal.GetLastWin32Error();
            if (!ok && err != ERROR_IO_PENDING) throw new IOException("WriteFile failed, Win32 error " + err);
            if (WaitForSingleObject(ev, (uint)timeoutMs) != 0) {
                CancelIo(h); GetOverlappedResult(h, ov, out n, true);
                throw new TimeoutException("no acknowledgement of the write within " + timeoutMs + " ms");
            }

            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            while (true) {
                int left = timeoutMs - (int)clock.ElapsedMilliseconds;
                if (left <= 0) throw new TimeoutException("no matching reply within " + timeoutMs + " ms");
                ResetEvent(ev);
                FillOverlapped(ov, ev);
                ok = ReadFile(h, rbuf, (uint)InLen, IntPtr.Zero, ov);
                err = Marshal.GetLastWin32Error();
                if (!ok && err != ERROR_IO_PENDING) throw new IOException("ReadFile failed, Win32 error " + err);
                if (WaitForSingleObject(ev, (uint)left) != 0) {
                    CancelIo(h); GetOverlappedResult(h, ov, out n, true);
                    throw new TimeoutException("no matching reply within " + timeoutMs + " ms");
                }
                if (!GetOverlappedResult(h, ov, out n, false)) throw new IOException("GetOverlappedResult failed");
                byte[] res = new byte[n];
                Marshal.Copy(rbuf, res, 0, (int)n);
                if (match == null || match(res)) return res;
            }
        } finally {
            Marshal.FreeHGlobal(wbuf); Marshal.FreeHGlobal(rbuf); Marshal.FreeHGlobal(ov); CloseHandle(ev);
        }
    }

    public void Dispose() { if (h != null) h.Dispose(); }
}
