using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using Metater;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HustleByEar
{
    // Finding things while walking: object categories, people, the tracker sound, opening doors and the wall sounds.
    internal partial class Navigation
    {
        private ConfigEntry<Key> trackKey, openDoorKey;
        private ConfigEntry<float> trackVolume;
        private ConfigEntry<bool> openingsOn;
        private AudioClip openingClip, trackClip;

        private void InitTracking(ConfigFile cfg)
        {
            trackKey = cfg.Bind("Keys", "TrackSelected", Key.J, "Start or stop the tracker: a repeating sound that leads you to the selected object, around walls.");
            openDoorKey = cfg.Bind("Keys", "OpenNearestDoor", Key.O, "Walk to the nearest closed door and open it. If a door is selected, that door is used.");
            trackVolume = cfg.Bind("Navigation", "TrackerVolume", 0.6f, "Tracker sound volume, 0 to 1.");
            openingsOn = cfg.Bind("Navigation", "OpeningSounds", false, "With wall sounds on, also play one soft tick when a wall beside you ends (a doorway or a corner).");
            InitLockOn(cfg);
            noRecoil = cfg.Bind("Guns", "NoRecoil", true, "Your own guns don't push you backward when you fire.");
            openingClip = Tone("HustleByEarOpening", 0.08f, 1400f, 45f, false);
            trackClip = Tone("HustleByEarTrack", 0.1f, 700f, 30f, false);
        }

        private void TrackingKeys(Keyboard kb, PlayerInteractor pi)
        {
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            if (kb.pageDownKey.wasPressedThisFrame) { if (shift) ChangeGroup(+1); else Cycle(+1); }
            if (kb.pageUpKey.wasPressedThisFrame) { if (shift) ChangeGroup(-1); else Cycle(-1); }
            if (kb.homeKey.wasPressedThisFrame) { if (shift) LevelView(); else Cycle(+1, true); }
            if (kb.endKey.wasPressedThisFrame && !shift) Cycle(-1, true);
            if (kb[trackKey.Value].wasPressedThisFrame || (shift && kb.endKey.wasPressedThisFrame)) ToggleTracking(pi);
            if (shift && kb.deleteKey.wasPressedThisFrame) { if (walking) StopWalking("Auto walk stopped"); else { ClearGoal(); StartWalking(pi); } }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) UseSelected(pi);
            if (kb.hKey.wasPressedThisFrame) SayActions(pi);
            if (kb[openDoorKey.Value].wasPressedThisFrame) OpenNearestDoor(pi);
        }

        // ---------- The selected target: an object or a person ----------

        private Interactable chosenObject;
        private Interactor person;

        private Interactable selectedObject
        {
            get => chosenObject;
            set { chosenObject = value; person = null; personName = null; }
        }

        private string personName; // still known after they have left

        private void Select(Component c)
        {
            if (c is Interactor p) { chosenObject = null; person = p; personName = PersonName(p); }
            else selectedObject = (Interactable)c;
        }

        private bool HasTarget => person != null ? Present(person) : Useful(chosenObject);
        private Vector3 TargetPos => person != null ? PersonPos(person) + Vector3.up : TargetPoint(chosenObject);
        private string TargetName => person != null ? PersonName(person) : ObjectLabel(chosenObject);
        private string TargetLabel => person != null ? LabelOf(person) : ObjectLabel(chosenObject);
        private string NoTarget => personName != null ? personName + " is no longer here. Page Down picks someone else." : "No object selected. Page Down picks one.";

        // The game takes people off its own list when they leave or get kicked.
        private static bool Present(Interactor p)
        {
            if (p == null || !p.isActiveAndEnabled || !Interactor.InteractorInstances.Contains(p)) return false;
            MetaPlayer player = p.GetComponent<MetaPlayer>();
            return player == null || !player.isSpectating;
        }

        // Someone knocked down slides or is carried away while their standing position stays behind.
        private static Vector3 PersonPos(Interactor p)
        {
            NpcRagdollManager npc = p.GetComponent<NpcRagdollManager>();
            if (npc != null) return npc.IsRagdolled && npc.hipsTransform != null ? npc.hipsTransform.position : p.transform.position;
            PlayerRagdollManager player = p.GetComponent<PlayerRagdollManager>();
            Transform hips = player != null && player.IsRagdollActive ? player.GetCurrentHipsTransform() : null;
            return hips != null ? hips.position : p.transform.position;
        }

        private static Vector3 PlaceOf(Component c) => c is Interactor p ? PersonPos(p) : c.transform.position;
        private static string Kind(Interactor p) => p is NpcInteractor ? "NPC" : "player";

        private static OfficeFloorStreaming office;

        // The game knows its floors. Without them (other maps), compare heights.
        private static bool OnFloor(Vector3 at, Vector3 me)
        {
            if (office == null) office = UnityEngine.Object.FindAnyObjectByType<OfficeFloorStreaming>();
            if (office == null || office.floors.Length == 0) return Mathf.Abs(at.y - me.y) <= 2.5f;
            // The border between two floors is at foot height, and some doors and items start a little below that.
            at += Vector3.up;
            me += Vector3.up;
            return office.GetCurrentFloor(at) == office.GetCurrentFloor(me) && office.IsBelowOffice(at) == office.IsBelowOffice(me);
        }

        // Objects further off than this only count inside the office, not across the street.
        private static bool InReach(Component c, Vector3 me)
        {
            Vector3 at = PlaceOf(c);
            if (c is Interactor || Flat(at, me) <= 40f) return true;
            if (office == null || office.floors.Length == 0) return false;
            Bounds b = office.floors[office.GetCurrentFloor(me + Vector3.up)].interior;
            return at.x > b.min.x - 1f && at.x < b.max.x + 1f && at.z > b.min.z - 1f && at.z < b.max.z + 1f;
        }

        private static string PersonName(Interactor p)
        {
            string name;
            if (p is NpcInteractor) name = AccessTools.Field(typeof(NpcInteractor), "npcDisplayName")?.GetValue(p) as string;
            else name = (p.GetComponentInParent<PlayerName>() ?? p.GetComponentInChildren<PlayerName>())?.playerName;
            name = UiText.Clean(name);
            return name.Length > 0 ? name : p is NpcInteractor ? "Coworker" : "Player";
        }

        private static bool EndsShift(Door d) => AccessTools.Field(typeof(Door), "endShiftEarlyOnInteract")?.GetValue(d) is bool b && b;

        // Once the day is running, a day door that closed again is an ordinary door: opening it starts nothing.
        private static bool StartsDay(Door d)
        {
            if (!d.startsGame) return false;
            ScammerGameManager gm = ScammerGameManager.Instance;
            return gm == null || !gm.ScammerGameStarted || gm.WaitingForDayStartDoor || gm.IsReviewPhase || gm.CanVoteToSkipReview;
        }

        private static string ObjectLabel(Interactable it)
        {
            string name = Plugin.ObjectName(it);
            if (it is Door d)
                return (d.startsGame ? "Day door" : EndsShift(d) ? "End of shift door" : name) + (d.IsOpen ? ", open" : ", closed");
            if (it is FloorEntranceDoor f)
                return name + (f.IsOpen ? ", open" : f.IsUnlocked ? ", closed" : ", locked until day " + f.UnlockDay);
            return StateLabel(it, name);
        }

        // ---------- Categories ----------

        private static readonly string[] Groups = { "Everything", "Doors", "Computers", "Seats", "People", "Items", "Other objects" };
        private int group;
        private readonly List<Component> found = new List<Component>();
        private Vector3 foundFrom;
        private int elsewhere, pickedAt; // how many are on other floors, and the place in the list of the last pick
        private float foundAt = -100f;

        private static bool InGroup(Interactable it, int g)
        {
            bool door = it is Door || it is FloorEntranceDoor || it is ElevatorCallButtonInteractable || it.GetType().Name == "PackageDoor";
            switch (g)
            {
                case 0: return !(it is ChairInteractable c && Patches.IsDeskChair(c)); // the computer at the same desk is listed
                case 1: return door;
                case 2: return it is MonitorInteractable;
                case 3: return it is ChairInteractable;
                case 5: return it is HeldItemInteractable;
                case 6: return !door && !(it is MonitorInteractable) && !(it is ChairInteractable) && !(it is HeldItemInteractable);
                default: return false;
            }
        }

        private void BuildFound(Vector3 pos)
        {
            found.Clear();
            foreach (Interactable it in allInteractables)
                if (Useful(it) && InGroup(it, group)) found.Add(it);
            if (group == 0 || group == 4)
                foreach (Interactor p in Interactor.InteractorInstances)
                    if (Present(p) && !ReferenceEquals(p, PlayerInteractor.LocalPlayerInstance)) found.Add(p);
            // Same floor only: something 4 meters above is not "4 meters away" on foot.
            elsewhere = found.RemoveAll(c => !OnFloor(PlaceOf(c), pos));
            HeldItemInteractable inHand = PlayerInteractor.LocalPlayerInstance.CurrentHeldItem;
            found.RemoveAll(c => !InReach(c, pos) || (inHand != null && ReferenceEquals(c, inHand)));
            found.Sort((a, b) => Flat(PlaceOf(a), pos).CompareTo(Flat(PlaceOf(b), pos)));
            foundFrom = pos;
            foundAt = Time.unscaledTime;
        }

        private void ChangeGroup(int step)
        {
            Vector3 pos = PersonPos(PlayerInteractor.LocalPlayerInstance);
            group = ((group + step) % Groups.Length + Groups.Length) % Groups.Length;
            BuildFound(pos);
            pickedAt = 0;
            if (found.Count > 0) Select(found[0]);
            else selectedObject = null; // or Enter would use something from the last category
            if (found.Count == 0) { Speech.Say(Nobody(), true); return; }
            int players = found.FindAll(c => c is PlayerInteractor).Count, npcs = found.Count - players;
            string who = group != 4 ? "" : ": " + players + (players == 1 ? " player, " : " players, ") + npcs + (npcs == 1 ? " NPC" : " NPCs") + (elsewhere > 0 ? ", " + elsewhere + " more on other floors" : "");
            Speech.Say(Groups[group] + ", " + found.Count + " on this floor" + who + ". Nearest: " + LabelOf(found[0]) + ", " + Meters(Flat(PlaceOf(found[0]), pos)), true);
        }

        private string Nobody() => Groups[group] + ", none on this floor" + (group == 4 && elsewhere > 0 ? ", " + elsewhere + " on other floors" : "");

        private static string Meters(float d) => Mathf.RoundToInt(d) == 1 ? "1 meter" : Mathf.RoundToInt(d) + " meters";
        private static string LabelOf(Component c) => c is Interactor p ? PersonName(p) + ", " + Kind(p) : ObjectLabel((Interactable)c);

        private void Cycle(int step, bool toEdge = false)
        {
            Vector3 pos = PersonPos(PlayerInteractor.LocalPlayerInstance);
            Component current = person != null ? (Component)person : chosenObject;
            // After walking somewhere the list starts again at the nearest object. Otherwise it goes on from the last one.
            bool restart = Flat(pos, foundFrom) > 1.5f || foundAt < 0f;
            // Look again on every press, because people leave and change floors. While stepping quickly the order
            // stays as it was, or two people walking past each other would be read twice.
            List<Component> order = restart || Time.unscaledTime - foundAt > 4f ? null : new List<Component>(found);
            BuildFound(pos);
            if (order != null)
            {
                var sorted = new List<Component>(order.FindAll(found.Contains));
                sorted.AddRange(found.FindAll(c => !order.Contains(c)));
                found.Clear();
                found.AddRange(sorted);
            }
            if (found.Count == 0) { selectedObject = null; Speech.Say(Nobody(), true); return; }
            int at = restart || toEdge ? -1 : found.IndexOf(current);
            int to = at < 0 ? (step > 0 ? 0 : found.Count - 1) : ((at + step) % found.Count + found.Count) % found.Count;
            // The last pick has left the list: go on from its place.
            if (at < 0 && order != null && !toEdge && pickedAt < order.Count && !found.Contains(order[pickedAt]) && (current == null || ReferenceEquals(current, order[pickedAt])))
                to = ((step > 0 ? pickedAt : pickedAt - 1) % found.Count + found.Count) % found.Count;
            pickedAt = to;
            Select(found[to]);
            DescribeSelected(", " + (to + 1) + " of " + found.Count);
        }

        private void DescribeSelected(string place)
        {
            if (!HasTarget) { Speech.Say(NoTarget, true); return; }
            Vector3 target = TargetPos;
            float dist = Flat(PlayerInteractor.LocalPlayerInstance.transform.position, target);
            string where = Relative(Body(), target); // before turning, so it says where the object was
            Face(target);
            if (person != null && !OnFloor(PersonPos(person), PlayerInteractor.LocalPlayerInstance.transform.position)) { Speech.Say(TargetLabel + ", on another floor", true); return; }
            Speech.Say(TargetLabel + ", " + (dist < 1.8f ? "within reach" : Meters(dist)) + ", " + where + place, true);
        }

        // ---------- Tracker ----------

        private bool tracking, noRouteSaid;
        private readonly List<Vector3> trackPath = new List<Vector3>();
        private int trackIndex;
        private Vector3 trackPlanFrom, trackPlanTo;
        private float nextTrackPlan, nextTrackPing;

        private void ToggleTracking(PlayerInteractor pi)
        {
            if (tracking) { tracking = false; Speech.Say("Tracker off", true); return; }
            if (!HasTarget) { Speech.Say(personName != null ? NoTarget : "Nothing to track. Pick something with Page Down first.", true); return; }
            if (person != null && !OnFloor(PersonPos(person), pi.transform.position)) { Speech.Say(TargetLabel + ", is on another floor", true); return; }
            noRouteSaid = false;
            if (Flat(pi.transform.position, TargetPos) < 1.8f) { Face(TargetPos); Speech.Say(TargetName + " is already within reach, in front of you", true); return; }
            tracking = true;
            trackPath.Clear();
            trackPlanFrom = trackPlanTo = Vector3.one * 9999f;
            nextTrackPlan = nextTrackPing = 0f;
            Vector3 target = TargetPos;
            Speech.Say("Tracking " + TargetLabel + ", " + Meters(Flat(pi.transform.position, target)) + ", " + Relative(Body(), target) + ". Turn until the sound is in the middle, then walk.", true);
        }

        private void Track(PlayerInteractor pi)
        {
            if (!tracking) return;
            if (!HasTarget) { tracking = false; Speech.Say("Tracker off. " + (personName ?? "It") + " is no longer here.", true); return; }
            if (person != null && !OnFloor(PersonPos(person), pi.transform.position)) { tracking = false; Speech.Say("Tracker off. " + TargetName + " is on another floor.", true); return; }
            if (!InGameplay || walking) return;
            Vector3 pos = pi.transform.position, target = TargetPos;
            float now = Time.unscaledTime;
            if (now >= nextTrackPlan && (Flat(pos, trackPlanFrom) > 2f || Flat(target, trackPlanTo) > 1.5f))
            {
                nextTrackPlan = now + 1.5f;
                trackPlanFrom = pos;
                trackPlanTo = target;
                trackPath.Clear();
                trackIndex = 0;
                SyncPlayerRadius();
                try { List<Vector3> route = Pathfinder.FindPath(pos, target, pi.transform.root, out _); if (route != null) trackPath.AddRange(route); }
                catch (Exception e) { Plugin.Log.LogWarning("Tracker route failed: " + e.Message); }
                if (trackPath.Count == 0)
                {
                    trackPlanFrom = Vector3.one * 9999f; // try again soon, also when nothing has moved
                    if (!noRouteSaid) Speech.Say("No clear route right now. The sound points straight at " + TargetName + ", also through walls.", false);
                    noRouteSaid = true;
                }
                else noRouteSaid = false;
            }
            while (trackIndex < trackPath.Count && Flat(pos, trackPath[trackIndex]) < 1f) trackIndex++;
            float direct = Flat(pos, target);
            if (direct < 1.8f && Mathf.Abs(target.y - pos.y) < 2.5f && trackIndex >= trackPath.Count - 1)
            {
                tracking = false;
                Face(target);
                Speech.Say("Reached " + TargetName + (person != null ? ", in front of you." : ". It is in front of you."), true);
                return;
            }
            if (now < nextTrackPing) return;
            Transform body = Body();
            if (body == null) return;
            Vector3 aim = trackIndex < trackPath.Count ? trackPath[trackIndex] : target;
            float left = Flat(pos, aim);
            for (int i = trackIndex + 1; i < trackPath.Count; i++) left += Flat(trackPath[i - 1], trackPath[i]);
            float angle = Vector3.SignedAngle(Vector3.ProjectOnPlane(body.forward, Vector3.up), Vector3.ProjectOnPlane(aim - pos, Vector3.up), Vector3.up);
            float off = Mathf.Abs(angle);
            // High and centered: straight ahead. Low: behind you. Faster: closer.
            PlayCue(trackClip, off < 15f ? 0f : Mathf.Sin(angle * Mathf.Deg2Rad) * 0.95f, off < 15f ? 1.5f : off > 100f ? 0.7f : 1f, trackVolume.Value);
            nextTrackPing = now + Mathf.Lerp(0.3f, 1.1f, Mathf.InverseLerp(2f, 15f, left));
        }

        private void PlayCue(AudioClip clip, float pan, float pitch, float volume)
        {
            wallSource.panStereo = pan;
            wallSource.pitch = pitch;
            wallSource.PlayOneShot(clip, volume);
        }

        // ---------- Aiming ----------
        // The game uses whatever the camera's crosshair is on, and the camera hangs beside the player's shoulder.
        // Turning the body toward a door one meter away leaves the crosshair on the wall next to it, which cancels
        // a hold. So keep correcting from the camera until the crosshair is on the target.

        private static Vector3 aimAt;
        private static float aimUntil;
        private Interactable holdTarget, holdObject, waitDoor;
        private float holdBy, onSince, holdStart;
        private int holdTries;

        private static bool LookingAt(PlayerInteractor pi, Interactable it) => ReferenceEquals(Plugin.LookedAt(pi), it);

        private static bool pitched;
        private static float lastPitch, camSide = 1f;

        // The direction to face so that the crosshair, which runs beside the player, meets the spot.
        private static float AimYaw(Vector3 feet, Vector3 spot)
        {
            Vector3 to = Vector3.ProjectOnPlane(spot - feet, Vector3.up);
            return Quaternion.LookRotation(to).eulerAngles.y - Mathf.Asin(Mathf.Clamp(camSide / to.magnitude, -0.95f, 0.95f)) * Mathf.Rad2Deg;
        }

        // The camera orbits the player, so looking steeply down puts it right above the head.
        private static void SetPitch(MetaPlayerController c, float down)
        {
            down = Mathf.Clamp(down, -45f, 45f);
            lastPitch = down;
            pitched = Mathf.Abs(down) > 3f;
            c.SetLookY(down);
        }

        private static void LevelAfterAim()
        {
            if (!pitched || MetaPlayerController.Instance == null) return;
            pitched = false;
            lastPitch = 0f;
            MetaPlayerController.Instance.SetLookY(0f);
        }

        private void HoldUse(Interactable it)
        {
            followed = null;
            holdTarget = holdObject = it;
            holdBy = Time.unscaledTime + 2.5f;
            onSince = holdStart = 0f;
            holdTries = 0;
            if (PlayerInteractor.LocalPlayerInstance == null) return;
            FindAim(PlayerInteractor.LocalPlayerInstance.transform.position, it, PlayerInteractor.LocalPlayerInstance, out aimAt);
            aimUntil = Time.unscaledTime + 4f;
        }

        // Starts the hold once the crosshair has come to rest, and starts it again if it slips off too early.
        private void StepHold(PlayerInteractor pi, float now)
        {
            bool on = LookingAt(pi, holdTarget);
            if (!on) onSince = 0f;
            else if (onSince == 0f) onSince = now;
            if (holdStart == 0f)
            {
                if (!(on && now - onSince >= 0.35f) && now < holdBy) return;
                if (!on && ApproachAgain(holdTarget, pi)) return;
                if (!on) Plugin.Log.LogInfo("Aim: crosshair is not on " + holdTarget.name + ", trying anyway");
                holdTries++;
                holdStart = now;
                holdTarget.CmdInteract(pi); // completes after its own hold time while the crosshair stays on it
                return;
            }
            // Never start again after a full hold: between days that would take the vote back.
            float needed = holdTarget is HoldInteractable h ? h.holdTime : 1f;
            // The game finishes a hold a few frames later than this clock, and cancels it when the crosshair leaves.
            // So the camera stays put for another half second.
            if (now - holdStart > needed && now - holdStart < needed + 0.5f && !DoorIsOpen(holdTarget)) return;
            if (now - holdStart > needed || DoorIsOpen(holdTarget)) { holdTarget = null; LevelAfterAim(); return; }
            if (on) return;
            Plugin.Log.LogInfo("Aim: lost " + holdTarget.name + " after " + (now - holdStart).ToString("0.00") + " of " + needed.ToString("0.0") + " seconds, try " + holdTries);
            holdTarget.ClientCancelInteract(pi);
            if (holdTries >= 4) { holdTarget = null; LevelAfterAim(); return; }
            holdStart = 0f;
            holdBy = now + 2.5f;
            aimUntil = now + 4f;
        }

        private void AimStep(Keyboard kb, PlayerInteractor pi)
        {
            float now = Time.unscaledTime;
            bool steering = kb.wKey.isPressed || kb.sKey.isPressed || kb.aKey.isPressed || kb.dKey.isPressed || kb.upArrowKey.isPressed || kb.downArrowKey.isPressed
                || kb[turnLeftKey.Value].isPressed || kb[turnRightKey.Value].isPressed;
            if (steering || walking) followed = null;
            if (steering) { aimUntil = 0f; holdTarget = null; LevelAfterAim(); return; }
            if (walking && now >= doorWaitUntil) return;
            if (holdTarget != null) StepHold(pi, now);
            if (walking && holdTarget == null) return; // waiting at a door needs the aim as much as standing still does
            Transform body = Body();
            Camera cam = Camera.main;
            MetaPlayerController c = MetaPlayerController.Instance;
            if (now >= aimUntil || body == null || cam == null || c == null) return;
            if (followed != null && Present(followed) && (Flat(PersonPos(followed), pi.transform.position) < 5f || pi.CurrentHeldItem != null)) aimAt = PersonAim(followed);
            if (holdTarget != null && !LookingAt(pi, holdTarget)) FindAim(pi.transform.position, holdTarget, pi, out aimAt); // a door may still be swinging
            // The camera circles a point beside the player's head, so turning or tilting also moves it. Correcting by what
            // the camera sees now would swing back and forth. The line of sight always runs through that point,
            // so both angles follow directly from it.
            Vector3 me = pi.transform.position, rel = cam.transform.position - me;
            float side = Vector3.Dot(rel, body.right), back = -Vector3.Dot(rel, body.forward);
            float tilt = Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x);
            if (!c.isThirdPerson || back > 1.7f) camSide = side; // closer means a wall pushed the camera in
            float eyeY = cam.transform.position.y - back * Mathf.Tan(tilt * Mathf.Deg2Rad);
            // Doors are taller than the eyes are high, so aim at them level instead of down at their middle.
            Vector3 spot = aimAt;
            Interactable aimed = holdTarget != null ? holdTarget : person == null ? chosenObject : null;
            Collider box = aimed != null && Flat(aimAt, TargetPoint(aimed)) < 0.1f ? aimed.GetComponentInChildren<Collider>() : null;
            if (box != null && box.bounds.size.y > 1.6f) spot.y = Mathf.Clamp(eyeY, box.bounds.min.y + 0.2f, box.bounds.max.y - 0.2f);
            float dist = Flat(spot, me);
            if (dist < 0.2f) return;
            float off = Mathf.DeltaAngle(body.eulerAngles.y, AimYaw(me, spot));
            float down = Mathf.Clamp(Mathf.Atan2(eyeY - spot.y, Mathf.Sqrt(Mathf.Max(dist * dist - camSide * camSide, 0.05f))) * Mathf.Rad2Deg, -45f, 45f);
            if (Mathf.Abs(off) > 1f) SetYaw(body, body.eulerAngles.y + off);
            if (Mathf.Abs(down - lastPitch) > 1f) SetPitch(c, down);
        }

        // ---------- Doors ----------

        private Interactable openingDoor;
        private float openingGiveUpAt;

        // Offices are stacked: a door right below the player is 0 meters away on the map.
        private static bool SameFloor(Interactable it, Vector3 pos)
        {
            float up = TargetPoint(it).y - pos.y;
            return up > -1f && up < 2.5f;
        }

        private static bool DoorIsOpen(Interactable it) => it is Door d ? d.IsOpen : it is FloorEntranceDoor f && f.IsOpen;

        private void OpenNearestDoor(PlayerInteractor pi)
        {
            Vector3 pos = pi.transform.position;
            Interactable door = chosenObject is Door || chosenObject is FloorEntranceDoor ? chosenObject : null;
            if (door != null && (!Useful(door) || DoorIsOpen(door) || Flat(TargetPoint(door), pos) > 12f)) door = null;
            bool dayDoor = false;
            float dayDoorAt = float.MaxValue;
            if (door == null)
            {
                var doors = new List<Interactable>();
                var spots = new List<Vector3>();
                foreach (Interactable it in allInteractables)
                {
                    if (!Useful(it) || !(it is Door || it is FloorEntranceDoor) || DoorIsOpen(it) || !SameFloor(it, pos)) continue;
                    // Opening these starts or ends the day, so they need a choice, not "the nearest door".
                    if (it is Door d && (StartsDay(d) || EndsShift(d))) { if (StartsDay(d)) { dayDoor = true; dayDoorAt = Mathf.Min(dayDoorAt, Flat(TargetPoint(d), pos)); } continue; }
                    doors.Add(it);
                    spots.Add(TargetPoint(it));
                }
                int pick = BestReachable(pos, spots, pi.transform.root, out float length);
                // A door far behind the closed day door is not the nearest one in any useful sense.
                if (pick >= 0 && !(dayDoor && dayDoorAt < length)) door = doors[pick];
            }
            if (door == null) { Speech.Say(dayDoor ? "The nearest closed door is the day door. Press N to open it." : "No closed door on this floor", true); return; }
            if (door is Door sd && (StartsDay(sd) || EndsShift(sd)))
            {
                Speech.Say(StartsDay(sd) ? "This is the day door. Press N to open it." : "This door ends your shift early. Walk to it with Backspace and hold E if you want that.", true);
                return;
            }
            selectedObject = door;
            if (Flat(TargetPoint(door), pos) < 2.3f && !pi.isSitting && Sees(pos, door, pi)) { UseDoor(door, pi); return; }
            ClearGoal();
            arriveRadius = 1.7f;
            onArrive = p => UseDoor(door, p);
            SetUseSpot(door, pi);
            StartWalking(pi);
        }

        private void UseDoor(Interactable door, PlayerInteractor pi)
        {
            Face(TargetPoint(door));
            if (DoorIsOpen(door)) { Speech.Say(ObjectLabel(door), true); return; }
            if (door is FloorEntranceDoor f && !f.IsUnlocked) { Speech.Say(ObjectLabel(door), true); return; }
            if (!door.CanInteract(pi)) { Speech.Say(ObjectLabel(door) + ". It can't be opened right now.", true); return; }
            HoldUse(door);
            openingDoor = door;
            openingGiveUpAt = Time.unscaledTime + 8f;
            Speech.Say("Opening, hold still", true);
        }

        private void WatchOpeningDoor()
        {
            if (openingDoor == null) return;
            if (DoorIsOpen(openingDoor))
            {
                DoorOpened(openingDoor);
                Speech.Say("The door is open. Walk forward" + (openingDoor is FloorEntranceDoor ? " now, it closes by itself after about 2 seconds." : "."), true);
                openingDoor = null;
            }
            else if (Time.unscaledTime > openingGiveUpAt) { openingDoor = null; Speech.Say("The door did not open. Press " + openDoorKey.Value + " to try again, and hold still.", true); }
        }

        // ---------- Walls ----------
        // One sound, only for what blocks the way you are walking. It stops once you touch the wall, and stays off
        // during auto walk. The old version played three streams at once, so any corridor was constant noise.

        private bool touching;
        private readonly bool[] sideWall = new bool[2];

        private void CycleWallSounds()
        {
            if (!wallsOn.Value) { wallsOn.Value = true; openingsOn.Value = false; }
            else if (!openingsOn.Value) openingsOn.Value = true;
            else wallsOn.Value = openingsOn.Value = false;
            Speech.Say("Wall sounds " + (!wallsOn.Value ? "off" : openingsOn.Value ? "ahead, plus a tick when a side wall ends" : "ahead only"), true);
        }

        private void Walls(PlayerInteractor pi)
        {
            Transform body = Body();
            MetaPlayerController c = MetaPlayerController.Instance;
            if (body == null || c == null || !InGameplay || walking || pi.isSitting) return;
            Vector2 move = c.movementVector;
            if (move.sqrMagnitude < 0.04f) return;
            Vector3 fwd = Vector3.ProjectOnPlane(body.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 origin = pi.transform.position + Vector3.up * 0.9f;
            float now = Time.unscaledTime;
            float d = WallDistance(origin, (fwd * move.y + right * move.x).normalized, pi.transform.root);
            if (d > wallRange.Value) touching = false;
            else if (!touching && now >= nextWallPing)
            {
                float near = 1f - d / wallRange.Value;
                touching = d < 0.55f;
                PlayCue(wallClip, Mathf.Clamp(move.x, -0.9f, 0.9f), touching ? 0.6f : move.y < -0.5f ? 0.8f : 1.2f, wallVolume.Value * (touching ? 1f : 0.4f + 0.4f * near));
                nextWallPing = now + Mathf.Lerp(0.6f, 0.25f, near);
            }
            if (!openingsOn.Value || now < nextSideCheck) return;
            nextSideCheck = now + 0.15f;
            for (int i = 0; i < 2; i++)
            {
                bool wall = WallDistance(origin, i == 0 ? -right : right, pi.transform.root) <= wallRange.Value;
                if (sideWall[i] && !wall) PlayCue(openingClip, i == 0 ? -0.9f : 0.9f, 1f, wallVolume.Value * 0.5f);
                sideWall[i] = wall;
            }
        }

        private float nextWallPing, nextSideCheck;
    }
}
