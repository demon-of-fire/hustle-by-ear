using System.Collections.Generic;
using Kolkata.UI;
using UnityEngine;

namespace HustleByEar
{
    // Says how a thing works when it lands in the player's hands, and keeps track of what is put away.
    internal partial class Navigation
    {
        // What the game's own key hints leave out, by the script that makes the item work.
        private static readonly Dictionary<string, string> Tips = new Dictionary<string, string>
        {
            ["ScamazonPackage"] = "This is a parcel. Hold semicolon for 2 seconds to open it",
            ["AkInteractable"] = "It locks on to the nearest person it can hit. It fires one long burst, then it is used up",
            ["JavelinInteractable"] = "It locks on to the nearest person at least 10 meters away. It has one missile",
            ["PepperSprayInteractable"] = "It locks on to the nearest player, only close up. Hold to spray. It blurs their screen",
            ["SmokeBombInteractable"] = "Then press E to throw it at the person you are locked on to",
            ["PlantablePlaneBombInteractable"] = "Keep holding until it says planted, then get away",
            ["C4DetonatorHeldItem"] = "Place a charge, walk away, then detonate within 1 minute",
            ["BoomVestInteractable"] = "Careful: talking loudly into your microphone makes it explode",
            ["KaraokeInteractable"] = "While you hold it, everybody in the office hears your voice",
            ["FireExtinguisherInteractable"] = "Stand within 4 meters of the fire and face it",
        };

        private static string Tip(HeldItemInteractable held)
        {
            if (held is DynamiteInteractable) return "Then press E to throw it at the person you are locked on to, and get away";
            foreach (MonoBehaviour part in held.GetComponents<MonoBehaviour>())
                if (part != null && Tips.TryGetValue(part.GetType().Name, out string tip)) return tip;
            return HoldsWeapon(PlayerInteractor.LocalPlayerInstance) ? "It locks on to the nearest person it can hit. Wait for the words locked on. Y takes the next person" : "";
        }

        private static bool CanPutAway(HeldItemInteractable held)
        {
            ButtStorage store = ButtStorage.LocalPlayerInstance;
            return store != null && held != null && held.canPutInButt && !store.IsButtFull && store.CanStore(held);
        }

        // ---------- Items put away with R ----------

        private readonly List<string> putAway = new List<string>();
        private int storedBefore;
        private float takenOutUntil;

        private static string putAwayText = ""; // for the key help, which has no player at hand
        private string StoredText => putAway.Count == 0 ? "" : string.Join(" and ", putAway);

        private void WatchStorage(PlayerInteractor pi)
        {
            ButtStorage store = ButtStorage.LocalPlayerInstance;
            int count = store != null ? store.storedItems.Count : 0;
            float now = Time.unscaledTime;
            if (count > storedBefore)
            {
                putAway.Add(heldBefore != null ? Plugin.ObjectName(heldBefore) : lastHeldName ?? "an item");
                Speech.Say("Put away " + StoredText + ". Your hands are free. Hold R again to take it out.", false);
            }
            else if (count < storedBefore) takenOutUntil = now + 2f;
            storedBefore = count;
            putAwayText = count > 0 ? StoredText : "";
            if (takenOutUntil == 0f) return;
            if (count > 0 || now > takenOutUntil) { takenOutUntil = 0f; if (count == 0) putAway.Clear(); return; }
            if (now < takenOutUntil - 1f) return; // they drop out one after the other
            takenOutUntil = 0f;
            HeldItemInteractable held = pi.CurrentHeldItem, next = null;
            float nearest = 3f;
            foreach (HeldItemInteractable it in Object.FindObjectsByType<HeldItemInteractable>(FindObjectsSortMode.None))
            {
                float d = Vector3.Distance(it.transform.position, pi.transform.position);
                if (d < nearest && it != held && Useful(it) && putAway.Contains(Plugin.ObjectName(it))) { nearest = d; next = it; }
            }
            string all = StoredText;
            putAway.Clear();
            if (next == null) { if (held == null) Speech.Say("Took out " + all, false); return; }
            selectedObject = next;
            Speech.Say("Took out " + all + ". " + ObjectLabel(next) + " is on the floor. " + (held == null ? "Press Enter to pick it up." : "To swap, press E to throw what you hold, then Enter to pick it up."), false);
        }

        private string lastHeldName;

        // ---------- Things that stay where they are ----------

        private static readonly HashSet<string> explained = new HashSet<string>();

        // Said after using something. The long part comes once per kind.
        private static string AfterUse(Interactable it)
        {
            switch (it)
            {
                case ApplianceDoorInteractable a:
                    string name = ObjectLabel(it).Split(',')[0];
                    string keys = ". Press Enter to " + (a.IsOpen ? "close" : "open") + " it";
                    return explained.Add(name) ? keys + ". In this game a " + name.ToLowerInvariant() + " only opens and closes, it does not cook" : keys;
                case CoffeeMachineInteractable c:
                    string s = c.State.ToString();
                    return s == "Ready" ? ". Empty your hands, then press Enter to take it. Drinking it makes you faster for a while" : s == "Empty" ? ". Press Enter to brew coffee" : "";
                case PackageDoor p:
                    return p.CanInteract(PlayerInteractor.LocalPlayerInstance) ? "" : ". The parcel is inside now. Pick it in the Items category";
                case BreakroomTvController _:
                    return ". Press Enter to switch it again";
            }
            return "";
        }
    }
}
