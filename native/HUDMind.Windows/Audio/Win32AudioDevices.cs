using System.Runtime.InteropServices;

namespace HUDMind.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct WAVEFORMATEX
{
    public ushort wFormatTag;
    public ushort nChannels;
    public uint nSamplesPerSec;
    public uint nAvgBytesPerSec;
    public ushort nBlockAlign;
    public ushort wBitsPerSample;
    public ushort cbSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WAVEHDR
{
    public IntPtr lpData;
    public uint dwBufferLength;
    public uint dwBytesRecorded;
    public IntPtr dwUser;
    public uint dwFlags;
    public uint dwLoops;
    public IntPtr lpNext;
    public IntPtr reserved;
}

/// <summary>
/// Zero-NuGet Win32/WASAPI audio endpoint enumeration:
/// uses Core Audio WASAPI COM (`PKEY_Device_FriendlyName`) for full untruncated device names
/// (avoiding WinMM's 31-character truncation) while resolving exact WinMM device IDs safely
/// with `WAVE_MAPPER` fallback and backward compatibility for legacy 31-char saved names.
/// </summary>
public static class Win32AudioDevices
{
    public const int WaveMapper = -1;
    internal const uint WhdrDone = 0x00000001;
    internal const int WavErrStillPlaying = 33;

    private const int DataFlowRender = 0;
    private const int DataFlowCapture = 1;
    private const uint DeviceStateActive = 0x00000001;
    private const uint StgmRead = 0x00000000;
    private const ushort VtLpwstr = 31;

    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly PROPERTYKEY PkeyDeviceFriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct WAVEOUTCAPSW
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
        public uint dwSupport;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct WAVEINCAPSW
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr ptr;
        public IntPtr ptr2;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int waveOutGetDevCapsW(UIntPtr uDeviceID, out WAVEOUTCAPSW pwoc, uint cbwoc);

    [DllImport("winmm.dll")]
    private static extern uint waveInGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int waveInGetDevCapsW(UIntPtr uDeviceID, out WAVEINCAPSW pwic, uint cbwic);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    private static List<(int Id, string Name)> GetInputDevices()
    {
        uint count = waveInGetNumDevs();
        var list = new List<(int Id, string Name)>((int)Math.Min(count, 32));
        uint size = (uint)Marshal.SizeOf<WAVEINCAPSW>();
        for (uint i = 0; i < count && i < 32; i++)
        {
            if (waveInGetDevCapsW((UIntPtr)i, out var caps, size) == 0 && !string.IsNullOrWhiteSpace(caps.szPname))
                list.Add(((int)i, caps.szPname.Trim()));
        }
        return list;
    }

    private static List<(int Id, string Name)> GetOutputDevices()
    {
        uint count = waveOutGetNumDevs();
        var list = new List<(int Id, string Name)>((int)Math.Min(count, 32));
        uint size = (uint)Marshal.SizeOf<WAVEOUTCAPSW>();
        for (uint i = 0; i < count && i < 32; i++)
        {
            if (waveOutGetDevCapsW((UIntPtr)i, out var caps, size) == 0 && !string.IsNullOrWhiteSpace(caps.szPname))
                list.Add(((int)i, caps.szPname.Trim()));
        }
        return list;
    }

    public static string[] GetInputDeviceNames()
    {
        var wasapi = EnumerateWasapiFriendlyNames(DataFlowCapture);
        if (wasapi.Length > 0)
            return wasapi;
        return [.. GetInputDevices().Select(d => d.Name)];
    }

    public static string[] GetOutputDeviceNames()
    {
        var wasapi = EnumerateWasapiFriendlyNames(DataFlowRender);
        if (wasapi.Length > 0)
            return wasapi;
        return [.. GetOutputDevices().Select(d => d.Name)];
    }

    public static int ResolveInputDeviceId(string? deviceName) =>
        ResolveByName(GetInputDevices(), deviceName);

    public static int ResolveOutputDeviceId(string? deviceName) =>
        ResolveByName(GetOutputDevices(), deviceName);

    /// <summary>
    /// Matches full WASAPI friendly names cleanly against WinMM's 31-character truncated szPname
    /// (and vice versa for legacy saved config names).
    /// </summary>
    public static bool IsDeviceNameMatch(string candidateName, string requestedName)
    {
        if (string.IsNullOrWhiteSpace(candidateName) || string.IsNullOrWhiteSpace(requestedName))
            return false;

        var c = candidateName.Trim();
        var r = requestedName.Trim();
        if (string.Equals(c, r, StringComparison.OrdinalIgnoreCase))
            return true;

        // WinMM szPname caps at 31 chars (32 including null terminator)
        if (c.Length >= 28 && r.StartsWith(c, StringComparison.OrdinalIgnoreCase))
            return true;
        if (r.Length >= 28 && c.StartsWith(r, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static int ResolveByName(List<(int Id, string Name)> devices, string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return WaveMapper;

        var target = deviceName.Trim();
        // Pass 1: exact match
        foreach (var (id, name) in devices)
        {
            if (string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
                return id;
        }
        // Pass 2: 31-char WinMM truncation prefix match (full WASAPI name -> WinMM szPname)
        foreach (var (id, name) in devices)
        {
            if (IsDeviceNameMatch(name, target))
                return id;
        }
        return WaveMapper;
    }

    internal static string[] EnumerateWasapiFriendlyNames(int dataFlow)
    {
        var result = new List<string>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        try
        {
            var enumType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator, throwOnError: false);
            if (enumType is null) return [];
            enumerator = Activator.CreateInstance(enumType) as IMMDeviceEnumerator;
            if (enumerator is null) return [];

            if (enumerator.EnumAudioEndpoints(dataFlow, DeviceStateActive, out collection) != 0 || collection is null)
                return [];

            if (collection.GetCount(out uint count) != 0 || count == 0)
                return [];

            uint limit = Math.Min(count, 32u);
            for (uint i = 0; i < limit; i++)
            {
                IMMDevice? dev = null;
                try
                {
                    if (collection.Item(i, out dev) != 0 || dev is null)
                        continue;
                    var name = ReadFriendlyName(dev);
                    if (!string.IsNullOrWhiteSpace(name) && !result.Contains(name, StringComparer.OrdinalIgnoreCase))
                        result.Add(name);
                }
                finally
                {
                    ReleaseCom(dev);
                }
            }
        }
        catch
        {
            return [];
        }
        finally
        {
            ReleaseCom(collection);
            ReleaseCom(enumerator);
        }
        return [.. result];
    }

    internal static string? ReadFriendlyName(object mmDeviceCom)
    {
        if (mmDeviceCom is not IMMDevice device)
            return null;

        IPropertyStore? store = null;
        var pv = default(PROPVARIANT);
        try
        {
            if (device.OpenPropertyStore(StgmRead, out store) != 0 || store is null)
                return null;
            var key = PkeyDeviceFriendlyName;
            if (store.GetValue(ref key, out pv) != 0)
                return null;
            if (pv.vt == VtLpwstr && pv.ptr != IntPtr.Zero)
                return Marshal.PtrToStringUni(pv.ptr)?.Trim();
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            try { _ = PropVariantClear(ref pv); } catch { }
            ReleaseCom(store);
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try { Marshal.ReleaseComObject(obj); } catch { }
        }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        [PreserveSig] int GetState(out int pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int Commit();
    }
}
