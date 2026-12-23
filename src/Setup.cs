// Hallow Setup - what's installed, what's newest, and installing / updating the Hallow apps (no window code).
// Nothing is downloaded until you click Install or Update. Every download is checked against the SHA-256 that GitHub
// reports for it, then the app's own installer runs as you (never as admin). Hallow Toolkit's installer needs admin,
// so Setup only starts it and Windows asks you (UAC).
// Developer test overrides (never set them for real use): HALLOW_SETUP_API (a stand-in for api.github.com),
// HALLOW_SETUP_LOCAL (stand-in for %LOCALAPPDATA%), HALLOW_SETUP_TOOLKIT (Toolkit folder), HALLOW_SETUP_RUNKEY
// (an HKCU key instead of ...\Run), HALLOW_SETUP_DRYRUN=1 (check and unpack, but don't run the installer).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace HallowSetup
{
    public class HallowApp
    {
        public string Name, Icon, Desc;
        public bool IsToolkit { get { return Name == "Toolkit"; } }
        // v1.11: Hallow Browser runs only while its window is open - no tray, no Start with Windows
        // v1.21: Hallow Files too (a windowed file manager - no tray icon, no Start with Windows anywhere)
        // v1.22: Hallow Paint, Hallow Notes and Hallow Uninstall too (windowed apps that start with their window; Hallow Net has a tray and starts with --tray)
        // v1.23: Hallow Doctor and Hallow Fonts too (normal windows, no tray icon); Hallow Updates, Switch and Clock start with "--tray"
        // v1.27: Hallow NAS and Hallow Printer are tray apps too ("--tray"; their own uninstallers remove the "HallowNAS" / "HallowPrinter" Run value)
        // v1.28: Hallow Messages is a tray app ("--tray", the "HallowMessages" value its own Settings switch writes); (until v1.28.1) Hallow Calculator was a
        // window - it has no Start with Windows of its own, and "--tray" shows nothing unless its hotkey or close-to-tray is on (both off by default)
        public bool NoTray { get { return Name == "Browser" || Name == "Files" || Name == "Paint" || Name == "Notes" || Name == "Uninstall" || Name == "Doctor" || Name == "Fonts"; } }   // v1.28.1: Calculator 1.1 has Start with Windows ("--tray", the HallowCalculator value; --tray always shows its tray icon)
        public string Title { get { return "Hallow " + Name; } }
        public string Repo { get { return "Dom428/hallow-" + Name.ToLowerInvariant(); } }
        public bool Ticked;   // v1.1: picked for "Install ticked"
        // v1.26: "Start it in the tray with Windows" - offered before installing Hallow Updates (off by default); applied once it's installed
        public bool OffersStartAtInstall { get { return Name == "Updates"; } }
        public bool CanStartWithWindows { get { return !IsToolkit && !NoTray; } }
        public bool StartAfterInstall;
        public string Exe { get { return IsToolkit ? Path.Combine(Setup.ToolkitDir, "HallowToolkit.ps1") : Path.Combine(Setup.Local, "Programs", "Hallow " + Name, "Hallow" + Name + ".exe"); } }
        public bool Installed { get { return File.Exists(Exe); } }
        public Version InstalledVersion
        {
            get
            {
                try
                {
                    if (!Installed) return null;
                    if (IsToolkit) { var m = Regex.Match(File.ReadAllText(Path.Combine(Setup.ToolkitDir, "HallowCore.ps1")), "AppVersion = '([^']+)'"); return m.Success ? Setup.Ver(m.Groups[1].Value) : null; }
                    return Setup.Ver(FileVersionInfo.GetVersionInfo(Exe).FileVersion);
                }
                catch { return null; }
            }
        }
        public Version Latest;          // from GitHub (null until checked)
        // v1.29: the newest version this Setup was made with (Setup.Apps); used only while GitHub hasn't answered
        public string Known;
        public Version KnownVersion { get { return Setup.Ver(Known); } }
        public Version NewestKnown { get { return Latest ?? KnownVersion; } }
        public bool KnownNewer { get { var v = InstalledVersion; var k = KnownVersion; return Latest == null && v != null && k != null && k > v; } }
        public bool Running { get { return !IsToolkit && Uninstaller.Processes(this).Length > 0; } }   // v1.3: only copies running from the installed exe
        public bool UpdateAvailable { get { var v = InstalledVersion; return v != null && Latest != null && Latest > v; } }

        // Start with Windows: the app's own HKCU Run value "Hallow<App>" = "<exe>" --tray (what its own Settings switch writes)
        public bool StartsWithWindows
        {
            get { try { using (var k = Registry.CurrentUser.OpenSubKey(Setup.RunKey)) { var v = k == null ? null : k.GetValue("Hallow" + Name) as string; return v != null; } } catch { return false; } }
        }
        public void SetStartWithWindows(bool on)
        {
            if (IsToolkit || NoTray) return;   // v1.21: never for a windowed app (Browser, Files; v1.22: Paint, Notes, Uninstall; v1.23: Doctor, Fonts)
            using (var k = Registry.CurrentUser.CreateSubKey(Setup.RunKey))
            {
                if (on) k.SetValue("Hallow" + Name, "\"" + Exe + "\" --tray"); else k.DeleteValue("Hallow" + Name, false);
            }
        }
    }

    // v1.18: a family part that isn't a Windows app (a NAS server, a phone app)
    public class FamilyPart
    {
        public string Name, Icon, Desc, Kind;
        public string Title { get { return "Hallow " + Name; } }
        public string Repo { get { return "Dom428/hallow-" + Name.ToLowerInvariant(); } }
        public string Url { get { return "https://github.com/" + Repo; } }
        public Version Latest;
    }

    public static class Setup
    {
        // v1.29: Known = the newest version of each app this Setup was made with, read from its repo (the tests fail when a repo on this PC is
        // newer, so the list can't fall behind). Shown when GitHub can't be reached; GitHub's own release always wins once it answers.
        public static readonly List<HallowApp> Apps = new List<HallowApp> {
            new HallowApp { Name = "Mixer",   Icon = "sliders",       Known = "3.31",   Desc = "Per-app volume: game, chat, music and media faders, your mic, presets and Hush" },
            new HallowApp { Name = "Hub",     Icon = "gamepad",       Known = "2.43",   Desc = "All your games in one place, with playtime, presets and game sessions" },
            new HallowApp { Name = "Vault",   Icon = "vault",         Known = "1.18",   Desc = "Backs up your game saves when a game closes, before Steam updates it and once a day" },
            new HallowApp { Name = "Overlay", Icon = "display",       Known = "1.27",   Desc = "A see-through stats panel over your games: FPS, temperatures, ping - anti-cheat safe" },
            new HallowApp { Name = "Remote",  Icon = "mobile-screen", Known = "1.43",   Desc = "Your phone as a remote for the Hallow apps - and the link Photos and Messages use" },
            new HallowApp { Name = "Clips",   Icon = "film",          Known = "1.18",   Desc = "Instant replay: save the last moments of your game as an MP4" },
            new HallowApp { Name = "Keys",    Icon = "key",           Known = "2.33",   Desc = "Your passwords on your PC: an encrypted vault with autofill, 2FA codes and an SSH agent" },
            new HallowApp { Name = "Assist",  Icon = "hand-holding-heart", Known = "1.16",   Desc = "Remote help for family through your own relay, with their OK - sound, recording, unattended" },
            new HallowApp { Name = "Guard",   Icon = "shield-halved", Known = "1.13",   Desc = "A friendly safety center on top of Microsoft Defender (not an antivirus of its own)" },
            new HallowApp { Name = "Tasks",   Icon = "gauge-high",    Known = "1.9",    Desc = "A better Task Manager: apps grouped, what's slowing your game, live graphs (no admin)" },
            new HallowApp { Name = "Browser", Icon = "globe",         Known = "1.31",   Desc = "A fast browser for gamers, with Hallow Shield built in and Keys autofill" },
            new HallowApp { Name = "VPN",     Icon = "globe",         Known = "1.7.2",  Desc = "Your NordVPN account on Windows' own VPN client: game-aware, split tunnel, kill switch" },
            new HallowApp { Name = "Torrents", Icon = "magnet",       Known = "1.18",   Desc = "A torrent client that only runs over your VPN, with every download scanned" },
            new HallowApp { Name = "Financials", Icon = "wallet",     Known = "1.5",    Desc = "Private money tracking in an encrypted vault: budgets, bills, statements - never moves money" },
            new HallowApp { Name = "Home",    Icon = "house",         Known = "1.4",    Desc = "Your pet feeder, cameras and lock through your own Home Assistant, with smarter alerts" },
            new HallowApp { Name = "Email",   Icon = "envelope",      Known = "2.3",    Desc = "A private email client: all your accounts in one inbox, trackers and phishing blocked" },
            new HallowApp { Name = "Gear",    Icon = "battery-three-quarters", Known = "1.6", Desc = "Battery and charging for your Logitech and Bluetooth gear, with time left" },
            new HallowApp { Name = "Capture", Icon = "camera",        Known = "1.6",    Desc = "Screenshots and screen recordings with an editor, OCR and a private clipboard history" },   // v1.19
            new HallowApp { Name = "Display", Icon = "display",       Known = "1.7",    Desc = "Brightness for every monitor, per-game resolution / refresh / HDR, layouts, night mode" },   // v1.19
            new HallowApp { Name = "Find",    Icon = "magnifying-glass", Known = "1.6", Desc = "Instant search for every file, app and setting as you type - nothing leaves the PC" },   // v1.20
            new HallowApp { Name = "Files",   Icon = "folder-open",   Known = "1.11",   Desc = "A faster file manager: tabs, dual pane, previews, folder sizes and search inside files" },   // v1.21
            new HallowApp { Name = "Net",     Icon = "gauge-high",    Known = "1.5",    Desc = "Apps online, ping to the game's server and a Wi-Fi vs internet check - no admin" },   // v1.22
            new HallowApp { Name = "Paint",   Icon = "tool-brush",    Known = "1.5",    Desc = "A better Paint: layers, real brushes, text and adjustments" },   // v1.22
            new HallowApp { Name = "Notes",   Icon = "file-lines",    Known = "1.5",    Desc = "A fast text and code editor: tabs, highlighting, find in files, compare" },   // v1.22
            new HallowApp { Name = "Uninstall", Icon = "broom",       Known = "1.5",    Desc = "Removes apps completely, leftovers included, and shows what starts with Windows" },   // v1.22
            new HallowApp { Name = "Doctor",  Icon = "stethoscope",   Known = "1.5",    Desc = "A crash and PC-health checkup in plain words: blue screens explained, stability history" },   // v1.23
            new HallowApp { Name = "Updates", Icon = "arrows-rotate", Known = "1.3.2",  Desc = "Every app update in one place through Windows' own app installer - never during a game" },   // v1.23
            new HallowApp { Name = "Switch",  Icon = "window-restore", Known = "1.5",   Desc = "A better Alt+Tab with live previews and search - Alt+` (Replace Alt+Tab is off by default)" },   // v1.23
            new HallowApp { Name = "Clock",   Icon = "clock",         Known = "1.6",    Desc = "Timers, alarms, a stopwatch, world clocks and a sleep timer that work around your games" },   // v1.23
            new HallowApp { Name = "Fonts",   Icon = "font",          Known = "1.4",    Desc = "A better font manager: previews, compare, sets, install just for you (no admin)" },   // v1.23
            new HallowApp { Name = "Photos",  Icon = "images",        Known = "1.3",    Desc = "Private photo backup from your phone to this PC and NAS through Hallow Remote, hearts too" },   // v1.25
            new HallowApp { Name = "NAS",     Icon = "server",        Known = "1.4",    Desc = "Your NAS's health and its Hallow services updated (asks first) - with Hallow NAS for Android" },   // v1.27
            new HallowApp { Name = "Printer", Icon = "print",         Known = "1.5",    Desc = "Your printers without the maker's app or an account: ink, the queue, scanning to PDF" },   // v1.27
            new HallowApp { Name = "Messages", Icon = "comment",      Known = "1.7",    Desc = "Your phone's texts and calls on this PC - needs Hallow Remote 1.31 (Remote for Android 1.8)" },   // v1.28
            new HallowApp { Name = "Calculator", Icon = "calculator", Known = "1.4",    Desc = "An exact calculator that understands \"12% of 84\": programmer, units, gamer tools, mini window" },   // v1.28
            new HallowApp { Name = "Toolkit", Icon = "bolt",          Known = "5.22",   Desc = "PC tune-up and clean-up tools, every Hallow app on one tab, find a tool (installs as admin)" },
        };

        // v1.18: the family parts that aren't Windows apps - listed (window, --list) so the catalogue is complete, never installed here
        public static readonly List<FamilyPart> Others = new List<FamilyPart> {
            new FamilyPart { Name = "Places", Icon = "location-dot", Kind = "server", Desc = "Private family location sharing on your own server (on your NAS - see its NAS-DEPLOY.md), with a phone app." },
            new FamilyPart { Name = "Authenticator", Icon = "lock", Kind = "phone", Desc = "Your 2FA codes on your phone: a web app Hallow Remote 1.19+ puts on it (Home > Authenticator)." },
        };
        // v1.24: the window shows the catalogue in sections (only the window - Apps keeps its order for installs and --list).
        // Hallow Shield goes in "Privacy & security"; an app missing here shows under "More".
        public static readonly string[] Sections = { "Gaming", "Everyday", "Privacy & security", "Home & life", "PC care" };
        static readonly Dictionary<string, string> SectionOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "Hub", "Gaming" }, { "Overlay", "Gaming" }, { "Clips", "Gaming" }, { "Vault", "Gaming" }, { "Mixer", "Gaming" }, { "Remote", "Gaming" }, { "Gear", "Gaming" },
            { "Browser", "Everyday" }, { "Files", "Everyday" }, { "Find", "Everyday" }, { "Notes", "Everyday" }, { "Paint", "Everyday" }, { "Capture", "Everyday" },
            { "Switch", "Everyday" }, { "Clock", "Everyday" }, { "Fonts", "Everyday" }, { "Email", "Everyday" }, { "Torrents", "Everyday" }, { "Printer", "Everyday" }, { "Calculator", "Everyday" },   // v1.27: Printer (v1.28: Calculator)
            { "Keys", "Privacy & security" }, { "Guard", "Privacy & security" }, { "VPN", "Privacy & security" }, { "Shield", "Privacy & security" },
            { "Home", "Home & life" }, { "Financials", "Home & life" }, { "Assist", "Home & life" }, { "Photos", "Home & life" }, { "NAS", "Home & life" }, { "Messages", "Home & life" },   // v1.25: Photos (v1.27: NAS, v1.28: Messages - with Photos, the other app your phone reaches through Hallow Remote)
            { "Tasks", "PC care" }, { "Net", "PC care" }, { "Display", "PC care" }, { "Doctor", "PC care" }, { "Updates", "PC care" }, { "Uninstall", "PC care" }, { "Toolkit", "PC care" },
        };
        public static string Section(string name) { string s; return name != null && SectionOf.TryGetValue(name, out s) ? s : "More"; }

        // v1.24: Open - starts the installed app (its exe; Hallow Toolkit: its own Start menu / Desktop shortcut, since it starts as admin).
        // Test mode never starts anything.
        public static string OpenTarget(HallowApp a)
        {
            if (a == null || !a.Installed) return null;
            return a.IsToolkit ? Uninstaller.Shortcuts(a).FirstOrDefault(File.Exists) : a.Exe;
        }
        public static string Open(HallowApp a)
        {
            if (a == null || !a.Installed) return (a == null ? "That app" : a.Title) + " isn't installed.";
            var t = OpenTarget(a);
            if (t == null) return "Open Hallow Toolkit from its Desktop or Start menu shortcut.";
            if (TestMode) return "Test run - would open " + Path.GetFileName(t) + ".";
            Process.Start(new ProcessStartInfo(t) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(t) });
            return "Opening " + a.Title + "...";
        }

        // v1.18: an app or part by name for the command line: "Hub", "hub", "Hallow Hub", "HallowHub" all work
        public static string Norm(string name)
        {
            var n = (name ?? "").Trim().Trim('"').Replace(" ", "");
            if (n.StartsWith("Hallow", StringComparison.OrdinalIgnoreCase) && n.Length > 6) n = n.Substring(6);
            return n.ToLowerInvariant();
        }
        public static HallowApp Find(string name) { var n = Norm(name); return n.Length == 0 ? null : Apps.FirstOrDefault(a => a.Name.ToLowerInvariant() == n); }
        public static FamilyPart FindOther(string name) { var n = Norm(name); return n.Length == 0 ? null : Others.FirstOrDefault(a => a.Name.ToLowerInvariant() == n); }
        // v1.18: downloads only ever come from the family's own GitHub releases (https://github.com/<repo>/releases/download/...);
        // the developer test stand-in (HALLOW_SETUP_API) may serve its own files from the same address
        public static bool AllowedDownload(string url, string repo)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(repo)) return false;
            if (url.StartsWith("https://github.com/" + repo + "/releases/download/", StringComparison.OrdinalIgnoreCase) && !url.Contains("..")) return true;
            return TestMode && url.StartsWith(Api + "/", StringComparison.OrdinalIgnoreCase);
        }

        static string Env(string n) { var v = Environment.GetEnvironmentVariable(n); return string.IsNullOrEmpty(v) ? null : v; }
        public static string Api { get { return (Env("HALLOW_SETUP_API") ?? "https://api.github.com").TrimEnd('/'); } }
        public static string Local { get { return Env("HALLOW_SETUP_LOCAL") ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }
        public static string ToolkitDir { get { return Env("HALLOW_SETUP_TOOLKIT") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "HallowToolkit"); } }
        public static string RunKey { get { return Env("HALLOW_SETUP_RUNKEY") ?? @"Software\Microsoft\Windows\CurrentVersion\Run"; } }
        public static bool DryRun { get { return Env("HALLOW_SETUP_DRYRUN") == "1"; } }
        public static bool TestMode { get { return Env("HALLOW_SETUP_API") != null; } }

        // "v3.12", "3.12.0.0" -> 3.12.0.0, so tags and file versions compare
        public static Version Ver(string text)
        {
            var m = Regex.Match(text ?? "", @"\d+(\.\d+){0,3}"); if (!m.Success) return null;
            var p = m.Value.Split('.').ToList(); while (p.Count < 4) p.Add("0");
            try { return new Version(string.Join(".", p)); } catch { return null; }
        }
        public static string Show(Version v)
        {
            if (v == null) return "-";
            var s = v.Major + "." + v.Minor; if (v.Build > 0 || v.Revision > 0) s += "." + v.Build; if (v.Revision > 0) s += "." + v.Revision; return s;
        }

        static readonly JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        static Dictionary<string, object> LatestRelease(HallowApp a) { return LatestReleaseOf(a.Repo); }
        // v1.6: also used for Hallow Shield (Shield.cs)
        public static Dictionary<string, object> LatestReleaseOf(string repo)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(Api + "/repos/" + repo + "/releases/latest");
            req.UserAgent = "HallowSetup"; req.Accept = "application/vnd.github+json"; req.Timeout = 15000;
            using (var r = req.GetResponse()) using (var rd = new StreamReader(r.GetResponseStream())) return js.Deserialize<Dictionary<string, object>>(rd.ReadToEnd());
        }
        // newest release of each app (only the release info, nothing is downloaded); failures leave Latest as it was
        public static void CheckLatest()
        {
            foreach (var a in Apps)
                try { var r = LatestRelease(a); object t; if (r.TryGetValue("tag_name", out t)) a.Latest = Ver(t as string); } catch { }
        }

        // v1.18: the newest release of the parts that aren't Windows apps (shown only)
        public static void CheckOthers() { foreach (var o in Others) try { var r = LatestReleaseOf(o.Repo); object t; if (r.TryGetValue("tag_name", out t)) o.Latest = Ver(t as string); } catch { } }
        // ---- install / update: download, check the SHA-256 GitHub gives for the zip, unpack, run the app's installer as you.
        // Returns a sentence for the window. progress gets short steps.
        public static string Install(HallowApp a, Action<string> progress)
        {
            Dictionary<string, object> rel;
            try { rel = LatestRelease(a); } catch (Exception e) { return "Couldn't reach GitHub: " + e.Message; }
            object o; var assets = rel.TryGetValue("assets", out o) ? o as System.Collections.ArrayList : null;
            var asset = assets == null ? null : assets.OfType<Dictionary<string, object>>().FirstOrDefault(x => (x.ContainsKey("name") ? x["name"] as string ?? "" : "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (asset == null) return "The latest " + a.Title + " release has no download.";
            var digest = asset.ContainsKey("digest") ? asset["digest"] as string ?? "" : "";
            var sha = digest.StartsWith("sha256:") ? digest.Substring(7) : "";
            if (!Regex.IsMatch(sha, "^[0-9a-fA-F]{64}$")) return "GitHub didn't give a checksum for the " + a.Title + " download - not installed.";
            var url = asset.ContainsKey("browser_download_url") ? asset["browser_download_url"] as string : null;
            if (url == null) return "The latest " + a.Title + " release has no download link.";
            if (!AllowedDownload(url, a.Repo)) return "The " + a.Title + " download isn't from its own GitHub releases - not installed.";   // v1.18
            var tmp = Path.Combine(Path.GetTempPath(), "hallow-setup-" + a.Name.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmp); var zip = Path.Combine(tmp, "download.zip");
            bool keep = false;
            try
            {
                progress("Downloading " + a.Title + "...");
                try { using (var wc = new WebClient()) { wc.Headers["User-Agent"] = "HallowSetup"; wc.DownloadFile(url, zip); } }
                catch (Exception e) { return "Download failed: " + e.Message; }
                progress("Checking the download...");
                string got; using (var s = File.OpenRead(zip)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
                if (!string.Equals(got, sha, StringComparison.OrdinalIgnoreCase)) return "The download doesn't match GitHub's checksum - " + a.Title + " not installed.";
                progress("Unpacking...");
                var x = Path.Combine(tmp, "x");
                try { ZipFile.ExtractToDirectory(zip, x); } catch (Exception e) { return "Couldn't unpack the download: " + e.Message; }
                var ver = rel.ContainsKey("tag_name") ? Show(Ver(rel["tag_name"] as string)) : "";
                if (a.IsToolkit)
                {
                    // Hallow Toolkit installs as admin: start its own INSTALL.bat and Windows asks you (UAC)
                    var bat = Directory.GetFiles(x, "INSTALL.bat", SearchOption.AllDirectories).FirstOrDefault();
                    if (bat == null) return "The " + a.Title + " download has no installer.";
                    if (DryRun) return "Checked and unpacked " + a.Title + " " + ver + " - test run, would start " + Path.GetFileName(bat) + " as admin.";
                    try { Process.Start(new ProcessStartInfo(bat) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(bat) }); }
                    catch (System.ComponentModel.Win32Exception e) { if (e.NativeErrorCode == 1223) return "Cancelled - Hallow Toolkit needs your OK to install."; throw; }
                    keep = true;   // the installer still needs its files
                    return "Hallow Toolkit's installer is running - finish it in its window.";
                }
                var inst = Directory.GetFiles(x, "Install.ps1", SearchOption.AllDirectories).FirstOrDefault();
                if (inst == null) return "The " + a.Title + " download has no installer.";
                if (DryRun) return "Checked and unpacked " + a.Title + " " + ver + " - test run, would run " + inst.Substring(x.Length + 1) + ".";
                progress("Installing " + a.Title + "...");
                var args = "-NoProfile -ExecutionPolicy Bypass -File \"" + inst + "\"";
                if (Elevated())
                {
                    // never pass admin rights on: Explorer starts the installer as you
                    var cmd = Path.Combine(tmp, "install.cmd");
                    File.WriteAllText(cmd, "@echo off\r\ntitle " + a.Title + " - installing\r\npowershell " + args + "\r\n", Encoding.ASCII);
                    Process.Start("explorer.exe", "\"" + cmd + "\""); keep = true;
                    return a.Title + "'s installer is running.";
                }
                var p = Process.Start(new ProcessStartInfo("powershell.exe", args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(inst) });
                if (!p.WaitForExit(5 * 60 * 1000)) return a.Title + "'s installer is still running.";
                return p.ExitCode == 0 ? a.Title + " " + ver + " is installed." : a.Title + "'s installer stopped with an error (code " + p.ExitCode + ").";
            }
            finally { if (!keep) try { Directory.Delete(tmp, true); } catch { } }
        }
        // v1.26: Install, then - when the user asked for it before installing (the window's tick box or --start-with-windows) - the app's
        // Start with Windows value ("Hallow<App>" = "<exe>" --tray, what its own Settings switch writes). Only after a successful install.
        public static string InstallAndStart(HallowApp a, Action<string> progress)
        {
            var msg = Install(a, progress);
            return Succeeded(msg) ? AfterInstall(a, msg) : msg;
        }
        public static string AfterInstall(HallowApp a, string msg)
        {
            if (a == null || !a.StartAfterInstall || !a.CanStartWithWindows) return msg;
            if (!a.Installed && !DryRun) return msg;
            try { a.SetStartWithWindows(true); a.StartAfterInstall = false; return msg + " It starts in the tray with Windows."; }
            catch (Exception e) { return msg + " Start with Windows wasn't turned on: " + e.Message; }
        }
        // v1.18: did Install() work? ("... not installed." also contains "installed" - the window used to show those in green)
        public static bool Succeeded(string msg)
        {
            if (msg == null) return false;
            foreach (var tail in new[] { " It starts in the tray with Windows.", " Start with Windows wasn't turned on:" }) { int i = msg.IndexOf(tail); if (i > 0) msg = msg.Substring(0, i); }   // v1.26: AfterInstall's words
            return Succeeded0(msg);
        }
        static bool Succeeded0(string msg) { return msg != null && (msg.EndsWith(" is installed.") || msg.Contains("installer is running") || msg.Contains("'s installer is running") || msg.Contains("test run")); }
        // ---- v1.1: install several apps one after another (Toolkit last, since it asks for admin). One line per app.
        public static List<string> InstallMany(IEnumerable<HallowApp> apps, Action<string> progress) { return InstallMany(apps, false, progress); }
        // v1.29: with Hallow Shield ticked too: its Chrome / Edge / Brave copy goes first (quick, no admin), Toolkit stays last
        public static List<string> InstallMany(IEnumerable<HallowApp> apps, bool shield, Action<string> progress)
        {
            var res = new List<string>(); var list = apps.OrderBy(x => x.IsToolkit ? 1 : 0).ToList(); int total = list.Count + (shield ? 1 : 0);
            if (shield)
            {
                progress("Installing " + Shield.Title + " (1 of " + total + ")...");
                string r; try { r = Shield.Install("chrome", progress); } catch (Exception e) { r = Shield.Title + ": install failed - " + e.Message; }
                res.Add(r);
            }
            foreach (var a in list)
            {
                progress("Installing " + a.Title + " (" + (res.Count + 1) + " of " + total + ")...");
                string r; try { r = InstallAndStart(a, progress); } catch (Exception e) { r = a.Title + ": install failed - " + e.Message; }
                res.Add(r);
            }
            return res;
        }
        // v1.29: the order Install ticked goes in (names): Shield first when ticked, the apps as listed, Toolkit last
        public static List<string> TickedOrder(IEnumerable<HallowApp> apps, bool shield)
        {
            var r = new List<string>(); if (shield) r.Add("Shield");
            r.AddRange(apps.OrderBy(x => x.IsToolkit ? 1 : 0).Select(x => x.Name)); return r;
        }
        // v1.29: tick every app with an update for Install ticked - and Hallow Shield when its Chrome copy has one. Returns what's newly
        // out ("Hallow Shield 1.10"), each named once per version. onlyNew (the check every few hours): only newly found updates are
        // ticked, so one you unticked stays unticked until a newer version comes out.
        public static readonly HashSet<string> Noticed = new HashSet<string>();
        public static List<string> TickUpdates(bool onlyNew)
        {
            var r = new List<string>();
            foreach (var a in Apps.Where(x => x.UpdateAvailable))
            {
                var key = a.Title + " " + Show(a.Latest); bool isNew = Noticed.Add(key);
                if (isNew) r.Add(key);
                if (isNew || !onlyNew) a.Ticked = true;
            }
            if (Shield.UpdateAvailable("chrome"))
            {
                var key = Shield.Title + " " + Show(Shield.Latest); bool isNew = Noticed.Add(key);
                if (isNew) r.Add(key);
                if (isNew || !onlyNew) Shield.Ticked = true;
            }
            return r;
        }
        // v1.29: while the window stays open, GitHub is asked again every 6 hours (nothing is downloaded); a clock set back counts as due
        public static readonly TimeSpan RecheckEvery = TimeSpan.FromHours(6);
        public static string NewlyOutText(List<string> found)
        {
            if (found == null || found.Count == 0) return "";
            return "New: " + string.Join(", ", found) + (found.Count == 1 ? " is" : " are") + " out - ticked for Install ticked.";
        }
        public static bool RecheckDue(DateTime last, DateTime now) { return now < last || now - last >= RecheckEvery; }
        // v1.29: when GitHub can't be reached - how many installed apps (and Shield) are older than the versions this Setup knows
        public static List<string> OlderThanKnown()
        {
            var r = Apps.Where(x => x.KnownNewer).Select(x => x.Title + " " + x.Known).ToList();
            if (Shield.KnownNewer) r.Add(Shield.Title + " " + Shield.Known);
            return r;
        }

        // ---- v1.1: Hallow Setup updates itself (same checks: GitHub's SHA-256 must match). The new exe replaces this one
        // after this copy closes, then opens.
        public static Version Current { get { return typeof(Setup).Assembly.GetName().Version; } }
        public static HallowApp Self = new HallowApp { Name = "Setup", Icon = "download", Desc = "" };
        public static bool SelfNewer() { return Self.Latest != null && Self.Latest > new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build), 0); }
        public static void CheckSelf() { try { var r = LatestRelease(Self); object t; if (r.TryGetValue("tag_name", out t)) Self.Latest = Ver(t as string); } catch { } }
        // returns an error, or null once the swap is under way (the caller then closes)
        public static string UpdateSelf(Action<string> progress)
        {
            Dictionary<string, object> rel;
            try { rel = LatestRelease(Self); } catch (Exception e) { return "Couldn't reach GitHub: " + e.Message; }
            object o; var assets = rel.TryGetValue("assets", out o) ? o as System.Collections.ArrayList : null;
            var asset = assets == null ? null : assets.OfType<Dictionary<string, object>>().FirstOrDefault(x => (x.ContainsKey("name") ? x["name"] as string ?? "" : "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (asset == null) return "The latest Hallow Setup release has no download.";
            var digest = asset.ContainsKey("digest") ? asset["digest"] as string ?? "" : ""; var sha = digest.StartsWith("sha256:") ? digest.Substring(7) : "";
            if (!Regex.IsMatch(sha, "^[0-9a-fA-F]{64}$")) return "GitHub didn't give a checksum for the Hallow Setup download - not updated.";
            var tmp = Path.Combine(Path.GetTempPath(), "hallow-setup-self-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
            var zip = Path.Combine(tmp, "download.zip");
            if (!AllowedDownload(asset.ContainsKey("browser_download_url") ? asset["browser_download_url"] as string : null, Self.Repo)) { try { Directory.Delete(tmp, true); } catch { } return "The Hallow Setup download isn't from its own GitHub releases - not updated."; }
            progress("Downloading Hallow Setup...");
            try { using (var wc = new WebClient()) { wc.Headers["User-Agent"] = "HallowSetup"; wc.DownloadFile(asset["browser_download_url"] as string, zip); } }
            catch (Exception e) { try { Directory.Delete(tmp, true); } catch { } return "Download failed: " + e.Message; }
            string got; using (var s = File.OpenRead(zip)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
            if (!string.Equals(got, sha, StringComparison.OrdinalIgnoreCase)) { try { Directory.Delete(tmp, true); } catch { } return "The download doesn't match GitHub's checksum - not updated."; }
            var xdir = Path.Combine(tmp, "x"); ZipFile.ExtractToDirectory(zip, xdir);
            var exe = Directory.GetFiles(xdir, "HallowSetup.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null) return "The download has no HallowSetup.exe.";
            var me = Process.GetCurrentProcess().MainModule.FileName;
            var cmd = Path.Combine(tmp, "swap.cmd");
            File.WriteAllText(cmd, "@echo off\r\n" +
                ":wait\r\ntasklist /fi \"PID eq " + Process.GetCurrentProcess().Id + "\" | find \"" + Process.GetCurrentProcess().Id + "\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                "copy /y \"" + exe + "\" \"" + me + "\" >nul\r\nstart \"\" \"" + me + "\"\r\n", Encoding.ASCII);
            if (DryRun) { try { Directory.Delete(tmp, true); } catch { } return "TEST: checked and unpacked Hallow Setup " + Show(Ver(rel["tag_name"] as string)) + " - would replace " + Path.GetFileName(me) + "."; }
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true });
            return null;
        }

        public static bool Elevated() { try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }

        // the shared Hallow accent (%APPDATA%\Hallow\theme.json), or null
        public static string Accent()
        {
            try
            {
                var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Hallow\theme.json"); if (!File.Exists(f)) return null;
                var d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); object a;
                var s = d != null && d.TryGetValue("accent", out a) ? a as string : null;
                return s != null && Regex.IsMatch(s, "^#[0-9A-Fa-f]{6}$") ? s.ToUpperInvariant() : null;
            }
            catch { return null; }
        }
    }
}
