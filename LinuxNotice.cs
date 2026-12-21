using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using UnityEngine;

namespace HustleByEar
{
    // On Linux the F keys need the launcher that the Linux installer puts in place. The updater only replaces the mod file,
    // so people who installed 3.3.0 or older have to run the new installer once. This tells them, at the first 3 game starts.
    internal static class LinuxNotice
    {
        private const int Times = 3;

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);

        public static void Init(ConfigFile cfg, MonoBehaviour host)
        {
            if (GetProcAddress(GetModuleHandle("ntdll.dll"), "wine_get_version") == IntPtr.Zero) return; // Windows
            bool found = HasLauncher(Environment.GetEnvironmentVariable("HBE_LAUNCHER"), Environment.GetEnvironmentVariable("WINEHOMEDIR"), File.Exists);
            Plugin.Log.LogInfo("Linux, launcher for the F keys found: " + found);
            if (found) return;
            ConfigEntry<int> said = cfg.Bind("Linux", "InstallerNoticeCount", 0, "How often the mod has said that the F keys need the new Linux installer. It stops after " + Times + " times.");
            if (said.Value < Times) host.StartCoroutine(Say(said));
        }

        // The launcher sets HBE_LAUNCHER. The launcher from before 3.3.1 did not, so look for its file as well.
        // Wine gives the Linux home folder as \??\unix\home\name or \??\Z:\home\name.
        internal static bool HasLauncher(string flag, string home, Func<string, bool> exists)
        {
            if (!string.IsNullOrEmpty(flag)) return true;
            if (string.IsNullOrEmpty(home)) return false;
            if (home.StartsWith(@"\??\", StringComparison.Ordinal)) home = home.Substring(4);
            if (home.StartsWith(@"unix\", StringComparison.OrdinalIgnoreCase)) home = @"Z:\" + home.Substring(5);
            return exists(home.TrimEnd('\\') + @"\.local\share\hustle-by-ear\linux-launch.sh");
        }

        private static IEnumerator Say(ConfigEntry<int> said)
        {
            yield return new WaitForSecondsRealtime(20f); // after the first messages and the update check
            said.Value++;
            Speech.Say("If F keys such as F1 do nothing in the game, close it, download the new Linux installer from the Hustle by Ear page on GitHub, and run it once.", false);
        }
    }
}
