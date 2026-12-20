using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace HustleByEar
{
    // Keyboard and speech access to every menu outside the in-game computer: main menu, settings, pause menu, dialogs,
    // character setup and the player list. Unity's own arrow navigation only visits buttons that happen to line up on
    // screen and never visits text, so while a menu is open this class takes the keys over and walks a plain list instead.
    internal static class MenuNavigator
    {
        private class Item
        {
            public VisualElement Element;
            public int Line;                    // long texts become one item per line
            public string Text;
            public string Key;                  // text without its changing parts, to find the item again after the game rebuilds a screen
            public string Section = "";
            public bool Control;
            public List<VisualElement> Tabs;    // a row of tabs is one item; Left and Right change the tab
        }

        private static List<Item> items = new List<Item>();
        private static int index;
        private static UIDocument[] documents = new UIDocument[0];
        private static float nextDocumentScan, nextRefresh;
        private static VisualElement root;
        private static string screen = "";
        private static bool isModal, playerList;
        private static float overlaySeenAt = -10f;
        private static bool announcedAny;
        private static string loadingText;
        private static float quietUntil;
        private static readonly Dictionary<string, string> lastItemOnScreen = new Dictionary<string, string>();

        // Text boxes
        private static readonly TextEcho echo = new TextEcho();
        private static int editStartFrame = -10, editEndFrame = -1, leaveCheckFrame = -1, leaveStep, leaveCursor;

        // Open dropdown list
        private static GenericDropdownMenu popup;
        private static VisualElement popupOwner;
        private static List<object> popupItems;
        private static int popupIndex;
        private static readonly FieldInfo PopupItemsField = AccessTools.Field(typeof(GenericDropdownMenu), "m_Items");
        private static readonly FieldInfo PopupContainerField = AccessTools.Field(typeof(GenericDropdownMenu), "m_MenuContainer");
        private static readonly MethodInfo PopupHide = AccessTools.Method(typeof(GenericDropdownMenu), "Hide");

        // What to say after an item was used
        private static float checkAt = -1f;
        private static string checkText;
        private static int checkSpeechCount;

        private static float rebindQuietUntil;
        private static bool wasRebinding;
        private static KeybindSettingsPanel rebindPanel;
        private static readonly MethodInfo RebindCancel = AccessTools.Method(typeof(KeybindSettingsPanel), "Cancel");
        private static int escapeFrame = -10;

        public static bool Active { get; private set; }
        public static bool Editing => echo.Field != null;
        public static bool TakesLetters => Editing || PopupOpen;
        public static bool OverlayOpenRecently => Time.unscaledTime - overlaySeenAt < 0.5f;
        public static bool EscapeHandled => escapeFrame == Time.frameCount;
        private static bool PopupOpen => popup != null;

        // ---------- Frame ----------

        public static void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            bool rebinding = GameInputBindings.IsRebinding;
            if (wasRebinding && !rebinding)
            {
                // The key just chosen must not also move or press something here.
                rebindQuietUntil = Time.unscaledTime + 0.3f;
                checkAt = rebindQuietUntil;
                checkText = null;
            }
            wasRebinding = rebinding;
            if (rebinding) overlaySeenAt = Time.unscaledTime; // Escape cancels the rebinding, not the menu
            if (rebinding && kb.escapeKey.wasPressedThisFrame && rebindPanel != null)
            {
                // The game would take Escape as the new key, and its Cancel button needs the mouse.
                escapeFrame = Time.frameCount;
                try { RebindCancel?.Invoke(rebindPanel, null); Speech.Say("Cancelled", true); }
                catch (Exception e) { Plugin.Log.LogWarning("Cancelling the key change failed: " + (e.InnerException ?? e).Message); }
            }

            if (PopupOpen) { TickPopup(kb); return; }
            if (Time.unscaledTime >= nextRefresh) Refresh();
            if (!Active) { if (Editing) echo.End(); return; }
            if (rebinding || Time.unscaledTime < rebindQuietUntil) return;
            if (TickEditing(kb)) return;
            TickAfterUse();
            HandleKeys(kb);
        }

        private static void HandleKeys(Keyboard kb)
        {
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
            if (kb.leftAltKey.isPressed || kb.rightAltKey.isPressed)
            {
                // Alt with Up and Down reorders the voice models; the game does that itself.
                if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame) ExpectChange();
                return;
            }
            if (kb.escapeKey.wasPressedThisFrame) { GoBack(); return; }
            if (kb.tabKey.wasPressedThisFrame) { if (ctrl) SwitchTab(shift ? -1 : 1); else MoveToControl(shift ? -1 : 1); return; }
            if (Pressed(kb.downArrowKey)) Move(1);
            else if (Pressed(kb.upArrowKey)) Move(-1);
            else if (Pressed(kb.rightArrowKey)) Adjust(1);
            else if (Pressed(kb.leftArrowKey)) Adjust(-1);
            else if (kb.pageDownKey.wasPressedThisFrame) Jump(index + 10);
            else if (kb.pageUpKey.wasPressedThisFrame) Jump(index - 10);
            else if (kb.homeKey.wasPressedThisFrame) Jump(0);
            else if (kb.endKey.wasPressedThisFrame) Jump(int.MaxValue);
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) Activate();
        }

        // Pressed now, or held long enough to repeat.
        private static KeyControl heldKey;
        private static float repeatAt;

        private static bool Pressed(KeyControl key)
        {
            if (key.wasPressedThisFrame) { heldKey = key; repeatAt = Time.unscaledTime + 0.5f; return true; }
            if (heldKey != key) return false;
            if (!key.isPressed) { heldKey = null; return false; }
            if (Time.unscaledTime < repeatAt) return false;
            repeatAt = Time.unscaledTime + 0.12f;
            return true;
        }

        // ---------- Which screen is open ----------

        private static float Order(UIDocument d) => d != null && d.panelSettings != null ? d.panelSettings.sortingOrder : 0f;

        private static bool IsUsable(UIDocument d)
        {
            if (d == null || !d.isActiveAndEnabled || d.rootVisualElement?.panel == null || d.panelSettings == null) return false;
            if (Plugin.IsWorldPanel(d)) return false;
            // During play the HUD and the player list are only menus while the cursor is free.
            if (Order(d) < 40f && UnityEngine.Cursor.lockState == CursorLockMode.Locked) return false;
            // The feedback document also shows a small "sent" button while its form is closed.
            VisualElement feedback = d.rootVisualElement.Q("feedback-overlay");
            return feedback == null || UiText.IsShown(feedback);
        }

        private static bool HasControl(VisualElement e)
        {
            if (!UiText.IsShownSelf(e) || e is Scroller) return false;
            if (IsControl(e)) return e.resolvedStyle.visibility != Visibility.Hidden && e.layout.width > 0f;
            int n = e.hierarchy.childCount;
            for (int i = 0; i < n; i++) if (HasControl(e.hierarchy[i])) return true;
            return false;
        }

        private static readonly string[] Overlays = { "save-reset-overlay", "agreement-overlay", "wishlist-overlay", "early-access-details", "feedback-overlay" };

        private static VisualElement FindOverlay(VisualElement docRoot)
        {
            foreach (string name in Overlays)
            {
                VisualElement o = docRoot.Q(name);
                if (o != null && UiText.IsShown(o) && HasControl(o)) return o;
            }
            VisualElement log = docRoot.Q(null, "unity-log-host");
            if (log != null && UiText.IsShown(log) && HasControl(log)) return log;
            VisualElement scrim = null;
            docRoot.Query<VisualElement>(null, "modal-scrim").ForEach(e => { if (UiText.IsShown(e) && HasControl(e)) scrim = e; });
            return scrim;
        }

        private static void Refresh(bool quiet = false)
        {
            nextRefresh = Time.unscaledTime + 0.2f;
            if (OsNavigator.AtComputer) { Deactivate(); return; }
            if (Time.unscaledTime >= nextDocumentScan)
            {
                nextDocumentScan = Time.unscaledTime + 0.5f;
                documents = UnityEngine.Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None);
            }

            ConnectingText loading = UnityEngine.Object.FindFirstObjectByType<ConnectingText>();
            if (loading != null && loading.isActiveAndEnabled && !loading.HasVersionMismatch)
            {
                Deactivate();
                string t = UiText.Clean(loading.GetComponent<UIDocument>()?.rootVisualElement?.Q<Label>("connecting-text")?.text).TrimEnd('.', ' ');
                if (t.Length > 0 && t != loadingText) { loadingText = t; Speech.Say(t, announcedAny); }
                return;
            }
            loadingText = null;

            UIDocument top = null;
            foreach (UIDocument d in documents)
                if (IsUsable(d) && (top == null || Order(d) > Order(top)) && HasControl(d.rootVisualElement)) top = d;
            if (top == null) { Deactivate(); return; }

            VisualElement docRoot = top.rootVisualElement;
            VisualElement overlay = FindOverlay(docRoot);
            isModal = overlay != null;
            root = overlay ?? docRoot;
            playerList = TabMenu.Instance != null && top.transform.IsChildOf(TabMenu.Instance.transform);
            if (isModal || Order(top) > 42f) overlaySeenAt = Time.unscaledTime;
            Active = true;

            VisualElement page = isModal ? null : docRoot.Q(null, "menu-screen--active");
            string newScreen = top.GetInstanceID() + "/" + (isModal ? overlay.name + "!" : "") + (page != null ? page.name : "");
            bool changed = newScreen != screen;
            if (changed || quiet) quietUntil = Time.unscaledTime + 0.5f; // styles settle over a few frames
            Item kept = index < items.Count ? items[index] : null;
            if (changed && kept != null) lastItemOnScreen[screen] = kept.Key;
            items = Build(root, page, Time.unscaledTime < quietUntil);

            // Some screens put the typing cursor in a box by themselves (join by code, feedback).
            TextField focused = TextEcho.Focused(docRoot.panel);
            int box = focused == null ? -1 : items.FindIndex(i => i.Element == focused);
            if (changed)
            {
                screen = newScreen;
                checkAt = -1f;
                if (Editing) echo.End();
                editEndFrame = -1;
                EnterScreen(page, box);
                if (box >= 0) StartEditing(focused, false);
                return;
            }
            index = Locate(kept);
            if (box >= 0 && !Editing) { index = box; StartEditing(focused, true); }
        }

        private static void Deactivate()
        {
            if (Active && index < items.Count) lastItemOnScreen[screen] = items[index].Key;
            Active = false;
            screen = "";
            items = new List<Item>();
            index = 0;
        }

        private static int Locate(Item kept)
        {
            int i = -1;
            if (kept != null)
            {
                i = items.FindIndex(it => it.Element == kept.Element && it.Line == kept.Line);
                if (i < 0 && kept.Tabs != null) i = items.FindIndex(it => it.Tabs != null && it.Tabs.Contains(kept.Element));
                if (i < 0) i = items.FindIndex(it => it.Key == kept.Key && it.Section == kept.Section);
            }
            return i >= 0 ? i : Mathf.Clamp(index, 0, Math.Max(0, items.Count - 1));
        }

        private static void EnterScreen(VisualElement page, int box)
        {
            string title = Title(page);
            index = box;
            if (index < 0 && page != null && lastItemOnScreen.TryGetValue(screen, out string key)) index = items.FindIndex(i => i.Control && i.Key == key);
            if (index < 0) index = items.FindIndex(i => i.Control && !IsCloseButton(i.Element));
            if (index < 0) index = items.FindIndex(i => i.Control);
            if (index < 0) index = 0;

            // Short dialogs are read out in full; long ones (the agreement) are for browsing.
            var parts = new List<string> { title };
            if (page == null)
            {
                var texts = new List<string>();
                int length = 0;
                foreach (Item it in items) if (!it.Control) { texts.Add(it.Text); length += it.Text.Length; }
                if (isModal && length <= 400 || texts.Count <= 4 && length <= 300)
                    foreach (string t in texts) if (t != title && t != title + ", heading") parts.Add(t);
            }
            else if (page.name == "join-code-screen")
                foreach (Item it in items) if (!it.Control && it.Element.ClassListContains("join-code-help")) parts.Add(it.Text);
            if (index < items.Count) parts.Add(items[index].Text);
            Plugin.Log.LogInfo("Menu screen " + screen + ", " + items.Count + " items");
            Speech.Say(UiText.JoinSentences(parts), announcedAny);
            announcedAny = true;
            FocusCurrent();
        }

        private static bool IsCloseButton(VisualElement e)
        {
            string n = e.name ?? "";
            return n == "close" || n.EndsWith("-close") || n.EndsWith("-back");
        }

        private static string Title(VisualElement page)
        {
            if (page != null)
            {
                switch (page.name)
                {
                    case "home-screen": return "Main menu";
                    case "multiplayer-screen": return "Play";
                    case "host-screen": return "Host a game. Who can join";
                    case "host-mode-screen": return "Choose a game mode";
                    case "public-screen": return "Public lobbies";
                    case "join-code-screen": return "Join by code";
                    default: return Pretty(page.name);
                }
            }
            if (!isModal && root.Q("pause-root") != null)
                return UnityEngine.Object.FindFirstObjectByType<MainMenuToolkitController>() != null ? "Settings" : "Pause menu";
            if (root.Q("employee-root") != null) return "Character setup";
            if (isModal && root.ClassListContains("unity-log-host")) return "Game logs";
            Label title = null;
            root.Query<Label>().ForEach(l =>
            {
                if (title == null && ClassHas(l, "title") && UiText.IsShown(l) && UiText.Clean(l.text).Length > 0) title = l;
            });
            return title != null ? UiText.Clean(title.text) : isModal ? "Dialog" : "Menu";
        }

        // ---------- Building the list ----------

        private static bool IsControl(VisualElement e) =>
            e is Button || e is Toggle || e is DropdownField || e is Slider || e is SliderInt || e is TextField;

        private static readonly Dictionary<VisualElement, string> watched = new Dictionary<VisualElement, string>();

        private class BuildState
        {
            public readonly List<Item> List = new List<Item>();
            public readonly HashSet<VisualElement> Spoken = new HashSet<VisualElement>(); // labels that are read as part of a control
            public readonly HashSet<VisualElement> Seen = new HashSet<VisualElement>();   // status labels found this time
            public VisualElement Done;
            public string Section = "";
            public bool Quiet;
        }

        private static List<Item> Build(VisualElement from, VisualElement page, bool quiet)
        {
            var b = new BuildState { Quiet = quiet };
            // The open page comes first; language, feedback and status around it follow.
            if (page != null) { Claim(page, b); Collect(page, b); b.Done = page; b.Section = ""; }
            else if (from.Q(null, "settings-screen--active") is VisualElement settings)
            {
                // Tabs, then the open tab's settings, then mute, close and the buttons at the bottom.
                if (from.Q(null, "tab-button") is VisualElement tab) Collect(tab, b);
                Claim(settings, b); Collect(settings, b); b.Done = settings; b.Section = "";
            }
            Claim(from, b);
            Collect(from, b);
            var gone = new List<VisualElement>();
            foreach (VisualElement e in watched.Keys) if (!b.Seen.Contains(e)) gone.Add(e);
            foreach (VisualElement e in gone) watched.Remove(e);
            return b.List;
        }

        // First pass: find the labels that belong to a control, so they are not read twice.
        private static void Claim(VisualElement e, BuildState b)
        {
            if (!UiText.IsShownSelf(e) || e == b.Done || e is Scroller) return;
            if (IsControl(e))
            {
                if (!HasRowName(e)) return;
                Label name = RowLabel(e), value = ValueLabel(e);
                if (name != null) b.Spoken.Add(name);
                if (value != null) b.Spoken.Add(value);
                VisualElement row = e is Toggle ? ModelRow(e) : null;
                if (row != null)
                    foreach (string c in new[] { "speech-model-grip", "speech-model-rank", "speech-model-title" })
                        if (row.Q(null, c) is VisualElement l) b.Spoken.Add(l);
                return;
            }
            int n = e.hierarchy.childCount;
            for (int i = 0; i < n; i++) Claim(e.hierarchy[i], b);
        }

        private static void Collect(VisualElement e, BuildState b)
        {
            if (!UiText.IsShownSelf(e) || e == b.Done || e is Scroller) return;
            bool visible = e.resolvedStyle.visibility != Visibility.Hidden;
            if (IsControl(e))
            {
                if (!visible) return;
                string tabClass = e.ClassListContains("tab-button") ? "tab-button" : e.ClassListContains("keybind-device-tab") ? "keybind-device-tab" : null;
                if (tabClass != null) { AddTabs(e, tabClass, b); return; }
                string text = Describe(e, out string key);
                if (text.Length > 0) b.List.Add(new Item { Element = e, Text = text, Key = key, Section = b.Section, Control = true });
                return;
            }
            if (e is TextElement te)
            {
                if (visible && !b.Spoken.Contains(e)) AddText(te, b);
                return;
            }
            int n = e.hierarchy.childCount;
            for (int i = 0; i < n; i++) Collect(e.hierarchy[i], b);
        }

        private static void AddTabs(VisualElement e, string tabClass, BuildState b)
        {
            foreach (Item it in b.List) if (it.Tabs != null && it.Tabs.Contains(e)) return;
            var tabs = new List<VisualElement>();
            e.hierarchy.parent.Query<VisualElement>(null, tabClass).ForEach(t => { if (UiText.IsShown(t)) tabs.Add(t); });
            if (!tabs.Contains(e)) tabs.Add(e);
            VisualElement active = tabs.Find(t => t.ClassListContains(tabClass + "--active")) ?? tabs[0];
            b.List.Add(new Item
            {
                Element = active, Tabs = tabs, Key = tabClass, Section = b.Section, Control = true,
                Text = UiText.Clean(((Button)active).text) + " tab, " + (tabs.IndexOf(active) + 1) + " of " + tabs.Count + ", left and right change tab"
            });
        }

        private static void AddText(TextElement te, BuildState b)
        {
            string raw = te.text ?? "";
            string all = UiText.Clean(raw);
            if (all.Length == 0 || all.Length == 1 && !char.IsLetterOrDigit(all[0])) return;
            if ((te.name ?? "").EndsWith("-placeholder")) return;
            if (IsStatus(te)) Watch(te, all, b);
            bool heading = ClassHas(te, "section-label") || ClassHas(te, "section-title") || ClassHas(te, "heading") || ClassHas(te, "modal-title") || ClassHas(te, "feedback-title");
            if (heading) b.Section = all;
            if (b.List.Count > 0 && b.List[b.List.Count - 1].Key == all) return;
            int line = 0;
            foreach (string l in raw.Split('\n'))
            {
                string s = UiText.Clean(l);
                if (s.Length == 0) continue;
                b.List.Add(new Item { Element = te, Line = line++, Text = heading ? s + ", heading" : s, Key = s, Section = b.Section });
            }
        }

        // ---------- Status messages ----------

        private static bool IsStatus(VisualElement e)
        {
            string n = e.name ?? "";
            return n.Contains("status") || n.Contains("error") || n.Contains("prompt") || n.Contains("warning")
                || e.ClassListContains("lobby-status") || e.ClassListContains("feedback-status");
        }

        private static void Watch(VisualElement e, string text, BuildState b)
        {
            b.Seen.Add(e);
            bool known = watched.TryGetValue(e, out string before);
            watched[e] = text;
            if (b.Quiet) return;
            // Counting numbers (a download, a lobby count) would never stop talking.
            if (!known || Regex.Replace(before, @"\d+", "") != Regex.Replace(text, @"\d+", "")) Speech.Say(text + (e.name == "keybind-prompt" ? ". Escape cancels" : ""), false);
        }

        // ---------- Describing a control ----------

        private static bool ClassHas(VisualElement e, string part)
        {
            foreach (string c in e.GetClasses()) if (c.Contains(part)) return true;
            return false;
        }

        private static bool IsReset(VisualElement e) => e.ClassListContains("reset-button") || e.ClassListContains("lobby-size-reset-button");

        private static bool HasRowName(VisualElement e) => !(e is Button) || IsReset(e) || e.ClassListContains("keybind-button");

        private static VisualElement ModelRow(VisualElement e)
        {
            for (VisualElement v = e; v != null; v = v.hierarchy.parent) if (v.ClassListContains("speech-model-row")) return v;
            return null;
        }

        private static Label RowLabel(VisualElement control) => HasRowName(control) ? RowText(control, IsNameLabel) : null;

        private static bool IsNameLabel(Label l)
        {
            foreach (string c in l.GetClasses())
                if (!c.StartsWith("unity-") && (c.EndsWith("label") || c == "keybind-name" || c == "speech-model-title") && !c.StartsWith("section")) return true;
            return false;
        }

        private static Label ValueLabel(VisualElement control) =>
            control is Slider || control is SliderInt ? RowText(control, l => ClassHas(l, "value") || (l.name ?? "").EndsWith("-value")) : null;

        // Settings keep the name of a control in a separate label on the same row. Climb until a label turns up,
        // and stop as soon as the area also holds another control, because the label could belong to that one.
        private static Label RowText(VisualElement control, Func<Label, bool> wanted)
        {
            VisualElement area = control.hierarchy.parent;
            for (int depth = 0; depth < 5 && area != null; depth++, area = area.hierarchy.parent)
            {
                int others = 0;
                Label found = null;
                ScanRow(area, control, wanted, ref others, ref found);
                if (others > (IsReset(control) ? 1 : 0)) return null;
                if (found != null) return found;
            }
            return null;
        }

        private static void ScanRow(VisualElement e, VisualElement self, Func<Label, bool> wanted, ref int others, ref Label found)
        {
            int n = e.hierarchy.childCount;
            for (int i = 0; i < n && others < 2; i++)
            {
                VisualElement c = e.hierarchy[i];
                if (c is Scroller || !UiText.IsShownSelf(c)) continue;
                if (IsControl(c)) { if (c != self && !IsReset(c)) others++; }
                else if (c is Label l) { if (found == null && wanted(l) && UiText.Clean(l.text).Length > 0) found = l; }
                else ScanRow(c, self, wanted, ref others, ref found);
            }
        }

        private static string Describe(VisualElement e, out string key)
        {
            Label rowLabel = RowLabel(e);
            string row = rowLabel != null ? UiText.Clean(rowLabel.text) : "";
            string help = rowLabel != null && !IsReset(e) ? UiText.Clean(rowLabel.tooltip) : "";
            string name, state;
            switch (e)
            {
                case Toggle t:
                    VisualElement model = ModelRow(t);
                    state = "checkbox, " + (t.value ? "checked" : "not checked");
                    if (model != null)
                    {
                        key = model.name;
                        return Finish(e, UiText.Clean(model.Q<Label>(null, "speech-model-title")?.text) + ", priority " + UiText.Clean(model.Q<Label>("speech-model-rank")?.text),
                            state + ", Alt Up and Alt Down change the priority", "");
                    }
                    name = First(t.label, t.text, row, e.tooltip, Pretty(t.name));
                    break;
                case DropdownField d:
                    name = First(d.label, row, e.tooltip, Pretty(d.name));
                    state = "dropdown, " + First(d.text, "nothing selected");
                    break;
                case Slider _:
                case SliderInt _:
                    name = First((e as Slider)?.label, (e as SliderInt)?.label, row, e.tooltip, Pretty(e.name));
                    state = "slider, " + SliderValue(e);
                    break;
                case TextField tf:
                    name = FieldName(tf, row);
                    state = "edit, " + FieldValue(tf);
                    break;
                default:
                    var b = (Button)e;
                    string text = First(b.text, UiText.InnerText(b)).Replace("✓", "").Replace("×", "").Trim();
                    if (b.ClassListContains("keybind-button"))
                    {
                        key = row + " key";
                        return Finish(e, row + ", " + (text.Length > 0 ? text : "no key"), "key button", help);
                    }
                    if (IsReset(b)) name = "Reset " + row;
                    else if (b.ClassListContains("color-swatch")) name = ColorName(b.tooltip);
                    else name = First(text, e.tooltip, OsNavigator.TipOf(b), Pretty(b.name));
                    state = "button" + (IsSelected(b) ? ", selected" : "");
                    break;
            }
            key = UiText.Clean(name);
            return Finish(e, name, state, help);
        }

        private static string SliderValue(VisualElement e) =>
            First(UiText.Clean(ValueLabel(e)?.text), e is SliderInt si ? si.value.ToString() : Math.Round(((Slider)e).value, 2).ToString());

        private static string Finish(VisualElement e, string name, string state, string help)
        {
            string result = UiText.Clean(name).TrimEnd('.', ' ');
            result = result.Length > 0 ? result + ", " + state : state;
            if (!e.enabledInHierarchy) result += ", unavailable";
            if (help.Length == 0 && !e.ClassListContains("color-swatch")) help = UiText.Clean(e.tooltip);
            if (help.Length > 0 && !Letters(result).Contains(Letters(help))) result += ". " + help;
            return result;
        }

        private static string Letters(string s) => Regex.Replace(s, @"[^\p{L}\p{Nd}]+", "").ToLowerInvariant();

        private static bool IsSelected(VisualElement e)
        {
            if (e.ClassListContains("voice-toggle")) return false; // its text already says Mute or Unmute
            foreach (string c in e.GetClasses()) if (c.EndsWith("--active") || c.EndsWith("--selected") || c == "is-selected" || c == "selected") return true;
            return e.Q<Label>() is Label l && (l.text ?? "").StartsWith("✓");
        }

        internal static string FieldName(TextField tf, string rowLabel)
        {
            if (tf.ClassListContains("kolkata-phone-transcript-input")) return "Message to the caller";
            string placeholder = UiText.Clean(tf.textEdition.placeholder);
            if (placeholder.Length == 0 && !string.IsNullOrEmpty(tf.name))
                placeholder = UiText.Clean(tf.panel?.visualTree.Q<Label>(tf.name.Replace("-field", "") + "-placeholder")?.text);
            return First(tf.label, rowLabel, placeholder.TrimEnd('.', '…'), tf.tooltip, Pretty(tf.name), "Text box");
        }

        internal static string FieldValue(TextField tf)
        {
            string v = tf.text ?? "";
            if (v.Trim().Length == 0) return "blank";
            return tf.isPasswordField ? v.Length + " characters" : v;
        }

        private static string First(params string[] options)
        {
            foreach (string o in options) if (!string.IsNullOrWhiteSpace(o)) return o;
            return "";
        }

        private static string Pretty(string name)
        {
            if (string.IsNullOrEmpty(name) || name.StartsWith("unity-")) return "";
            string s = Regex.Replace(name, @"[-_]+", " ");
            s = Regex.Replace(s, @"([a-z])([A-Z])", "$1 $2");
            s = Regex.Replace(s, @"\b(button|field|dropdown|slider|toggle|screen|overlay)\b", "");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length == 0 ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        // Colour buttons only carry a code such as 2F6FB0.
        private static string ColorName(string code)
        {
            if (string.IsNullOrEmpty(code) || !Regex.IsMatch(code, "^[0-9A-Fa-f]{6}$") || !ColorUtility.TryParseHtmlString("#" + code, out Color c)) return First(UiText.Clean(code), "Color");
            Color.RGBToHSV(c, out float h, out float s, out float v);
            if (v < 0.15f) return "black";
            if (s < 0.12f) return v > 0.9f ? "white" : v > 0.6f ? "light gray" : v > 0.35f ? "gray" : "dark gray";
            float d = h * 360f;
            string hue = d < 15f || d >= 345f ? "red" : d < 42f ? (v < 0.65f ? "brown" : "orange") : d < 68f ? "yellow" : d < 160f ? "green"
                : d < 195f ? "teal" : d < 255f ? "blue" : d < 290f ? "purple" : "pink";
            return (v < 0.45f && hue != "brown" ? "dark " : s < 0.4f ? "pale " : "") + hue;
        }

        // ---------- Moving ----------

        private static void Move(int step)
        {
            Refresh();
            if (items.Count == 0) { Speech.Say("This screen is empty", true); return; }
            int next = index + step;
            if (next < 0 || next >= items.Count) { Speech.Say((next < 0 ? "Top. " : "Bottom. ") + items[index].Text, true); return; }
            Select(next, false);
        }

        private static void MoveToControl(int step)
        {
            Refresh();
            int n = items.Count;
            for (int k = 1; k <= n; k++)
            {
                int i = ((index + step * k) % n + n) % n;
                if (!items[i].Control) continue;
                Select(i, true);
                return;
            }
            Speech.Say("No controls on this screen", true);
        }

        private static void Jump(int to)
        {
            Refresh();
            if (items.Count > 0) Select(Mathf.Clamp(to, 0, items.Count - 1), true);
        }

        private static void Select(int i, bool sayNewSection)
        {
            string section = index < items.Count ? items[index].Section : "";
            index = i;
            checkAt = -1f;
            Item it = items[i];
            string intro = sayNewSection && it.Section.Length > 0 && it.Section != section && it.Key != it.Section ? it.Section + ". " : "";
            Speech.Say(intro + it.Text, true);
            FocusCurrent();
        }

        private static void FocusCurrent()
        {
            if (index < 0 || index >= items.Count) return;
            VisualElement e = items[index].Element;
            if (e.panel == null) return;
            try { e.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(e); } catch (Exception) { }
            // Focusing a text box starts typing, so that waits for Enter.
            if (items[index].Control && !(e is TextField) && e.canGrabFocus) e.Focus();
        }

        // ---------- Using a control ----------

        private static void ExpectChange()
        {
            checkAt = Time.unscaledTime + 0.35f;
            checkText = index < items.Count ? items[index].Text : "";
            checkSpeechCount = Speech.Count;
            nextRefresh = Time.unscaledTime + 0.05f;
        }

        // After using an item: say its new state, or at least confirm the press when nothing else was said.
        private static void TickAfterUse()
        {
            if (checkAt < 0f || Time.unscaledTime < checkAt) return;
            string before = checkText;
            checkAt = -1f;
            Refresh();
            if (index >= items.Count) return;
            string now = items[index].Text;
            if (before == null) Speech.Say(now, false);
            else if (now != before) Speech.Say(now, checkSpeechCount == Speech.Count);
            else if (checkSpeechCount == Speech.Count) Speech.Say("Pressed", false);
        }

        private static void Activate()
        {
            Refresh();
            if (index >= items.Count) return;
            Item it = items[index];
            VisualElement e = it.Element;
            if (!it.Control || it.Tabs != null || !e.enabledInHierarchy) { Speech.Say(it.Text, true); return; }
            Plugin.Log.LogInfo("Menu use " + e.GetType().Name + " " + e.name);
            switch (e)
            {
                case TextField tf:
                    StartEditing(tf, true);
                    return;
                case Toggle t:
                    ExpectChange();
                    t.value = !t.value;
                    return;
                case DropdownField d:
                    OpenDropdown(d);
                    return;
                case Slider _:
                case SliderInt _:
                    Speech.Say(it.Text + ", left and right change it", true);
                    return;
            }
            ExpectChange();
            OsNavigator.Click(e);
            if (IsReset(e))
            {
                // Say what the setting is now.
                Refresh();
                if (index > 0 && index < items.Count && items[index - 1].Control) Speech.Say(items[index].Key + ". " + items[index - 1].Text, true);
            }
        }

        private static void Adjust(int dir)
        {
            Refresh();
            if (index >= items.Count) return;
            Item it = items[index];
            if (it.Tabs != null) { ChangeTab(it, dir); return; }
            VisualElement e = it.Element;
            if (!it.Control || e is Button || e is Toggle || e is TextField) return;
            if (!e.enabledInHierarchy) { Speech.Say("Unavailable", true); return; }
            switch (e)
            {
                // These two leave the game or rebuild every screen, so they always go through the list.
                case DropdownField d when d.name == "save-slot-dropdown" || (d.name ?? "").Contains("language") || d.choices == null || d.choices.Count == 0:
                    OpenDropdown(d);
                    return;
                case DropdownField d:
                    d.index = ((d.index + dir) % d.choices.Count + d.choices.Count) % d.choices.Count;
                    Speech.Say(First(d.text, "nothing selected"), true);
                    break;
                case Slider s:
                    s.value = Mathf.Clamp(s.value + dir * Mathf.Max(0.01f, (s.highValue - s.lowValue) / 20f), s.lowValue, s.highValue);
                    Speech.Say(SliderValue(s), true);
                    break;
                case SliderInt si:
                    si.value = Mathf.Clamp(si.value + dir * Math.Max(1, (si.highValue - si.lowValue) / 20), si.lowValue, si.highValue);
                    Speech.Say(SliderValue(si), true);
                    break;
            }
            Refresh();
        }

        private static void ChangeTab(Item it, int dir)
        {
            int n = it.Tabs.Count;
            VisualElement target = it.Tabs[((it.Tabs.IndexOf(it.Element) + dir) % n + n) % n];
            string name = UiText.Clean(((Button)target).text);
            if (!target.enabledInHierarchy) { Speech.Say(name + " tab, unavailable", true); return; }
            OsNavigator.Click(target);
            Refresh(true); // the new tab's own status texts are for browsing
            if (index >= items.Count) return;
            Speech.Say(items[index].Element == target ? items[index].Text : name + " tab did not open", true);
            FocusCurrent();
        }

        private static void SwitchTab(int dir)
        {
            Refresh();
            int i = items.FindIndex(x => x.Key == "tab-button");
            if (i < 0) { Speech.Say("No tabs on this screen", true); return; }
            index = i;
            ChangeTab(items[i], dir);
        }

        // The button Escape stands for. Everywhere else the game handles Escape itself.
        private static Button BackButton()
        {
            if (root?.panel == null) return null;
            if (isModal) return root.name == "early-access-details" ? root.Q<Button>("early-access-close") : root.ClassListContains("unity-log-host") ? root.Q<Button>("log-close") : null;
            if (root.Q("employee-root") != null) return root.Q<Button>("done"); // the game would open the pause menu as well
            VisualElement page = root.Q(null, "menu-screen--active");
            if (page == null || page.name == "home-screen") return null;
            Button back = null;
            page.Query<Button>().ForEach(b => { if ((b.name ?? "").EndsWith("back-button") && UiText.IsShown(b)) back = b; });
            return back;
        }

        private static bool PlayerListOpen => TabMenu.Instance != null && TabMenu.Instance.IsOpen && screen.Length > 0 && !OverlayOpenRecently && playerList;

        private static void GoBack()
        {
            if (PlayerListOpen)
            {
                escapeFrame = Time.frameCount;
                TabMenu.Instance.IsOpen = false;
                Speech.Say("Player list closed", true);
                nextRefresh = 0f;
                return;
            }
            Button back = BackButton();
            if (back == null) return;
            escapeFrame = Time.frameCount;
            OsNavigator.Click(back);
            nextRefresh = 0f;
        }

        // ---------- Text boxes ----------

        private static void StartEditing(TextField tf, bool announce)
        {
            if (!tf.enabledInHierarchy) return;
            editStartFrame = Time.frameCount;
            editEndFrame = -1;
            leaveCheckFrame = -1;
            if (TextEcho.Focused(tf.panel) != tf) tf.Focus();
            echo.Begin(tf, true);
            string hint = tf.isReadOnly ? "read only" : "type now";
            if (announce && index < items.Count) Speech.Say(items[index].Text + ", " + hint, true);
            else Speech.Say(hint, false);
        }

        private static void StopEditing(bool announce)
        {
            TextField tf = echo.Field;
            echo.End();
            editEndFrame = -1;
            leaveCheckFrame = -1;
            if (tf?.panel != null && TextEcho.Focused(tf.panel) == tf) (tf.panel.focusController.focusedElement as VisualElement)?.Blur();
            Refresh();
            if (announce && index < items.Count) Speech.Say("Stopped typing. " + items[index].Text, true);
        }

        // Returns true while the keys belong to the text box.
        private static bool TickEditing(Keyboard kb)
        {
            TextField tf = echo.Field;
            if (tf == null) return false;
            if (editEndFrame >= 0)
            {
                // Enter reaches the game first (it may submit the box), then typing ends.
                if (Time.frameCount < editEndFrame) return true;
                string before = screen;
                StopEditing(false);
                if (Active && screen == before) { ExpectChange(); checkText = null; }
                return true;
            }
            if (tf.panel == null || !UiText.IsShown(tf) || (Time.frameCount > editStartFrame + 3 && TextEcho.Focused(tf.panel) != tf))
            {
                echo.End(); // the game moved on by itself
                return true;
            }
            echo.Tick(kb);
            if (Time.frameCount <= editStartFrame + 1) return true;
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            if (kb.escapeKey.wasPressedThisFrame) { escapeFrame = Time.frameCount; StopEditing(true); return true; }
            if (kb.tabKey.wasPressedThisFrame) { StopEditing(false); MoveToControl(shift ? -1 : 1); return true; }
            if (!tf.multiline && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) { editEndFrame = Time.frameCount + 2; return true; }
            if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame)
            {
                int step = kb.upArrowKey.wasPressedThisFrame ? -1 : 1;
                if (!tf.multiline) { StopEditing(false); Move(step); return true; }
                // In a box with several lines, only leave when the cursor has no line left to go to.
                leaveStep = step;
                leaveCursor = tf.cursorIndex;
                leaveCheckFrame = Time.frameCount + 3;
            }
            else if (leaveCheckFrame >= 0 && Time.frameCount >= leaveCheckFrame)
            {
                leaveCheckFrame = -1;
                bool atEdge = leaveStep < 0 ? leaveCursor == 0 : leaveCursor >= (tf.text ?? "").Length;
                if (atEdge && tf.cursorIndex == leaveCursor) { StopEditing(false); Move(leaveStep); }
            }
            return true;
        }

        // ---------- Dropdown lists ----------

        private static void OpenDropdown(DropdownField d)
        {
            ExpectChange();
            using (NavigationSubmitEvent e = NavigationSubmitEvent.GetPooled()) { e.target = d; d.SendEvent(e); }
            if (!PopupOpen) Plugin.Log.LogWarning("Dropdown " + d.name + " did not open a list");
        }

        private static void PopupOpened(GenericDropdownMenu __instance, VisualElement targetElement)
        {
            if (!Active || OsNavigator.AtComputer) return;
            try
            {
                if (!(PopupItemsField?.GetValue(__instance) is IList list) || list.Count == 0) return;
                popupOwner = targetElement;
                int owner = items.FindIndex(i => i.Element == targetElement);
                if (owner >= 0) index = owner; // the mouse may have opened it
                popupItems = new List<object>();
                foreach (object o in list) popupItems.Add(o);
                string current = UiText.Clean((targetElement as DropdownField)?.text);
                popupIndex = Math.Max(0, popupItems.FindIndex(o => UiText.Clean(Part<string>(o, "name")) == current));
                checkAt = -1f;
                popup = __instance;
                Speech.Say("List, " + popupItems.Count + " items. " + PopupText(popupIndex), true);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Reading the dropdown list failed: " + e); popup = null; }
        }

        private static T Part<T>(object o, string field) where T : class => AccessTools.Field(o.GetType(), field)?.GetValue(o) as T;

        private static string PopupText(int i)
        {
            VisualElement el = Part<VisualElement>(popupItems[i], "element");
            string name = UiText.Clean(Part<string>(popupItems[i], "name"));
            bool current = name == UiText.Clean((popupOwner as DropdownField)?.text);
            string tip = UiText.Clean(el?.tooltip);
            return name + (current ? ", selected" : "") + (el != null && !el.enabledSelf ? ", unavailable" : "") + ", " + (i + 1) + " of " + popupItems.Count
                + (tip.Length > 0 && tip != name ? ". " + tip : "");
        }

        private static void TickPopup(Keyboard kb)
        {
            if ((PopupContainerField?.GetValue(popup) as VisualElement)?.panel == null) { ClosePopup(false); return; } // closed by the game or the mouse
            int n = popupItems.Count;
            int to = popupIndex;
            if (kb.escapeKey.wasPressedThisFrame) { escapeFrame = Time.frameCount; ClosePopup(true); return; }
            if (kb.tabKey.wasPressedThisFrame) { ClosePopup(true); return; }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) { ChoosePopup(); return; }
            if (Pressed(kb.downArrowKey)) to++;
            else if (Pressed(kb.upArrowKey)) to--;
            else if (kb.pageDownKey.wasPressedThisFrame) to = Math.Min(n - 1, to + 10);
            else if (kb.pageUpKey.wasPressedThisFrame) to = Math.Max(0, to - 10);
            else if (kb.homeKey.wasPressedThisFrame) to = 0;
            else if (kb.endKey.wasPressedThisFrame) to = n - 1;
            else
            {
                to = LetterJump(kb);
                if (to < 0) return;
            }
            string edge = to < 0 ? "Top. " : to >= n ? "Bottom. " : "";
            popupIndex = Mathf.Clamp(to, 0, n - 1);
            VisualElement el = Part<VisualElement>(popupItems[popupIndex], "element");
            try { el?.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(el); } catch (Exception) { }
            Speech.Say(edge + PopupText(popupIndex), true);
        }

        // A letter goes to the next entry that starts with it.
        private static int LetterJump(Keyboard kb)
        {
            for (int k = 0; k < 26; k++)
            {
                if (!kb[Key.A + k].wasPressedThisFrame) continue;
                for (int s = 1; s <= popupItems.Count; s++)
                {
                    int i = (popupIndex + s) % popupItems.Count;
                    string name = UiText.Clean(Part<string>(popupItems[i], "name"));
                    if (name.Length > 0 && char.ToLowerInvariant(name[0]) == 'a' + k) return i;
                }
            }
            return -1;
        }

        private static void ChoosePopup()
        {
            object o = popupItems[popupIndex];
            VisualElement el = Part<VisualElement>(o, "element");
            if (el != null && !el.enabledSelf) { Speech.Say(PopupText(popupIndex), true); return; }
            Plugin.Log.LogInfo("Menu choose " + Part<string>(o, "name"));
            try
            {
                Part<Action>(o, "action")?.Invoke();
                Part<Action<object>>(o, "actionUserData")?.Invoke(el?.userData);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Choosing a dropdown entry failed: " + e); }
            ClosePopup(true);
        }

        private static void ClosePopup(bool hide)
        {
            GenericDropdownMenu p = popup;
            popup = null;
            if (hide && (PopupContainerField?.GetValue(p) as VisualElement)?.panel != null)
                try { PopupHide?.Invoke(p, new object[] { true }); } catch (Exception e) { Plugin.Log.LogWarning("Closing the dropdown failed: " + e.Message); }
            checkAt = Time.unscaledTime + 0.1f;
            checkText = null; // say the dropdown with its value
            nextRefresh = 0f;
        }

        // ---------- Reading and patches ----------

        public static void ReadScreen()
        {
            if (Editing) { Speech.Say(FieldName(echo.Field, "") + ", " + FieldValue(echo.Field), true); return; }
            Refresh();
            var parts = new List<string>();
            foreach (Item it in items) parts.Add(it.Text);
            Speech.Say(parts.Count == 0 ? "No text on screen" : UiText.JoinSentences(parts), true);
        }

        public static void Patch(Harmony harmony)
        {
            Type handler = AccessTools.TypeByName("UnityEngine.UIElements.PanelEventHandler");
            foreach (string m in new[] { "OnMove", "OnSubmit", "OnCancel", "ProcessTabEvent" }) Prefix(harmony, handler, m, nameof(BlockNavigation));
            Prefix(harmony, handler, "SendKeyDownEvent", nameof(FilterKeyDown));
            Prefix(harmony, typeof(GameInputBindings), "Pressed", nameof(FilterEscape));
            Prefix(harmony, typeof(KeybindSettingsPanel), "StartRebind", nameof(RebindStarted));
            try
            {
                harmony.Patch(AccessTools.Method(typeof(GenericDropdownMenu), "DropDown", new[] { typeof(Rect), typeof(VisualElement), typeof(DropdownMenuSizeMode) }),
                    postfix: new HarmonyMethod(typeof(MenuNavigator), nameof(PopupOpened)));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Dropdown patch failed: " + e.Message); }
        }

        private static void Prefix(Harmony harmony, Type type, string method, string patch)
        {
            try { harmony.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(MenuNavigator), patch)); }
            catch (Exception e) { Plugin.Log.LogWarning("Menu patch " + method + " failed: " + e.Message); }
        }

        private static void RebindStarted(KeybindSettingsPanel __instance) => rebindPanel = __instance;

        private static bool OwnsKeys => Active && !OsNavigator.AtComputer;

        private static bool BlockNavigation() => !OwnsKeys;

        // What the game's own controls may still hear while this class handles the keys.
        private static bool FilterKeyDown(Event e)
        {
            if (!OwnsKeys || GameInputBindings.IsRebinding) return true;
            if (e.keyCode == KeyCode.Escape || e.character == (char)27) return !TakesLetters && Time.frameCount > escapeFrame + 1;
            if (PopupOpen) return false;
            if (!Editing) return e.alt;
            if (Time.frameCount <= editStartFrame + 1) return false; // the Enter that opened the box
            if (e.keyCode == KeyCode.Tab || e.character == '\t') return false;
            return echo.Field.multiline || (e.keyCode != KeyCode.UpArrow && e.keyCode != KeyCode.DownArrow);
        }

        // Escape closes a list or leaves a text box first; only the next Escape reaches the menu behind it.
        // The game may ask before or after this class has seen the key, so both cases are covered.
        private static bool FilterEscape(string action, ref bool __result)
        {
            // Tab moves between controls here, and 7 would silently give the character a random look.
            if ((action == "Scoreboard" || action == "SkinPreview") && OwnsKeys) { __result = false; return false; }
            if (action != "PauseMenu" && action != "WishlistDismiss" && action != "FeedbackDismiss" && action != "HUDReviewDismiss" && action != "SkinPreviewExit") return true;
            if (!EscapeHandled && !(OwnsKeys && (TakesLetters || PlayerListOpen || BackButton() != null))) return true;
            __result = false;
            return false;
        }
    }
}
