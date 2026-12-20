using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Kolkata.UI;
using UnityEngine;

namespace HustleByEar
{
    // Shots go to the person picked in the People category, or the one locked on to (LockOn.cs), when nothing is in between, and every shot says what it did.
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
            PatchRecoil(harmony);
            try { PatchLockOn(harmony); }
            catch (Exception e) { Plugin.Log.LogWarning("Lock on: " + e.Message); }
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

        // False holds the shot back, so a blocked one costs nothing.
        private static bool BeforeShot(RaycastWeapon __instance)
        {
            shooter = null;
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            if (current == null || !__instance.isLocalPlayer || pi == null || BossFight.Fighting(out _, out _)) return true; // the boss fight aims by itself
            if (!HoldsWeapon(pi)) { current.AimPunch(__instance, pi); return true; }
            shooter = current;
            current.shotHits.Clear();
            current.inFront = null;
            current.shotProblem = null;
            current.shotTurn = null;
            Interactor who = current.shotAt = current.TargetNow(pi);
            if (current.shotAt == null) return true;
            string problem = null;
            try { problem = current.FindShot(__instance, ReachOf(Arm.Gun, pi, __instance), who, out current.shotStart, out current.shotWay); }
            catch (Exception e) { Plugin.Log.LogWarning("Finding a clear shot failed: " + e.Message); current.shotWay = Vector3.zero; }
            Face(current.shotWay != Vector3.zero ? current.shotStart + current.shotWay * 10f : PersonAim(who)); // the next shot and anything that flies out of the barrel follow the player's view
            current.followed = who;
            aimUntil = Time.unscaledTime + 4f;
            if (problem == null) current.inFront = null;
            else if (current.shotWay != Vector3.zero) current.shotProblem = problem; // someone else stands in the way, so the shot goes to them
            if (problem == null || current.shotWay != Vector3.zero) return true;
            shooter = null;
            UiHandler.Instance?.CancelBar(1); // the charge bar
            Speech.Say("Not fired. " + problem + ". Press Enter to walk closer, or pick someone else.", true);
            return false;
        }

        // A punch goes to someone within arm's reach. No extra speech, because a hit already has its own sound.
        private void AimPunch(RaycastWeapon gun, PlayerInteractor pi)
        {
            punchWay = Vector3.zero;
            if (pi.CurrentHeldItem != null || Carrying) return;
            try
            {
                Interactor who = TargetNow(pi);
                if (who == null || FindShot(gun, ReachOf(Arm.Fists, pi, gun), who, out punchStart, out Vector3 way) != null) return;
                punchWay = way;
                Face(PersonAim(who));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Aiming the punch failed: " + e.Message); }
        }

        private Vector3 punchStart, punchWay;

        private static void AimShot(RaycastWeapon __instance, ref Ray ray)
        {
            if (!__instance.isLocalPlayer) return;
            if (shooter == null)
            {
                if (current == null || current.punchWay == Vector3.zero) return;
                ray = new Ray(current.punchStart, current.punchWay);
                current.punchWay = Vector3.zero;
                return;
            }
            try { shooter.Aim(__instance, ref ray); }
            catch (Exception e) { Plugin.Log.LogWarning("Aiming the shot failed: " + e.Message); }
        }

        private void Aim(RaycastWeapon gun, ref Ray ray)
        {
            gun.SetInteractDistance();
            float reach = (float)reachOf.GetValue(gun);
            LayerMask mask = (LayerMask)maskOf.GetValue(gun);
            PlayerInteractor me = PlayerInteractor.LocalPlayerInstance;
            if (shotAt != null && shotTurn == null && shotWay != Vector3.zero) shotTurn = Quaternion.FromToRotation(ray.direction, shotWay);
            if (shotTurn != null) ray = new Ray(shotStart, shotTurn.Value * ray.direction); // pellets keep their spread
            if (!Physics.Raycast(ray, out RaycastHit hit, reach, mask, QueryTriggerInteraction.Ignore)) return;
            Interactor victim = VictimOf(hit);
            if (victim == null || ReferenceEquals(victim, me)) return;
            if (friendlyBlocked != null && (bool)friendlyBlocked.Invoke(gun, new object[] { hit.transform.GetComponentInParent<Mirror.NetworkIdentity>() })) { shotProblem = "The host has turned off hurting other players"; return; }
            string name = LabelOf(victim);
            if (!shotHits.Contains(name)) shotHits.Add(name);
        }

        private Vector3 shotStart, shotWay;
        private Interactor inFront;
        private readonly List<Vector3> bodyPoints = new List<Vector3>();

        // Looks for a part of the person that nothing covers, for example the head above a desk wall. Null when there is one,
        // otherwise what is in the way. If that is another person, start and way lead to them.
        private string FindShot(RaycastWeapon gun, float reach, Interactor who, out Vector3 start, out Vector3 way)
        {
            way = Vector3.zero;
            LayerMask mask = (LayerMask)maskOf.GetValue(gun);
            PlayerInteractor me = PlayerInteractor.LocalPlayerInstance;
            // From the head, because the camera stands behind the player and would hit the player first after a turn.
            Vector3 head = me.transform.position + Vector3.up * 1.5f, middle = PersonAim(who);
            start = head;
            float away = Vector3.Distance(head, middle);
            if (away > reach) return PersonName(who) + " is " + Meters(away) + " away, this reaches " + Meters(reach);
            bodyPoints.Clear();
            bodyPoints.Add(middle);
            Mirror.NetworkIdentity id = who.GetComponentInParent<Mirror.NetworkIdentity>();
            foreach (Collider c in (id != null ? id.transform : who.transform).GetComponentsInChildren<Collider>())
                if (c.enabled && !c.isTrigger && (mask.value & (1 << c.gameObject.layer)) != 0 && bodyPoints.Count < 24) bodyPoints.Add(c.bounds.center);
            Vector3 side = Vector3.Cross(Vector3.up, (middle - head).normalized).normalized * 0.18f, feet = PersonPos(who);
            if (!IsDown(who))
                foreach (float height in new[] { 1.65f, 1.4f, 1.1f, 0.7f, 0.3f })
                    foreach (int to in new[] { 0, -1, 1 }) bodyPoints.Add(feet + Vector3.up * height + side * to);
            Transform mine = me.transform.root, gunRoot = me.CurrentHeldItem != null ? me.CurrentHeldItem.transform.root : mine;
            RaycastHit block = default;
            inFront = null;
            foreach (Vector3 at in bodyPoints)
            {
                Vector3 to = (at - head).normalized;
                float far = Vector3.Distance(head, at);
                // The gun in the player's own hands can be in the way, so start right behind it.
                float skip = Mathf.Min(0.5f, far * 0.3f);
                foreach (RaycastHit own in Physics.RaycastAll(head, to, Mathf.Min(2f, far), mask, QueryTriggerInteraction.Ignore))
                    if (own.transform.root == mine || own.transform.root == gunRoot) skip = Mathf.Max(skip, own.distance + 0.3f);
                Vector3 from = head + to * Mathf.Min(skip, far * 0.8f);
                if (!Physics.Raycast(from, to, out RaycastHit first, reach, mask, QueryTriggerInteraction.Ignore)) continue;
                if (VictimOf(first) == who) { start = from; way = to; inFront = null; return null; }
                if (block.collider == null) block = first;
                Interactor other = VictimOf(first);
                if (inFront != null || other == null || ReferenceEquals(other, me) || Vector3.Distance(head, first.point) > far) continue;
                inFront = other;
                block = first;
                start = from;
                way = to;
            }
            return Blocker(block) + " is between you and " + PersonName(who);
        }

        private static string Blocker(RaycastHit hit)
        {
            if (hit.collider == null) return "Something";
            Interactor other = VictimOf(hit);
            if (other != null) return PersonName(other);
            if (hit.collider.GetComponentInParent<OfficeGlassPane>() != null || hit.collider.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0) return "Glass";
            if (hit.collider.name.IndexOf("cubicle", StringComparison.OrdinalIgnoreCase) >= 0) return "A cubicle wall";
            if (hit.collider.name.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0) return "A door";
            return hit.collider.name.IndexOf("wall", StringComparison.OrdinalIgnoreCase) >= 0 || hit.collider.name.IndexOf("partition", StringComparison.OrdinalIgnoreCase) >= 0 ? "A wall" : "Something";
        }

        // With a gun in hand, says when the line to the picked person opens up.
        private float nextShotLook, clearSaidAt = -100f;
        private bool clearBefore;
        private Interactor clearFor;
        private void WatchShot(PlayerInteractor pi)
        {
            if (Time.unscaledTime < nextShotLook) return;
            nextShotLook = Time.unscaledTime + 0.3f;
            Interactor who = person;
            if (who == null || !HoldsWeapon(pi) || !Present(who) || IsDown(who) || !OnFloor(PersonPos(who), pi.transform.position) || BossFight.Fighting(out _, out _)) { clearBefore = false; return; }
            if (!ReferenceEquals(who, clearFor)) { clearFor = who; clearBefore = false; clearSaidAt = -100f; }
            RaycastWeapon gun = pi.GetComponent<RaycastWeapon>();
            bool clear = FindShot(gun, ReachOf(Arm.Gun, pi, gun), who, out _, out _) == null;
            if (clear && !clearBefore && Time.unscaledTime > clearSaidAt + 4f) { clearSaidAt = Time.unscaledTime; Speech.Say("Clear shot at " + PersonName(who), false); }
            clearBefore = clear;
        }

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
            n.WatchVictim(n.shotAt != null && n.shotHits.Contains(LabelOf(n.shotAt)) ? n.shotAt : n.inFront != null && n.shotHits.Contains(LabelOf(n.inFront)) ? n.inFront : null);
            if (n.shotHits.Count > 0)
            {
                bool other = n.shotAt != null && !n.shotHits.Contains(LabelOf(n.shotAt));
                Speech.Say("Hit " + string.Join(" and ", n.shotHits) + (other ? ", not " + PersonName(n.shotAt) + (n.shotProblem != null ? ". " + n.shotProblem : "") + "." : ""), true);
            }
            else Speech.Say("Missed. " + (n.shotProblem ?? (n.shotAt != null ? PersonName(n.shotAt) + " was not hit" : "Nobody was in reach with a clear line")) + ".", true);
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
        // They work only once, so with lock on they are held back while nobody can be hit.
        private static bool BeforeBurst(AkInteractable __instance)
        {
            HeldItemInteractable held = __instance.GetComponent<HeldItemInteractable>();
            if (held == null || !ReferenceEquals(held.Holder, PlayerInteractor.LocalPlayerInstance) || current == null) return true;
            return current.AimView("Firing") || !current.lockOn.Value;
        }

        private static bool MissileTarget(JavelinInteractable __instance, ref Vector3 pos, ref bool __result)
        {
            if (current == null) return true;
            if (!current.AimView("Missile fired")) { __result = false; return !current.lockOn.Value; }
            pos = PersonAim(current.followed);
            __result = true;
            return false;
        }

        private float aheadSaidUntil;

        private bool AimView(string what)
        {
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            Interactor who = TargetNow(pi);
            if (who == null)
            {
                if (Time.unscaledTime > aheadSaidUntil) Speech.Say(lockOn.Value ? "Not fired. Nobody can be hit from here. It works only once, so it waits." : what + " straight ahead. Nobody was picked in the People category.", true);
                aheadSaidUntil = Time.unscaledTime + 1f; // asked again every frame while the key is held
                return false;
            }
            Face(PersonAim(who));
            followed = who;
            aimUntil = Time.unscaledTime + 5f;
            WatchVictim(who);
            Speech.Say(what + " at " + LabelOf(who) + ", " + Meters(Flat(PersonPos(who), pi.transform.position)), true);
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
