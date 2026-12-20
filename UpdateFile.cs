using System;
using System.IO;
using System.Security.Cryptography;

namespace HustleByEar
{
    // The file work of the updater, without anything from the game, so it can be tested on its own.
    internal static class UpdateFile
    {
        public static bool Newer(string tag, string mine)
        {
            Version a, b;
            return Version.TryParse((tag ?? "").TrimStart('v'), out a) && Version.TryParse(mine, out b) && a > b;
        }

        // GitHub lists the SHA-256 of every file. Without it nothing is installed.
        public static bool Matches(byte[] data, string digest)
        {
            if (data == null || data.Length == 0 || digest == null || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return false;
            using (SHA256 sha = SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""), digest.Substring(7), StringComparison.OrdinalIgnoreCase);
        }

        // Windows does not let a loaded file be overwritten, but it can be renamed.
        public static void Swap(string file, byte[] data)
        {
            string fresh = file + ".new", old = file + ".old";
            File.WriteAllBytes(fresh, data);
            if (File.Exists(old)) File.Delete(old);
            File.Move(file, old);
            try { File.Move(fresh, file); }
            catch { File.Move(old, file); throw; }
        }

        public static void CleanUp(string file)
        {
            foreach (string left in new[] { file + ".old", file + ".new" })
                try { if (File.Exists(left)) File.Delete(left); }
                catch (Exception) { } // still in use, the next start tries again
        }
    }
}
