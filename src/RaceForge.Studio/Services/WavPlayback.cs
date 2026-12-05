using System.Runtime.InteropServices;

namespace RaceForge.Studio.Services;

/// <summary>
/// Plays a wav through winmm PlaySound. Ogg is not sent to that API.
/// </summary>
public static class WavPlayback
{
    private const uint SoundFileName = 0x00020000;
    private const uint SoundAsync = 0x0001;
    private const uint SoundNoDefault = 0x0002;

    public static bool TryPlay(string path, out string message)
    {
        if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            message = "Playback is implemented for wav only. The Play button did not call an audio API.";
            return false;
        }
        if (!File.Exists(path))
        {
            message = "The assigned wav is not on disk. PlaySound was not called.";
            return false;
        }
        var accepted = PlaySound(path, IntPtr.Zero, SoundFileName | SoundAsync | SoundNoDefault);
        message = accepted
            ? $"PlaySound accepted {Path.GetFileName(path)}."
            : $"PlaySound returned false for {path}.";
        return accepted;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);
}
