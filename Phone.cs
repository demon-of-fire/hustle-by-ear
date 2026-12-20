using System;
using System.Collections.Generic;
using HarmonyLib;
using Kolkata.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace HustleByEar
{
    // Phone shortcuts that work from any window, the phone window with its controls first, and the taskbar.
    internal partial class OsNavigator
    {
        private static string AppId(object app)
        {
            object def = F<object>(app, "Definition");
            return def != null ? AccessTools.Field(def.GetType(), "id")?.GetValue(def) as string ?? "" : "";
        }

        private object FindApp(KolkataOsController os, string id)
        {
            foreach (object app in Apps(os)) if (AppId(app) == id) return app;
            return null;
        }

        private VisualElement PhoneRoot(KolkataOsController os)
        {
            object app = FindApp(os, "phone");
            return app == null ? null : F<VisualElement>(app, "WindowContent");
        }

        private static Button HangUpButton(VisualElement phone)
        {
            Button b = phone?.Q<Button>(null, "kolkata-command-button--hangup");
            return b != null && b.resolvedStyle.display != DisplayStyle.None && b.enabledSelf ? b : null;
        }

        private class Line { public string Speaker, Text; public bool Caller; }

        private static List<Line> Transcript(VisualElement phone)
        {
            var lines = new List<Line>();
            string speaker = "";
            bool caller = false;
            phone.Query<Label>().ForEach(l =>
            {
                string s = UiText.Clean(l.text);
                if (s.Length == 0) return;
                if (l.ClassListContains("kolkata-phone-transcript-speaker")) { speaker = s; caller = l.ClassListContains("kolkata-phone-transcript-speaker--caller"); return; }
                if (!l.ClassListContains("kolkata-phone-transcript-message")) return;
                if (lines.Exists(x => x.Text == s && x.Speaker == speaker)) return; // the small layout repeats the last line
                lines.Add(new Line { Speaker = speaker, Text = s, Caller = caller });
            });
            return lines;
        }

        // During a call: what you use most first, the conversation last with the newest line on top.
        private static bool CollectPhone(VisualElement root, List<Item> list)
        {
            TextField box = root.Q<TextField>(null, "kolkata-phone-transcript-input");
            Button hang = HangUpButton(root);
            if (box == null || hang == null || !UiText.IsShown(box)) return false;
            Action<VisualElement, string> add = (e, text) => { if (e != null && UiText.IsShown(e)) list.Add(new Item { Kind = ItemKind.Element, Element = e, Text = text ?? UiText.Describe(e) }); };
            add(box, null);
            add(root.Q<Button>("phone-send-message"), null);
            add(hang, null);
            Label trust = root.Q<Label>(null, "kolkata-phone-trust-value");
            if (trust != null) list.Add(new Item { Kind = ItemKind.Element, Element = trust, Text = TrustText(root) });
            add(root.Q<Button>(null, "kolkata-phone-microphone-button"), null);
            add(root.Q<Button>(null, "kolkata-phone-volume-button"), null);
            add(root.Q<Button>("phone-language-button"), null);
            List<Line> lines = Transcript(root);
            if (lines.Count > 0) add(root.Q<Button>("phone-copy-conversation"), null);
            for (int i = lines.Count - 1; i >= 0; i--)
                list.Add(new Item { Kind = ItemKind.Text, Element = trust, Text = lines[i].Speaker + ": " + lines[i].Text });
            return true;
        }

        private static string TrustText(VisualElement phone)
        {
            string who = UiText.Clean(phone.Q<Label>(null, "kolkata-phone-webcam-title")?.text);
            string mood = UiText.Clean(phone.Q<Label>(null, "kolkata-phone-mood")?.text);
            return (who.Length > 0 ? who + ", " : "") + "trust " + UiText.Clean(phone.Q<Label>(null, "kolkata-phone-trust-value")?.text) + (mood.Length > 0 ? ", " + mood.ToLowerInvariant() : "");
        }

        private int readBack;
        private float lastReadAt;

        // Control with E, D, R or T. These also work while typing in a text box.
        private bool PhoneKeys(KolkataOsController os, Keyboard kb)
        {
            if (!kb.leftCtrlKey.isPressed && !kb.rightCtrlKey.isPressed) return false;
            bool e = kb.eKey.wasPressedThisFrame, d = kb.dKey.wasPressedThisFrame, r = kb.rKey.wasPressedThisFrame, t = kb.tKey.wasPressedThisFrame;
            if (!e && !d && !r && !t) return false;
            VisualElement phone = PhoneRoot(os);
            Button hang = HangUpButton(phone);
            if (r && phone != null)
            {
                List<Line> said = Transcript(phone).FindAll(x => x.Caller);
                if (said.Count == 0) { Speech.Say("The caller has not said anything yet", true); return true; }
                readBack = Time.unscaledTime - lastReadAt < 5f ? Mathf.Min(readBack + 1, said.Count - 1) : 0;
                lastReadAt = Time.unscaledTime;
                Speech.Say((readBack == 0 ? "" : readBack + " back. ") + said[said.Count - 1 - readBack].Text, true);
                return true;
            }
            if (hang == null) { Speech.Say("You are not in a call", true); return true; }
            if (t) { Speech.Say(TrustText(phone), true); return true; }
            if (d)
            {
                Click(hang);
                Speech.Say("Hung up", true);
                return true;
            }
            object app = FindApp(os, "phone");
            Blur(os);
            viewIsCall = onTaskbar = false;
            if (!ReferenceEquals(Get(ActiveAppField, os), app) || !IsOpenVisible(app)) Invoke(DesktopIconClicked, os, app);
            viewApp = lastSeenActive = app;
            Rebuild(os);
            index = Math.Max(0, items.FindIndex(i => i.Element is TextField));
            if (items.Count > 0 && items[index].Element is TextField box)
            {
                box.Focus();
                Speech.Say(UiText.Describe(box) + ", type now. Enter sends.", true);
            }
            else Speech.Say("The message box is not ready yet", true);
            return true;
        }

        // ---------- Taskbar ----------

        private bool onTaskbar;
        private float clockOutArmed;
        private static readonly System.Reflection.FieldInfo RootField = AccessTools.Field(typeof(KolkataOsController), "m_root");
        private static readonly System.Reflection.MethodInfo TaskbarClicked = AccessTools.Method(typeof(KolkataOsController), "OnTaskbarClicked");

        // The whole desktop fades in when the computer starts, so only look at the taskbar's own parts.
        private static bool ShownIn(VisualElement e, VisualElement bar)
        {
            for (; e != null && e != bar; e = e.parent)
                if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }

        private void CollectTaskbar(KolkataOsController os, List<Item> list)
        {
            VisualElement bar = (Get(RootField, os) as VisualElement)?.Q("taskbar");
            if (bar == null) return;
            object active = Get(ActiveAppField, os);
            var apps = new List<Item>();
            foreach (object app in Apps(os))
            {
                Button b = F<Button>(app, "TaskbarButton");
                if (b == null || b.parent == null || !ShownIn(b, bar)) continue;
                string state = F<object>(app, "State")?.ToString();
                apps.Add(new Item { Kind = ItemKind.Taskbar, App = app, Element = b, Text = AppTitle(app) + (state == "OpenVisible" ? ReferenceEquals(app, active) ? ", open, in front" : ", open" : state == "OpenMinimized" ? ", minimized" : ", not open") });
            }
            apps.Sort((a, b) => a.Element.parent.IndexOf(a.Element).CompareTo(b.Element.parent.IndexOf(b.Element)));
            list.AddRange(apps);
            Action<string, string> add = (name, text) =>
            {
                VisualElement e = bar.Q(name) ?? (Get(RootField, os) as VisualElement)?.Q(name);
                if (e == null || !ShownIn(e, bar)) return;
                string s = text ?? UiText.Clean((e as TextElement)?.text);
                if (s.Length > 0) list.Add(new Item { Kind = ItemKind.Element, Element = e, Text = s });
            };
            add("hidden-apps-button", "Hidden apps, button");
            foreach (string label in new[] { "taskbar-day-time", "taskbar-personal-money", "taskbar-team-money", "taskbar-quota", "clock-time", "clock-date" }) add(label, null);
            add("clock-out-button", "Clock out, ends the work day early, button");
            add("show-desktop-button", "Show desktop, button");
            add("power-button", "Power, leaves the computer, button");
        }

        private void ShowTaskbar(KolkataOsController os)
        {
            Blur(os);
            viewIsCall = false;
            onTaskbar = true;
            viewApp = null;
            Rebuild(os);
            index = 0;
            Speech.Say("Taskbar, " + items.Count + " items" + (items.Count > 0 ? ". " + items[0].Text : ""), true);
        }

        private void UseTaskbarApp(KolkataOsController os, Item it)
        {
            Invoke(TaskbarClicked, os, it.App);
            lastSeenActive = Get(ActiveAppField, os);
            if (IsOpenVisible(it.App)) { onTaskbar = false; ShowView(os, it.App, false); return; }
            Rebuild(os);
            Speech.Say("Minimized " + AppTitle(it.App), true);
        }

        // ---------- Number boxes (casino wagers) ----------

        private LongField numberBox;
        private string digits = "";

        private bool NumberKeys(Keyboard kb)
        {
            if (numberBox == null) return false;
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                if (long.TryParse(digits, out long v)) numberBox.value = v;
                Speech.Say("Set to " + numberBox.value, true);
                numberBox = null;
                return true;
            }
            if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame) { numberBox = null; return false; }
            if (kb.backspaceKey.wasPressedThisFrame && digits.Length > 0) { digits = digits.Substring(0, digits.Length - 1); Speech.Say(digits.Length > 0 ? digits : "blank", true); }
            for (int n = 0; n <= 9; n++)
            {
                Key top = n == 0 ? Key.Digit0 : Key.Digit1 + (n - 1);
                if (!kb[top].wasPressedThisFrame && !kb[Key.Numpad0 + n].wasPressedThisFrame) continue;
                if (digits.Length < 12) digits += n;
                Speech.Say(n.ToString(), true);
            }
            return true;
        }
    }
}
