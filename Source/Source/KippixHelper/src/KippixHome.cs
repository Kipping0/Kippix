using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Playnite.SDK;

namespace KippixHelper
{
    /// <summary>
    /// (1.2.0) Where Kippix lives: its GitHub repository and its theme folder, whatever its maker's GitHub name is just now.
    /// The name was Kipping0 and is changing to kipping1, so both are looked for. A name on its own proves nothing (once it's
    /// given up, anyone can register it), but GitHub's number for an account never changes: a repository only counts when it
    /// belongs to that number. Updates are only ever offered from one that does.
    /// </summary>
    internal static class KippixHome
    {
        private const string OwnerId = "343212293";   // GitHub's number for the maker's account (Kipping0, later kipping1)
        private static readonly string[] Names = { "Kipping0/Kippix", "kipping1/Kippix" };
        private static readonly string[] ThemeIds = { "Kippix_Kipping0", "Kippix_Kipping1" };

        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly object finding = new object();
        private static volatile string found;      // checked with GitHub since Playnite started
        private static volatile string remembered; // checked another time (kept in the settings)

        /// <summary>Told when the repository is somewhere new, to keep it for next time (any thread).</summary>
        internal static Action<string> Moved;

        /// <summary>From the settings: where it was last time.</summary>
        internal static void Remember(string repo)
        {
            if (!string.IsNullOrEmpty(repo) && Regex.IsMatch(repo, @"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")) remembered = repo;
        }

        /// <summary>owner/repo, as far as is known without asking GitHub.</summary>
        internal static string Repo { get { return found ?? remembered ?? Names[0]; } }
        internal static string Url { get { return "https://github.com/" + Repo; } }
        internal static string Owner { get { return Repo.Split('/')[0]; } }

        /// <summary>
        /// Worker thread. owner/repo, checked with GitHub (once each time Playnite runs): the last known place, both names, then
        /// the account's own number, which finds it under any other name too. Throws when GitHub can't be reached or none is it.
        /// </summary>
        internal static string Find()
        {
            if (found != null) return found;
            lock (finding)
            {
                if (found != null) return found;
                Exception error = null;
                foreach (string name in new[] { remembered }.Concat(Names).Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try { if (Check(name)) return found; }
                    catch (Exception ex) { error = ex; }
                }
                try
                {
                    string login = GitHubApi.Text(GitHubApi.Get("/user/" + OwnerId), "login");
                    if (login.Length > 0 && Check(login + "/Kippix")) return found;
                }
                catch (Exception ex) { error = error ?? ex; }
                throw error ?? new GitHubApi.Failure(404, "Kippix's page on GitHub wasn't found");
            }
        }

        /// <summary>Worker thread. The same, or the last known place when GitHub can't say just now.</summary>
        internal static string FindOrLast()
        {
            try { return Find(); }
            catch (Exception ex) { logger.Info("Kippix: checking where Kippix is on GitHub: " + ex.Message); return Repo; }
        }

        private static bool Check(string name)
        {
            Dictionary<string, object> repo;
            try { repo = GitHubApi.Get("/repos/" + name); }
            catch (GitHubApi.Failure f) { if (f.Status == 404) return false; throw; }
            object owner;
            string id = repo.TryGetValue("owner", out owner) ? GitHubApi.Text(owner as Dictionary<string, object>, "id") : "";
            string full = GitHubApi.Text(repo, "full_name");
            if (id != OwnerId || full.Length == 0)
            {
                logger.Warn("Kippix: " + name + " on GitHub belongs to somebody else now: not used");
                return false;
            }
            found = full;   // (GitHub sends an old name on to the new one: this is the name it has today)
            if (!string.Equals(full, remembered, StringComparison.Ordinal))
            {
                remembered = full;
                var moved = Moved;
                if (moved != null) moved(full);
            }
            return true;
        }

        // ---------------- the theme's folder ----------------

        /// <summary>The theme's folder under Playnite's Themes\Fullscreen: by either name, the newest when there are two (null: neither).</summary>
        internal static string ThemeFolder(string configPath)
        {
            string best = null;
            Version bestVersion = null;
            foreach (string id in ThemeIds)
            {
                try
                {
                    string dir = Path.Combine(configPath, "Themes", "Fullscreen", id), yaml = Path.Combine(dir, "theme.yaml");
                    if (!File.Exists(yaml)) continue;
                    var m = Regex.Match(File.ReadAllText(yaml), @"(?m)^Version:\s*([0-9]+(\.[0-9]+){1,3})");
                    Version v;
                    if (!m.Success || !Version.TryParse(m.Groups[1].Value, out v)) v = new Version(0, 0);
                    if (best == null || v > bestVersion) { best = dir; bestVersion = v; }
                }
                catch (Exception) { }
            }
            return best;
        }

        /// <summary>The same, or where it would be.</summary>
        internal static string ThemeFolderOrDefault(string configPath)
        {
            return ThemeFolder(configPath) ?? Path.Combine(configPath, "Themes", "Fullscreen", ThemeIds[0]);
        }
    }
}
