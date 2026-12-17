using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Isla;

internal static class AudioDevices
{
    public readonly record struct Output(string Id, string Name, bool IsDefault);

    public static List<Output> Outputs()
    {
        var list = new List<Output>();
        try
        {
            using var devices = new MMDeviceEnumerator();
            string current = "";
            if (devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                current = device.ID;
            }
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device) list.Add(new Output(device.ID, device.FriendlyName, device.ID == current));
            }
        }
        catch (Exception error) { Log.Error("Audio: listar las salidas", error); }
        return list;
    }

    public static void SetDefaultOutput(string id)
    {
        IPolicyConfig? policy = null;
        try
        {
            policy = (IPolicyConfig)new PolicyConfigClient();
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Console));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Multimedia));
        }
        catch (Exception error) { Log.Error("Audio: cambiar la salida", error); }
        finally
        {
            if (policy != null && Marshal.IsComObject(policy)) Marshal.ReleaseComObject(policy);
        }
    }

    public static bool? MicMuted()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var mics = DefaultMics(devices);
            if (mics.Count == 0) return null;
            try { return mics.All(m => m.AudioEndpointVolume.Mute); }
            finally { foreach (var m in mics) m.Dispose(); }
        }
        catch (Exception error)
        {
            Log.Error("Audio: micrófono", error);
            return null;
        }
    }

    public static bool? ToggleMic()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var mics = DefaultMics(devices);
            if (mics.Count == 0) return null;
            try
            {
                bool target = !mics.All(m => m.AudioEndpointVolume.Mute);
                foreach (var m in mics) m.AudioEndpointVolume.Mute = target;
                return target;
            }
            finally { foreach (var m in mics) m.Dispose(); }
        }
        catch (Exception error)
        {
            Log.Error("Audio: micrófono", error);
            return null;
        }
    }

    private static List<MMDevice> DefaultMics(MMDeviceEnumerator devices)
    {
        var result = new List<MMDevice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in new[] { Role.Communications, Role.Multimedia })
        {
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Capture, role)) continue;
            var mic = devices.GetDefaultAudioEndpoint(DataFlow.Capture, role);
            if (seen.Add(mic.ID)) result.Add(mic);
            else mic.Dispose();
        }
        return result;
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void Unused1();
        void Unused2();
        void Unused3();
        void Unused4();
        void Unused5();
        void Unused6();
        void Unused7();
        void Unused8();
        void Unused9();
        void Unused10();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, Role role);
    }
}
