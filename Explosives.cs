using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HustleByEar
{
    // Fuses, timers and placed charges are only shown on screen, so say when one starts, goes out or goes off.
    internal partial class Navigation
    {
        private sealed class Bomb
        {
            public string Name;
            public DynamiteInteractable Dynamite;
            public SmokeBombInteractable Smoke;
            public PlantablePlaneBombInteractable Plant;
            public Vector3 At;
            public bool Lit;
        }

        private readonly List<Bomb> bombs = new List<Bomb>(); // everything the player has had in hand, until it is gone
        private C4DetonatorHeldItem detonator;
        private int chargesBefore;
        private float placeCheckAt, setOffUntil;

        private void WatchExplosives(PlayerInteractor pi)
        {
            HeldItemInteractable held = pi.CurrentHeldItem;
            if (held != null && !bombs.Exists(b => ReferenceEquals(Item(b), held)))
            {
                var found = new Bomb
                {
                    Name = Plugin.ObjectName(held), Dynamite = held as DynamiteInteractable,
                    Smoke = held.GetComponent<SmokeBombInteractable>(), Plant = held.GetComponent<PlantablePlaneBombInteractable>()
                };
                if (found.Dynamite != null || found.Smoke != null || found.Plant != null) bombs.Add(found);
            }
            for (int i = bombs.Count - 1; i >= 0; i--)
                if (!StepBomb(bombs[i], pi)) bombs.RemoveAt(i);
            WatchCharges(held);
        }

        private static Component Item(Bomb b) =>
            b.Dynamite != null ? b.Dynamite : b.Smoke != null ? b.Smoke.GetComponent<HeldItemInteractable>() : b.Plant != null ? b.Plant.GetComponent<HeldItemInteractable>() : null;

        // False once there is nothing more to say about it.
        private static bool StepBomb(Bomb b, PlayerInteractor pi)
        {
            Component item = Item(b);
            bool gone = item == null, over = gone, lit = false;
            string start = "";
            if (!gone)
            {
                b.At = item.transform.position;
                bool inHand = ReferenceEquals(item, pi.CurrentHeldItem);
                string throwIt = inHand ? ThrowHint(pi) : "";
                if (b.Dynamite != null)
                {
                    DynamiteState s = b.Dynamite.dynamiteState;
                    over = s == DynamiteState.Exploded;
                    lit = s == DynamiteState.PrimaryFuse || s == DynamiteState.SecondaryFuse || s == DynamiteState.ChainReacting;
                    start = b.Name + " is lit." + (b.Dynamite.fuseSfx != null && b.Dynamite.fuseSfx.clip != null ? " It goes off in " + Seconds(b.Dynamite.fuseSfx.clip.length) + "." : "") + (b.Dynamite.playerRagdollRadius >= 1f ? " It knocks people down up to " + Meters(b.Dynamite.playerRagdollRadius) + " away." : "") + throwIt;
                }
                else if (b.Smoke != null)
                {
                    lit = b.Smoke.IsActivated;
                    start = b.Name + " is on." + throwIt;
                }
                else if (b.Plant != null)
                {
                    over = b.Plant.NetworkhasDetonated;
                    lit = b.Plant.NetworkisPlanted && b.Plant.NetworkcountdownDuration > 0f;
                    start = "Planted. It goes off in " + Seconds(b.Plant.NetworkcountdownDuration) + ". Get away.";
                }
            }
            if (over)
            {
                if (b.Lit && b.Smoke == null) Speech.Say(b.Name + " went off, " + Meters(Flat(b.At, pi.transform.position)) + " away", false);
                return false;
            }
            if (lit && !b.Lit) Speech.Say(start, true);
            else if (!lit && b.Lit) Speech.Say(b.Name + (b.Smoke != null ? " is finished" : " went out. Light it again."), false);
            b.Lit = lit;
            return true;
        }

        // E uses the thing in front of the player before it throws, for example a locker or a chair.
        private static string ThrowHint(PlayerInteractor pi)
        {
            var front = Plugin.LookedAt(pi) as Interactable;
            bool throws = front == null || ReferenceEquals(front, pi.CurrentHeldItem) || Hint(pi.GetInteractTutorialText()).IndexOf("throw", System.StringComparison.OrdinalIgnoreCase) >= 0;
            return throws ? " Press E to throw it." : " Turn away from the " + ObjectLabel(front) + ", then press E to throw it.";
        }

        private static readonly AccessTools.FieldRef<C4Spawner, InputActionReference>
            placeKey = AccessTools.FieldRefAccess<C4Spawner, InputActionReference>("placeC4Action"),
            detonateKey = AccessTools.FieldRefAccess<C4Spawner, InputActionReference>("detonateC4Action");
        private static readonly System.Reflection.MethodInfo menuOpen = AccessTools.Method(typeof(PlayerInteractor), "IsAnyMenuOpen"), inputAllowed = AccessTools.Method(typeof(PlayerInteractor), "IsInputAllowed");
        private C4Spawner spawner;
        private bool keysWoken;

        // The game gives the player a copy of the controls and switches the original off, but charges still listen to the original.
        // So keep those two actions in step with the player's own while the detonator is in hand.
        private void WakeChargeKeys(bool holding)
        {
            if (!holding && !keysWoken) return;
            if (spawner == null && PlayerInteractor.LocalPlayerInstance != null) spawner = PlayerInteractor.LocalPlayerInstance.GetComponent<C4Spawner>();
            if (spawner == null) return;
            Follow(placeKey(spawner), holding);
            Follow(detonateKey(spawner), holding);
            keysWoken = holding;
        }

        private static void Follow(InputActionReference key, bool holding)
        {
            InputAction a = key != null ? key.action : null, own = a != null ? GameInputBindings.LocalPlayerMap?.FindAction(a.name) : null;
            if (own == null || ReferenceEquals(own, a)) return;
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            bool on = holding && own.enabled && pi != null && !(menuOpen != null && (bool)menuOpen.Invoke(pi, null)) && (inputAllowed == null || (bool)inputAllowed.Invoke(pi, null)); // a semicolon typed at the computer must not place a charge
            if (on && !a.enabled) a.Enable();
            else if (!on && a.enabled) a.Disable();
        }

        private static string Seconds(float s) => Mathf.RoundToInt(s) + (Mathf.RoundToInt(s) == 1 ? " second" : " seconds");

        private static readonly AccessTools.FieldRef<C4Spawner, LayerMask> chargeMask = AccessTools.FieldRefAccess<C4Spawner, LayerMask>("placementMask");

        // The game places charges where the mouse pointer is, which a keyboard player can't control. Use the middle of the
        // view instead, and the floor in front of the player when nothing is close enough ahead.
        private static bool PlaceCharge(C4Spawner __instance, ref RaycastHit hit, ref bool __result)
        {
            Camera cam = Camera.main;
            if (cam == null) return true;
            Vector3 eye = cam.transform.position, ahead = cam.transform.forward, flat = new Vector3(ahead.x, 0f, ahead.z).normalized;
            __result = FirstSurface(__instance, eye, ahead, 3f, out hit) || FirstSurface(__instance, eye, flat + Vector3.down * 1.5f, 4f, out hit)
                || FirstSurface(__instance, eye, Vector3.down, 4f, out hit);
            return false;
        }

        private static bool FirstSurface(C4Spawner who, Vector3 eye, Vector3 way, float reach, out RaycastHit best)
        {
            best = default;
            float near = float.MaxValue;
            HeldItemInteractable held = PlayerInteractor.LocalPlayerInstance != null ? PlayerInteractor.LocalPlayerInstance.CurrentHeldItem : null;
            foreach (RaycastHit h in Physics.RaycastAll(eye, way, reach, chargeMask(who), QueryTriggerInteraction.Ignore))
            {
                if (h.distance >= near || h.collider.transform.IsChildOf(who.transform) || (held != null && h.collider.transform.IsChildOf(held.transform))) continue;
                near = h.distance;
                best = h;
            }
            return near < float.MaxValue;
        }

        private void WatchCharges(HeldItemInteractable held)
        {
            var now = held as C4DetonatorHeldItem;
            WakeChargeKeys(now != null);
            if (!ReferenceEquals(now, detonator)) { detonator = now; chargesBefore = now != null ? now.placedC4Count : 0; placeCheckAt = 0f; }
            if (now == null) return;
            int count = now.placedC4Count;
            if (count != chargesBefore)
            {
                string left = count == 1 ? "1 charge is placed" : count + " charges are placed";
                bool setOff = Time.unscaledTime < setOffUntil;
                Speech.Say(count > chargesBefore ? "Charge placed. " + left + ". Walk away, then press apostrophe within 1 minute."
                    : (setOff ? "Detonated. " : "A charge was removed. The game removes charges after 1 minute. ") + (count == 0 ? "No charges left" : left), count > chargesBefore || setOff);
                chargesBefore = count;
                placeCheckAt = 0f;
            }
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.quoteKey.wasPressedThisFrame) setOffUntil = Time.unscaledTime + 3f;
            if (kb != null && kb.semicolonKey.wasPressedThisFrame && spawner != null && placeKey(spawner)?.action is InputAction place && place.enabled) placeCheckAt = Time.unscaledTime + 0.8f;
            if (placeCheckAt == 0f || Time.unscaledTime < placeCheckAt) return;
            placeCheckAt = 0f;
            Speech.Say(count >= 3 ? "No more charges can be placed" : "Nothing placed. Move a little and try again.", true);
        }
    }
}
