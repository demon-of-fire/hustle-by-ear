using System;
using System.Collections;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Networking;

namespace HustleByEar
{
    // Once per game start, asks GitHub for the newest release. A newer mod file is downloaded, checked and put in place,
    // and the next game start uses it. Nothing about the player or the PC is sent.
    internal static class Updater
    {
        public const string Version = "3.3.0";
        private const string Latest = "https://api.github.com/repos/demon-of-fire/hustle-by-ear/releases/latest";
        private const string Downloads = "https://github.com/demon-of-fire/hustle-by-ear/releases/download/";

        [Serializable] private class Asset { public string name = "", digest = "", browser_download_url = ""; }
        [Serializable] private class Release { public string tag_name = ""; public Asset[] assets = new Asset[0]; }

        public static void Init(ConfigFile cfg, MonoBehaviour host, string file)
        {
            ConfigEntry<bool> auto = cfg.Bind("Updates", "Automatic", true, "When the game starts, look on GitHub for a newer version of the mod and download it. It is used from the next game start.");
            UpdateFile.CleanUp(file);
            if (auto.Value) host.StartCoroutine(Check(file));
        }

        private static IEnumerator Check(string file)
        {
            yield return new WaitForSecondsRealtime(10f); // let the game start and the first messages finish
            string json;
            using (UnityWebRequest ask = UnityWebRequest.Get(Latest))
            {
                ask.timeout = 20;
                yield return ask.SendWebRequest();
                if (ask.result != UnityWebRequest.Result.Success) { Plugin.Log.LogInfo("Update check: " + ask.error); yield break; }
                json = ask.downloadHandler.text;
            }
            Release found = null;
            try { found = JsonUtility.FromJson<Release>(json); }
            catch (Exception e) { Plugin.Log.LogWarning("Update check: " + e.Message); }
            if (found == null || !UpdateFile.Newer(found.tag_name, Version)) { Plugin.Log.LogInfo("Update check: " + Version + " is the newest"); yield break; }
            string name = found.tag_name.TrimStart('v');
            Asset mod = Array.Find(found.assets ?? new Asset[0], a => a.name == "HustleByEar.dll");
            if (mod == null || !mod.browser_download_url.StartsWith(Downloads, StringComparison.Ordinal))
            {
                Speech.Say("Hustle by Ear " + name + " is out. Download the installer to update.", false);
                yield break;
            }
            byte[] data;
            using (UnityWebRequest get = UnityWebRequest.Get(mod.browser_download_url))
            {
                get.timeout = 120;
                yield return get.SendWebRequest();
                if (get.result != UnityWebRequest.Result.Success) { Plugin.Log.LogWarning("Update download: " + get.error); yield break; }
                data = get.downloadHandler.data;
            }
            if (!UpdateFile.Matches(data, mod.digest)) { Plugin.Log.LogWarning("Update download: the file is damaged, nothing was changed"); yield break; }
            try { UpdateFile.Swap(file, data); }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Update " + name + " could not be saved: " + e.Message);
                Speech.Say("Hustle by Ear " + name + " is out, but it could not be saved. Download the installer to update.", false);
                yield break;
            }
            Plugin.Log.LogInfo("Update " + name + " is in place");
            Speech.Say("Hustle by Ear " + name + " is downloaded. You get it the next time you start the game.", false);
        }
    }
}
