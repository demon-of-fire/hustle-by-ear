using System;
using System.Collections.Generic;
using HarmonyLib;
using Metater;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HustleByEar
{
    // A letter goes to the next entry of a list that starts with it, Shift and the letter to the previous one.
    internal static class FirstLetter
    {
        private static char Pressed(Keyboard kb)
        {
            for (int k = 0; k < 26; k++) if (kb[Key.A + k].wasPressedThisFrame) return (char)('a' + k);
            return '\0';
        }

        public static bool Alt(Keyboard kb) => kb.leftAltKey.isPressed || kb.rightAltKey.isPressed;

        // The place to go to, or -1. Says so when nothing starts with the letter.
        public static int Next(Keyboard kb, int count, int current, Func<int, string> text, bool withAlt = false, bool micKey = true)
        {
            if (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed || Alt(kb) != withAlt) return -1;
            char c = Pressed(kb);
            if (c == '\0' || (!withAlt && micKey && MicMute.IsKey(c))) return -1;
            int step = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? -1 : 1;
            if (current < 0) current = step > 0 ? -1 : 0;
            for (int s = 1; s <= count; s++)
            {
                int i = ((current + step * s) % count + count) % count;
                if (Starts(text(i), c)) return i;
            }
            Speech.Say("Nothing here starts with " + char.ToUpperInvariant(c), true);
            return -1;
        }

        private static bool Starts(string text, char c)
        {
            foreach (char t in text ?? "") if (char.IsLetterOrDigit(t)) return char.ToLowerInvariant(t) == c;
            return false;
        }
    }

    internal partial class Navigation
    {
        // ---------- Alt and a letter in the list of things around you ----------
        // The letters walk and use things, so the game does not get to see any key while Alt is down.

        private List<InputAction> altBlocked;

        private void ReleaseAlt(Keyboard kb)
        {
            if (altBlocked == null || (FirstLetter.Alt(kb) && InGameplay)) return;
            foreach (InputAction a in altBlocked) a.Enable();
            altBlocked = null;
        }

        // True while Alt is down, so that the mod's own letter keys stay quiet too.
        private bool AltKeys(Keyboard kb)
        {
            if (!FirstLetter.Alt(kb)) return false;
            if (altBlocked == null)
            {
                altBlocked = InputSystem.ListEnabledActions();
                foreach (InputAction a in altBlocked) a.Disable();
                return true;
            }
            Component now = person != null ? (Component)person : chosenObject;
            if (!AnyLetter(kb)) return true;
            Vector3 pos = PersonPos(PlayerInteractor.LocalPlayerInstance);
            BuildFound(pos);
            if (found.Count == 0) { Speech.Say(Nobody(), true); return true; }
            int to = FirstLetter.Next(kb, found.Count, found.IndexOf(now), i => LabelOf(found[i]), true);
            if (to < 0) return true;
            pickedAt = to;
            Select(found[to]);
            DescribeSelected(", " + (to + 1) + " of " + found.Count);
            return true;
        }

        private static bool AnyLetter(Keyboard kb)
        {
            for (int k = 0; k < 26; k++) if (kb[Key.A + k].wasPressedThisFrame) return true;
            return false;
        }

        // ---------- Recoil ----------
        // A shot throws the player backward, up to dozens of meters with the big guns. Without seeing the room slide by,
        // that is like being teleported, so your own guns don't push you. Explosions still do.

        private static BepInEx.Configuration.ConfigEntry<bool> noRecoil;
        private static bool inRecoil;

        private static void PatchRecoil(Harmony harmony)
        {
            var start = new HarmonyMethod(typeof(Navigation), nameof(RecoilStart));
            var end = new HarmonyMethod(typeof(Navigation), nameof(RecoilEnd));
            foreach (var m in new[] { AccessTools.Method(typeof(RaycastWeapon), "FireRayFromRay"), AccessTools.Method(typeof(AkInteractable), "ApplyServerRecoilForShot"), AccessTools.Method(typeof(JavelinInteractable), "ApplyLocalRecoil") })
                if (m != null) harmony.Patch(m, prefix: start, finalizer: end);
                else Plugin.Log.LogWarning("Guns: a recoil method was not found");
            var push = AccessTools.Method(typeof(MetaPlayerController), "AddKnockback");
            if (push != null) harmony.Patch(push, prefix: new HarmonyMethod(typeof(Navigation), nameof(RecoilPush)));
        }

        private static void RecoilStart() => inRecoil = true;
        private static void RecoilEnd() => inRecoil = false;

        private static bool RecoilPush(MetaPlayerController __instance, MetaPlayerKnockbackEnvelope envelope)
        {
            if (!inRecoil || !ReferenceEquals(__instance, MetaPlayerController.Instance) || !noRecoil.Value) return true;
            Plugin.Log.LogInfo("Recoil held back: " + envelope.force.ToString("0") + " for " + envelope.duration.ToString("0.0") + " seconds");
            return false;
        }
    }
}
