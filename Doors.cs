using System;
using System.Collections.Generic;
using HarmonyLib;
using Kolkata.UI;
using UnityEngine;

namespace HustleByEar
{
    // What happens at a door, in words: a hold that starts, finishes or breaks off, and doors that open or close nearby.
    internal sealed partial class Navigation
    {
        private static readonly AccessTools.FieldRef<HoldInteractable, bool> holdingNow = AccessTools.FieldRefAccess<HoldInteractable, bool>("isHolding");
        private HoldInteractable held, heldDone;
        private float heldSince, heldDoneAt = -100f;
        private bool heldByMod;

        private static bool AnyDoor(Interactable it) => it is Door || it is FloorEntranceDoor || it is PackageDoor;

        private void WatchHold(PlayerInteractor pi)
        {
            float now = Time.unscaledTime;
            if (held == null)
            {
                foreach (HoldInteractable h in HoldInteractable.RegisteredHoldInteractables)
                {
                    if (h == null || !holdingNow(h)) continue;
                    held = h;
                    heldSince = now;
                    heldByMod = ReferenceEquals(h, holdTarget);
                    if (!heldByMod && AnyDoor(h)) Speech.Say("Holding, keep E down", false);
                    break;
                }
                return;
            }
            if (holdingNow(held)) return;
            HoldInteractable was = held;
            held = null;
            if (now - heldSince >= was.holdTime - 0.1f)
            {
                heldDone = was;
                heldDoneAt = now;
                // Holds done with E by hand get the same result message as Enter and O.
                if (!heldByMod && (was is FloorEntranceDoor || was is Door d && !StartsDay(d) && !EndsShift(d))) { openingDoor = was; openingGiveUpAt = now + 2f; }
                else if (!heldByMod && was is PackageDoor) { watchedUse = was; watchedLabel = ObjectLabel(was); watchUntil = now + 4f; }
            }
            else if (!heldByMod && AnyDoor(was)) Speech.Say("Stopped too early. Hold E until you hear the result, and don't turn or walk.", true);
        }

        private bool HoldFinished(Interactable it, float since) => ReferenceEquals(heldDone, it) && heldDoneAt >= since;

        private readonly Dictionary<Interactable, bool> doorStates = new Dictionary<Interactable, bool>();
        private readonly Dictionary<Interactable, float> doorSaid = new Dictionary<Interactable, float>();
        private Interactable ownDoor;
        private float ownDoorUntil, nextDoorLook;

        // Doors within a few steps that someone else opens, and the player's own door when it falls shut again.
        private void WatchNearDoors(PlayerInteractor pi)
        {
            float now = Time.unscaledTime;
            if (now < nextDoorLook) return;
            nextDoorLook = now + 0.2f;
            if (now > ownDoorUntil) ownDoor = null;
            Vector3 pos = pi.transform.position;
            foreach (Interactable it in allInteractables)
            {
                if (it == null || !(it is Door || it is FloorEntranceDoor)) continue;
                bool open = DoorIsOpen(it);
                bool known = doorStates.TryGetValue(it, out bool before);
                doorStates[it] = open;
                if (!known || before == open || walking || ReferenceEquals(it, openingDoor) || ReferenceEquals(it, watchDoor) || ReferenceEquals(it, watchedUse)) continue;
                if (!it.isActiveAndEnabled || !SameFloor(it, pos) || Flat(TargetPoint(it), pos) > 4f) continue;
                bool own = ReferenceEquals(it, ownDoor);
                if (own && open) continue; // already said
                if (!own && doorSaid.TryGetValue(it, out float at) && now - at < 10f) continue; // NPCs walk in and out all day
                doorSaid[it] = now;
                if (own) ownDoor = null;
                Speech.Say(ObjectLabel(it).Split(',')[0] + (open ? " opened, " : " closed again, ") + Relative(Body(), TargetPoint(it)), false);
            }
        }

        private void DoorOpened(Interactable it)
        {
            ownDoor = it;
            ownDoorUntil = Time.unscaledTime + 20f;
            doorStates[it] = true;
        }

        // What to press at a door you walked to.
        private string DoorHint(Interactable it, PlayerInteractor pi)
        {
            if (it is PackageDoor) return it.CanInteract(pi) ? "Press Enter to take the delivery in." : "Nothing to take in right now.";
            if (!(it is Door || it is FloorEntranceDoor)) return null;
            if (DoorIsOpen(it)) return "Walk forward to go through.";
            if (it is FloorEntranceDoor f && !f.IsUnlocked) return null; // the label says which day
            if (it is Door e && EndsShift(e)) return "Press Enter twice to end the work day early.";
            if (it is Door s && StartsDay(s)) return "Press Enter to start or continue the day.";
            return it.CanInteract(pi) ? "Press Enter to open it." : "It can't be opened right now.";
        }

        // Whether the walk leads through this door in the next few meters. A door beside the way stays shut.
        private bool OnRoute(Interactable it, Vector3 pos, Vector3 goal)
        {
            Collider c = it.GetComponentInChildren<Collider>();
            if (c == null) return true;
            Bounds b = c.bounds;
            b.Expand(new Vector3(0.6f, 0f, 0.6f));
            Vector3 a = pos;
            a.y = b.center.y;
            float left = 4f;
            for (int i = pathIndex; left > 0f && i <= path.Count; i++)
            {
                if (i == path.Count && path.Count > 0) break;
                Vector3 to = path.Count > 0 ? path[i] : goal;
                to.y = a.y;
                float len = Vector3.Distance(a, to);
                if (b.Contains(a) || len > 0.01f && b.IntersectRay(new Ray(a, to - a), out float hit) && hit <= Mathf.Min(len, left)) return true;
                left -= len;
                a = to;
            }
            return false;
        }
    }
}
