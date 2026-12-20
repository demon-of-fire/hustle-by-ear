// Hustle by Ear installer ("Hustle by Ear.exe"). It installs only the version inside this file and never goes online.
// It finds the game through Steam and unpacks the mod loader (BepInEx) and the mod into it.
// All prompts are standard message boxes, which screen readers read.
// Compiled by build-installers.ps1. BuildInfo.Version comes from Updater.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

static class Installer
{
    const string Game = "Scam With Your Friends";
    const string GameExe = Game + ".exe";
    const string Title = "Hustle by Ear Setup";
    const string OldFolder = @"BepInEx\plugins\ScamAccess"; // two screen reader mods would both speak

    [STAThread]
    static int Main(string[] args)
    {
        // Testing: "/silent <folder>" installs into that folder with no prompts.
        if (args.Length == 2 && args[0] == "/silent")
        {
            try { Install(args[1]); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        try
        {
            string dir = FindGame();
            if (dir == null)
            {
                Info("The game was not found automatically. In the next window, choose the folder where " + Game + " is installed. It is the folder that contains " + GameExe + ".");
                dir = AskForFolder();
                if (dir == null) return 1;
            }

            // Running the installer over an older copy is how people update.
            bool update = Directory.Exists(Path.Combine(dir, @"BepInEx\plugins\HustleByEar"));
            string old = Directory.Exists(Path.Combine(dir, OldFolder)) ? "\n\nScam Access, the older mod, is also installed. The two can't run together, so Scam Access is removed. Its settings are kept." : "";
            string intro = update
                ? "Hustle by Ear is already installed in this game. This replaces it with version " + BuildInfo.Version + ". Your settings are kept.\n\nGame folder:\n" + dir + old + "\n\nUpdate now?"
                : "This installs Hustle by Ear " + BuildInfo.Version + ", the screen reader mod for " + Game + ".\n\nGame folder:\n" + dir + old + "\n\nInstall now?";
            if (MessageBox.Show(intro, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;

            while (Process.GetProcessesByName(Game).Length > 0)
            {
                if (MessageBox.Show("The game is running. Close it, then choose OK to continue.", Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return 1;
            }

            Install(dir);

            string done = (update ? "Hustle by Ear is updated." : "Hustle by Ear is installed.") + " Start the game from Steam with NVDA running.\n\n"
                + "Main keys:\n"
                + "Arrow keys move through menus, Enter selects.\n"
                + "F1 says the keys for the place you are in. F5 opens the full guide.\n"
                + "F2 says how much of the day is left, F7 the day and F8 your money. F9 reads the screen. F10 repeats the last message.\n"
                + "V mutes or unmutes your microphone in the game.\n"
                + "Control+C copies the lobby invite code for your friends.\n"
                + "Control+K copies the number a caller just gave you and fills it into its app.\n"
                + "In the boss fight, semicolon punches Mr Curry and Slash faces him.\n"
                + "Control+Q twice closes the game.\n"
                + "F11 sets the game language back to English.\n";
            Info(done);
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            Error("Windows did not allow writing to the game folder. Right-click this installer, choose Run as administrator, and try again.");
            return 1;
        }
        catch (Exception e)
        {
            Error("The installation failed.\n\n" + e.Message);
            return 1;
        }
    }

    // A topmost owner so the message comes to the front even when nothing of ours had focus.
    static void Show(string text, MessageBoxIcon icon)
    {
        using (var owner = new Form { TopMost = true, ShowInTaskbar = false })
            MessageBox.Show(owner, text, Title, MessageBoxButtons.OK, icon);
    }
    static void Info(string text) { Show(text, MessageBoxIcon.Information); }
    static void Error(string text) { Show(text, MessageBoxIcon.Error); }

    static bool IsGameFolder(string dir)
    {
        return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, GameExe));
    }

    // Steam keeps its folder in the registry and its extra libraries in libraryfolders.vdf.
    static string FindGame()
    {
        var steamDirs = new List<string>();
        string[] keys =
        {
            @"HKEY_CURRENT_USER\Software\Valve\Steam|SteamPath",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam|InstallPath",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam|InstallPath",
        };
        foreach (string key in keys)
        {
            string[] parts = key.Split('|');
            try
            {
                string value = Registry.GetValue(parts[0], parts[1], null) as string;
                if (!string.IsNullOrEmpty(value)) steamDirs.Add(value.Replace('/', '\\'));
            }
            catch { }
        }

        var libraries = new List<string>(steamDirs);
        foreach (string steam in steamDirs)
        {
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"([^\"]+)\""))
                    libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch { }
        }

        foreach (string library in libraries)
        {
            string dir = Path.Combine(library, @"steamapps\common\" + Game);
            if (IsGameFolder(dir)) return dir;
        }
        return null;
    }

    static string AskForFolder()
    {
        while (true)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose the " + Game + " folder";
                dialog.ShowNewFolderButton = false;
                if (dialog.ShowDialog() != DialogResult.OK) return null;
                if (IsGameFolder(dialog.SelectedPath)) return dialog.SelectedPath;
            }
            if (MessageBox.Show("That folder does not contain " + GameExe + ". Choose another folder?", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return null;
        }
    }

    static void Install(string dir)
    {
        string root = Path.GetFullPath(dir);
        using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) continue;
                string target = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                entry.ExtractToFile(target, true);
            }
        }
        string old = Path.Combine(root, OldFolder);
        if (Directory.Exists(old)) Directory.Delete(old, true);
    }
}
