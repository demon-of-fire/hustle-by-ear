using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HustleByEar
{
    // With a weapon in hand, locks on to the nearest person it can hit and aims at them while the attack key is down.
    // Someone picked in the People category always comes first.
    internal partial class Navigation
    {
        private enum Arm { None, Fists, Gun, Burst, Missile, Spray, Throw }

        private const float MissileSafe = 10f;
        private ConfigEntry<bool> lockOn;
        private ConfigEntry<Key> lockKey;
        private Interactor locked, saidLock;
        private float nextLockLook, lockClearAt, lockSaidAt = -100f;
        private readonly List<Interactor> near = new List<Interactor>();

        private void InitLockOn(ConfigFile cfg)
        {
            lockOn = cfg.Bind("Guns", "LockOn", true, "With a weapon in hand, lock on to the nearest person it can hit and aim at them when you attack.");
            lockKey = cfg.Bind("Keys", "LockOn", Key.Y, "Lock on to the next person. With Shift, turn lock on off or on.");
        }

        private void PatchLockOn(Harmony harmony)
        {
            var inSight = AccessTools.Method(typeof(RaycastWeapon), "IsAttackLayerRaycastHitting");
            if (inSight != null) harmony.Patch(inSight, postfix: new HarmonyMethod(typeof(Navigation), nameof(LockedInSight)));
            var drop = AccessTools.Method(typeof(Interactor), "CmdDropHeldItem");
            if (drop != null) harmony.Patch(drop, prefix: new HarmonyMethod(typeof(Navigation), nameof(AimThrow)));
        }

        // Who a shot goes to: the person picked by hand, or the one locked on to.
        private Interactor Aimed(PlayerInteractor pi)
        {
            if (PickedHere(pi)) return person;
            return lockOn.Value && Lockable(locked, pi) ? locked : null;
        }

        private bool PickedHere(PlayerInteractor pi) => person != null && Present(person) && OnFloor(PersonPos(person), pi.transform.position);

        private static bool Lockable(Interactor who, PlayerInteractor pi) =>
            who != null && !ReferenceEquals(who, pi) && Present(who) && !IsDown(who) && OnFloor(PersonPos(who), pi.transform.position);

        private static Arm ArmOf(PlayerInteractor pi)
        {
            HeldItemInteractable held = pi.CurrentHeldItem;
            if (held == null) return Carrying ? Arm.None : Arm.Fists;
            if (held.GetComponent<AkInteractable>() != null) return Arm.Burst;
            if (held.GetComponent<JavelinInteractable>() != null) return Arm.Missile;
            if (held is PepperSprayInteractable) return Arm.Spray;
            if (LitBomb(held)) return Arm.Throw;
            return HoldsWeapon(pi) ? Arm.Gun : Arm.None;
        }

        private static bool LitBomb(HeldItemInteractable held)
        {
            if (held is DynamiteInteractable d) return d.dynamiteState == DynamiteState.PrimaryFuse || d.dynamiteState == DynamiteState.SecondaryFuse || d.dynamiteState == DynamiteState.ChainReacting;
            SmokeBombInteractable smoke = held.GetComponent<SmokeBombInteractable>();
            return smoke != null && smoke.IsActivated;
        }

        private static float ReachOf(Arm arm, PlayerInteractor pi, RaycastWeapon gun)
        {
            switch (arm)
            {
                case Arm.Burst: return pi.CurrentHeldItem.GetComponent<AkInteractable>().impactDistance;
                case Arm.Missile: return pi.CurrentHeldItem.GetComponent<JavelinInteractable>().maxDistance;
                case Arm.Throw: return 15f;
                case Arm.Spray:
                    var can = (PepperSprayInteractable)pi.CurrentHeldItem;
                    return Vector3.Distance(can.spherecastBegin.position, can.spherecastEnd.position) + can.spherecastRadius;
            }
            gun.SetInteractDistance();
            return (float)reachOf.GetValue(gun);
        }

        private bool CanHit(Interactor who, Arm arm, PlayerInteractor pi, RaycastWeapon gun, float reach)
        {
            if (!Lockable(who, pi)) return false;
            if (arm == Arm.Spray && who is NpcInteractor) return false; // it only does something to players
            float away = Vector3.Distance(PersonPos(who), pi.transform.position);
            if (away > reach || (arm == Arm.Missile && away < MissileSafe)) return false;
            return FindShot(gun, reach, who, out _, out _) == null;
        }

        // The nearest person who can be hit. With "after", the next one further away, and then the nearest again.
        private Interactor FindTarget(PlayerInteractor pi, Arm arm, int most, Interactor after = null)
        {
            RaycastWeapon gun = pi.GetComponent<RaycastWeapon>();
            if (gun == null || arm == Arm.None) return null;
            float reach = ReachOf(arm, pi, gun);
            Vector3 me = pi.transform.position;
            near.Clear();
            foreach (Interactor p in Interactor.InteractorInstances)
                if (Lockable(p, pi) && Vector3.Distance(PersonPos(p), me) <= reach) near.Add(p);
            near.Sort((a, b) => Vector3.Distance(PersonPos(a), me).CompareTo(Vector3.Distance(PersonPos(b), me)));
            int from = after != null ? near.IndexOf(after) + 1 : 0;
            for (int i = 0; i < near.Count && i < most; i++)
            {
                Interactor p = near[(from + i) % near.Count];
                if (CanHit(p, arm, pi, gun, reach)) return p;
            }
            return null;
        }

        private void WatchLock(PlayerInteractor pi)
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || !InGameplay) return;
            bool alt = kb.leftAltKey.isPressed || kb.rightAltKey.isPressed; // Alt and a letter moves through the list
            if (!alt && lockKey.Value != Key.None && kb[lockKey.Value].wasPressedThisFrame) LockPressed(pi, kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed);
            if (!lockOn.Value || BossFight.Fighting(out _, out _)) { locked = null; return; }
            Arm arm = ArmOf(pi);
            if (arm == Arm.None || arm == Arm.Fists) { locked = saidLock = null; return; } // a punch looks for someone by itself
            float now = Time.unscaledTime;
            if (now >= nextLockLook)
            {
                nextLockLook = now + 0.3f;
                RaycastWeapon gun = pi.GetComponent<RaycastWeapon>();
                if (PickedHere(pi)) locked = saidLock = null;
                else if (gun != null)
                {
                    if (locked != null && CanHit(locked, arm, pi, gun, ReachOf(arm, pi, gun))) lockClearAt = now;
                    else if (locked == null || !Lockable(locked, pi) || now > lockClearAt + 1.5f) // a desk in between for a moment changes nothing
                    {
                        locked = FindTarget(pi, arm, 8);
                        if (locked != null) lockClearAt = now;
                    }
                    SayLock(pi, now);
                }
            }
            AimWhileAttacking(pi, now);
        }

        private void SayLock(PlayerInteractor pi, float now)
        {
            if (ReferenceEquals(locked, saidLock) || now < lockSaidAt + 2f) return;
            lockSaidAt = now;
            saidLock = locked;
            Speech.Say(locked != null ? LockText(pi) : "Nobody to aim at", false);
        }

        private string LockText(PlayerInteractor pi) => "Locked on " + LabelOf(locked) + ", " + Meters(Flat(PersonPos(locked), pi.transform.position));

        private void LockPressed(PlayerInteractor pi, bool shift)
        {
            if (shift)
            {
                lockOn.Value = !lockOn.Value;
                locked = saidLock = null;
                Speech.Say("Lock on " + (lockOn.Value ? "on" : "off"), true);
                return;
            }
            if (!lockOn.Value) { Speech.Say("Lock on is off. Shift " + lockKey.Value + " turns it on.", true); return; }
            Arm arm = ArmOf(pi);
            if (arm == Arm.None || arm == Arm.Fists) { Speech.Say("Lock on needs a weapon in your hand", true); return; }
            Interactor next = FindTarget(pi, arm, 40, PickedHere(pi) ? person : locked);
            if (next == null) { Speech.Say("Nobody to aim at. Walk around, you hear it when someone can be hit.", true); return; }
            if (person != null) selectedObject = null; // the pick by hand would come first
            locked = saidLock = next;
            lockClearAt = lockSaidAt = Time.unscaledTime;
            Speech.Say(LockText(pi), true);
        }

        // Only while the attack key is down, so turning and walking stay free the rest of the time.
        private void AimWhileAttacking(PlayerInteractor pi, float now)
        {
            InputAction attack = GameInputBindings.LocalPlayerMap?.FindAction("Attack");
            if (attack == null || !attack.IsPressed() || pi.isSitting) return;
            Interactor who = Aimed(pi);
            if (who == null) return;
            if (!ReferenceEquals(followed, who) || now >= aimUntil) Face(PersonAim(who));
            followed = who;
            aimUntil = Mathf.Max(aimUntil, now + 1f);
        }

        // Just before a shot: the lock may be a moment old, so look again when that person can't be hit any more.
        private Interactor TargetNow(PlayerInteractor pi)
        {
            if (PickedHere(pi)) return person;
            if (!lockOn.Value) return null;
            Arm arm = ArmOf(pi);
            RaycastWeapon gun = pi.GetComponent<RaycastWeapon>();
            if (gun == null || arm == Arm.None) return null;
            try
            {
                if (locked == null || !CanHit(locked, arm, pi, gun, ReachOf(arm, pi, gun))) locked = FindTarget(pi, arm, 20);
            }
            catch (System.Exception e) { Plugin.Log.LogWarning("Lock on: " + e.Message); locked = null; }
            return locked;
        }

        // Some weapons only start when the crosshair is on a person. The shot goes to the target anyway, so that counts.
        private static void LockedInSight(RaycastWeapon __instance, ref bool __result)
        {
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            if (__result || current == null || pi == null || !__instance.isLocalPlayer || !HoldsWeapon(pi) || BossFight.Fighting(out _, out _)) return;
            Interactor who = current.Aimed(pi);
            __result = who != null && current.CanHit(who, Arm.Gun, pi, __instance, ReachOf(Arm.Gun, pi, __instance));
        }

        // A burning or smoking bomb flies toward the target. Anything else is dropped the way the player faces.
        private static void AimThrow(Interactor __instance, ref Vector3 forward)
        {
            PlayerInteractor pi = PlayerInteractor.LocalPlayerInstance;
            if (current == null || pi == null || !ReferenceEquals(__instance, pi) || pi.CurrentHeldItem == null || !LitBomb(pi.CurrentHeldItem)) return;
            Interactor who = current.TargetNow(pi);
            if (who == null) return;
            Vector3 way = (PersonAim(who) - pi.CurrentHeldItem.transform.position).normalized;
            forward = (way + Vector3.up * 0.2f).normalized;
            Speech.Say("Thrown at " + LabelOf(who), false);
        }
    }
}
