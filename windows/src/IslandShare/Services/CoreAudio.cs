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

    // ---------- Mixer por app (v2): sessões de áudio via IAudioSessionManager2 ----------

    [Guid("BFA971F1-4D5E-40BB-935E-967039BFBEE4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager
    {
        int GetAudioSessionControl([MarshalAs(UnmanagedType.LPStruct)] Guid sessionId, uint streamFlags,
            out IAudioSessionControl sessionControl);
        int GetSimpleAudioVolume([MarshalAs(UnmanagedType.LPStruct)] Guid sessionId, uint streamFlags,
            out ISimpleAudioVolume audioVolume);
    }

    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2 : IAudioSessionManager
    {
        int GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
        int RegisterSessionNotification(IntPtr notification);
        int UnregisterSessionNotification(IntPtr notification);
        int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr notification);
        int UnregisterDuckNotification(IntPtr notification);
    }

    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        int GetCount(out int count);
        int GetSession(int index, out IAudioSessionControl session);
    }

    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        int GetState(out int state); // 0 = inativa, 1 = ativa, 2 = expirada
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr eventContext);
        int GetGroupingParam(out Guid groupingParam);
        int SetGroupingParam([MarshalAs(UnmanagedType.LPStruct)] Guid groupingParam, IntPtr eventContext);
        int RegisterAudioSessionNotification(IntPtr notification);
        int UnregisterAudioSessionNotification(IntPtr notification);
    }

    [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2 : IAudioSessionControl
    {
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        int GetProcessId(out uint processId);
        int IsSystemSoundsSession([MarshalAs(UnmanagedType.Bool)] out bool isSystem);
        int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        int SetMasterVolume(float level, IntPtr eventContext);
        int GetMasterVolume(out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    public sealed record AudioSessionInfo(
        string InstanceId, string Name, uint ProcessId, float Volume, bool Muted, float Peak);

    /// <summary>Sessões de áudio não expiradas do dispositivo de saída padrão,
    /// com volume e pico atual. Lista vazia = nenhum app com sessão (ou API indisponível).</summary>
    public static IReadOnlyList<AudioSessionInfo> GetAudioSessions()
    {
        var list = new List<AudioSessionInfo>();
        try
        {
            var manager = GetEndpoint<IAudioSessionManager2>(EDataFlow.Render);
            if (manager is null) return list;
            if (manager.GetSessionEnumerator(out var enumerator) != 0 || enumerator is null) return list;
            if (enumerator.GetCount(out var count) != 0) return list;
            for (var i = 0; i < count; i++)
            {
                try
                {
                    if (enumerator.GetSession(i, out var control) != 0 || control is null) continue;
                    var control2 = (IAudioSessionControl2)control;
                    control.GetState(out var state);
                    if (state == 2) continue; // expirada
                    control2.GetSessionInstanceIdentifier(out var instanceId);
                    control2.GetProcessId(out var pid);
                    control.GetDisplayName(out var displayName);
                    var name = !string.IsNullOrWhiteSpace(displayName) ? displayName : ProcessName(pid);
                    float volume = 1, peak = 0;
                    var muted = false;
                    if (control.GetGroupingParam(out var guid) == 0
                        && manager.GetSimpleAudioVolume(guid, 0, out var simple) == 0 && simple is not null)
                    {
                        simple.GetMasterVolume(out volume);
                        simple.GetMute(out muted);
                    }
                    try
                    {
                        var meter = (IAudioMeterInformation)control;
                        meter.GetPeakValue(out peak);
                    }
                    catch { /* sem medidor para esta sessão */ }
                    list.Add(new AudioSessionInfo(instanceId ?? "", name, pid, volume, muted, peak));
                }
                catch { /* uma sessão ruim não derruba o mixer */ }
            }
        }
        catch { }
        return list;
    }

    /// <summary>Define o volume (0..1) de uma sessão, localizada pelo InstanceId.</summary>
    public static void SetSessionVolume(string instanceId, float level)
    {
        try
        {
            var manager = GetEndpoint<IAudioSessionManager2>(EDataFlow.Render);
            if (manager is null) return;
            if (manager.GetSessionEnumerator(out var enumerator) != 0 || enumerator is null) return;
            if (enumerator.GetCount(out var count) != 0) return;
            for (var i = 0; i < count; i++)
            {
                if (enumerator.GetSession(i, out var control) != 0 || control is null) continue;
                var control2 = (IAudioSessionControl2)control;
                control2.GetSessionInstanceIdentifier(out var id);
                if (!string.Equals(id, instanceId, StringComparison.Ordinal)) continue;
                if (control.GetGroupingParam(out var guid) == 0
                    && manager.GetSimpleAudioVolume(guid, 0, out var simple) == 0 && simple is not null)
                    simple.SetMasterVolume(Math.Clamp(level, 0, 1), IntPtr.Zero);
                return;
            }
        }
        catch { }
    }

    private static string ProcessName(uint pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return "App de áudio"; }
    }
}
