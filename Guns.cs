using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kolkata.UI;
using UnityEngine;

namespace HustleByEar
{
    // Shots go to the person picked in the People category when nothing is in between, and every shot says what it did.
    internal partial class Navigation
    {
        private static readonly FieldInfo reachOf = AccessTools.Field(typeof(RaycastWeapon), "maxDistance"), maskOf = AccessTools.Field(typeof(RaycastWeapon), "layerMask");
        private static readonly MethodInfo friendlyBlocked = AccessTools.Method(typeof(RaycastWeapon), "IsFriendlyFireBlocked");
        private static Navigation shooter; // set while a shot is being worked out
        private static Navigation current;
        private Interactor shotAt;
        private Quaternion? shotTurn;
        private string shotProblem;
        private readonly List<string> shotHits = new List<string>();

        public void PatchGuns(Harmony harmony)
        {
            current = this;
            MethodInfo fire = AccessTools.Method(typeof(RaycastWeapon), "FireChargedWeapon"), ray = AccessTools.Method(typeof(RaycastWeapon), "FireRayFromRay");
            if (fire == null || ray == null) { Plugin.Log.LogWarning("Guns: the game's fire methods were not found"); return; }
            harmony.Patch(fire, prefix: new HarmonyMethod(typeof(Navigation), nameof(BeforeShot)), postfix: new HarmonyMethod(typeof(Navigation), nameof(AfterShot)));
            harmony.Patch(ray, prefix: new HarmonyMethod(typeof(Navigation), nameof(AimShot)));
            MethodInfo burst = AccessTools.Method(typeof(AkInteractable), "OnLeftClick"), missile = AccessTools.Method(typeof(JavelinInteractable), "TryRaycastTarget");
            if (burst != null) harmony.Patch(burst, prefix: new HarmonyMethod(typeof(Navigation), nameof(BeforeBurst)));
            if (missile != null) harmony.Patch(missile, prefix: new HarmonyMethod(typeof(Navigation), nameof(MissileTarget)));
            MethodInfo place = AccessTools.Method(typeof(C4Spawner), "TryGetPlacementHit");
            if (place != null) harmony.Patch(place, prefix: new HarmonyMethod(typeof(Navigation), nameof(PlaceCharge)));
        }

        internal static bool HoldsWeapon(PlayerInteractor pi)
        {
            RaycastWeapon w = pi != null && pi.CurrentHeldItem != null ? pi.GetComponent<RaycastWeapon>() : null;
            return w != null && w.HasUsableWeapon && !w.IsCurrentWeaponUnarmed && !w.IsCurrentWeaponScannerWand;
        }

        private static void BeforeShot(RaycastWeapon __instance)
        {
            shooter = null;
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            if (current == null || !__instance.isLocalPlayer || !HoldsWeapon(pi) || BossFight.Fighting(out _, out _)) return; // the boss fight aims by itself
            shooter = current;
            current.shotHits.Clear();
            current.shotProblem = null;
            current.shotTurn = null;
            Interactor who = current.person;
            current.shotAt = who != null && Present(who) && OnFloor(PersonPos(who), pi.transform.position) ? who : null;
            if (current.shotAt == null) return;
            Face(PersonAim(who)); // the next shot and anything that flies out of the barrel follow the player's view
            current.followed = who;
            aimUntil = Time.unscaledTime + 4f;
        }

        private static void AimShot(RaycastWeapon __instance, ref Ray ray)
        {
            if (shooter == null || !__instance.isLocalPlayer) return;
            try { shooter.Aim(__instance, ref ray); }
            catch (Exception e) { Plugin.Log.LogWarning("Aiming the shot failed: " + e.Message); }
        }

        private void Aim(RaycastWeapon gun, ref Ray ray)
        {
            gun.SetInteractDistance();
            float reach = (float)reachOf.GetValue(gun);
            LayerMask mask = (LayerMask)maskOf.GetValue(gun);
            PlayerInteractor me = PlayerInteractor.LocalPlayerInstance;
            if (shotAt != null && shotTurn == null && shotProblem == null)
            {
                // From the head, because the camera stands behind the player and would hit the player first after a turn.
                Vector3 head = me.transform.position + Vector3.up * 1.5f, at = PersonAim(shotAt);
                Vector3 to = (at - head).normalized;
                float far = Vector3.Distance(head, at);
                // The gun in the player's own hands can be in the way, so start right behind it.
                float skip = Mathf.Min(0.5f, far * 0.3f);
                Transform mine = me.transform.root, gunRoot = me.CurrentHeldItem.transform.root;
                foreach (RaycastHit own in Physics.RaycastAll(head, to, Mathf.Min(2f, far), mask, QueryTriggerInteraction.Ignore))
                    if (own.transform.root == mine || own.transform.root == gunRoot) skip = Mathf.Max(skip, own.distance + 0.3f);
                Vector3 start = head + to * Mathf.Min(skip, far * 0.8f);
                if (far > reach) shotProblem = PersonName(shotAt) + " is " + Meters(far) + " away, this reaches " + Meters(reach);
                else if (!Physics.Raycast(start, to, out RaycastHit first, reach, mask, QueryTriggerInteraction.Ignore) || VictimOf(first) != shotAt)
                {
                    shotProblem = "Something is between you and " + PersonName(shotAt);
                    Plugin.Log.LogInfo("Shot: " + far.ToString("0.0") + " m to " + PersonName(shotAt) + ", reach " + reach.ToString("0.0") + ", met " + (first.collider != null ? first.collider.name + " of " + first.transform.root.name + " at " + first.distance.ToString("0.0") + " m" : "nothing"));
                }
                else { Plugin.Log.LogInfo("Shot: clear, " + far.ToString("0.0") + " m to " + PersonName(shotAt) + ", reach " + reach.ToString("0.0")); shotTurn = Quaternion.FromToRotation(ray.direction, to); shotStart = start; }
            }
            if (shotTurn != null) ray = new Ray(shotStart, shotTurn.Value * ray.direction); // pellets keep their spread
            if (!Physics.Raycast(ray, out RaycastHit hit, reach, mask, QueryTriggerInteraction.Ignore)) return;
            Interactor victim = VictimOf(hit);
            if (victim == null || ReferenceEquals(victim, me)) return;
            if (friendlyBlocked != null && (bool)friendlyBlocked.Invoke(gun, new object[] { hit.transform.GetComponentInParent<Mirror.NetworkIdentity>() })) { shotProblem = "The host has turned off hurting other players"; return; }
            string name = LabelOf(victim);
            if (!shotHits.Contains(name)) shotHits.Add(name);
        }

        private Vector3 shotStart;

        private static Interactor VictimOf(RaycastHit hit)
        {
            Mirror.NetworkIdentity id = hit.transform != null ? hit.transform.GetComponentInParent<Mirror.NetworkIdentity>() : null;
            return id != null ? id.GetComponentInChildren<Interactor>() : null;
        }

        private static void AfterShot()
        {
            Navigation n = shooter;
            shooter = null;
            if (n == null) return;
            n.WatchVictim(n.shotAt != null && n.shotHits.Contains(LabelOf(n.shotAt)) ? n.shotAt : null);
            if (n.shotHits.Count > 0)
            {
                bool other = n.shotAt != null && !n.shotHits.Contains(LabelOf(n.shotAt));
                Speech.Say("Hit " + string.Join(" and ", n.shotHits) + (other ? ", not " + PersonName(n.shotAt) + (n.shotProblem != null ? ". " + n.shotProblem : "") + "." : ""), true);
            }
            else Speech.Say("Missed. " + (n.shotProblem ?? (n.shotAt != null ? PersonName(n.shotAt) + " was not hit" : "Pick someone in the People category first, then the shot goes to them")) + ".", true);
        }

        // Says it when the person goes down, because a hit alone does not show that.
        private Interactor victim;
        private float victimUntil;
        private void WatchVictim(Interactor who)
        {
            victim = who != null && !IsDown(who) ? who : null;
            victimUntil = Time.unscaledTime + 5f;
        }

        private static bool IsDown(Interactor p)
        {
            NpcRagdollManager npc = p.GetComponent<NpcRagdollManager>();
            if (npc != null) return npc.IsRagdolled;
            PlayerRagdollManager player = p.GetComponent<PlayerRagdollManager>();
            return player != null && player.IsRagdollActive;
        }

        private void StepVictim()
        {
            if (victim == null) return;
            if (Time.unscaledTime > victimUntil || !Present(victim)) { victim = null; return; }
            if (!IsDown(victim)) return;
            Speech.Say(PersonName(victim) + " is down", false);
            victim = null;
        }

        // The AK-47 and the missile launcher have their own firing code, which shoots where the player looks.
        private static void BeforeBurst(AkInteractable __instance)
        {
            HeldItemInteractable held = __instance.GetComponent<HeldItemInteractable>();
            if (held == null || !ReferenceEquals(held.Holder, PlayerInteractor.LocalPlayerInstance)) return;
            current?.AimView("Firing");
        }

        private static bool MissileTarget(JavelinInteractable __instance, ref Vector3 pos, ref bool __result)
        {
            if (current == null || !current.AimView("Missile fired")) return true;
            pos = PersonAim(current.person);
            __result = true;
            return false;
        }

        private float aheadSaidUntil;

        private bool AimView(string what)
        {
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            if (person == null || !Present(person) || !OnFloor(PersonPos(person), pi.transform.position)) 
            {
                if (Time.unscaledTime > aheadSaidUntil) Speech.Say(what + " straight ahead. Nobody was picked in the People category.", true);
                aheadSaidUntil = Time.unscaledTime + 1f; // asked again every frame while the key is held
                return false;
            }
            Face(PersonAim(person));
            followed = person;
            aimUntil = Time.unscaledTime + 5f;
            WatchVictim(person);
            Speech.Say(what + " at " + LabelOf(person) + ", " + Meters(Flat(PersonPos(person), pi.transform.position)), true);
            return true;
        }

        // ---------- Deliveries ----------

        private ScamazonSystem shop;
        private float nextShopLook, parcelUntil;
        private bool deliveryWaiting;
        private HeldItemInteractable parcel;
        private Vector3 parcelAt;

        private void WatchDeliveries(PlayerInteractor pi)
        {
            StepVictim();
            float now = Time.unscaledTime;
            if (now >= nextShopLook)
            {
                nextShopLook = now + 1f;
                if (shop == null) shop = UnityEngine.Object.FindAnyObjectByType<ScamazonSystem>();
                if (office == null) office = UnityEngine.Object.FindAnyObjectByType<OfficeFloorStreaming>();
                bool waiting = shop != null && shop.HasPendingDeliveriesOnFloor(office != null && office.floors.Length > 0 ? office.GetCurrentFloor(pi.transform.position + Vector3.up) : 0);
                if (waiting && !deliveryWaiting) Speech.Say("A delivery is waiting at the delivery door. It is in the Doors category.", false);
                deliveryWaiting = waiting;
            }
            // An opened parcel disappears and its contents drop in front of the player.
            HeldItemInteractable held = pi.CurrentHeldItem;
            if (held != null && held.GetComponent<ScamazonPackage>() != null) { parcel = held; parcelAt = held.transform.position; parcelUntil = now + 2f; return; }
            if (parcelUntil == 0f) return;
            if (now > parcelUntil || held != null) { parcelUntil = 0f; return; }
            if (parcel != null) return; // thrown, or not gone yet
            HeldItemInteractable inside = null;
            float nearest = 4f;
            foreach (HeldItemInteractable it in UnityEngine.Object.FindObjectsByType<HeldItemInteractable>(FindObjectsSortMode.None))
            {
                float d = Vector3.Distance(it.transform.position, parcelAt);
                if (d < nearest && it.GetComponent<ScamazonPackage>() == null && Useful(it)) { nearest = d; inside = it; }
            }
            if (inside == null) return;
            parcelUntil = 0f;
            selectedObject = inside;
            Speech.Say("Parcel open. " + ObjectLabel(inside) + " is on the floor. Press Enter to pick it up.", false);
        }
    }
}
