using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HustleByEar
{
    // F1 speaks every key for the place you are in. F5 opens the guide, read line by line or by category.
    // While the guide is open the game gets no input, so arrows do not walk and Escape does not pause.
    internal static class Guide
    {
        private class Section { public string Title; public string[] Lines; }

        private const string Walking = "Walking keys", Computer = "Computer keys", Phone = "Phone call keys", Menus = "Menu keys", Anywhere = "Keys that work everywhere";

        private static readonly Section[] Sections =
        {
            new Section { Title = "Start here", Lines = new[]
            {
                "From the main menu choose Play, Host a game, Invite only or Public, then Campaign.",
                "Press N. You run to the day door and open it, which starts the work day.",
                "Press M. You run to a free work computer, sit down and the computer opens.",
                "When the phone rings, press Enter to answer. Talk with your microphone, or press Control E and type.",
                "Follow the steps in the scam app you have open. Each finished step is spoken.",
                "When the caller gives a number, press Control K. It is copied and filled into its app. Then press Enter on the box.",
                "Press F2 at any time to hear how much of the day is left.",
            } },
            new Section { Title = Anywhere, Lines = new[]
            {
                "F1: all keys for the place you are in.",
                "F2: time left in the day, and money still needed.",
                "F5: open or close this guide.",
                "F7: which day it is. F8: your own money, then how much the team made and the target. In Frenzy the target is a number of scams.",
                "F9: read the whole screen or window.",
                "F10: repeat the last message.",
                "Comma and period: previous and next message, up to the last 50. Shift comma: oldest. Shift period: newest.",
                "F11: set the game language back to English.",
                "V: mute or unmute your microphone, outside text boxes.",
                "Control Q twice: close the game.",
            } },
            new Section { Title = Walking, Lines = new[]
            {
                "Up and down arrows, or W and S: walk.",
                "Left and right arrows: turn. With Shift: turn 90 degrees. A and D: step sideways.",
                "Shift Page Down and Shift Page Up: next and previous category of objects: everything, doors, computers, seats, people, items, other objects.",
                "Page Down and Page Up: next and previous object in the category, nearest first.",
                "Home and End: first and last object in the category.",
                "Alt and a letter: next object in the category that starts with that letter. Alt Shift and the letter: previous one.",
                "Enter: walk to the selected object and use it. With a person selected, go to them.",
                "Shift End, or J: tracker on or off, a sound that leads you to the selected object.",
                "Shift Delete, or Backspace: walk to the selected object without using it. Any movement key stops.",
                "Backslash: where the selected object is.",
                "H: what you can do right now, and with which keys.",
                "E: use what is in front of you, hold it for doors. E also drops what you carry.",
                "Semicolon: left click, for example punch or drink. Apostrophe, the key right of semicolon: right click, for example carry someone.",
                "Y: with a weapon in hand, lock on to the next person. Shift Y: lock on off or on.",
                "N: go to the day door and start the day. M: go to a free work computer.",
                "O: walk to the nearest closed door and open it. You hear when the hold starts, when the door is open and when it fails. A floor entrance closes by itself after about 2 seconds.",
                "Space: jump, or stand up from a chair. Shift Home: look straight ahead.",
                "F3: wall sounds off, ahead only, or ahead plus openings. F4: object sounds on or off.",
                "Minus: money, target and time left. Control C: copy the lobby invite code. Escape: pause menu.",
            } },
            new Section { Title = "Objects and people", Lines = new[]
            {
                "Microwaves, fridges and freezers: select one and press Enter to open or close its door. That is all they do in this game.",
                "Coffee machine: Enter brews coffee. When it says coffee ready, press Enter again to take it. Semicolon and apostrophe then drink or throw.",
                "Break room TV: Enter turns it on or off.",
                "Staff uniforms locker: Enter opens the clothes screen.",
                "Deliveries: the mod says when one is waiting at the delivery door. Enter takes it in. The section Items, guns and the shop explains the rest.",
                "End of shift door: ends the day early, so it asks you to press Enter twice.",
                "Items: Enter picks one up. You can carry one thing at a time.",
                "People: each name is followed by player, for a real person, or NPC, for a computer character. Enter goes to them and keeps facing them for 10 seconds.",
                "Carrying someone: about three quick punches with semicolon knock them down. They get up after about 2 seconds, so press Enter right away. Apostrophe drops them.",
            } },
            new Section { Title = "Items, guns and the shop", Lines = new[]
            {
                "Where to get things: sit at a computer, open Scamazon from the desktop and choose Items shop. B and Shift B go through the products, Enter buys. The first time you have to buy Items Shop Tab under Day unlocks: 300 dollars, from day 6, and you keep it for good.",
                "You pay with your own money. Minus says how much you have. Some things only show up from a later day on.",
                "The parcel arrives after 5 seconds and the mod says so. Leave the computer with Escape, pick Delivery door in the Doors category and press Enter. Then go to the Items category: Enter picks up a parcel, hold semicolon for 2 seconds to open it, Enter takes what was inside.",
                "When you pick something up, the mod says what its keys do. H says it again.",
                "Swapping: you can have one thing in your hand and one put away. Hold R for about 2 seconds to put away what you hold, then pick up the second thing. To swap, hold R again: the first thing drops on the floor. Press E to throw what you hold, then Enter to pick the first one up. With empty hands, R gives it straight back. H says what is put away.",
                "If you are knocked down or jump a lot while you are full, what you put away falls out. E throws what you hold.",
                "Lock on: with a weapon in hand, the mod locks on to the nearest person it can hit and says locked on and the name. Shoot with semicolon and it aims for you. Y locks on to the next person. Shift Y turns lock on off or on. Punches go to the nearest person in reach. A lit dynamite, flashbang or smoke bomb is thrown at the person you are locked on to.",
                "To aim at one certain person, choose them in the People category with Page Down. They come first, before the lock. You don't have to turn. The shot goes to them if nothing is in between. The mod says hit, missed and why, and when they are down. Backslash says how far away they are.",
                "Taser, 350 dollars: hold semicolon. It reaches about 40 meters and knocks people down. Batton, 45 dollars: semicolon hits. It only works close up, so press Enter on the person first. Bear Mace, 35 dollars: stand in front of them and hold semicolon.",
                "With a gun in hand and a person picked in the People category, you hear clear shot when nothing is in the way. Lock on skips people it can't hit. Glass and walls stop a shot: it is not fired, and you hear what is in the way. If another person stands in the way, the shot is fired and hits them. Players can be hit too, unless the host has turned that off.",
                "Traq Gun, 600 dollars: hold semicolon, reaches about 40 meters. Conflict Resolution Shotgun, 650 dollars: hold semicolon, reaches about 13 meters. Remote-Work Sniper, 1800 dollars, day 7: hold semicolon, you don't need the aim key.",
                "AK-47, 1200 dollars, day 7: one long burst, then it is used up. Javelin, 5000 dollars, day 10: one missile, it locks on to people at least 10 meters away. With lock on, both wait while nobody can be hit, so they are not wasted.",
                "Smoke Bomb, 25 dollars, and Flashbang, 75 dollars: semicolon starts it, then E throws it. It flies at the person you are locked on to, or where you face. Don't stand in front of a chair, door or locker, because E would use that instead of throwing. Dynamite, 100 dollars, day 8: press semicolon again and again until it burns, then E throws it.",
                "Plantable C4, 300 dollars, day 8: hold semicolon to plant it, then get away within 45 seconds. C4 Detonator, 250 dollars, day 8: semicolon places a charge on whatever is in front of you or on the floor, up to 3, and apostrophe sets them off. The game removes a charge after 1 minute. It can't be put away with R.",
                "One-Way Team-Building Vest, 800 dollars, day 9: it explodes when you talk loudly into your microphone. Karaoke Microphone, 50 dollars, day 3: the whole office hears you while you hold it.",
                "Drinks and food: semicolon drinks or eats, where the item has that. Polaroid camera, 100 dollars, day 3: semicolon takes a picture, apostrophe turns it to yourself.",
                "Riot shield, plant, gem, footballs and other curios have no key of their own. You can hold them, put them away or throw them.",
            } },
            new Section { Title = Computer, Lines = new[]
            {
                "Up and down arrows: move. Home and End: first and last. Enter: use.",
                "A letter: next line that starts with it. Shift and the letter: previous one. V stays the microphone key, B jumps between products in the shop, and G guesses on the trace globe.",
                "Left and right arrows: change a slider or a list.",
                "Tab and Shift Tab: next and previous window, the desktop and the taskbar.",
                "F6: taskbar, with every running app, the time left, money, clock out and power.",
                "1 to 9: go to an open window. 0: desktop. The key left of 1: list open windows.",
                "Control W: close this window. Control C: copy the line you are on.",
                "B and Shift B: next and previous product in Scamazon.",
                "G: place your guess on the IP Geolocation globe.",
                "Escape: leave the computer.",
            } },
            new Section { Title = Phone, Lines = new[]
            {
                "Enter: answer a ringing call. Down arrow, then Enter: decline.",
                "Control E: go straight to the message box and type. Enter sends.",
                "Control R: hear the caller's last reply. Press it again for older ones.",
                "Control T: caller trust.",
                "Control D: hang up.",
                "Control K: copy the newest number this caller gave and fill it into its app. Press it again for older numbers. It says so if the caller made the number up.",
                "Control V: paste in a text box. Enter: press the Verify or Claim button of that box.",
                "The Phone window starts with the message box and Hang Up. The conversation is at the end, newest line first.",
            } },
            new Section { Title = "Computer apps", Lines = new[]
            {
                "The desktop lists every app you own, including those inside folders.",
                "Script: what to say for each scam, and a button that opens its app.",
                "Scamazon: each product is one line. Enter buys it, or opens the app if you own it.",
                "Camera: open the camera tools first, then choose Take Selfie. Pictures are listed by date.",
                "Banditcam: records your calls. Pictures and videos can be copied or deleted once selected.",
                "Rainbit: on the custom wager press Enter, type the amount, and press Enter again.",
                "AnyViewer: type the caller's code and press Enter to connect to their computer.",
            } },
            new Section { Title = Menus, Lines = new[]
            {
                "Up and down arrows: move through everything, text included. Tab and Shift Tab: controls only.",
                "Enter or Space: use a control, or start typing in a text box.",
                "Left and right arrows: change a slider, a dropdown or a row of tabs. Control Tab: next settings tab.",
                "Home and End: first and last. Page Up and Page Down: ten items.",
                "A letter: next item that starts with it, also in dropdown lists and in this guide. Shift and the letter: previous one. In menus V stays the microphone key.",
                "Escape: go back, or stop typing.",
            } },
            new Section { Title = "Playing with friends", Lines = new[]
            {
                "While walking, Control C copies the invite code. Your friend chooses Play, Join by code, and pastes it.",
                "Between days the day door is a vote. N votes, and the door opens when everyone has voted.",
                "The People category lists players and coworkers. The tracker follows them while they move.",
            } },
            new Section { Title = "Boss fight", Lines = new[]
            {
                "Beeps come from Mr Curry and speed up when he charges.",
                "Slash: face him and hear how far he is. Semicolon: punch.",
            } },
        };

        // ---------- F1 ----------

        private static void SayKeys()
        {
            var say = new List<string>();
            if (OsNavigator.AtComputer) { Add(say, Computer); Add(say, Phone); }
            else Add(say, MenuNavigator.Active || PlayerInteractor.LocalPlayerInstance == null ? Menus : Walking);
            Add(say, Anywhere);
            Speech.Say(string.Join(" ", say), true);
        }

        private static void Add(List<string> say, string title)
        {
            foreach (Section s in Sections)
                if (s.Title == title) { say.Add(title + "."); say.AddRange(s.Lines); }
        }

        // ---------- F5 ----------

        public static bool Open { get; private set; }
        private static int section, line; // line -1 is the category title
        private static List<InputAction> blocked;

        // Returns true while the guide takes all keys.
        public static bool Update(Keyboard kb)
        {
            if (!Open)
            {
                // Give the keys back only once Escape or F5 is up, or the same press would also reach the game.
                if (blocked != null)
                {
                    if (kb.escapeKey.isPressed || kb.f5Key.isPressed) return true;
                    foreach (InputAction a in blocked) a.Enable();
                    blocked = null;
                    return true;
                }
                if (kb.f1Key.wasPressedThisFrame) SayKeys();
                if (!kb.f5Key.wasPressedThisFrame || FirstLetter.Alt(kb)) return false;
                Open = true;
                blocked = InputSystem.ListEnabledActions();
                foreach (InputAction a in blocked) a.Disable();
                section = 0;
                line = -1;
                Speech.Say("Hustle by Ear guide, " + Sections.Length + " categories. Up and down arrows read line by line. Tab and Shift Tab change category. Home and End go to the top and bottom of a category. Escape closes. " + Sections[0].Title, true);
                return true;
            }
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
            if (kb.escapeKey.wasPressedThisFrame || kb.f5Key.wasPressedThisFrame) { Open = false; Speech.Say("Guide closed", true); }
            else if (kb.downArrowKey.wasPressedThisFrame) Step(1);
            else if (kb.upArrowKey.wasPressedThisFrame) Step(-1);
            else if (kb.tabKey.wasPressedThisFrame) Jump(shift ? -1 : 1);
            else if (kb.pageDownKey.wasPressedThisFrame) Jump(1);
            else if (kb.pageUpKey.wasPressedThisFrame) Jump(-1);
            else if (kb.homeKey.wasPressedThisFrame) { line = 0; Read(); }
            else if (kb.endKey.wasPressedThisFrame) { line = Sections[section].Lines.Length - 1; Read(); }
            else
            {
                int to = FirstLetter.Next(kb, Sections[section].Lines.Length, line, i => Sections[section].Lines[i], micKey: false);
                if (to >= 0) { line = to; Read(); }
            }
            return true;
        }

        private static void Step(int d)
        {
            int to = line + d, count = Sections[section].Lines.Length;
            if (to >= count)
            {
                if (section == Sections.Length - 1) { Speech.Say("End of the guide. " + Sections[section].Lines[line], true); return; }
                section++;
                to = -1;
            }
            else if (to < -1)
            {
                if (section == 0) { Speech.Say("Top of the guide. " + Sections[0].Title, true); return; }
                section--;
                to = Sections[section].Lines.Length - 1;
            }
            line = to;
            Read();
        }

        private static void Jump(int d)
        {
            section = (section + d + Sections.Length) % Sections.Length;
            line = -1;
            Read();
        }

        private static void Read()
        {
            Section s = Sections[section];
            Speech.Say(line < 0 ? s.Title + ", category " + (section + 1) + " of " + Sections.Length + ", " + s.Lines.Length + " lines" : s.Lines[line], true);
        }
    }
}
