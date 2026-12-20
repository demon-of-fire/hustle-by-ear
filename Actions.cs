using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using Kolkata.UI;
using UnityEngine;

namespace HustleByEar
{
    // Enter walks to the selected thing and uses it. H says what the keys do right now.
    internal partial class Navigation
    {
        private Interactable watchedUse;
        private string watchedLabel;
        private float watchUntil, endShiftArmed;
        private HeldItemInteractable heldBefore;

        // The game leaves "NULL" in texts it does not use.
        internal static string Hint(string s)
        {
            s = UiText.Clean(s);
            return s == "NULL" ? "" : s;
        }

        internal static bool IsBody(Interactable it) => it is NpcGrabInteractable || it is ArrestInteractable;

        // The game names every person "Grab NPC" or "Grab Player", also when they can't be grabbed.
        internal static string BodyLabel(Interactable it, PlayerInteractor pi)
        {
            Interactor who = it.GetComponentInParent<Interactor>() ?? it.GetComponentInChildren<Interactor>();
            string name = who != null ? LabelOf(who) : it is NpcGrabInteractable ? "NPC" : "Player";
            return name + (it.CanInteract(pi) ? ", knocked down. Press Enter, or the apostrophe key right of semicolon, to carry them" : "");
        }

        private static string StateLabel(Interactable it, string name)
        {
            switch (it)
            {
                case ApplianceDoorInteractable a:
                    return Regex.Replace(name, " door$", "", RegexOptions.IgnoreCase) + (a.IsOpen ? ", open" : ", closed");
                case CoffeeMachineInteractable c:
                    string s = c.State.ToString();
                    return name + (s == "Ready" ? ", coffee ready" : s == "Brewing" ? ", brewing" : s == "Empty" ? ", empty" : ", wait a moment");
                case BreakroomTvController tv:
                    return name + (AccessTools.Field(typeof(BreakroomTvController), "powered")?.GetValue(tv) is bool on && on ? ", on" : ", off");
                case PackageDoor p:
                    return "Delivery door" + (PlayerInteractor.LocalPlayerInstance != null && p.CanInteract(PlayerInteractor.LocalPlayerInstance) ? ", delivery waiting" : ", no delivery");
            }
            return name;
        }

        private void UseSelected(PlayerInteractor pi)
        {
            if (!HasTarget) { Speech.Say(personName != null ? NoTarget : "Nothing selected. Page Down picks an object, Shift Page Down picks a category.", true); return; }
            if (walking) StopWalking(null);
            Interactable it = chosenObject;
            if (person == null)
            {
                if (it is Door day && StartsDay(day) && !day.IsOpen) { GoToStartDoor(pi); return; }
                if (it is Door end && EndsShift(end) && Time.unscaledTime > endShiftArmed)
                {
                    endShiftArmed = Time.unscaledTime + 6f;
                    Speech.Say("This door ends the work day early. Press Enter again to do it.", true);
                    return;
                }
                if (it is MonitorInteractable m && !m.UsesStandingInteraction) { GoToDesk(m, pi); return; }
            }
            Interactor who = person;
            approaches = 0;
            if (Flat(pi.transform.position, TargetPos) < 2.3f && !pi.isSitting && (who != null || Sees(pi.transform.position, it, pi))) { Use(it, who, pi); return; }
            approaches = 0;
            Approach(it, who, pi);
        }

        private int approaches;

        private void Approach(Interactable it, Interactor who, PlayerInteractor pi)
        {
            ClearGoal();
            arriveRadius = 1.7f;
            onArrive = p => Use(it, who, p);
            if (who == null) SetUseSpot(it, pi);
            StartWalking(pi);
        }

        private static readonly RaycastHit[] sightHits = new RaycastHit[16];

        private static bool Sees(Vector3 feet, Interactable it, PlayerInteractor pi) => FindAim(feet, it, pi, out _);

        // A point on the object with a free line to it for someone standing there, from beside their head, where the
        // crosshair runs. The middle is tried first. An open door seen from its edge, or a machine behind a cup, needs another.
        private static bool FindAim(Vector3 feet, Interactable it, PlayerInteractor pi, out Vector3 point)
        {
            foreach (Vector3 at in AimPoints(it))
            {
                point = at;
                if (Flat(at, feet) < Mathf.Abs(camSide) + 0.2f) continue;
                Vector3 eye = feet + Quaternion.Euler(0f, AimYaw(feet, at), 0f) * Vector3.right * camSide + Vector3.up * 2f, to = at - eye;
                int n = Physics.RaycastNonAlloc(eye, to.normalized, sightHits, to.magnitude + 0.3f, ~0, QueryTriggerInteraction.Ignore);
                float nearest = float.MaxValue;
                bool sees = false;
                for (int i = 0; i < n; i++)
                {
                    if (sightHits[i].distance >= nearest || sightHits[i].transform.root == pi.transform.root) continue;
                    nearest = sightHits[i].distance;
                    sees = ReferenceEquals(sightHits[i].collider.GetComponentInParent<Interactable>(), it);
                }
                if (sees) return true;
            }
            point = TargetPoint(it);
            return false;
        }

        private static IEnumerable<Vector3> AimPoints(Interactable it)
        {
            yield return TargetPoint(it);
            Collider c = it.GetComponentInChildren<Collider>();
            Bounds b;
            if (c is BoxCollider bc) b = new Bounds(bc.center, bc.size);
            else if (c is MeshCollider mc && mc.sharedMesh != null) b = mc.sharedMesh.bounds;
            else yield break;
            foreach (float y in new[] { 0f, 0.6f, -0.6f })
                foreach (float x in new[] { 0f, 0.6f, -0.6f })
                    foreach (float z in new[] { 0f, 0.6f, -0.6f })
                        yield return c.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(x, y, z)));
        }

        // A microwave can't be opened from behind, so walk to a spot that can see its door.
        private void SetUseSpot(Interactable it, PlayerInteractor pi)
        {
            Vector3 at = TargetPoint(it);
            at.y = pi.transform.position.y;
            var spots = new List<Vector3>();
            foreach (float away in new[] { 2f, 1.6f, 1.3f })
            {
                for (int deg = 0; deg < 360; deg += 30)
                {
                    Vector3 spot = at + Quaternion.Euler(0f, deg, 0f) * Vector3.forward * away;
                    // Knees to head must be free, or the spot is inside a counter or wall.
                    if (Physics.CheckCapsule(spot + Vector3.up * 0.6f, spot + Vector3.up * 1.4f, 0.3f, ~0, QueryTriggerInteraction.Ignore) && Flat(spot, pi.transform.position) > 0.6f) continue;
                    if (Sees(spot, it, pi)) spots.Add(spot);
                }
                if (spots.Count > 0) break;
            }
            int pick = BestReachable(pi.transform.position, spots, pi.transform.root, out float length);
            Plugin.Log.LogInfo("Use spot: " + spots.Count + " free spots for " + it.name + (pick >= 0 && length < 1e6f ? ", route " + Mathf.RoundToInt(length) + " m" : ", none reachable"));
            if (pick < 0 || length >= 1e6f) return;
            goalOverride = spots[pick];
            arriveRadius = 0.4f;
        }

        // The player slides on a little after stopping. If the object is out of sight from there, go to another spot.
        private bool ApproachAgain(Interactable it, PlayerInteractor pi)
        {
            if (!ReferenceEquals(it, watchedUse) || approaches >= 2) return false;
            approaches++;
            holdTarget = null;
            watchedUse = null;
            LevelAfterAim();
            Plugin.Log.LogInfo("Aim: " + it.name + " is not in sight, trying another spot");
            Approach(it, null, pi);
            return true;
        }

        private void Use(Interactable it, Interactor who, PlayerInteractor pi)
        {
            if (who != null)
            {
                Face(PersonAim(who));
                followed = who; // people walk off, so keep the crosshair on them for a while
                aimUntil = Time.unscaledTime + 10f;
                Interactable body = (Interactable)who.GetComponentInChildren<NpcGrabInteractable>() ?? who.GetComponentInChildren<ArrestInteractable>();
                if (Carrying) { Speech.Say("You are already carrying " + carried + ". Press apostrophe, the key right of semicolon, to drop them first.", true); return; }
                if (body != null && body.CanInteract(pi) && TryGrab(body)) { carried = PersonName(who); return; } // WatchUse says it once the game agrees
                Speech.Say(PersonName(who) + " is in front of you" + (body != null && body.CanInteract(pi) ? ", knocked down. Press Enter again to grab them." : ""), true);
                return;
            }
            if (it == null) return;
            if (it is FloorEntranceDoor || it is Door plain && !StartsDay(plain) && !EndsShift(plain)) { UseDoor(it, pi); return; } // the same messages as the O key
            Face(TargetPoint(it));
            string label = ObjectLabel(it);
            if (it is HeldItemInteractable && pi.CurrentHeldItem != null) { Speech.Say("Your hands are full with " + Plugin.ObjectName(pi.CurrentHeldItem) + ". Press E to drop it first.", true); return; }
            if (it is JwPaintPrinter) { Speech.Say(label + ". " + Hint(it.ItemInstruction), true); return; }
            if (!it.CanInteract(pi))
            {
                Speech.Say(label + (it is CoffeeMachineInteractable && pi.CurrentHeldItem != null ? ". Empty your hands first, E drops what you hold." : ". It can't be used right now."), true);
                return;
            }
            watchedUse = it;
            watchedLabel = label;
            watchUntil = Time.unscaledTime + (it is HoldInteractable ? 8f : 4f);
            if (it is HoldInteractable) { HoldUse(it); Speech.Say("Using " + label + ", hold still", true); return; }
            if (it is MonitorInteractable mon) mon.LocalPredictInteraction();
            it.ClientInteract(pi);
            Speech.Say("Using " + label, true);
        }

        private Interactor followed;

        private static Vector3 PersonAim(Interactor who)
        {
            Interactable body = (Interactable)who.GetComponentInChildren<NpcGrabInteractable>() ?? who.GetComponentInChildren<ArrestInteractable>();
            Collider c = body != null ? body.GetComponentInChildren<Collider>() : null;
            return c != null ? c.bounds.center : who.transform.position + Vector3.up;
        }

        private string carried = "someone";
        private bool carriedBefore;
        private static bool Carrying => PlayerTackle.LocalPlayerInstance != null && PlayerTackle.LocalPlayerInstance.IsHoldingSomeoneSynced;

        private static bool TryGrab(Interactable body)
        {
            PlayerTackle tackle = PlayerTackle.LocalPlayerInstance;
            if (tackle == null) return false;
            if (body is NpcGrabInteractable npc) return tackle.LocalTryGrabNpc(npc.Ragdoll);
            PlayerRagdollManager player = body.GetComponent<PlayerRagdollManager>();
            if (player == null || !tackle.CanOverrideTackle(player)) return false;
            tackle.LocalTryTacklePlayer(player);
            return true;
        }

        // Says the result of a use, and whatever lands in or leaves the player's hands.
        private void WatchUse(PlayerInteractor pi)
        {
            if (watchedUse != null)
            {
                string now = ObjectLabel(watchedUse);
                if (now != watchedLabel) { Speech.Say(now + AfterUse(watchedUse), false); watchedLabel = now; if (!(watchedUse is CoffeeMachineInteractable)) watchedUse = null; else watchUntil = Time.unscaledTime + 6f; }
                else if (Time.unscaledTime > watchUntil)
                {
                    if (watchedUse is HoldInteractable && !HoldFinished(watchedUse, watchUntil - 8f)) Speech.Say(watchedLabel.Split(',')[0] + " did not react. Press Enter to try again, and don't move until you hear the result.", false);
                    watchedUse = null;
                }
            }
            bool carrying = Carrying;
            if (carrying != carriedBefore)
            {
                if (carrying) Speech.Say("Carrying " + carried + ". Press apostrophe, the key right of semicolon, to drop them.", true);
                else { Speech.Say("Put down " + carried, true); carried = "someone"; }
                carriedBefore = carrying;
            }
            WatchDeliveries(pi);
            WatchStorage(pi);
            WatchExplosives(pi);
            WatchShot(pi);
            WatchLock(pi);
            HeldItemInteractable held = pi.CurrentHeldItem;
            if (ReferenceEquals(held, heldBefore)) return;
            if (held == null) Speech.Say("Your hands are empty", false);
            else Speech.Say("Holding " + Plugin.ObjectName(held) + ". " + HeldKeys(held), false);
            heldBefore = held;
            if (held != null) lastHeldName = Plugin.ObjectName(held);
        }

        private static string HeldKeys(HeldItemInteractable held)
        {
            var say = new List<string>();
            string left = Hint(held.TutorialLeftClickText), right = Hint(held.TutorialRightClickText), drop = Hint(held.TutorialHeldInteractText);
            if (left.Length > 0) say.Add("Semicolon: " + left);
            if (right.Length > 0 && right != left) say.Add("Apostrophe: " + right);
            string tip = Tip(held);
            if (tip.Length > 0) say.Add(tip);
            else if (left.Length == 0 && right.Length == 0) say.Add("It does nothing by itself, you can only throw it");
            if (CanPutAway(held)) say.Add("Hold R: put it away to free your hands");
            else if (putAwayText.Length > 0) say.Add("Hold R: drop the " + putAwayText + " you put away, to swap");
            say.Add("E: " + (drop.Length > 0 ? drop : "Drop"));
            return UiText.JoinSentences(say);
        }

        private void SayActions(PlayerInteractor pi)
        {
            var say = new List<string>();
            if (Plugin.LookedAt(pi) is Interactable it && it != null)
            {
                if (IsBody(it)) say.Add(BodyLabel(it, pi));
                else
                {
                    string hint = Hint(pi.GetInteractTutorialText());
                    if (hint.Length == 0 && it.CanInteract(pi)) hint = "Use";
                    say.Add("In front of you: " + ObjectLabel(it) + (hint.Length > 0 ? ". E: " + hint : ". Nothing to do with it right now"));
                }
            }
            else say.Add("Nothing in front of you to use");
            if (pi.CurrentHeldItem != null) say.Add("You hold " + Plugin.ObjectName(pi.CurrentHeldItem) + ". " + HeldKeys(pi.CurrentHeldItem));
            else
            {
                string left = Hint(pi.GetLeftClickTutorialText()), right = Hint(pi.GetRightClickTutorialText());
                if (left.Length > 0) say.Add("Semicolon: " + left);
                if (right.Length > 0 && !Carrying) say.Add("Apostrophe: " + right);
            }
            if (putAway.Count > 0) say.Add("Put away: " + StoredText + (pi.CurrentHeldItem == null ? ". Hold R: take it out" : ""));
            if (Carrying) say.Add("You are carrying " + carried + ". Apostrophe: drop them");
            if (pi.isSitting) say.Add("You are sitting. Space: stand up");
            if (HasTarget) say.Add(person != null ? "Enter: go to " + TargetName : "Enter: walk to " + TargetName + " and use it");
            Speech.Say(UiText.JoinSentences(say), true);
        }
    }
}
