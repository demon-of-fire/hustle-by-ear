using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace HustleByEar
{
    // Speaks what happens inside a text box: typed and deleted characters, and the character, word or line at the cursor.
    internal class TextEcho
    {
        private enum Step { Character, Word, Line }

        private static ConfigEntry<bool> speakTyped;

        public TextField Field { get; private set; }
        public int Cursor => cursor; // as last seen, so before the key of this frame

        private string text = "";
        private int cursor, select;
        private int caretToEndFrame = -1;
        private float enterAt = -1f, sentAt = -1f;
        private bool refusalDue;
        private Step step;

        public static void Init(ConfigFile cfg)
        {
            speakTyped = cfg.Bind("Menus", "SpeakTypedCharacters", true, "Speak each character typed in a text box. Turn this off if NVDA already speaks typed characters in the game.");
        }

        public void Begin(TextField field, bool caretToEnd)
        {
            Field = field;
            refusalDue = false;
            caretToEndFrame = caretToEnd ? Time.frameCount + 2 : -1;
            Sync();
        }

        public void End()
        {
            Field = null;
            caretToEndFrame = -1;
        }

        private void Sync()
        {
            text = Field.text ?? "";
            cursor = Field.cursorIndex;
            select = Field.selectIndex;
        }

        private bool InPhoneMessage()
        {
            for (VisualElement e = Field as VisualElement; e != null; e = e.parent)
                if (e.ClassListContains("kolkata-phone-transcript-input") || e.name == "kolkata-phone-transcript-input") return true;
            return false;
        }

        public void Tick(Keyboard kb)
        {
            if (Field == null) return;
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) { enterAt = Time.unscaledTime; refusalDue = InPhoneMessage() && !string.IsNullOrWhiteSpace(Field.text); }
            bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
            if (kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed) step = ctrl ? Step.Word : Step.Character;
            else if (kb.upArrowKey.isPressed || kb.downArrowKey.isPressed) step = Step.Line;
            else if (kb.homeKey.isPressed || kb.endKey.isPressed) step = Step.Character;

            if (caretToEndFrame >= 0)
            {
                // Unity selects the whole text on focus, so the first typed letter would erase it.
                if (Time.frameCount < caretToEndFrame) { Sync(); return; }
                caretToEndFrame = -1;
                int end = (Field.text ?? "").Length;
                Field.textSelection.SelectRange(end, end);
                Sync();
                return;
            }

            if (refusalDue && Time.unscaledTime - enterAt > 0.6f)
            {
                refusalDue = false;
                // The game ignores Enter while the caller thinks or speaks, and keeps the text.
                if (!string.IsNullOrEmpty(Field.text)) Speech.Say("Not sent. The caller is still answering. Press Enter again in a moment.", true);
            }

            string now = Field.text ?? "";
            int c = Field.cursorIndex, s = Field.selectIndex;
            if (now != text)
            {
                string before = text;
                text = now; cursor = c; select = s;
                if (now.Length == 0 && Time.unscaledTime - enterAt < 0.5f) { refusalDue = false; sentAt = Time.unscaledTime; Speech.Say("Sent", true); return; } // the game empties a message box after sending
                SpeakChange(before, now);
                return;
            }
            if (c == cursor && s == select) return;
            if (Time.unscaledTime - sentAt < 0.3f) { cursor = c; select = s; return; } // only the emptied box
            int from = cursor;
            cursor = c; select = s;
            if (c != s)
            {
                int start = Mathf.Clamp(Math.Min(c, s), 0, now.Length), end = Mathf.Clamp(Math.Max(c, s), 0, now.Length);
                Speech.Say("Selected " + (Hidden ? (end - start) + " characters" : Shorten(now.Substring(start, end - start))), true);
            }
            else Speech.Echo(AtCursor(now, from, Mathf.Clamp(c, 0, now.Length)));
        }

        private bool Hidden => Field.isPasswordField;

        private void SpeakChange(string before, string now)
        {
            int start = 0;
            int max = Math.Min(before.Length, now.Length);
            while (start < max && before[start] == now[start]) start++;
            int tail = 0;
            while (tail < max - start && before[before.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;
            string removed = before.Substring(start, before.Length - start - tail);
            string added = now.Substring(start, now.Length - start - tail);
            if (added.Length == 1) { if (speakTyped.Value) Speech.Echo(Hidden ? "star" : CharName(added[0])); }
            else if (added.Length > 1) Speech.Say(Hidden ? added.Length + " characters" : Shorten(added), true);
            else if (removed.Length == 1) Speech.Echo(Hidden ? "star" : CharName(removed[0]));
            else if (removed.Length > 1) Speech.Say("Deleted " + (Hidden ? removed.Length + " characters" : Shorten(removed)), true);
        }

        private string AtCursor(string t, int from, int c)
        {
            if (t.Length == 0) return "blank";
            if (Hidden) return c >= t.Length ? "blank" : "star";
            if (step == Step.Line)
            {
                int start = c == 0 ? 0 : t.LastIndexOf('\n', c - 1) + 1;
                int end = t.IndexOf('\n', c);
                if (end < 0) end = t.Length;
                // A long line wraps on screen; inside the same line, speak on from the cursor.
                if (from > start && from <= end && c > start) start = c;
                string line = t.Substring(start, end - start);
                return string.IsNullOrWhiteSpace(line) ? "blank" : Shorten(line);
            }
            if (c >= t.Length) return "blank";
            if (step == Step.Word)
            {
                int end = c;
                while (end < t.Length && !char.IsWhiteSpace(t[end])) end++;
                return end > c + 1 ? t.Substring(c, end - c) : CharName(t[c]);
            }
            return CharName(t[c]);
        }

        private static string Shorten(string s) => s.Length == 1 ? CharName(s[0]) : s.Length > 300 ? s.Substring(0, 300) : s;

        private static readonly Dictionary<char, string> Names = new Dictionary<char, string>
        {
            [' '] = "space", ['\n'] = "new line", ['\r'] = "new line", ['\t'] = "tab", ['.'] = "dot", [','] = "comma", ['?'] = "question",
            ['!'] = "bang", ['-'] = "dash", ['_'] = "underscore", [':'] = "colon", [';'] = "semicolon", ['\''] = "apostrophe", ['"'] = "quote",
            ['('] = "left paren", [')'] = "right paren", ['['] = "left bracket", [']'] = "right bracket", ['{'] = "left brace", ['}'] = "right brace",
            ['/'] = "slash", ['\\'] = "backslash", ['@'] = "at", ['#'] = "number", ['$'] = "dollar", ['%'] = "percent", ['^'] = "caret",
            ['&'] = "and", ['*'] = "star", ['+'] = "plus", ['='] = "equals", ['<'] = "less", ['>'] = "greater", ['|'] = "bar", ['~'] = "tilde", ['`'] = "grave"
        };

        public static string CharName(char c)
        {
            if (Names.TryGetValue(c, out string n)) return n;
            return char.IsUpper(c) ? "cap " + c : c.ToString();
        }

        // The text box that holds keyboard focus in a panel, or null.
        public static TextField Focused(IPanel panel)
        {
            for (VisualElement v = panel?.focusController?.focusedElement as VisualElement; v != null; v = v.hierarchy.parent)
                if (v is TextField tf) return tf;
            return null;
        }
    }
}
