using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Isla;

/// <summary>Salidas de audio y micrófono, para el menú de la píldora.</summary>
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
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            // Como el selector de Windows: la salida normal. La de llamadas no se toca
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Console));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, Role.Multimedia));
        }
        catch (Exception error) { Log.Error("Audio: cambiar la salida", error); }
    }

    /// <summary>Si el micrófono está silenciado; null si no hay ninguno.</summary>
    public static bool? MicMuted() => WithMic(mic => mic.AudioEndpointVolume.Mute);

    public static void ToggleMic() => WithMic(mic => mic.AudioEndpointVolume.Mute = !mic.AudioEndpointVolume.Mute);

    private static bool? WithMic(Func<MMDevice, bool> action)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)) return null;
            using var mic = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            return action(mic);
        }
        catch (Exception error)
        {
            Log.Error("Audio: micrófono", error);
            return null;
        }
    }

    // Windows no publica cómo cambiar la salida predeterminada: esta es la interfaz que usa su panel de sonido
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // Los diez primeros no se usan; están para que SetDefaultEndpoint quede en su posición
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
