using NAudio.CoreAudioApi;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SoundSplitter;

public sealed record AudioApp(string DeviceId, string Key, string Name, uint[] Pids, float Volume, bool Muted);
public sealed record Output(string Id, string Name, float Volume, bool Muted, List<AudioApp> Apps);

public sealed class Audio : IDisposable
{
    readonly MMDeviceEnumerator enumerator = new();
    public string DefaultId() { using var d = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); return d.ID; }
    public List<Output> Read()
    {
        var result = new List<Output>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        using (device)
        {
            var apps = new List<AudioApp>();
            try {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                using (var s = sessions[i])
                {
                    try {
                        var pid = s.GetProcessID;
                        if ((int)s.State == 2) continue;
                        string name = pid == 0 ? "Systemsounds" : "PID " + pid;
                        string key = name;
                        if (pid != 0) {
                            using var process = Process.GetProcessById((int)pid);
                            name = process.ProcessName;
                            key = name;
                            try { key = process.MainModule?.FileName ?? key; } catch { }
                        }
                        apps.Add(new(device.ID, key, name, new[] {pid}, s.SimpleAudioVolume.Volume, s.SimpleAudioVolume.Mute));
                    } catch { /* session can disappear while enumerating */ }
                }
            } catch { /* disconnected during enumeration */ }
            try {
                var grouped = apps.GroupBy(a => a.Key, StringComparer.OrdinalIgnoreCase).Select(g =>
                    new AudioApp(device.ID, g.Key, g.First().Name, g.SelectMany(a=>a.Pids).Distinct().ToArray(),
                        g.First().Volume, g.All(a=>a.Muted))).OrderBy(a=>a.Name).ToList();
                result.Add(new(device.ID, device.FriendlyName, device.AudioEndpointVolume.MasterVolumeLevelScalar,
                    device.AudioEndpointVolume.Mute, grouped));
            } catch { }
        }
        return result.OrderBy(x => x.Name).ToList();
    }
    public void DeviceVolume(string id, float? volume, bool? mute)
    {
        using var d = enumerator.GetDevice(id);
        if (volume.HasValue) d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume.Value, 0, 1);
        if (mute.HasValue) d.AudioEndpointVolume.Mute = mute.Value;
    }
    public void AppVolume(AudioApp app, float? volume, bool? mute)
    {
        using var d = enumerator.GetDevice(app.DeviceId);
        var sessions = d.AudioSessionManager.Sessions;
        bool found = false;
        for (int i = 0; i < sessions.Count; i++)
        using (var s = sessions[i])
        {
            if (!app.Pids.Contains(s.GetProcessID)) continue;
            if (volume.HasValue) s.SimpleAudioVolume.Volume = Math.Clamp(volume.Value,0,1);
            // Mute is a separate Core Audio flag. Never replace the saved scalar with zero.
            if (mute.HasValue) s.SimpleAudioVolume.Mute = mute.Value;
            found = true;
        }
        if (!found) throw new InvalidOperationException("Die Anwendung hat keine aktuelle Audiositzung. Bitte aktualisieren.");
    }
    public void Route(AudioApp app, string? endpoint)
    {
        if (app.Pids.Contains(0u)) throw new InvalidOperationException("Systemsounds können nicht pro Prozess verschoben werden.");
        if (endpoint != null) { using var d = enumerator.GetDevice(endpoint); if (d.State != DeviceState.Active) throw new InvalidOperationException("Ausgang ist nicht verfügbar."); }
        foreach (uint pid in app.Pids) Routing.Set(pid, endpoint);
    }
    public void Dispose() => enumerator.Dispose();
}

// Windows' internal AudioPolicyConfig WinRT API: two known interface revisions.
// IInspectable has six base slots; the endpoint setter follows 19 interface slots.
// Reference for ABI: File-New-Project/EarTrumpet (MIT), interop MMDeviceAPI variants.
// This is an undocumented Windows interface; HRESULT errors are surfaced to the UI.
internal static class Routing
{
    [DllImport("combase.dll", CharSet=CharSet.Unicode)]
    static extern int WindowsCreateString(string text, uint length, out IntPtr value);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr value);
    [DllImport("combase.dll")] static extern int RoInitialize(uint initType);
    [DllImport("combase.dll")] static extern void RoUninitialize();
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr name, ref Guid iid, out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Setter(IntPtr self, uint pid, int flow, int role, IntPtr endpoint);
    static IntPtr HString(string text)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(text,(uint)text.Length,out IntPtr h));
        return h;
    }
    public static void Set(uint pid, string? endpoint)
    {
        IntPtr name = IntPtr.Zero, factory = IntPtr.Zero, h = IntPtr.Zero;
        int init = RoInitialize(0); // STA, matching WPF UI thread
        if (init < 0 && init != unchecked((int)0x80010106)) Marshal.ThrowExceptionForHR(init);
        try {
            name = HString("Windows.Media.Internal.AudioPolicyConfig");
            Guid iid = new("ab3d4648-e242-459f-b02f-541c70306324");
            int hr = RoGetActivationFactory(name,ref iid,out factory);
            if (hr < 0) {
                if (factory != IntPtr.Zero) { Marshal.Release(factory); factory = IntPtr.Zero; }
                iid = new("2a59116d-6c4f-45e0-a74f-707e3fef9258");
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(name,ref iid,out factory));
            }
            if (endpoint != null)
                h = HString(@"\\?\SWD#MMDEVAPI#" + endpoint + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}");
            IntPtr slot = Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), 25 * IntPtr.Size);
            var setter = Marshal.GetDelegateForFunctionPointer<Setter>(slot);
            // Render, console and multimedia roles; communications remain untouched.
            Marshal.ThrowExceptionForHR(setter(factory,pid,0,1,h));
            Marshal.ThrowExceptionForHR(setter(factory,pid,0,0,h));
        } finally {
            if (h != IntPtr.Zero) WindowsDeleteString(h);
            if (factory != IntPtr.Zero) Marshal.Release(factory);
            if (name != IntPtr.Zero) WindowsDeleteString(name);
            if (init >= 0) RoUninitialize();
        }
    }
}
