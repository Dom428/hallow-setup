// Hallow Setup 1.29 tests: the catalogue kept up with the apps' own repos (each app's Known version vs. the version in its repo on
// this PC - skipped when the repos aren't here), Hallow Shield in Install ticked, the update check every 6 hours, and the versions
// this Setup knows when GitHub can't be reached. Only temp folders, made-up versions and the local GitHub stand-in; the sibling repos
// are only read (never built, run or changed).
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HallowSetup.Tests
{
    public static partial class Run
    {
        static void NewApps129(string tmp)
        {
            CatalogueCaughtUp();
            KnownVersions(tmp);
            ShieldTicked(tmp);
            Ok(Setup.RecheckDue(DateTime.Today, DateTime.Today.AddHours(6)) && !Setup.RecheckDue(DateTime.Today, DateTime.Today.AddHours(5.9)) && Setup.RecheckDue(DateTime.Today, DateTime.Today.AddMinutes(-1)), "1.29: GitHub is asked again after 6 hours (not before; a clock set back counts as due)");
            Ok(Setup.NewlyOutText(new List<string> { "Hallow Shield 1.10" }) == "New: Hallow Shield 1.10 is out - ticked for Install ticked." && Setup.NewlyOutText(new List<string> { "Hallow Hub 2.44", "Hallow Shield 1.10" }).Contains(" are out") && Setup.NewlyOutText(new List<string>()) == "", "1.29: what the status bar says when the 6-hour check finds something new");
            Ok(Program.Version == "1.30" && typeof(Program).Assembly.GetName().Version.ToString() == "1.30.0.0", "version 1.30 (1.30.0.0)");
        }

        // where the Hallow repos are: HALLOW_SETUP_REPOS, else the folder this repo sits in (tests\..\..)
        static string ReposRoot()
        {
            var env = Environment.GetEnvironmentVariable("HALLOW_SETUP_REPOS");
            if (!string.IsNullOrEmpty(env)) return env;
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\.."));
        }
        // an app's version as its repo says: Toolkit's HallowCore.ps1, Shield's extension\manifest.json, otherwise the AssemblyFileVersion
        // in its src (src\App.cs first), or a FileVersion constant (Hallow Torrents keeps it in BuildInfo.cs). null = not found.
        // The repo's last commit is what counts (git, read-only: show / grep), so another app's half-finished, uncommitted version
        // bump doesn't fail Setup's tests; a folder that isn't a git repo is read as it is on disk.
        public static string RepoVersion(string dir, string name)
        {
            try
            {
                var top = Git(dir, "rev-parse --show-toplevel");
                bool git = top != null && string.Equals(Path.GetFullPath(top.Trim().Replace('/', '\\')).TrimEnd('\\'), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                Func<string, string> text = rel => git ? Git(dir, "show HEAD:" + rel) : (File.Exists(Path.Combine(dir, rel)) ? File.ReadAllText(Path.Combine(dir, rel)) : null);
                if (name == "Toolkit") { var m = Regex.Match(text("HallowCore.ps1") ?? "", "AppVersion = '([0-9.]+)'"); return m.Success ? m.Groups[1].Value : null; }
                if (name == "Shield") { var m = Regex.Match(text("extension/manifest.json") ?? "", "\"version\"\\s*:\\s*\"([0-9.]+)\""); return m.Success ? m.Groups[1].Value : null; }
                var pats = new[] { "AssemblyFileVersion\\(\"([0-9.]+)\"\\)", "FileVersion\\s*=\\s*\"([0-9.]+)\"" };
                if (git)
                {
                    var app = text("src/App.cs") ?? "";
                    foreach (var pat in pats) { var m = Regex.Match(app, pat); if (m.Success) return m.Groups[1].Value; }
                    foreach (var g in new[] { "AssemblyFileVersion\\(.[0-9.]+.\\)", "FileVersion *= *.[0-9.]+." })
                    {
                        var hits = Git(dir, "grep -h -o -E \"" + g + "\" HEAD -- src") ?? "";
                        foreach (var pat in pats) { var m = Regex.Match(hits, pat); if (m.Success) return m.Groups[1].Value; }
                    }
                    return null;
                }
                var src = Path.Combine(dir, "src"); if (!Directory.Exists(src)) return null;
                var files = new List<string>(); var appf = Path.Combine(src, "App.cs"); if (File.Exists(appf)) files.Add(appf);
                files.AddRange(Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !string.Equals(f, appf, StringComparison.OrdinalIgnoreCase)));
                foreach (var pat in pats)
                    foreach (var f in files) { var m = Regex.Match(File.ReadAllText(f), pat); if (m.Success) return m.Groups[1].Value; }
            }
            catch { }
            return null;
        }
        // git, read-only, in that folder: its output, or null (no git, not a repo, an error, or 15 s gone)
        static string Git(string dir, string args)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("git", "-C \"" + dir + "\" " + args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    var o = p.StandardOutput.ReadToEndAsync(); p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return null; }
                    return p.ExitCode == 0 ? o.Result : null;
                }
            }
            catch { return null; }
        }

        // ---- the catalogue against the repos on this PC: a repo newer than Setup's Known fails, so the list can't drift silently
        static void CatalogueCaughtUp()
        {
            Ok(Setup.Apps.All(a => a.KnownVersion != null) && Setup.Ver(Shield.Known) != null, "1.29: every app (and Hallow Shield) has a Known version");
            Ok(Setup.Apps.All(a => !string.IsNullOrEmpty(a.Desc) && a.Desc.Length <= 95), "1.29: descriptions are short (95 characters at most): " + string.Join(", ", Setup.Apps.Where(a => a.Desc == null || a.Desc.Length > 95).Select(a => a.Name + " " + (a.Desc ?? "").Length)));
            var root = ReposRoot();
            if (!Directory.Exists(Path.Combine(root, "HallowHub")) && !Directory.Exists(Path.Combine(root, "HallowMixer")))
            { Ok(true, "1.29: catalogue vs. the repos - skipped, the Hallow repos aren't next to this one (" + root + "; set HALLOW_SETUP_REPOS)"); return; }
            int seen = 0; var behind = new List<string>(); var missing = new List<string>();
            foreach (var a in Setup.Apps.Select(x => Tuple.Create(x.Name, x.Known)).Concat(new[] { Tuple.Create("Shield", Shield.Known) }))
            {
                var dir = Path.Combine(root, "Hallow" + a.Item1);
                if (!Directory.Exists(dir)) continue;   // that repo isn't on this PC: nothing to compare
                var rv = RepoVersion(dir, a.Item1);
                if (rv == null) { missing.Add(a.Item1); continue; }
                seen++;
                if (Setup.Ver(rv) > Setup.Ver(a.Item2)) behind.Add("Hallow " + a.Item1 + " is " + rv + " in its repo, Setup knows " + a.Item2);
            }
            Ok(behind.Count == 0, "1.29: no repo is newer than Setup's catalogue (" + seen + " compared)" + (behind.Count == 0 ? "" : " - update Known (and the description) in Setup.Apps: " + string.Join("; ", behind)));
            Ok(missing.Count == 0, "1.29: every repo on this PC gave its version" + (missing.Count == 0 ? "" : " - not found in: " + string.Join(", ", missing)));
            // a new Windows app next to these (Hallow<Name> with build.ps1 and src\App.cs) has to be in the catalogue too
            var apps = Directory.GetDirectories(root, "Hallow*").Select(Path.GetFileName)
                .Where(n => Regex.IsMatch(n, "^Hallow[A-Za-z]+$") && !n.EndsWith("Android") && !n.EndsWith("Wear") && n != "HallowSetup")
                .Where(n => File.Exists(Path.Combine(root, n, "build.ps1")) && File.Exists(Path.Combine(root, n, "src", "App.cs"))).ToList();
            var notListed = apps.Where(n => Setup.Find(n) == null).ToList();
            Ok(notListed.Count == 0, "1.29: every Hallow Windows app repo on this PC is in the catalogue (" + apps.Count + ")" + (notListed.Count == 0 ? "" : " - missing: " + string.Join(", ", notListed)));
            // the drift check really fails: a made-up repo one version ahead
            var fake = Path.Combine(Path.GetTempPath(), "hallow-setup-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(fake, "src")); File.WriteAllText(Path.Combine(fake, "src", "App.cs"), "[assembly: AssemblyFileVersion(\"9.9.0.0\")]");
                Ok(RepoVersion(fake, "Hub") == "9.9.0.0" && Setup.Ver(RepoVersion(fake, "Hub")) > Setup.Find("Hub").KnownVersion, "1.29: a repo ahead of Setup is noticed (a made-up 9.9)");
                File.WriteAllText(Path.Combine(fake, "src", "App.cs"), "[assembly: AssemblyFileVersion(X.BuildInfo.FileVersion)]"); File.WriteAllText(Path.Combine(fake, "src", "BuildInfo.cs"), "public const string FileVersion = \"1.2.0.0\";");
                Ok(RepoVersion(fake, "Torrents") == "1.2.0.0", "1.29: a version kept in a FileVersion constant is read too");
            }
            finally { CleanTemp(fake); }
        }

        // ---- the versions this Setup knows: shown until GitHub answers; GitHub's answer always wins
        static void KnownVersions(string tmp)
        {
            var keep = Environment.GetEnvironmentVariable("HALLOW_SETUP_LOCAL"); var lo = Path.Combine(tmp, "known-local");
            var hub = Setup.Find("Hub"); var stub = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SetupTests.exe");   // file version 1.29 stands in for an older Hub
            try
            {
                Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", lo);
                foreach (var a in Setup.Apps) a.Latest = null; Shield.Latest = null;
                Ok(Setup.OlderThanKnown().Count == 0 && !hub.KnownNewer && hub.NewestKnown == hub.KnownVersion, "1.29: nothing installed - nothing older; not installed rows show the known version");
                Directory.CreateDirectory(Path.GetDirectoryName(hub.Exe)); File.Copy(stub, hub.Exe, true);
                var sd = Shield.Dir("chrome"); Directory.CreateDirectory(sd);
                File.WriteAllText(Path.Combine(sd, "manifest.json"), "{\"name\":\"Hallow Shield\",\"version\":\"1.0\"}"); File.WriteAllText(Path.Combine(sd, "version.json"), "{\"version\":\"1.0\"}");
                Ok(hub.KnownNewer && !hub.UpdateAvailable, "1.29: Hub 1.29 installed, Setup knows " + hub.Known + ", GitHub not asked - newer by what Setup knows (Update shows)");
                var older = Setup.OlderThanKnown();
                Ok(older.Contains("Hallow Hub " + hub.Known) && older.Contains("Hallow Shield " + Shield.Known) && older.Count == 2, "1.29: couldn't reach GitHub - " + string.Join(", ", older));
                hub.Latest = new Version(1, 29); Shield.Latest = new Version(1, 0);
                Ok(!hub.KnownNewer && !hub.UpdateAvailable && hub.NewestKnown == new Version(1, 29) && !Shield.KnownNewer && Setup.OlderThanKnown().Count == 0, "1.29: once GitHub answers, its version wins (even when it's older than Known)");
                Shield.Latest = null; hub.Latest = null;
                // --list --json carries "known"
                Dictionary<string, object> list = null; try { list = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Cli.List(false, true)); } catch { }
                var items = list == null ? new Dictionary<string, object>[0] : ((System.Collections.ArrayList)list["items"]).Cast<Dictionary<string, object>>().ToArray();
                Ok(items.Any(i => (string)i["name"] == "Hub" && (string)i["known"] == hub.Known && i["latest"] == null) && items.Any(i => (string)i["name"] == "Shield" && (string)i["known"] == Shield.Known), "1.29: --list --json gives each app's and Shield's \"known\" (\"latest\" stays GitHub's)");
            }
            finally { foreach (var a in Setup.Apps) a.Latest = null; Shield.Latest = null; Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", keep); }
        }

        // ---- Hallow Shield in Install ticked: ticked by itself when an update is out, installed first (Toolkit stays last)
        static void ShieldTicked(string tmp)
        {
            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_DRYRUN" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var hub = Setup.Find("Hub"); var tool = Setup.Find("Toolkit"); var lo = Path.Combine(tmp, "tick-local");
            var stub = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SetupTests.exe");
            Ok(string.Join(",", Setup.TickedOrder(new[] { tool, hub }, true)) == "Shield,Hub,Toolkit" && string.Join(",", Setup.TickedOrder(new[] { hub }, false)) == "Hub", "1.29: Install ticked order - Shield first, the apps, Toolkit last");
            Ok(Shield.Succeeded("Hallow Shield 1.10 for Chrome / Edge / Brave is in C:\\x\\chrome.") && Shield.Succeeded("Checked and unpacked Hallow Shield 1.10 for Chrome / Edge / Brave - test run, would replace C:\\x.")
                && !Shield.Succeeded("The download doesn't match GitHub's checksum - Hallow Shield not installed.") && !Shield.Succeeded("Couldn't reach GitHub: x") && !Shield.Succeeded(null), "1.29: Shield's install answer - worked / didn't");
            using (var gh = new FakeGitHub())
            {
                try
                {
                    Environment.SetEnvironmentVariable("HALLOW_SETUP_API", gh.Url); Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", lo); Environment.SetEnvironmentVariable("HALLOW_SETUP_DRYRUN", "1");
                    Setup.Noticed.Clear(); foreach (var a in Setup.Apps) { a.Ticked = false; a.Latest = null; } Shield.Ticked = false; Shield.Latest = null;
                    Directory.CreateDirectory(Path.GetDirectoryName(hub.Exe)); File.Copy(stub, hub.Exe, true);   // Hub "1.29" installed
                    var sd = Shield.Dir("chrome"); Directory.CreateDirectory(sd);
                    File.WriteAllText(Path.Combine(sd, "manifest.json"), "{\"name\":\"Hallow Shield\",\"version\":\"1.0\"}"); File.WriteAllText(Path.Combine(sd, "version.json"), "{\"version\":\"1.0\"}");
                    gh.Release("Hub", "v99.0", AppZip("Hub", stub));
                    ShieldRelease(gh, "1.10");
                    Setup.CheckLatest(); Shield.CheckLatest();
                    var found = Setup.TickUpdates(false);
                    Ok(hub.Ticked && Shield.Ticked && found.Contains("Hallow Hub 99.0") && found.Contains("Hallow Shield 1.10") && found.Count == 2, "1.29: Check for updates ticks Hallow Shield's update too (" + string.Join(", ", found) + ")");
                    hub.Ticked = false; Shield.Ticked = false;
                    found = Setup.TickUpdates(true);
                    Ok(found.Count == 0 && !hub.Ticked && !Shield.Ticked, "1.29: the 6-hour check doesn't tick again what you unticked (same versions)");
                    ShieldRelease(gh, "1.11"); Shield.CheckLatest();
                    found = Setup.TickUpdates(true);
                    Ok(found.Count == 1 && found[0] == "Hallow Shield 1.11" && Shield.Ticked && !hub.Ticked, "1.29: the 6-hour check notices a new Shield on its own and ticks it (Hub stays unticked)");
                    found = Setup.TickUpdates(false);
                    Ok(found.Count == 0 && hub.Ticked, "1.29: Check for updates ticks every update again");
                    var steps = new List<string>();
                    var res = Setup.InstallMany(new[] { hub }, true, p => steps.Add(p));
                    Ok(res.Count == 2 && Shield.Succeeded(res[0]) && res[0].Contains("1.11") && Setup.Succeeded(res[1]) && res[1].Contains("Hallow Hub"), "1.29: Install ticked with Shield - Shield first, then Hub (test run): " + string.Join(" | ", res));
                    Ok(steps.Contains("Installing Hallow Shield (1 of 2)...") && steps.Contains("Installing Hallow Hub (2 of 2)..."), "1.29: the progress counts Shield in");
                    Ok(Setup.Show(Shield.InstalledVersion("chrome")) == "1.0" && gh.Hits.Count(h => h.StartsWith("/dl/")) == 2, "1.29: test run - the Shield folder isn't replaced (still " + Setup.Show(Shield.InstalledVersion("chrome")) + "); two downloads from the stand-in (" + gh.Hits.Count(h => h.StartsWith("/dl/")) + ")");
                    Ok(!gh.Hits.Any(h => !h.StartsWith("/repos/Dom428/hallow-") && !h.StartsWith("/dl/")), "1.29: only the family's release addresses were asked for");
                }
                finally
                {
                    Setup.Noticed.Clear(); foreach (var a in Setup.Apps) { a.Ticked = false; a.Latest = null; } Shield.Ticked = false; Shield.Latest = null;
                    foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                }
            }
        }
        // a Shield release on the stand-in: hallow-shield-chrome-<v>.zip with a manifest.json that names Hallow Shield
        static void ShieldRelease(FakeGitHub gh, string v)
        {
            byte[] zip;
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    using (var w = new StreamWriter(z.CreateEntry("manifest.json").Open())) w.Write("{\"name\":\"Hallow Shield\",\"version\":\"" + v + "\"}");
                    using (var w = new StreamWriter(z.CreateEntry("version.json").Open())) w.Write("{\"version\":\"" + v + "\"}");
                }
                zip = ms.ToArray();
            }
            string digest; using (var h = SHA256.Create()) digest = "sha256:" + BitConverter.ToString(h.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
            var dl = "/dl/shield/hallow-shield-chrome-" + v + ".zip";
            var rel = new Dictionary<string, object> { { "tag_name", "v" + v }, { "assets", new object[] { new Dictionary<string, object> { { "name", "hallow-shield-chrome-" + v + ".zip" }, { "digest", digest }, { "browser_download_url", gh.Url + dl } } } } };
            lock (gh.Json) { gh.Json["/repos/Dom428/hallow-shield/releases/latest"] = new JavaScriptSerializer().Serialize(rel); gh.Files[dl] = zip; }
        }
    }
}
