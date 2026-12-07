using System.Runtime.InteropServices;

namespace IslandShare.Services;

/// <summary>Interop mínima com Core Audio (Windows): volume do sistema e mudo do microfone.
/// Sem dependências externas — só COM + P/Invoke.</summary>
public static class CoreAudio
{
    private const int CLSCTX_ALL = 0x17;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [Guid("A95664D2-9614-4F35-A746-9C3FB54987C5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        // Ordem real da vtable: EnumAudioEndpoints, GetDefaultAudioEndpoint, GetDevice, ...
        int EnumAudioEndpoints(EDataFlow flow, uint stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(EDataFlow flow, ERole role, out IMMDevice device);
        int GetDevice(string id, out IMMDevice device);
        int RegisterEndpointNotificationCallback(IntPtr callback);
        int UnregisterEndpointNotificationCallback(IntPtr callback);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate([MarshalAs(UnmanagedType.LPStruct)] Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object device);
        int NotImpl1(); int NotImpl2(); int NotImpl3(); int NotImpl4(); int NotImpl5(); int NotImpl6();
    }

    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float levelDb, IntPtr eventContext);
        int SetMasterVolumeLevelScalar(float level, IntPtr eventContext);
        int GetMasterVolumeLevel(out float levelDb);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float levelDb, IntPtr eventContext);
        int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr eventContext);
        int GetChannelVolumeLevel(uint channel, out float levelDb);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        int GetVolumeStepInfo(out uint step, out uint stepCount);
        int VolumeStepUp(IntPtr eventContext);
        int VolumeStepDown(IntPtr eventContext);
        int QueryHardwareSupport(out uint hardwareSupportMask);
        int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
    }

    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E006B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        int GetPeakValue(out float peak);
        int GetMeteringChannelCount(out uint count);
        int GetChannelsPeakValues(uint count, [Out] float[] values);
        int QueryHardwareSupport(out uint mask);
    }

    private enum EDataFlow { Render = 0, Capture = 1, All = 2 }
    private enum ERole { Console = 0, Multimedia = 1, Communications = 2 }

    private static T? GetEndpoint<T>(EDataFlow flow) where T : class
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(flow, ERole.Multimedia, out var device));
            var iid = typeof(T).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(iid, CLSCTX_ALL, IntPtr.Zero, out var obj));
            return (T)obj;
        }
        catch { return null; }
    }

    public static float? GetMasterVolume()
    {
        var vol = GetEndpoint<IAudioEndpointVolume>(EDataFlow.Render);
        if (vol is null) return null;
        return vol.GetMasterVolumeLevelScalar(out var level) == 0 ? level : null;
    }

    public static void SetMasterVolume(float level)
    {
        var vol = GetEndpoint<IAudioEndpointVolume>(EDataFlow.Render);
        vol?.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 1), IntPtr.Zero);
    }

    public static void VolumeStepUp() => GetEndpoint<IAudioEndpointVolume>(EDataFlow.Render)?.VolumeStepUp(IntPtr.Zero);
    public static void VolumeStepDown() => GetEndpoint<IAudioEndpointVolume>(EDataFlow.Render)?.VolumeStepDown(IntPtr.Zero);

    /// <summary>Alterna o mudo do microfone padrão (todos os apps). Devolve o novo estado.</summary>
    public static bool? ToggleMicMute()
    {
        var vol = GetEndpoint<IAudioEndpointVolume>(EDataFlow.Capture);
        if (vol is null) return null;
        vol.GetMute(out var muted);
        vol.SetMute(!muted, IntPtr.Zero);
        return !muted;
    }

    public static bool? IsMicMuted()
    {
        var vol = GetEndpoint<IAudioEndpointVolume>(EDataFlow.Capture);
        if (vol is null) return null;
        vol.GetMute(out var muted);
        return muted;
    }

    /// <summary>Pico atual do microfone (0..1). &gt; 0,01 indica provável captura ativa.</summary>
    public static float? GetMicPeak()
    {
        var meter = GetEndpoint<IAudioMeterInformation>(EDataFlow.Capture);
        if (meter is null) return null;
        return meter.GetPeakValue(out var peak) == 0 ? peak : null;
    }
}
