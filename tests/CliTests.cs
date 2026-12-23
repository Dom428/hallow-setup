// Hallow Setup 1.18 tests: the command line (--list / --install / --update), the catalogue, where downloads may come from, and the
// window at 1366x768. Every install runs against a local stand-in for GitHub (a tiny HTTP server on 127.0.0.1) and a temp folder
// for %LOCALAPPDATA% - never GitHub, never the real Programs folder.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace HallowSetup.Tests
{
    public static partial class Run
    {
        // ---- a stand-in for api.github.com and its downloads
        class FakeGitHub : IDisposable
        {
            readonly TcpListener l; public readonly int Port; public readonly string Url; volatile bool stop;
            public readonly Dictionary<string, string> Json = new Dictionary<string, string>();     // path -> JSON
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();    // path -> bytes
            public readonly List<string> Hits = new List<string>();
            public FakeGitHub()
            {
                l = new TcpListener(IPAddress.Loopback, 0); l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port; Url = "http://127.0.0.1:" + Port;
                new Thread(Loop) { IsBackground = true }.Start();
            }
            void Loop()
            {
                while (!stop)
                {
                    TcpClient c; try { c = l.AcceptTcpClient(); } catch { return; }
                    new Thread(() => Serve(c)) { IsBackground = true }.Start();
                }
            }
            void Serve(TcpClient c)
            {
                using (c)
                {
                    try
                    {
                        var s = c.GetStream(); var buf = new List<byte>(); var b = new byte[1];
                        while (s.Read(b, 0, 1) == 1) { buf.Add(b[0]); var n = buf.Count; if (n >= 4 && buf[n - 4] == 13 && buf[n - 3] == 10 && buf[n - 2] == 13 && buf[n - 1] == 10) break; }
                        var line = Encoding.ASCII.GetString(buf.ToArray()).Split('\r')[0]; var path = line.Split(' ').Length > 1 ? line.Split(' ')[1] : "/";
                        lock (Hits) Hits.Add(path);
                        byte[] body; string type = "application/json"; int code = 200;
                        string js; byte[] f;
                        lock (Json) { Json.TryGetValue(path, out js); Files.TryGetValue(path, out f); }
                        if (js != null) body = Encoding.UTF8.GetBytes(js);
                        else if (f != null) { body = f; type = "application/zip"; }
                        else { code = 404; body = Encoding.UTF8.GetBytes("{\"message\":\"Not Found\"}"); }
                        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + (code == 200 ? " OK" : " Not Found") + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                        s.Write(head, 0, head.Length); s.Write(body, 0, body.Length); s.Flush();
                    }
                    catch { }
                }
            }
            public void Dispose() { stop = true; try { l.Stop(); } catch { } }
            // a release of <app> with one zip asset; digest = the real SHA-256 unless given; url = the stand-in's own address unless given
            public void Release(string app, string tag, byte[] zip, string digest = null, string url = null)
            {
                var dl = "/dl/" + app + "/Hallow." + app + ".zip";
                if (digest == null) using (var h = SHA256.Create()) digest = "sha256:" + BitConverter.ToString(h.ComputeHash(zip)).Replace("-", "").ToLowerInvariant();
                var rel = new Dictionary<string, object> { { "tag_name", tag }, { "assets", new object[] { new Dictionary<string, object> { { "name", "Hallow." + app + ".zip" }, { "digest", digest }, { "browser_download_url", url ?? Url + dl } } } } };
                lock (Json) { Json["/repos/Dom428/hallow-" + app.ToLowerInvariant() + "/releases/latest"] = new JavaScriptSerializer().Serialize(rel); Files[dl] = zip; }
            }
        }

        // a stand-in app zip: "Hallow <App>\Install.ps1" copies "Hallow<App>.exe" into the test %LOCALAPPDATA%\Programs\Hallow <App>
        static byte[] AppZip(string app, string exeFrom)
        {
            using (var ms = new MemoryStream())
            {
                using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    var e = z.CreateEntry("Hallow " + app + "/Hallow" + app + ".exe"); using (var w = e.Open()) { var b = File.ReadAllBytes(exeFrom); w.Write(b, 0, b.Length); }
                    var ps = z.CreateEntry("Hallow " + app + "/Install.ps1");
                    using (var w = new StreamWriter(ps.Open()))
                        w.Write("$d = Join-Path $env:HALLOW_SETUP_LOCAL 'Programs\\Hallow " + app + "'\r\nif (-not $env:HALLOW_SETUP_LOCAL) { exit 9 }\r\nNew-Item -ItemType Directory -Force $d | Out-Null\r\nCopy-Item (Join-Path $PSScriptRoot 'Hallow" + app + ".exe') $d -Force\r\n");
                }
                return ms.ToArray();
            }
        }

        static Tuple<int, string> Setup_(string exe, string args, Dictionary<string, string> env, int ms = 60000)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var k in new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_TOOLKIT", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_DRYRUN" }) psi.EnvironmentVariables.Remove(k);
            foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;
            using (var p = Process.Start(psi))
            {
                var o = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(ms)) { try { p.Kill(); } catch { } return Tuple.Create(-1, "timed out"); }
                return Tuple.Create(p.ExitCode, o.Result.Trim());
            }
        }

        // v1.19: Hallow Capture and Hallow Display - in the list with their icons, the uninstall notes, Capture's history wipe
        // (a temp folder only) and Display's restore.json guard. HALLOW_SETUP_APPDATA points at the temp folder while these run.
        static void NewApps119(string tmp)
        {
            var cap = Setup.Find("Capture"); var dis = Setup.Find("hallow display");
            Ok(cap != null && cap.Repo == "Dom428/hallow-capture" && cap.Icon == "camera" && Icons.Get("camera") != null && dis != null && dis.Repo == "Dom428/hallow-display" && dis.Icon == "display" && Icons.Get("display") != null, "1.19: Capture (camera) and Display (display) in the catalogue");
            Ok(Setup.Apps.IndexOf(cap) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && Setup.Apps.IndexOf(dis) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && !cap.NoTray && !dis.NoTray, "1.19: both before Toolkit, both start in the tray");
            foreach (var n in new[] { "capture", "display" })
            {
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\" + n + ".png")); var s = File.Exists(pf) ? File.OpenRead(pf) : null;   // build.ps1 builds every src\icons\*.png into HallowSetup.exe
                bool ok = false; if (s != null) using (s) { var b = new byte[24]; s.Read(b, 0, 24); ok = b[0] == 0x89 && b[1] == (byte)'P' && (b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19]) == 64 && (b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]) == 64; }
                Ok(ok, "1.19: src\\icons\\" + n + ".png is there (64 x 64 PNG like the others)");
            }
            var keep = Environment.GetEnvironmentVariable("HALLOW_SETUP_APPDATA");
            var ad = Path.Combine(tmp, "appdata119"); Directory.CreateDirectory(ad);
            try
            {
                Environment.SetEnvironmentVariable("HALLOW_SETUP_APPDATA", ad);
                Ok(Uninstaller.DataDir(cap) == Path.Combine(ad, "HallowCapture") && Uninstaller.DataDir(dis) == Path.Combine(ad, "HallowDisplay"), "1.19: data folders %APPDATA%\\HallowCapture / HallowDisplay");
                var capNote = Uninstaller.KeptNote(cap);
                Ok(capNote != null && capNote.Contains("clipboard history is deleted") && capNote.Contains("Hallow Captures"), "1.19: Capture's note - history deleted, captures folder stays");
                Directory.CreateDirectory(Uninstaller.DataDir(cap));
                File.WriteAllText(Path.Combine(Uninstaller.DataDir(cap), "settings.json"), "{\"SaveRoot\":\"D:\\\\Shots\",\"Format\":\"png\"}");
                var kept = Uninstaller.KeptFolders(cap);
                Ok(kept != null && kept.Count == 1 && kept[0] == @"D:\Shots" && Uninstaller.KeptNote(cap).Contains(@"D:\Shots"), "1.19: Capture's own save folder is the kept folder");
                File.WriteAllText(Path.Combine(Uninstaller.DataDir(cap), "settings.json"), "{\"SaveRoot\":" + new JavaScriptSerializer().Serialize(Path.Combine(Uninstaller.DataDir(cap), "shots")) + "}");
                Ok(Uninstaller.DataBlocked(cap) != null && Uninstaller.DataBlocked(cap).Contains("captures are inside"), "1.19: captures saved inside the data folder keep it");
                File.Delete(Path.Combine(Uninstaller.DataDir(cap), "settings.json"));
                Ok(Uninstaller.DataBlocked(cap) == null, "1.19: otherwise Capture's settings can go");
                // the history wipe: only history\ index.bin / img-*.bin / *.tmp, for good; anything else is left and counted
                var h = Path.Combine(Uninstaller.DataDir(cap), "history"); Directory.CreateDirectory(h);
                foreach (var f in new[] { "index.bin", "index.bin.tmp", "img-a1.bin", "img-b2.bin" }) File.WriteAllBytes(Path.Combine(h, f), new byte[] { 1, 2, 3 });
                File.WriteAllText(Path.Combine(Uninstaller.DataDir(cap), "settings.json"), "{}");
                Ok(Uninstaller.WipeCaptureHistory(Uninstaller.DataDir(cap)) == 0 && !Directory.Exists(h) && File.Exists(Path.Combine(Uninstaller.DataDir(cap), "settings.json")), "1.19: Capture's history wiped, the folder gone, settings untouched");
                Directory.CreateDirectory(h); File.WriteAllBytes(Path.Combine(h, "index.bin"), new byte[] { 1 }); File.WriteAllText(Path.Combine(h, "notes.txt"), "mine");
                Ok(Uninstaller.WipeCaptureHistory(Uninstaller.DataDir(cap)) == 1 && File.Exists(Path.Combine(h, "notes.txt")) && !File.Exists(Path.Combine(h, "index.bin")), "1.19: an unknown file in history\\ is left and counted");
                var other = Path.Combine(ad, "NotCapture"); Directory.CreateDirectory(Path.Combine(other, "history")); File.WriteAllBytes(Path.Combine(other, "history", "index.bin"), new byte[] { 1 });
                Ok(Uninstaller.WipeCaptureHistory(other) == 0 && File.Exists(Path.Combine(other, "history", "index.bin")) && Uninstaller.WipeCaptureHistory(null) == 0, "1.19: the wipe only ever runs in a HallowCapture folder");
                // Display: put back first, its folder kept while restore.json says a change is still out
                var disNote = Uninstaller.KeptNote(dis);
                Ok(disNote != null && disNote.Contains("put back first") && disNote.Contains("quit"), "1.19: Display's note - display changes put back first");
                Ok(Uninstaller.QuitWaitMs(dis) >= 30000 && Uninstaller.QuitWaitMs(cap) == 15000, "1.19: Display gets 30 s to put things back after quit");
                Directory.CreateDirectory(Uninstaller.DataDir(dis));
                Ok(Uninstaller.DataBlocked(dis) == null, "1.19: Display's settings can go when nothing is waiting");
                File.WriteAllText(Path.Combine(Uninstaller.DataDir(dis), "restore.json"), "{}");
                Ok(Uninstaller.DataBlocked(dis) != null && Uninstaller.DataBlocked(dis).Contains("restore.json"), "1.19: Display's folder stays while restore.json is there");
            }
            finally { Environment.SetEnvironmentVariable("HALLOW_SETUP_APPDATA", keep); }
        }

        // v1.20: Hallow Find - in the list with its icon; uninstall sends "--cmd quit" first and always deletes its file index
        // (%LOCALAPPDATA%\HallowFind) for good, while its settings follow the usual choice. Temp folders only: HALLOW_SETUP_LOCAL and
        // HALLOW_SETUP_APPDATA point into the test folder while this runs.
        static void NewApps120(string tmp)
        {
            var find = Setup.Find("Find");
            Ok(find != null && find.Repo == "Dom428/hallow-find" && find.Icon == "magnifying-glass" && Icons.Get("magnifying-glass") != null && Setup.Find("hallow find") == find, "1.20: Find (magnifying-glass) in the catalogue");
            Ok(Setup.Apps.IndexOf(find) > Setup.Apps.IndexOf(Setup.Find("Display")) && Setup.Apps.IndexOf(find) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && !find.NoTray && !find.IsToolkit, "1.20: after Display, before Toolkit, starts in the tray (--tray)");
            Ok(find.Desc.Contains("nothing leaves the PC"), "1.20: Find's description");
            {
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\find.png")); var s = File.Exists(pf) ? File.OpenRead(pf) : null;
                bool ok = false; if (s != null) using (s) { var b = new byte[24]; s.Read(b, 0, 24); ok = b[0] == 0x89 && b[1] == (byte)'P' && (b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19]) == 64 && (b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]) == 64; }
                Ok(ok, "1.20: src\\icons\\find.png is there (64 x 64 PNG like the others)");
            }
            Ok(Uninstaller.QuitByCmdFirst(find) && !Uninstaller.QuitByCmdFirst(Setup.Find("Display")) && !Uninstaller.QuitByCmdFirst(Setup.Find("Hub")) && !Uninstaller.QuitByCmdFirst(null), "1.20: Find is told \"--cmd quit\" first (1.21: Files too), not Display or Hub");
            Ok(Uninstaller.QuitWaitMs(find) == 15000, "1.20: Find gets the usual 15 s after quit");
            var keepA = Environment.GetEnvironmentVariable("HALLOW_SETUP_APPDATA"); var keepL = Environment.GetEnvironmentVariable("HALLOW_SETUP_LOCAL");
            var ad = Path.Combine(tmp, "appdata120"); var lo = Path.Combine(tmp, "local120"); var outside = Path.Combine(tmp, "outside120");
            Directory.CreateDirectory(ad); Directory.CreateDirectory(lo); Directory.CreateDirectory(outside);
            try
            {
                Environment.SetEnvironmentVariable("HALLOW_SETUP_APPDATA", ad); Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", lo);
                var ix = Path.Combine(lo, "HallowFind");
                Ok(Uninstaller.DataDir(find) == Path.Combine(ad, "HallowFind") && Uninstaller.FindIndexDir() == ix, "1.20: settings in %APPDATA%\\HallowFind, the index in %LOCALAPPDATA%\\HallowFind");
                var note = Uninstaller.KeptNote(find);
                Ok(note != null && note.Contains("file index is removed too") && note.Contains(ix) && note.Contains("Also remove my settings and data"), "1.20: Find's note - index removed for good, settings follow the choice");
                Directory.CreateDirectory(Uninstaller.DataDir(find)); File.WriteAllText(Path.Combine(Uninstaller.DataDir(find), "settings.json"), "{\"Engine\":\"google\"}");
                Ok(Uninstaller.DataBlocked(find) == null && Uninstaller.KeptFolders(find) != null && Uninstaller.KeptFolders(find).Count == 0, "1.20: Find's settings can go when ticked (nothing kept)");
                // the wipe: every file in the index folder (sub folders too, read-only too), then the folders - nothing next to it
                Directory.CreateDirectory(Path.Combine(ix, "old"));
                foreach (var f in new[] { "index.bin", "index.bin.tmp", @"old\index.bin" }) File.WriteAllBytes(Path.Combine(ix, f), new byte[] { 1, 2, 3 });
                File.SetAttributes(Path.Combine(ix, "index.bin"), FileAttributes.ReadOnly);
                var sib = Path.Combine(lo, "HallowClips"); Directory.CreateDirectory(sib); File.WriteAllText(Path.Combine(sib, "keep.txt"), "mine");
                Ok(Uninstaller.WipeFindIndex(ix) == 0 && !Directory.Exists(ix) && File.Exists(Path.Combine(sib, "keep.txt")) && File.Exists(Path.Combine(Uninstaller.DataDir(find), "settings.json")), "1.20: the index folder deleted for good; Clips' folder and Find's settings untouched");
                Ok(Uninstaller.WipeFindIndex(ix) == 0, "1.20: no index folder - nothing to do");
                Ok(Uninstaller.WipeFindIndex(sib) == 0 && File.Exists(Path.Combine(sib, "keep.txt")) && Uninstaller.WipeFindIndex(null) == 0 && Uninstaller.WipeFindIndex("") == 0, "1.20: the wipe only ever runs in a folder called HallowFind");
                // a link inside is never followed: what it points at stays, and it's counted as left
                Directory.CreateDirectory(ix); File.WriteAllBytes(Path.Combine(ix, "index.bin"), new byte[] { 1 }); File.WriteAllText(Path.Combine(outside, "precious.txt"), "mine");
                var link = Path.Combine(ix, "link");
                bool made = false; try { using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + outside + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) { p.StandardOutput.ReadToEnd(); p.WaitForExit(10000); } made = Directory.Exists(link); } catch { }
                if (made)
                {
                    int left = Uninstaller.WipeFindIndex(ix);
                    Ok(left == 1 && File.Exists(Path.Combine(outside, "precious.txt")) && !File.Exists(Path.Combine(ix, "index.bin")), "1.20: a junction in the index folder is never followed (counted as left)");
                    try { Directory.Delete(link); } catch { }   // the link only (not recursive)
                    try { Directory.Delete(ix); } catch { }
                }
                else Ok(true, "1.20: (junction check skipped - mklink /J unavailable)");
            }
            finally { Environment.SetEnvironmentVariable("HALLOW_SETUP_APPDATA", keepA); Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", keepL); }
        }

        // v1.21: Hallow Files - in the list with its icon and no Start with Windows (windowed, like Browser); uninstall runs
        // "HallowFiles.exe --cmd quit", then "HallowFiles.exe --undo-default-fm", then removes the program folder; its settings follow
        // the usual choice. A whole uninstall runs in test mode on temp folders: the two commands are only recorded (never run - they
        // would reach the real app's pipe and the real registry), the Recycle Bin is only recorded, the registry keys are made-up
        // names under HKCU that don't exist (only read / delete-if-there - nothing is written).
        static void NewApps121(string tmp)
        {
            var files = Setup.Find("Files");
            Ok(files != null && files.Repo == "Dom428/hallow-files" && files.Icon == "folder-open" && Icons.Get("folder-open") != null && Setup.Find("hallow files") == files && Setup.Find("HallowFiles") == files, "1.21: Files (folder-open) in the catalogue");
            Ok(Setup.Apps.IndexOf(files) == Setup.Apps.IndexOf(Setup.Find("Find")) + 1 && Setup.Apps.IndexOf(files) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && !files.IsToolkit, "1.21: after Find, before Toolkit");
            Ok(files.Desc.Contains("file manager") && files.Desc.Contains("dual pane"), "1.21: Files' description");
            {
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\files.png")); var s = File.Exists(pf) ? File.OpenRead(pf) : null;
                bool ok = false; if (s != null) using (s) { var b = new byte[24]; s.Read(b, 0, 24); ok = b[0] == 0x89 && b[1] == (byte)'P' && (b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19]) == 64 && (b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23]) == 64; }
                Ok(ok, "1.21: src\\icons\\files.png is there (64 x 64 PNG like the others)");
            }
            // no Start with Windows: the row shows "Opens from its shortcut" (NoTray) like Browser, and the switch can't write one
            Ok(files.NoTray && Setup.Find("Browser").NoTray && !Setup.Find("Find").NoTray && !Setup.Find("Hub").NoTray, "1.21: Files has no Start with Windows (NoTray, like Browser)");
            Ok(Uninstaller.QuitByCmdFirst(files) && Uninstaller.QuitWaitMs(files) == 30000, "1.21: Files hears \"--cmd quit\" first and gets 30 s (it lets a running copy finish)");
            Ok(Uninstaller.PointsAtFiles("\"C:\\Users\\x\\AppData\\Local\\Programs\\Hallow Files\\HallowFiles.exe\" \"%1\"") && !Uninstaller.PointsAtFiles("%SystemRoot%\\Explorer.exe") && !Uninstaller.PointsAtFiles(null)
                && Uninstaller.FilesCommandKeys.Length == 3 && Uninstaller.FilesCommandKeys.All(k => k.StartsWith(@"Software\Classes\") && k.EndsWith(@"\command")), "1.21: the leftover check only ever removes a folder-open command that names HallowFiles.exe");
            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_APPDATA", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP", "HALLOW_SETUP_PROGRAMDATA", "HALLOW_SETUP_REGROOT", "HALLOW_SETUP_PIPE" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var root = Path.Combine(tmp, "files121"); var lo = Path.Combine(root, "local"); var ad = Path.Combine(root, "appdata"); var sm = Path.Combine(root, "startmenu"); var dt = Path.Combine(root, "desktop"); var pd = Path.Combine(root, "programdata");
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N");   // never created: every registry step finds nothing there
            try
            {
                foreach (var d in new[] { lo, ad, sm, dt, pd }) Directory.CreateDirectory(d);
                var vals = new Dictionary<string, string> { { "HALLOW_SETUP_API", "http://127.0.0.1:9/unused" }, { "HALLOW_SETUP_LOCAL", lo }, { "HALLOW_SETUP_RUNKEY", @"Software\" + fake + @"\Run" }, { "HALLOW_SETUP_APPDATA", ad },
                    { "HALLOW_SETUP_PROGRAMS", sm }, { "HALLOW_SETUP_DESKTOP", dt }, { "HALLOW_SETUP_PROGRAMDATA", pd }, { "HALLOW_SETUP_REGROOT", @"Software\" + fake }, { "HALLOW_SETUP_PIPE", fake } };
                foreach (var kv in vals) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                Ok(Setup.TestMode && Uninstaller.TestGuard() == null, "1.21: test mode with every place pointing at temp folders / made-up keys");
                Ok(!files.StartsWithWindows, "1.21: no Start with Windows value for Files (read from the made-up key)");
                Ok(Uninstaller.DataDir(files) == Path.Combine(ad, "HallowFiles") && Uninstaller.KeptFolders(files) != null && Uninstaller.KeptFolders(files).Count == 0, "1.21: settings in %APPDATA%\\HallowFiles, nothing kept");
                var note = Uninstaller.KeptNote(files);
                Ok(note != null && note.Contains("File Explorer") && note.Contains("Open folders with Hallow Files") && note.Contains("never touched"), "1.21: Files' uninstall note - File Explorer opens folders again");
                var prog = Path.Combine(lo, "Programs", "Hallow Files"); var data = Path.Combine(ad, "HallowFiles");
                Func<bool, UninstallResult> run = withData =>
                {
                    Directory.CreateDirectory(prog); File.WriteAllText(Path.Combine(prog, "HallowFiles.exe"), "not a real exe");
                    Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
                    File.WriteAllText(Path.Combine(sm, "Hallow Files.lnk"), "x"); File.WriteAllText(Path.Combine(dt, "Hallow Files.lnk"), "x");
                    lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear();
                    Uninstaller.RecordRecycle = true;
                    try { return Uninstaller.Uninstall(files, withData, false, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                };
                var r = run(false); var log = Uninstaller.TestLog.ToList();
                int iQuit = log.IndexOf("run HallowFiles.exe --cmd quit"), iUndo = log.IndexOf("run HallowFiles.exe --undo-default-fm"), iProg = log.IndexOf("recycle " + prog);
                Ok(iQuit == 0 && iUndo == 1 && iProg > iUndo && log.Count(l => l.StartsWith("run ")) == 2, "1.21: uninstall order - --cmd quit, then --undo-default-fm, then the program folder (" + string.Join(" | ", log.Select(l => l.Replace(root, "<tmp>"))) + ")");
                Ok(log.Contains("recycle " + Path.Combine(sm, "Hallow Files.lnk")) && log.Contains("recycle " + Path.Combine(dt, "Hallow Files.lnk")) && log.IndexOf("recycle " + Path.Combine(sm, "Hallow Files.lnk")) > iUndo, "1.21: shortcuts go after the undo too");
                Ok(!log.Contains("recycle " + data) && r.Ok && r.Message.Contains("Folders open in File Explorer again") && r.Message.Contains("Your settings stay in " + data), "1.21: settings kept when not ticked; the result says File Explorer opens folders again (" + r.Message.Replace(root, "<tmp>") + ")");
                Ok(File.Exists(Path.Combine(prog, "HallowFiles.exe")) && File.Exists(Path.Combine(data, "settings.json")), "1.21: test mode deleted nothing (recycles only recorded)");
                r = run(true); log = Uninstaller.TestLog.ToList();
                Ok(log.IndexOf("recycle " + data) > log.IndexOf("recycle " + prog) && log.IndexOf("run HallowFiles.exe --undo-default-fm") < log.IndexOf("recycle " + data) && r.Message.Contains("Settings and data are in the Recycle Bin"), "1.21: ticked - settings removed after the undo (it reads its backup from them) and after the program folder");
            }
            finally
            {
                Uninstaller.RecordRecycle = false;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }
        }

        // v1.22: Hallow Net, Paint, Notes and Uninstall - the catalogue, their icons, Start with Windows (Net only), the uninstall
        // order (always "<exe> --cmd quit" first), Net's history wipe, Notes' backups of unsaved text only when ticked, and Hallow
        // Uninstall's "error busy removing" (wait - nothing removed, never forced). Test mode on temp folders only: the apps' exes are
        // never run (Uninstaller.CmdReply records the line, TestCmdReply is the answer), recycles are only recorded, the registry keys
        // are made-up names under HKCU that don't exist (read / delete-if-there only - nothing is written).
        static void NewApps122(string tmp)
        {
            var net = Setup.Find("Net"); var paint = Setup.Find("hallow paint"); var notes = Setup.Find("HallowNotes"); var un = Setup.Find("Hallow Uninstall");
            var four = new[] { net, paint, notes, un };
            Ok(four.All(a => a != null) && net.Repo == "Dom428/hallow-net" && paint.Repo == "Dom428/hallow-paint" && notes.Repo == "Dom428/hallow-notes" && un.Repo == "Dom428/hallow-uninstall", "1.22: Net, Paint, Notes and Uninstall in the catalogue with their repos");
            if (four.Any(a => a == null)) return;
            Ok(net.Icon == "gauge-high" && paint.Icon == "tool-brush" && notes.Icon == "file-lines" && un.Icon == "broom" && four.All(a => Icons.Get(a.Icon) != null), "1.22: icons gauge-high / tool-brush / file-lines / broom, path data in Icons.g.cs");
            var files = Setup.Find("Files"); int iF = Setup.Apps.IndexOf(files);
            Ok(Setup.Apps.IndexOf(net) == iF + 1 && Setup.Apps.IndexOf(paint) == iF + 2 && Setup.Apps.IndexOf(notes) == iF + 3 && Setup.Apps.IndexOf(un) == iF + 4 && Setup.Apps.IndexOf(un) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && four.All(a => !a.IsToolkit), "1.22: after Files, before Toolkit");
            Ok(net.Desc.Contains("ping") && net.Desc.Contains("no admin") && paint.Desc.Contains("layers") && notes.Desc.Contains("find in files") && un.Desc.Contains("leftovers"), "1.22: descriptions");
            // the catalogue icons: 64 x 64 PNGs, the 64 px frame of each app's own hallow.ico (compared when the sibling repo is on this PC)
            foreach (var a in four)
            {
                var n = a.Name.ToLowerInvariant();
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\" + n + ".png")); byte[] png = File.Exists(pf) ? File.ReadAllBytes(pf) : null;
                Ok(png != null && png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P' && (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19]) == 64 && (png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]) == 64, "1.22: src\\icons\\" + n + ".png is there (64 x 64 PNG like the others)");
                var ico = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\Hallow" + a.Name + @"\src\hallow.ico"));
                if (File.Exists(ico) && png != null) Ok(IcoFrame(File.ReadAllBytes(ico), 64) != null && IcoFrame(File.ReadAllBytes(ico), 64).SequenceEqual(png), "1.22: " + n + ".png is the 64 px frame of Hallow " + a.Name + "'s own hallow.ico");
            }
            // Start with Windows: Net starts in the tray (--tray, Setup's switch), the three windowed ones have none
            Ok(!net.NoTray && paint.NoTray && notes.NoTray && un.NoTray && files.NoTray && Setup.Find("Browser").NoTray && !Setup.Find("Find").NoTray, "1.22: Start with Windows - Net yes (--tray); Paint, Notes, Uninstall no (NoTray, like Files / Browser)");
            Ok(four.All(a => Uninstaller.QuitByCmdFirst(a) && Uninstaller.QuitAlways(a)) && Uninstaller.QuitAlways(files) && !Uninstaller.QuitAlways(Setup.Find("Find")) && !Uninstaller.QuitAlways(Setup.Find("Hub")) && !Uninstaller.QuitAlways(null), "1.22: all four hear \"--cmd quit\" first, always (Files too; not Find, not Hub)");
            Ok(Uninstaller.QuitWaitMs(paint) == 30000 && Uninstaller.QuitWaitMs(net) == 15000 && Uninstaller.QuitWaitMs(notes) == 15000 && Uninstaller.QuitWaitMs(un) == 15000, "1.22: Paint gets 30 s to write its recovery pictures, the others 15 s");
            Ok(Uninstaller.NeverForced(un) && !Uninstaller.NeverForced(paint) && !Uninstaller.NeverForced(notes) && !Uninstaller.NeverForced(net) && !Uninstaller.NeverForced(null), "1.22: only Hallow Uninstall is never force-stopped");
            Ok(Uninstaller.IsBusyReply("error busy removing") && Uninstaller.IsBusyReply(" error busy removing\r") && !Uninstaller.IsBusyReply("error busy") && !Uninstaller.IsBusyReply("ok") && !Uninstaller.IsBusyReply(null), "1.22: only \"error busy removing\" means wait (a plain \"error busy\" is a slow window, not a removal)");

            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_APPDATA", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP", "HALLOW_SETUP_PROGRAMDATA", "HALLOW_SETUP_REGROOT", "HALLOW_SETUP_PIPE" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var root = Path.Combine(tmp, "apps122"); var lo = Path.Combine(root, "local"); var ad = Path.Combine(root, "appdata"); var sm = Path.Combine(root, "startmenu"); var dt = Path.Combine(root, "desktop"); var pd = Path.Combine(root, "programdata");
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N");   // never created: every registry step finds nothing there
            try
            {
                foreach (var d in new[] { lo, ad, sm, dt, pd }) Directory.CreateDirectory(d);
                var vals = new Dictionary<string, string> { { "HALLOW_SETUP_API", "http://127.0.0.1:9/unused" }, { "HALLOW_SETUP_LOCAL", lo }, { "HALLOW_SETUP_RUNKEY", @"Software\" + fake + @"\Run" }, { "HALLOW_SETUP_APPDATA", ad },
                    { "HALLOW_SETUP_PROGRAMS", sm }, { "HALLOW_SETUP_DESKTOP", dt }, { "HALLOW_SETUP_PROGRAMDATA", pd }, { "HALLOW_SETUP_REGROOT", @"Software\" + fake }, { "HALLOW_SETUP_PIPE", fake } };
                foreach (var kv in vals) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                Ok(Setup.TestMode && Uninstaller.TestGuard() == null, "1.22: test mode with every place pointing at temp folders / made-up keys");
                Ok(four.All(a => !a.StartsWithWindows), "1.22: no Start with Windows value read for any of them (the made-up key)");
                Ok(Uninstaller.NetHistoryDir() == Path.Combine(lo, "HallowNet") && Uninstaller.LocalDataDir(notes) == Path.Combine(lo, "HallowNotes") && Uninstaller.LocalDataDir(un) == Path.Combine(lo, "HallowUninstall")
                    && Uninstaller.LocalDataDir(net) == null && Uninstaller.LocalDataDir(paint) == null && four.All(a => Uninstaller.DataDir(a) == Path.Combine(ad, "Hallow" + a.Name)), "1.22: data folders - %APPDATA%\\Hallow<App>; Net's history, Notes' backups and Uninstall's backups in %LOCALAPPDATA%");
                // the dialog's words
                var nn = Uninstaller.KeptNote(net); var pn = Uninstaller.KeptNote(paint); var on = Uninstaller.KeptNote(notes); var un2 = Uninstaller.KeptNote(un);
                Ok(nn != null && nn.Contains("quit first") && nn.Contains("never starts or approves the helper") && nn.Contains("deleted for good") && nn.Contains(Uninstaller.NetHistoryDir()), "1.22: Net's note - quit first, helper never started, history deleted for good");
                Ok(pn != null && pn.Contains("quit first") && pn.Contains("recovery") && pn.Contains("Also remove my settings and data"), "1.22: Paint's note - quit first, unsaved pictures kept in recovery, they follow the data choice");
                Ok(on != null && on.Contains("ONLY if you tick") && on.Contains("Also remove my settings and data") && on.Contains(Path.Combine(lo, "HallowNotes", "backup")) && UninstallDialog.DataText(notes).Contains(Path.Combine(lo, "HallowNotes")) && UninstallDialog.DataText(notes).Contains("unsaved text"), "1.22: Notes' dialog says its unsaved-text backups go only when ticked (note and the tick box's line)");
                Ok(un2 != null && un2.Contains("registry backups") && un2.Contains("stay unless you tick") && un2.Contains("never stops") && UninstallDialog.DataText(un).Contains(Path.Combine(lo, "HallowUninstall")) && UninstallDialog.DataText(un).Contains("registry backups") && UninstallDialog.DataText(paint) == Uninstaller.DataDir(paint), "1.22: Uninstall's dialog says its registry backups stay unless ticked, and that Setup never stops it mid-removal");

                Func<HallowApp, bool, bool, UninstallResult> run = (a, withData, force) =>
                {
                    var prog = Path.Combine(lo, "Programs", a.Title); Directory.CreateDirectory(prog); File.WriteAllText(Path.Combine(prog, "Hallow" + a.Name + ".exe"), "not a real exe");
                    var data = Uninstaller.DataDir(a); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
                    File.WriteAllText(Path.Combine(sm, a.Title + ".lnk"), "x"); File.WriteAllText(Path.Combine(dt, a.Title + ".lnk"), "x");
                    lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear();
                    Uninstaller.RecordRecycle = true;
                    try { return Uninstaller.Uninstall(a, withData, force, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                };
                Func<string> logText = () => string.Join(" | ", Uninstaller.TestLog.Select(l => l.Replace(root, "<tmp>")));
                // the order for each: "<exe> --cmd quit" first, then the shortcuts and the program folder; settings kept when not ticked
                foreach (var a in four)
                {
                    Uninstaller.TestCmdReply = "ok";
                    var r = run(a, false, false); var log = Uninstaller.TestLog.ToList(); var prog = Path.Combine(lo, "Programs", a.Title);
                    int iQuit = log.IndexOf("run Hallow" + a.Name + ".exe --cmd quit"), iProg = log.IndexOf("recycle " + prog), iLnk = log.IndexOf("recycle " + Path.Combine(sm, a.Title + ".lnk"));
                    Ok(iQuit == 0 && iLnk > iQuit && iProg > iQuit && log.Count(l => l.StartsWith("run ")) == 1 && r.Ok && !r.Busy && !r.StillRunning, "1.22: " + a.Name + " - --cmd quit first, then shortcuts and program folder (" + logText() + ")");
                    Ok(!log.Contains("recycle " + Uninstaller.DataDir(a)) && r.Message.Contains("Your settings stay in " + Uninstaller.DataDir(a)), "1.22: " + a.Name + " - settings kept when not ticked (" + r.Message.Replace(root, "<tmp>") + ")");
                    r = run(a, true, false); log = Uninstaller.TestLog.ToList();
                    Ok(log.IndexOf("recycle " + Uninstaller.DataDir(a)) > log.IndexOf("recycle " + prog) && r.Message.Contains("Settings and data are in the Recycle Bin"), "1.22: " + a.Name + " - ticked: settings to the Recycle Bin after the program folder");
                }
                Uninstaller.TestCmdReply = null;
                // Net: its history always goes, for good - file by file, only the HallowNet folder; Setup never starts its helper
                var hist = Uninstaller.NetHistoryDir(); Directory.CreateDirectory(hist);
                foreach (var f in new[] { "history.csv", "history.csv.tmp", "timeline.csv" }) File.WriteAllText(Path.Combine(hist, f), "t,ping\n1,34\n");
                var rn = run(net, false, false); var ln = Uninstaller.TestLog.ToList();
                Ok(!Directory.Exists(hist) && rn.Message.Contains("Its history is deleted") && !ln.Contains("recycle " + hist) && Directory.Exists(Uninstaller.DataDir(net)), "1.22: Net - history deleted for good (not the Recycle Bin) with the settings kept (" + rn.Message.Replace(root, "<tmp>") + ")");
                Ok(!ln.Any(l => l.Contains("--helper") || l.Contains("runas")), "1.22: Net - Setup never starts its helper (" + logText() + ")");
                var notNet = Path.Combine(lo, "NotHallowNet"); Directory.CreateDirectory(notNet); File.WriteAllText(Path.Combine(notNet, "history.csv"), "x");
                Ok(Uninstaller.WipeNetHistory(notNet) == 0 && File.Exists(Path.Combine(notNet, "history.csv")) && Uninstaller.WipeNetHistory(null) == 0, "1.22: the history wipe only ever runs in a HallowNet folder");
                // Notes: the backups of unsaved text stay unless ticked
                var nb = Path.Combine(Uninstaller.LocalDataDir(notes), "backup"); Directory.CreateDirectory(nb); File.WriteAllText(Path.Combine(nb, "tab-1.txt"), "unsaved text");
                var ro = run(notes, false, false); var lno = Uninstaller.TestLog.ToList();
                Ok(lno[0] == "run HallowNotes.exe --cmd quit" && !lno.Any(l => l.StartsWith("recycle " + Uninstaller.LocalDataDir(notes))) && File.Exists(Path.Combine(nb, "tab-1.txt")) && ro.Message.Contains("backups of your unsaved tabs stay in " + Uninstaller.LocalDataDir(notes)), "1.22: Notes not ticked - its unsaved-text backups stay, and the result says where (" + ro.Message.Replace(root, "<tmp>") + ")");
                ro = run(notes, true, false); lno = Uninstaller.TestLog.ToList();
                Ok(lno.IndexOf("recycle " + Uninstaller.LocalDataDir(notes)) > lno.IndexOf("recycle " + Path.Combine(lo, "Programs", notes.Title)) && ro.Message.Contains("backups of your unsaved tabs are in the Recycle Bin"), "1.22: Notes ticked - the backups go to the Recycle Bin, after quit and the program folder (" + logText() + ")");
                // Hallow Uninstall busy removing: nothing removed, never forced - not even with force
                var ub = Path.Combine(Uninstaller.LocalDataDir(un), "backups", "removal-1"); Directory.CreateDirectory(ub); File.WriteAllText(Path.Combine(ub, "keys.reg"), "Windows Registry Editor Version 5.00");
                Uninstaller.TestCmdReply = "error busy removing";
                foreach (var force in new[] { false, true })
                {
                    var rb = run(un, true, force); var lb = Uninstaller.TestLog.ToList();
                    Ok(rb.Busy && !rb.Ok && !rb.StillRunning && rb.Message.Contains("wait") && rb.Message.Contains("never stops it") && lb.Count == 1 && lb[0] == "run HallowUninstall.exe --cmd quit"
                        && File.Exists(Path.Combine(lo, "Programs", un.Title, "HallowUninstall.exe")) && File.Exists(Path.Combine(ub, "keys.reg")), "1.22: Uninstall busy removing" + (force ? " (even with force)" : "") + " - stops after quit, removes nothing, says wait (" + rb.Message + ")");
                }
                Uninstaller.TestCmdReply = null;
                var ru = run(un, false, false); var lu = Uninstaller.TestLog.ToList();
                Ok(ru.Ok && !lu.Any(l => l.StartsWith("recycle " + Uninstaller.LocalDataDir(un))) && File.Exists(Path.Combine(ub, "keys.reg")) && ru.Message.Contains("history and registry backups stay in " + Uninstaller.LocalDataDir(un)), "1.22: Uninstall not ticked - its registry backups stay, and the result says so (" + ru.Message.Replace(root, "<tmp>") + ")");
                ru = run(un, true, false); lu = Uninstaller.TestLog.ToList();
                Ok(lu.Contains("recycle " + Uninstaller.LocalDataDir(un)) && ru.Message.Contains("registry backups are in the Recycle Bin"), "1.22: Uninstall ticked - history and registry backups to the Recycle Bin");
                Ok(Directory.Exists(Path.Combine(lo, "Programs", un.Title)) && File.Exists(Path.Combine(ub, "keys.reg")), "1.22: test mode deleted nothing it only recorded (program folder and backups still on disk)");
            }
            finally
            {
                Uninstaller.RecordRecycle = false; Uninstaller.TestCmdReply = null;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }
        }
        // the PNG frame of an .ico with this width (null if there's none)
        static byte[] IcoFrame(byte[] ico, int size)
        {
            if (ico == null || ico.Length < 6) return null;
            int n = BitConverter.ToUInt16(ico, 4);
            for (int i = 0; i < n && 6 + 16 * i + 16 <= ico.Length; i++)
            {
                int e = 6 + 16 * i, w = ico[e] == 0 ? 256 : ico[e], len = BitConverter.ToInt32(ico, e + 8), off = BitConverter.ToInt32(ico, e + 12);
                if (w != size || off < 0 || len <= 0 || off + len > ico.Length) continue;
                var f = new byte[len]; Array.Copy(ico, off, f, 0, len); return f;
            }
            return null;
        }

        // v1.23: Hallow Doctor, Updates, Switch, Clock and Fonts - the catalogue, their icons, Start with Windows (Updates, Switch, Clock), the
        // uninstall order (always "<exe> --cmd quit" first), each app's "busy" answer (Doctor / Fonts "error busy", Updates "error busy
        // updating" = wait, nothing removed), and what "Also remove my settings and data" takes (Doctor's dumps and reports, Updates' history,
        // Clock's alarms, Fonts' collections - the dialog says so). Test mode on temp folders only: the apps' exes are never run
        // (Uninstaller.CmdReply records the line, TestCmdReply is the answer), recycles are only recorded, the registry keys are made-up names
        // under HKCU that don't exist (read / delete-if-there only - nothing is written).
        static void NewApps123(string tmp)
        {
            var doc = Setup.Find("Doctor"); var upd = Setup.Find("hallow updates"); var sw = Setup.Find("HallowSwitch"); var clk = Setup.Find("Hallow Clock"); var fon = Setup.Find("fonts");
            var five = new[] { doc, upd, sw, clk, fon };
            Ok(five.All(a => a != null) && doc.Repo == "Dom428/hallow-doctor" && upd.Repo == "Dom428/hallow-updates" && sw.Repo == "Dom428/hallow-switch" && clk.Repo == "Dom428/hallow-clock" && fon.Repo == "Dom428/hallow-fonts", "1.23: Doctor, Updates, Switch, Clock and Fonts in the catalogue with their repos");
            if (five.Any(a => a == null)) return;
            Ok(doc.Icon == "stethoscope" && upd.Icon == "arrows-rotate" && sw.Icon == "window-restore" && clk.Icon == "clock" && fon.Icon == "font" && five.All(a => Icons.Get(a.Icon) != null), "1.23: icons stethoscope / arrows-rotate / window-restore / clock / font, path data in Icons.g.cs");
            var un = Setup.Find("Uninstall"); int iU = Setup.Apps.IndexOf(un);
            Ok(Enumerable.Range(0, 5).All(k => Setup.Apps.IndexOf(five[k]) == iU + 1 + k) && Setup.Apps.IndexOf(fon) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && five.All(a => !a.IsToolkit), "1.23: after Uninstall, before Toolkit");
            Ok(doc.Desc.Contains("crash") && upd.Desc.Contains("app installer") && sw.Desc.Contains("Alt+Tab") && sw.Desc.Contains("off by default") && clk.Desc.Contains("alarms") && fon.Desc.Contains("no admin"), "1.23: descriptions (Switch says Replace Alt+Tab is off by default)");
            Ok(five.All(a => a.Exe.EndsWith(@"Programs\Hallow " + a.Name + @"\Hallow" + a.Name + ".exe")), "1.23: installed to %LOCALAPPDATA%\\Programs\\Hallow <App>\\Hallow<App>.exe (the release zip's top folder)");
            foreach (var a in five)
            {
                var n = a.Name.ToLowerInvariant();
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\" + n + ".png")); byte[] png = File.Exists(pf) ? File.ReadAllBytes(pf) : null;
                Ok(png != null && png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P' && (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19]) == 64 && (png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]) == 64, "1.23: src\\icons\\" + n + ".png is there (64 x 64 PNG like the others)");
                var ico = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\Hallow" + a.Name + @"\src\hallow.ico"));
                if (File.Exists(ico) && png != null) Ok(IcoFrame(File.ReadAllBytes(ico), 64) != null && IcoFrame(File.ReadAllBytes(ico), 64).SequenceEqual(png), "1.23: " + n + ".png is the 64 px frame of Hallow " + a.Name + "'s own hallow.ico");
            }
            // Start with Windows: Updates, Switch and Clock start in the tray (--tray, Setup's switch); Doctor and Fonts are windowed - none
            Ok(doc.NoTray && fon.NoTray && !upd.NoTray && !sw.NoTray && !clk.NoTray, "1.23: Start with Windows - Updates, Switch, Clock yes (--tray); Doctor, Fonts no (NoTray, windowed)");
            Ok(five.All(a => Uninstaller.QuitByCmdFirst(a) && Uninstaller.QuitAlways(a)) && five.All(a => Uninstaller.QuitWaitMs(a) == 15000) && five.All(a => !Uninstaller.NeverForced(a)), "1.23: all five hear \"--cmd quit\" first, always; 15 s wait; none is the never-forced Hallow Uninstall");
            // each app's own busy answer to quit
            Ok(Uninstaller.IsBusyReply(doc, "error busy") && Uninstaller.IsBusyReply(fon, " error busy\r") && Uninstaller.IsBusyReply(upd, "error busy updating") && !Uninstaller.IsBusyReply(upd, "error busy")
                && !Uninstaller.IsBusyReply(doc, "ok") && !Uninstaller.IsBusyReply(doc, "error busybody") && !Uninstaller.IsBusyReply(clk, "error busy") && !Uninstaller.IsBusyReply(sw, "error busy") && !Uninstaller.IsBusyReply(fon, null) && !Uninstaller.IsBusyReply(null, "error busy"), "1.23: busy = Doctor / Fonts \"error busy\", Updates \"error busy updating\" (not Clock or Switch, not \"ok\")");
            Ok(Uninstaller.IsBusyReply(un, "error busy removing") && !Uninstaller.IsBusyReply(un, "error busy"), "1.23: Hallow Uninstall's rule is unchanged (only \"error busy removing\")");

            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_APPDATA", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP", "HALLOW_SETUP_PROGRAMDATA", "HALLOW_SETUP_REGROOT", "HALLOW_SETUP_PIPE" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var root = Path.Combine(tmp, "apps123"); var lo = Path.Combine(root, "local"); var ad = Path.Combine(root, "appdata"); var sm = Path.Combine(root, "startmenu"); var dt = Path.Combine(root, "desktop"); var pd = Path.Combine(root, "programdata");
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N");   // never created: every registry step finds nothing there
            try
            {
                foreach (var d in new[] { lo, ad, sm, dt, pd }) Directory.CreateDirectory(d);
                var vals = new Dictionary<string, string> { { "HALLOW_SETUP_API", "http://127.0.0.1:9/unused" }, { "HALLOW_SETUP_LOCAL", lo }, { "HALLOW_SETUP_RUNKEY", @"Software\" + fake + @"\Run" }, { "HALLOW_SETUP_APPDATA", ad },
                    { "HALLOW_SETUP_PROGRAMS", sm }, { "HALLOW_SETUP_DESKTOP", dt }, { "HALLOW_SETUP_PROGRAMDATA", pd }, { "HALLOW_SETUP_REGROOT", @"Software\" + fake }, { "HALLOW_SETUP_PIPE", fake } };
                foreach (var kv in vals) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                Ok(Setup.TestMode && Uninstaller.TestGuard() == null, "1.23: test mode with every place pointing at temp folders / made-up keys");
                Ok(five.All(a => !a.StartsWithWindows), "1.23: no Start with Windows value read for any of them (the made-up key)");
                Ok(Uninstaller.LocalDataDir(doc) == Path.Combine(lo, "HallowDoctor") && Uninstaller.LocalDataDir(upd) == Path.Combine(lo, "HallowUpdates") && Uninstaller.LocalDataDir(fon) == Path.Combine(lo, "HallowFonts")
                    && Uninstaller.LocalDataDir(sw) == null && Uninstaller.LocalDataDir(clk) == null && five.All(a => Uninstaller.DataDir(a) == Path.Combine(ad, "Hallow" + a.Name)), "1.23: data folders - %APPDATA%\\Hallow<App>; Doctor's dumps, Updates' history and Fonts' plans in %LOCALAPPDATA%");
                // the dialog's words: the notes, the tick box's line and the Recycle Bin footer say what each app's data includes
                var dn = Uninstaller.KeptNote(doc); var un2 = Uninstaller.KeptNote(upd); var sn = Uninstaller.KeptNote(sw); var cn = Uninstaller.KeptNote(clk); var fn = Uninstaller.KeptNote(fon);
                Ok(dn != null && dn.Contains("quit first") && dn.Contains("wait") && dn.Contains("analysis reports") && dn.Contains(Uninstaller.LocalDataDir(doc)) && dn.Contains("never starts its admin helper"), "1.23: Doctor's note - quit first, wait while busy, dumps and reports stay unless ticked, helper never started");
                Ok(un2 != null && un2.Contains("quit first") && un2.Contains("wait") && un2.Contains("history of updates") && un2.Contains("apps it updated stay"), "1.23: Updates' note - wait while it installs, history stays unless ticked, the apps it updated stay");
                Ok(sn != null && sn.Contains("quit first") && sn.Contains("Alt+Tab"), "1.23: Switch's note - quit first so its Alt+Tab hook comes out");
                Ok(cn != null && cn.Contains("quit first") && cn.Contains("alarms") && cn.Contains(Uninstaller.DataDir(clk)), "1.23: Clock's note - quit first so alarms are saved, they stay unless ticked");
                Ok(fn != null && fn.Contains("stay installed") && fn.Contains("collections") && fn.Contains("wait"), "1.23: Fonts' note - installed fonts stay, collections stay unless ticked, wait while busy");
                Ok(UninstallDialog.DataText(doc).Contains(Path.Combine(lo, "HallowDoctor")) && UninstallDialog.DataText(doc).Contains("analysis reports") && UninstallDialog.DataText(upd).Contains("history of updates")
                    && UninstallDialog.DataText(clk) == Uninstaller.DataDir(clk) + " - including your alarms, timers and reminders" && UninstallDialog.DataText(fon).Contains("collections") && UninstallDialog.DataText(fon).Contains(Path.Combine(lo, "HallowFonts"))
                    && UninstallDialog.DataText(sw) == Uninstaller.DataDir(sw) && UninstallDialog.DataText(paintOf()) == Uninstaller.DataDir(paintOf()), "1.23: the tick box's line names Doctor's dumps / reports, Updates' history, Clock's alarms, Fonts' collections");
                Ok(UninstallDialog.FooterText(doc).Contains("Recycle Bin") && UninstallDialog.FooterText(doc).Contains("analysis reports") && UninstallDialog.FooterText(upd).Contains("history of updates") && UninstallDialog.FooterText(clk).Contains("alarms")
                    && UninstallDialog.FooterText(fon).Contains("collections") && UninstallDialog.FooterText(sw) == "Everything removed goes to the Recycle Bin, so you can get it back." && UninstallDialog.FooterText(Setup.Find("Net")).StartsWith("Everything else removed"), "1.23: the Recycle Bin footer says what the ticked data includes (Clock alarms, Fonts collections, Updates history, Doctor reports)");

                Func<HallowApp, bool, bool, UninstallResult> run = (a, withData, force) =>
                {
                    var prog = Path.Combine(lo, "Programs", a.Title); Directory.CreateDirectory(prog); File.WriteAllText(Path.Combine(prog, "Hallow" + a.Name + ".exe"), "not a real exe");
                    var data = Uninstaller.DataDir(a); Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
                    File.WriteAllText(Path.Combine(sm, a.Title + ".lnk"), "x"); File.WriteAllText(Path.Combine(dt, a.Title + ".lnk"), "x");
                    lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear();
                    Uninstaller.RecordRecycle = true;
                    try { return Uninstaller.Uninstall(a, withData, force, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                };
                Func<string> logText = () => string.Join(" | ", Uninstaller.TestLog.Select(l => l.Replace(root, "<tmp>")));
                // the order for each: "<exe> --cmd quit" first, then the shortcuts and the program folder; settings kept when not ticked
                foreach (var a in five)
                {
                    Uninstaller.TestCmdReply = "ok";
                    var r = run(a, false, false); var log = Uninstaller.TestLog.ToList(); var prog = Path.Combine(lo, "Programs", a.Title);
                    int iQuit = log.IndexOf("run Hallow" + a.Name + ".exe --cmd quit"), iProg = log.IndexOf("recycle " + prog), iLnk = log.IndexOf("recycle " + Path.Combine(sm, a.Title + ".lnk"));
                    Ok(iQuit == 0 && iLnk > iQuit && iProg > iQuit && log.Count(l => l.StartsWith("run ")) == 1 && r.Ok && !r.Busy && !r.StillRunning, "1.23: " + a.Name + " - --cmd quit first, then shortcuts and program folder (" + logText() + ")");
                    Ok(!log.Contains("recycle " + Uninstaller.DataDir(a)) && r.Message.Contains("Your settings stay in " + Uninstaller.DataDir(a)), "1.23: " + a.Name + " - settings kept when not ticked (" + r.Message.Replace(root, "<tmp>") + ")");
                    r = run(a, true, false); log = Uninstaller.TestLog.ToList();
                    Ok(log.IndexOf("recycle " + Uninstaller.DataDir(a)) > log.IndexOf("recycle " + prog) && r.Message.Contains("Settings and data are in the Recycle Bin"), "1.23: " + a.Name + " - ticked: settings to the Recycle Bin after the program folder");
                }
                Uninstaller.TestCmdReply = null;
                // the %LOCALAPPDATA% folders: kept and said so unless ticked, then to the Recycle Bin (never deleted for good)
                foreach (var a in new[] { doc, upd, fon })
                {
                    var ld = Uninstaller.LocalDataDir(a); Directory.CreateDirectory(Path.Combine(ld, "sub")); File.WriteAllText(Path.Combine(ld, "sub", "keep.txt"), "x");
                    var rk = run(a, false, false); var lk = Uninstaller.TestLog.ToList();
                    Ok(rk.Ok && !lk.Any(l => l.StartsWith("recycle " + ld)) && File.Exists(Path.Combine(ld, "sub", "keep.txt")) && rk.Message.Contains(Uninstaller.LocalDataWords(a) + (a == doc ? " stay in " : " stays in ") + ld), "1.23: " + a.Name + " not ticked - " + Uninstaller.LocalDataWords(a).ToLowerInvariant() + " stay(s), and the result says where (" + rk.Message.Replace(root, "<tmp>") + ")");
                    rk = run(a, true, false); lk = Uninstaller.TestLog.ToList();
                    Ok(lk.IndexOf("recycle " + ld) > lk.IndexOf("recycle " + Path.Combine(lo, "Programs", a.Title)) && rk.Message.Contains(Uninstaller.LocalDataWords(a) + (a == doc ? " are" : " is") + " in the Recycle Bin too") && File.Exists(Path.Combine(ld, "sub", "keep.txt")), "1.23: " + a.Name + " ticked - to the Recycle Bin (only recorded here) after the program folder (" + logText() + ")");
                }
                // busy: Doctor / Fonts "error busy", Updates "error busy updating" - stop after quit, remove nothing, say wait (even with force)
                foreach (var t in new[] { Tuple.Create(doc, "error busy", "crash dumps"), Tuple.Create(fon, "error busy", "fonts"), Tuple.Create(upd, "error busy updating", "installing updates") })
                    foreach (var force in new[] { false, true })
                    {
                        Uninstaller.TestCmdReply = t.Item2;
                        var rb = run(t.Item1, true, force); var lb = Uninstaller.TestLog.ToList();
                        Ok(rb.Busy && !rb.Ok && !rb.StillRunning && rb.Message.Contains("wait") && rb.Message.Contains(t.Item3) && rb.Message.Contains("nothing was removed") && lb.Count == 1 && lb[0] == "run Hallow" + t.Item1.Name + ".exe --cmd quit"
                            && File.Exists(Path.Combine(lo, "Programs", t.Item1.Title, "Hallow" + t.Item1.Name + ".exe")), "1.23: " + t.Item1.Name + " \"" + t.Item2 + "\"" + (force ? " (even with force)" : "") + " - stops after quit, removes nothing, says wait (" + rb.Message + ")");
                    }
                // Clock and Switch: a plain "error busy" isn't theirs to say - the uninstall goes on (nothing of theirs runs halfway)
                Uninstaller.TestCmdReply = "error busy";
                var rc = run(clk, false, false);
                Ok(rc.Ok && !rc.Busy && Uninstaller.TestLog.Contains("recycle " + Path.Combine(lo, "Programs", clk.Title)), "1.23: Clock answering \"error busy\" doesn't stop the uninstall (" + logText() + ")");
                Uninstaller.TestCmdReply = null;
                Ok(Directory.Exists(Path.Combine(lo, "Programs", doc.Title)) && File.Exists(Path.Combine(Uninstaller.LocalDataDir(doc), "sub", "keep.txt")), "1.23: test mode deleted nothing it only recorded (program folder and Doctor's dumps still on disk)");
            }
            finally
            {
                Uninstaller.RecordRecycle = false; Uninstaller.TestCmdReply = null;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }
        }
        static HallowApp paintOf() { return Setup.Find("Paint"); }

        // v1.25: Hallow Photos - the catalogue (after Fonts, Home & life), its icon, Start with Windows (a tray app: --tray), and the
        // uninstall: the photo library is never touched (its LibraryDir, also with the box ticked; the data folder stays when the library is
        // inside it), receive.json always goes to the Recycle Bin (Hallow Remote stops taking photos), settings / index / thumbnails only when
        // ticked. Test mode on temp folders only: Hallow Photos' exe is never run, recycles are only recorded, the registry keys are made-up
        // names under HKCU that don't exist (read / delete-if-there only - nothing is written).
        static void NewApps125(string tmp)
        {
            var ph = Setup.Find("Photos");
            Ok(ph != null && ph.Repo == "Dom428/hallow-photos" && Setup.Find("hallow photos") == ph && Setup.Find("HallowPhotos") == ph, "1.25: Hallow Photos in the catalogue with its repo");
            if (ph == null) return;
            Ok(ph.Icon == "images" && Icons.Get("images") != null, "1.25: icon images, path data in Icons.g.cs");
            Ok(Setup.Apps.IndexOf(ph) == Setup.Apps.IndexOf(Setup.Find("Fonts")) + 1 && Setup.Apps.IndexOf(ph) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && !ph.IsToolkit, "1.25: after Fonts, before Toolkit");
            Ok(Setup.Section("Photos") == "Home & life", "1.25: in the Home & life section");
            Ok(ph.Desc.Contains("phone") && ph.Desc.Contains("NAS") && ph.Desc.Contains("Hallow Remote"), "1.25: description (phone, NAS, through Hallow Remote)");
            Ok(ph.Exe.EndsWith(Path.Combine("Programs", "Hallow Photos", "HallowPhotos.exe")), "1.25: installed to %LOCALAPPDATA%/Programs/Hallow Photos/HallowPhotos.exe (the release zip's top folder)");
            Ok(!ph.NoTray, "1.25: a tray app - Start with Windows is offered (--tray, what its own Settings writes)");
            Ok(!Uninstaller.QuitAlways(ph) && !Uninstaller.QuitByCmdFirst(ph) && !Uninstaller.NeverForced(ph) && Uninstaller.LocalDataDir(ph) == null && !Uninstaller.IsBusyReply(ph, "error busy"), "1.25: no --cmd quit (its pipe has none), no busy rule, no second data folder");
            var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "src", "icons", "photos.png")); byte[] png = File.Exists(pf) ? File.ReadAllBytes(pf) : null;
            Ok(png != null && png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P' && (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19]) == 64 && (png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]) == 64, "1.25: src/icons/photos.png is there (64 x 64 PNG like the others)");
            var ico = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "HallowPhotos", "src", "hallow.ico"));
            if (File.Exists(ico) && png != null) Ok(IcoFrame(File.ReadAllBytes(ico), 64) != null && IcoFrame(File.ReadAllBytes(ico), 64).SequenceEqual(png), "1.25: photos.png is the 64 px frame of Hallow Photos' own hallow.ico");

            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_APPDATA", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP", "HALLOW_SETUP_PROGRAMDATA", "HALLOW_SETUP_REGROOT", "HALLOW_SETUP_PIPE" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var root = Path.Combine(tmp, "apps125"); var lo = Path.Combine(root, "local"); var ad = Path.Combine(root, "appdata"); var sm = Path.Combine(root, "startmenu"); var dt = Path.Combine(root, "desktop"); var pd = Path.Combine(root, "programdata");
            var lib = Path.Combine(root, "pictures", "Hallow Photos");
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N");   // never created: every registry step finds nothing there
            try
            {
                foreach (var d in new[] { lo, ad, sm, dt, pd, Path.Combine(lib, "2024", "07 July"), Path.Combine(lib, ".hallow-incoming") }) Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(lib, "2024", "07 July", "IMG_0001.jpg"), "made-up photo"); File.WriteAllText(Path.Combine(lib, ".hallow-incoming", "part.tmp"), "made-up upload");
                var sep = Path.DirectorySeparatorChar.ToString();
                var vals = new Dictionary<string, string> { { "HALLOW_SETUP_API", "http://127.0.0.1:9/unused" }, { "HALLOW_SETUP_LOCAL", lo }, { "HALLOW_SETUP_RUNKEY", "Software" + sep + fake + sep + "Run" }, { "HALLOW_SETUP_APPDATA", ad },
                    { "HALLOW_SETUP_PROGRAMS", sm }, { "HALLOW_SETUP_DESKTOP", dt }, { "HALLOW_SETUP_PROGRAMDATA", pd }, { "HALLOW_SETUP_REGROOT", "Software" + sep + fake }, { "HALLOW_SETUP_PIPE", fake } };
                foreach (var kv in vals) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                Ok(Setup.TestMode && Uninstaller.TestGuard() == null, "1.25: test mode with every place pointing at temp folders / made-up keys");
                Ok(!ph.StartsWithWindows && Uninstaller.DataDir(ph) == Path.Combine(ad, "HallowPhotos"), "1.25: no Start with Windows value read (the made-up key); settings in %APPDATA%/HallowPhotos");
                var data = Uninstaller.DataDir(ph); Directory.CreateDirectory(data);
                Func<string, string> settings = libDir => "{\"LibraryDir\":" + new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(libDir) + ",\"Receive\":true,\"NasDir\":\"\"}";
                Func<bool, string, UninstallResult> run = (withData, libDir) =>
                {
                    var prog = Path.Combine(lo, "Programs", ph.Title); Directory.CreateDirectory(prog); File.WriteAllText(Path.Combine(prog, "HallowPhotos.exe"), "not a real exe");
                    Directory.CreateDirectory(Path.Combine(data, "thumbs")); File.WriteAllText(Path.Combine(data, "settings.json"), settings(libDir));
                    File.WriteAllText(Path.Combine(data, "library.json"), "{}"); File.WriteAllText(Path.Combine(data, "receive.json"), "{\"receive\":true}");
                    File.WriteAllText(Path.Combine(sm, ph.Title + ".lnk"), "x"); File.WriteAllText(Path.Combine(dt, ph.Title + ".lnk"), "x");
                    lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear();
                    Uninstaller.RecordRecycle = true;
                    try { return Uninstaller.Uninstall(ph, withData, false, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                };
                Func<string> logText = () => string.Join(" | ", Uninstaller.TestLog.Select(l => l.Replace(root, "<tmp>")));
                File.WriteAllText(Path.Combine(data, "settings.json"), settings(lib));
                var kept = Uninstaller.KeptFolders(ph);
                Ok(kept != null && kept.Count == 1 && kept[0] == lib && Uninstaller.DataBlocked(ph) == null, "1.25: the kept folder is its library (LibraryDir from its settings)");
                File.WriteAllText(Path.Combine(data, "settings.json"), settings(""));
                var dk = Uninstaller.KeptFolders(ph);
                Ok(dk != null && dk.Count == 1 && dk[0] == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Hallow Photos"), "1.25: no LibraryDir - the default Pictures/Hallow Photos is kept");
                var note = Uninstaller.KeptNote(ph);
                Ok(note != null && note.Contains("never touched") && note.Contains("NAS") && note.Contains("Hallow Remote stops taking photos") && note.Contains("index and thumbnails"), "1.25: the dialog's note - photos and the NAS copy never touched, Remote stops taking photos, index and thumbnails follow the tick");
                Ok(UninstallDialog.DataText(ph) == data && UninstallDialog.FooterText(ph) == "Everything removed goes to the Recycle Bin, so you can get it back.", "1.25: the tick box's line and the footer are the usual ones");

                // not ticked: program folder and shortcuts go, receive.json goes (to the Recycle Bin), settings and the library stay
                var r = run(false, lib); var log = Uninstaller.TestLog.ToList(); var progDir = Path.Combine(lo, "Programs", ph.Title);
                Ok(r.Ok && !log.Any(l => l.StartsWith("run ")) && log.Contains("recycle " + progDir) && log.Contains("recycle " + Path.Combine(sm, ph.Title + ".lnk")) && log.Contains("recycle " + Path.Combine(data, "receive.json")), "1.25: not ticked - receive.json, shortcuts and program folder to the Recycle Bin, nothing run (" + logText() + ")");
                Ok(!log.Contains("recycle " + data) && !log.Any(l => l.StartsWith("recycle " + lib)) && r.Message.Contains("Your settings stay in " + data) && r.Message.Contains("Hallow Remote stops taking photos") && r.Message.Contains("Your photos and videos are still there"), "1.25: not ticked - settings and library stay, and it says so (" + r.Message.Replace(root, "<tmp>") + ")");
                // ticked: the settings folder (index, thumbnails) goes too - never the library
                r = run(true, lib); log = Uninstaller.TestLog.ToList();
                Ok(r.Ok && log.IndexOf("recycle " + data) > log.IndexOf("recycle " + progDir) && !log.Any(l => l.StartsWith("recycle " + lib)) && r.Message.Contains("Settings and data are in the Recycle Bin"), "1.25: ticked - settings, index and thumbnails to the Recycle Bin after the program folder, the library never (" + logText() + ")");
                // a library inside the settings folder: that folder stays even when ticked (receive.json still goes)
                var inner = Path.Combine(data, "My library");
                r = run(true, inner); log = Uninstaller.TestLog.ToList();
                Ok(Uninstaller.DataBlocked(ph) != null && Uninstaller.DataBlocked(ph).Contains("photos are inside") && !log.Contains("recycle " + data) && log.Contains("recycle " + Path.Combine(data, "receive.json")) && r.Message.Contains("photos are inside"), "1.25: library inside its settings folder - the folder stays, receive.json still goes (" + r.Message.Replace(root, "<tmp>") + ")");
                // no receive.json (never received): nothing to say about Remote
                File.Delete(Path.Combine(data, "receive.json"));
                lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear(); Uninstaller.RecordRecycle = true;
                try { r = Uninstaller.Uninstall(ph, false, false, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                Ok(r.Ok && !r.Message.Contains("Hallow Remote stops"), "1.25: no receive.json - nothing said about Hallow Remote");
                Ok(File.Exists(Path.Combine(lib, "2024", "07 July", "IMG_0001.jpg")) && File.Exists(Path.Combine(lib, ".hallow-incoming", "part.tmp")) && Directory.Exists(progDir), "1.25: test mode deleted nothing (the made-up library, its staging folder and the program folder are still on disk)");
            }
            finally
            {
                Uninstaller.RecordRecycle = false;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }
        }

        // v1.26: Hallow Updates' "Start it in the tray with Windows" before it's installed (off by default, applied only after a good install,
        // the same Run value as Hallow Updates 1.3's own Settings > Tray switch), --install <App> --start-with-windows, the --list fields, and
        // Hallow Clock's wiring from its README. The Run key is a made-up HKCU key (HALLOW_SETUP_RUNKEY) that's removed afterwards - never
        // the real Run key; installs run against the local stand-in for GitHub in temp folders, and no installed app is started.
        static void NewApps126(string tmp)
        {
            var upd = Setup.Find("Updates"); var clk = Setup.Find("Clock");
            Ok(upd != null && clk != null && upd.Repo == "Dom428/hallow-updates" && clk.Repo == "Dom428/hallow-clock", "1.26: Updates and Clock are in the catalogue");
            if (upd == null || clk == null) return;
            Ok(upd.OffersStartAtInstall && !clk.OffersStartAtInstall && !Setup.Apps.Any(a => a != upd && a.OffersStartAtInstall), "1.26: only Hallow Updates offers the choice before installing");
            Ok(!upd.StartAfterInstall && Setup.Apps.All(a => !a.StartAfterInstall), "1.26: the choice is off by default");
            Ok(upd.CanStartWithWindows && clk.CanStartWithWindows && !Setup.Find("Doctor").CanStartWithWindows && !Setup.Find("Toolkit").CanStartWithWindows && !Setup.Find("Files").CanStartWithWindows, "1.26: who can start with Windows (tray apps yes; windowed apps and Toolkit no)");
            // Clock per its README: release, folder, Start with Windows --tray as HallowClock, --cmd quit first, data in %APPDATA%\HallowClock, Everyday
            Ok(clk.Exe.EndsWith(Path.Combine("Programs", "Hallow Clock", "HallowClock.exe")) && Uninstaller.QuitByCmdFirst(clk) && Uninstaller.DataDir(clk).EndsWith("HallowClock") && Setup.Section("Clock") == "Everyday" && !clk.NoTray, "1.26: Hallow Clock wired as its README asks (folder, --cmd quit first, data folder, Everyday, tray)");
            Ok(upd.Exe.EndsWith(Path.Combine("Programs", "Hallow Updates", "HallowUpdates.exe")) && Uninstaller.QuitByCmdFirst(upd) && Uninstaller.IsBusyReply(upd, "error busy updating"), "1.26: Hallow Updates wired as its README asks (folder, --cmd quit first, waits while it updates)");
            // the flag
            Ok(Cli.StartFlag(new[] { "--install", "Updates" }, "Updates") == null && !upd.StartAfterInstall, "--start-with-windows: not given - nothing changes");
            Ok(Cli.StartFlag(new[] { "--install", "Doctor", "--start-with-windows" }, "Doctor").Item1 == 2 && Cli.StartFlag(new[] { "--install", "Toolkit", "--start-with-windows" }, "Toolkit").Item2.Contains("own shortcut"), "--start-with-windows: windowed apps and Toolkit - exit 2");
            Ok(Cli.StartFlag(new[] { "--install", "Updates", "--start-with-windows" }, "updates") == null && upd.StartAfterInstall, "--start-with-windows: Updates - remembered for after the install");
            upd.StartAfterInstall = false;

            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_DRYRUN" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N"); var runKey = @"Software\" + fake + @"\Run";
            var lo = Path.Combine(tmp, "apps126");
            Func<string, string> runValue = n => { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey)) return k == null ? null : k.GetValue(n) as string; };
            try
            {
                Directory.CreateDirectory(lo);
                Environment.SetEnvironmentVariable("HALLOW_SETUP_API", "http://127.0.0.1:9/unused"); Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", lo);
                Environment.SetEnvironmentVariable("HALLOW_SETUP_RUNKEY", runKey); Environment.SetEnvironmentVariable("HALLOW_SETUP_DRYRUN", null);
                Ok(Setup.RunKey == runKey && !Setup.RunKey.EndsWith(@"CurrentVersion\Run"), "1.26: the tests use a made-up Run key");
                // not asked for: nothing written
                Ok(Setup.AfterInstall(upd, "Hallow Updates 1.3 is installed.") == "Hallow Updates 1.3 is installed." && runValue("HallowUpdates") == null, "1.26: not ticked - no Start with Windows");
                // asked for, but the exe isn't there (the install didn't really happen): nothing written
                upd.StartAfterInstall = true;
                Ok(Setup.AfterInstall(upd, "Hallow Updates 1.3 is installed.") == "Hallow Updates 1.3 is installed." && runValue("HallowUpdates") == null, "1.26: ticked but nothing installed - nothing written");
                // a failed install: nothing written (the stand-in API isn't there)
                var failed = Setup.InstallAndStart(upd, p => { });
                Ok(!Setup.Succeeded(failed) && runValue("HallowUpdates") == null && upd.StartAfterInstall, "1.26: a failed install never turns it on (" + failed + ")");
                // installed: the value Hallow Updates 1.3 writes itself
                Directory.CreateDirectory(Path.GetDirectoryName(upd.Exe)); File.WriteAllText(upd.Exe, "not a real exe");
                var m = Setup.AfterInstall(upd, "Hallow Updates 1.3 is installed.");
                Ok(m == "Hallow Updates 1.3 is installed. It starts in the tray with Windows." && runValue("HallowUpdates") == "\"" + upd.Exe + "\" --tray" && upd.StartsWithWindows && !upd.StartAfterInstall, "1.26: installed - HallowUpdates = \"<exe>\" --tray, said, and the choice is used up");
                Ok(Setup.Succeeded(m) && !Setup.Succeeded("The download doesn't match GitHub's checksum - Hallow Updates not installed. It starts in the tray with Windows."), "1.26: the added words keep a good install good (and a failed one failed)");
                upd.SetStartWithWindows(false);
                Ok(runValue("HallowUpdates") == null && !upd.StartsWithWindows, "1.26: More > Start with Windows off removes it again");
                // a windowed app never gets one, even if asked
                var doc = Setup.Find("Doctor"); doc.StartAfterInstall = true; Directory.CreateDirectory(Path.GetDirectoryName(doc.Exe)); File.WriteAllText(doc.Exe, "x");
                Ok(Setup.AfterInstall(doc, "ok.") == "ok." && runValue("HallowDoctor") == null, "1.26: a windowed app never starts with Windows");
                doc.StartAfterInstall = false;
                File.Delete(doc.Exe); File.Delete(upd.Exe);
            }
            finally
            {
                upd.StartAfterInstall = false;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }

            // the real exe against the stand-in GitHub: --install Updates --quiet --start-with-windows
            var exe = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\HallowSetup.exe"));
            var local = Path.Combine(tmp, "local126"); Directory.CreateDirectory(local);
            try
            {
                using (var gh = new FakeGitHub())
                {
                    var env = new Dictionary<string, string> { { "HALLOW_SETUP_API", gh.Url }, { "HALLOW_SETUP_LOCAL", local }, { "HALLOW_SETUP_TOOLKIT", Path.Combine(tmp, "toolkit126") }, { "HALLOW_SETUP_RUNKEY", runKey } };
                    var stub = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SetupTests.exe");
                    gh.Release("Updates", "v1.0", AppZip("Updates", stub)); gh.Release("Clock", "v1.0", AppZip("Clock", stub)); gh.Release("Doctor", "v1.0", AppZip("Doctor", stub));
                    var r = Setup_(exe, "--install Doctor --quiet --start-with-windows", env);
                    Ok(r.Item1 == 2 && !gh.Hits.Any(h => h.StartsWith("/dl/Doctor")), "--install Doctor --start-with-windows: exit 2, nothing downloaded (" + r.Item2 + ")");
                    r = Setup_(exe, "--install Clock --quiet", env);
                    Ok(r.Item1 == 0 && runValue("HallowClock") == null, "--install Clock without the flag: installed, no Start with Windows (" + r.Item2 + ")");
                    r = Setup_(exe, "--install Updates --quiet --start-with-windows", env);
                    var updExe = Path.Combine(local, @"Programs\Hallow Updates\HallowUpdates.exe");
                    Ok(r.Item1 == 0 && File.Exists(updExe) && r.Item2.EndsWith("It starts in the tray with Windows.") && runValue("HallowUpdates") == "\"" + updExe + "\" --tray", "--install Updates --start-with-windows: installed, then HallowUpdates = \"<exe>\" --tray (" + r.Item2 + ")");
                    r = Setup_(exe, "--list --json", env);
                    var list = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(r.Item2);
                    var items = ((System.Collections.ArrayList)list["items"]).Cast<Dictionary<string, object>>().ToList();
                    Func<string, Dictionary<string, object>> it = n => items.First(i => (string)i["name"] == n);
                    Ok((bool)it("Updates")["startsWithWindows"] && (bool)it("Updates")["canStartWithWindows"] && !(bool)it("Clock")["startsWithWindows"] && !(bool)it("Doctor")["canStartWithWindows"] && !(bool)it("Toolkit")["canStartWithWindows"], "--list --json: canStartWithWindows / startsWithWindows");
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey, true)) k.DeleteValue("HallowUpdates", false);
                    r = Setup_(exe, "--update Updates --quiet --start-with-windows", env);
                    Ok(r.Item1 == 0 && r.Item2.Contains("is up to date") && r.Item2.EndsWith("It starts in the tray with Windows.") && runValue("HallowUpdates") != null, "--update Updates --start-with-windows when it's up to date: turned on, nothing downloaded again (" + r.Item2 + ")");
                    Ok(!gh.Hits.Any(h => !h.StartsWith("/repos/Dom428/hallow-") && !h.StartsWith("/dl/")), "1.26: only the family's release addresses were asked for");
                }
            }
            finally { try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\" + fake, false); } catch { } }
            Ok(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\" + fake) == null, "1.26: the made-up Run key is gone again");
            Ok(Program.Version.CompareTo("1.26") >= 0, "1.26: the version is 1.26 or newer (" + Program.Version + ")");
        }

        // v1.27: Hallow NAS and Hallow Printer - the catalogue (after Photos, NAS under Home & life, Printer under Everyday), their icons (64 px
        // frame of each hallow.ico; server / print path data from their Icons.g.cs), Start with Windows (both tray apps: "<exe>" --tray, the
        // HallowNAS / HallowPrinter value their own uninstallers remove), and the uninstall: "<exe> --cmd quit" first, each one's busy answer
        // (NAS "error busy updating", Printer "error busy" = wait, nothing removed), Printer's saved scans never touched (its ScanFolder, else
        // Pictures\Scans), settings only when ticked. Test mode on temp folders only: the apps' exes are never run (CmdReply records the line,
        // TestCmdReply answers), recycles are only recorded, the registry keys are made-up names under HKCU that don't exist.
        static void NewApps127(string tmp)
        {
            var nas = Setup.Find("NAS"); var prn = Setup.Find("hallow printer");
            Ok(nas != null && prn != null && nas.Repo == "Dom428/hallow-nas" && prn.Repo == "Dom428/hallow-printer" && Setup.Find("HallowNAS") == nas && Setup.Find("Hallow NAS") == nas && Setup.Find("HallowPrinter") == prn, "1.27: Hallow NAS and Hallow Printer in the catalogue with their repos");
            if (nas == null || prn == null) return;
            var two = new[] { nas, prn };
            Ok(nas.Icon == "server" && prn.Icon == "print" && two.All(a => Icons.Get(a.Icon) != null), "1.27: icons server / print, path data in Icons.g.cs");
            int iP = Setup.Apps.IndexOf(Setup.Find("Photos"));
            Ok(Setup.Apps.IndexOf(nas) == iP + 1 && Setup.Apps.IndexOf(prn) == iP + 2 && Setup.Apps.IndexOf(prn) < Setup.Apps.IndexOf(Setup.Find("Toolkit")) && two.All(a => !a.IsToolkit), "1.27: after Photos, before Toolkit");
            Ok(Setup.Section("NAS") == "Home & life" && Setup.Section("Printer") == "Everyday", "1.27: NAS under Home & life, Printer under Everyday");
            Ok(nas.Desc.Contains("NAS") && nas.Desc.Contains("Hallow NAS for Android") && nas.Desc.Contains("asks first") && prn.Desc.Contains("account") && prn.Desc.Contains("ink") && prn.Desc.Contains("scanning"), "1.27: descriptions (NAS: asks first, its phone app; Printer: no account, ink, scanning)");
            Ok(nas.Exe.EndsWith(@"Programs\Hallow NAS\HallowNAS.exe") && prn.Exe.EndsWith(@"Programs\Hallow Printer\HallowPrinter.exe"), "1.27: installed to %LOCALAPPDATA%\\Programs\\Hallow NAS\\HallowNAS.exe and ...\\Hallow Printer\\HallowPrinter.exe (their installers' folders)");
            foreach (var a in two)
            {
                var n = a.Name.ToLowerInvariant();
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\" + n + ".png")); byte[] png = File.Exists(pf) ? File.ReadAllBytes(pf) : null;
                Ok(png != null && png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P' && (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19]) == 64 && (png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]) == 64, "1.27: src\\icons\\" + n + ".png is there (64 x 64 PNG like the others)");
                var ico = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\Hallow" + a.Name + @"\src\hallow.ico"));
                if (File.Exists(ico) && png != null) Ok(IcoFrame(File.ReadAllBytes(ico), 64) != null && IcoFrame(File.ReadAllBytes(ico), 64).SequenceEqual(png), "1.27: " + n + ".png is the 64 px frame of Hallow " + a.Name + "'s own hallow.ico");
            }
            Ok(two.All(a => !a.NoTray && a.CanStartWithWindows && !a.OffersStartAtInstall), "1.27: both are tray apps - Start with Windows (--tray) under More; no tick box before installing (only Hallow Updates has that)");
            Ok(Cli.StartFlag(new[] { "--install", "NAS", "--start-with-windows" }, "NAS") == null && nas.StartAfterInstall && Cli.StartFlag(new[] { "--install", "Printer", "--start-with-windows" }, "printer") == null && prn.StartAfterInstall, "1.27: --install NAS / Printer --start-with-windows is accepted");
            nas.StartAfterInstall = false; prn.StartAfterInstall = false;
            Ok(two.All(a => Uninstaller.QuitByCmdFirst(a) && Uninstaller.QuitAlways(a) && Uninstaller.QuitWaitMs(a) == 15000 && !Uninstaller.NeverForced(a) && Uninstaller.LocalDataDir(a) == null), "1.27: both hear \"--cmd quit\" first, always; 15 s wait; not never-forced; no second data folder");
            Ok(Uninstaller.IsBusyReply(nas, "error busy updating") && !Uninstaller.IsBusyReply(nas, "error busy") && !Uninstaller.IsBusyReply(nas, "ok") && Uninstaller.IsBusyReply(prn, "error busy") && Uninstaller.IsBusyReply(prn, " error busy\r")
                && !Uninstaller.IsBusyReply(prn, "ok") && !Uninstaller.IsBusyReply(prn, "error busybody") && !Uninstaller.IsBusyReply(Setup.Find("Photos"), "error busy"), "1.27: busy = NAS \"error busy updating\" (what its quit says while it updates the NAS), Printer \"error busy\" (fixing or scanning)");

            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_APPDATA", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP", "HALLOW_SETUP_PROGRAMDATA", "HALLOW_SETUP_REGROOT", "HALLOW_SETUP_PIPE" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var root = Path.Combine(tmp, "apps127"); var lo = Path.Combine(root, "local"); var ad = Path.Combine(root, "appdata"); var sm = Path.Combine(root, "startmenu"); var dt = Path.Combine(root, "desktop"); var pd = Path.Combine(root, "programdata");
            var scans = Path.Combine(root, "pictures", "Scans");
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N");   // never created: every registry step finds nothing there
            try
            {
                foreach (var d in new[] { lo, ad, sm, dt, pd, scans }) Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(scans, "Scan 2026-01-02 10.00.pdf"), "made-up scan");
                var vals = new Dictionary<string, string> { { "HALLOW_SETUP_API", "http://127.0.0.1:9/unused" }, { "HALLOW_SETUP_LOCAL", lo }, { "HALLOW_SETUP_RUNKEY", @"Software\" + fake + @"\Run" }, { "HALLOW_SETUP_APPDATA", ad },
                    { "HALLOW_SETUP_PROGRAMS", sm }, { "HALLOW_SETUP_DESKTOP", dt }, { "HALLOW_SETUP_PROGRAMDATA", pd }, { "HALLOW_SETUP_REGROOT", @"Software\" + fake }, { "HALLOW_SETUP_PIPE", fake } };
                foreach (var kv in vals) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                Ok(Setup.TestMode && Uninstaller.TestGuard() == null, "1.27: test mode with every place pointing at temp folders / made-up keys");
                Ok(two.All(a => !a.StartsWithWindows && Uninstaller.DataDir(a) == Path.Combine(ad, "Hallow" + a.Name)), "1.27: no Start with Windows value read (the made-up key); settings in %APPDATA%\\HallowNAS / HallowPrinter");
                Ok(Uninstaller.PipeName(nas).StartsWith(fake + ".NAS.") && Uninstaller.PipeName(prn).StartsWith(fake + ".Printer."), "1.27: family pipe names NAS / Printer (HallowFamily.<App>.<user>)");
                var pdata = Uninstaller.DataDir(prn); Directory.CreateDirectory(pdata);
                Func<string, string> psettings = dir => "{\"Look\":\"follow\",\"ScanFolder\":" + new JavaScriptSerializer().Serialize(dir) + ",\"ScanFormat\":\"pdf\"}";
                File.WriteAllText(Path.Combine(pdata, "settings.json"), psettings(scans));
                var kept = Uninstaller.KeptFolders(prn);
                Ok(kept != null && kept.Count == 1 && kept[0] == scans && Uninstaller.DataBlocked(prn) == null, "1.27: Printer's kept folder is its scans folder (ScanFolder from its settings)");
                File.WriteAllText(Path.Combine(pdata, "settings.json"), psettings(""));
                kept = Uninstaller.KeptFolders(prn);
                Ok(kept != null && kept.Count == 1 && kept[0] == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Scans"), "1.27: no ScanFolder - the default Pictures\\Scans is kept");
                Ok(Uninstaller.KeptFolders(nas) != null && Uninstaller.KeptFolders(nas).Count == 0 && Uninstaller.DataBlocked(nas) == null, "1.27: NAS keeps no folder on this PC (nothing of yours is in it); its settings can go when ticked");
                var nn = Uninstaller.KeptNote(nas); var pn = Uninstaller.KeptNote(prn);
                Ok(nn != null && nn.Contains("Nothing on your NAS changes") && nn.Contains("agent") && nn.Contains("paired phones") && nn.Contains("quit first") && nn.Contains("wait") && nn.Contains("fingerprint"), "1.27: NAS's note - nothing on the NAS changes (services, agent, phones, backups), quit first, wait while it updates, fingerprint follows the tick");
                Ok(pn != null && pn.Contains("printers stay") && pn.Contains("never touched") && pn.Contains("Pictures") && pn.Contains("quit first") && pn.Contains("wait"), "1.27: Printer's note - printers stay, scans never touched (and where), quit first, wait while it fixes or scans");
                Ok(UninstallDialog.DataText(nas).StartsWith(Uninstaller.DataDir(nas)) && UninstallDialog.DataText(nas).Contains("fingerprint") && UninstallDialog.DataText(prn) == Uninstaller.DataDir(prn)
                    && UninstallDialog.FooterText(nas).Contains("Recycle Bin") && UninstallDialog.FooterText(nas).Contains("fingerprint") && UninstallDialog.FooterText(prn) == "Everything removed goes to the Recycle Bin, so you can get it back.", "1.27: the tick box's line and the footer (NAS names the trusted fingerprint)");

                Func<HallowApp, bool, bool, UninstallResult> run = (a, withData, force) =>
                {
                    var prog = Path.Combine(lo, "Programs", a.Title); Directory.CreateDirectory(prog); File.WriteAllText(Path.Combine(prog, "Hallow" + a.Name + ".exe"), "not a real exe");
                    var data = Uninstaller.DataDir(a); Directory.CreateDirectory(data);
                    File.WriteAllText(Path.Combine(data, "settings.json"), a == prn ? psettings(scans) : "{\"Host\":\"nas.example\",\"User\":\"made-up\"}");
                    if (a == nas) File.WriteAllText(Path.Combine(data, "known_hosts"), "nas.example ssh-ed25519 AAAAmadeup");
                    File.WriteAllText(Path.Combine(sm, a.Title + ".lnk"), "x"); File.WriteAllText(Path.Combine(dt, a.Title + ".lnk"), "x");
                    lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear();
                    Uninstaller.RecordRecycle = true;
                    try { return Uninstaller.Uninstall(a, withData, force, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                };
                Func<string> logText = () => string.Join(" | ", Uninstaller.TestLog.Select(l => l.Replace(root, "<tmp>")));
                foreach (var a in two)
                {
                    Uninstaller.TestCmdReply = "ok";
                    var r = run(a, false, false); var log = Uninstaller.TestLog.ToList(); var prog = Path.Combine(lo, "Programs", a.Title); var data = Uninstaller.DataDir(a);
                    int iQuit = log.IndexOf("run Hallow" + a.Name + ".exe --cmd quit"), iProg = log.IndexOf("recycle " + prog), iLnk = log.IndexOf("recycle " + Path.Combine(sm, a.Title + ".lnk"));
                    Ok(iQuit == 0 && iLnk > iQuit && iProg > iQuit && log.Count(l => l.StartsWith("run ")) == 1 && r.Ok && !r.Busy && !r.StillRunning, "1.27: " + a.Name + " - --cmd quit first, then shortcuts and program folder (" + logText() + ")");
                    Ok(!log.Contains("recycle " + data) && !log.Any(l => l.StartsWith("recycle " + scans)) && r.Message.Contains("Your settings stay in " + data), "1.27: " + a.Name + " - not ticked: settings stay, and it says so (" + r.Message.Replace(root, "<tmp>") + ")");
                    Ok(a == nas ? r.Message.StartsWith("Hallow NAS is uninstalled. Nothing on your NAS was changed.") : r.Message.StartsWith("Hallow Printer is uninstalled. Your printers and saved scans are still there."), "1.27: " + a.Name + " - the result says what stayed (" + r.Message.Replace(root, "<tmp>") + ")");
                    r = run(a, true, false); log = Uninstaller.TestLog.ToList();
                    Ok(r.Ok && log.IndexOf("recycle " + data) > log.IndexOf("recycle " + prog) && !log.Any(l => l.StartsWith("recycle " + scans)) && r.Message.Contains("Settings and data are in the Recycle Bin"), "1.27: " + a.Name + " - ticked: settings to the Recycle Bin after the program folder, never the scans (" + logText() + ")");
                }
                // scans inside Hallow Printer's settings folder: that folder stays even when ticked
                var inner = Path.Combine(pdata, "My scans");
                File.WriteAllText(Path.Combine(pdata, "settings.json"), psettings(inner));
                Ok(Uninstaller.DataBlocked(prn) != null && Uninstaller.DataBlocked(prn).Contains("scans are inside"), "1.27: scans inside Printer's settings folder - the box can't be ticked (" + Uninstaller.DataBlocked(prn).Replace(root, "<tmp>") + ")");
                // busy: NAS "error busy updating", Printer "error busy" - stop after quit, remove nothing, say wait (even with force)
                foreach (var t in new[] { Tuple.Create(nas, "error busy updating", "on your NAS"), Tuple.Create(prn, "error busy", "fixing a printer or scanning") })
                    foreach (var force in new[] { false, true })
                    {
                        Uninstaller.TestCmdReply = t.Item2;
                        var rb = run(t.Item1, true, force); var lb = Uninstaller.TestLog.ToList();
                        Ok(rb.Busy && !rb.Ok && !rb.StillRunning && rb.Message.Contains("wait") && rb.Message.Contains(t.Item3) && rb.Message.Contains("nothing was removed") && lb.Count == 1 && lb[0] == "run Hallow" + t.Item1.Name + ".exe --cmd quit"
                            && File.Exists(Path.Combine(lo, "Programs", t.Item1.Title, "Hallow" + t.Item1.Name + ".exe")), "1.27: " + t.Item1.Name + " \"" + t.Item2 + "\"" + (force ? " (even with force)" : "") + " - stops after quit, removes nothing, says wait (" + rb.Message + ")");
                    }
                // NAS answering a plain "error busy" (not its quit's answer) doesn't stop the uninstall
                Uninstaller.TestCmdReply = "error busy";
                var rn = run(nas, false, false);
                Ok(rn.Ok && !rn.Busy && Uninstaller.TestLog.Contains("recycle " + Path.Combine(lo, "Programs", nas.Title)), "1.27: NAS answering a plain \"error busy\" doesn't stop the uninstall (" + logText() + ")");
                Uninstaller.TestCmdReply = null;
                Ok(File.Exists(Path.Combine(scans, "Scan 2026-01-02 10.00.pdf")) && Directory.Exists(Path.Combine(lo, "Programs", prn.Title)) && File.Exists(Path.Combine(Uninstaller.DataDir(nas), "known_hosts")), "1.27: test mode deleted nothing (the made-up scan, program folder and NAS settings still on disk)");
            }
            finally
            {
                Uninstaller.RecordRecycle = false; Uninstaller.TestCmdReply = null; nas.StartAfterInstall = false; prn.StartAfterInstall = false;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }
            Ok(Program.Version.CompareTo("1.27") >= 0, "1.27: the version is 1.27 or newer (" + Program.Version + ")");
        }

        // v1.28: Hallow Messages and Hallow Calculator - the catalogue (after Printer, Messages under Home & life, Calculator under Everyday),
        // their icons (64 px frame of each hallow.ico; comment / calculator path data from their Icons.g.cs), Start with Windows (Messages is a
        // tray app: "<exe>" --tray, the HallowMessages value its own switch writes; Calculator is a window - none), and the uninstall: "<exe>
        // --cmd quit" first, Messages' busy answer ("error busy" while it sends a text = wait, nothing removed), Calculator always quits, settings
        // only when ticked. Test mode on temp folders only: the apps' exes are never run (CmdReply records the line, TestCmdReply answers),
        // recycles are only recorded, the registry keys are made-up names under HKCU that don't exist.
        static void NewApps128(string tmp)
        {
            var msg = Setup.Find("Messages"); var calc = Setup.Find("hallow calculator");
            Ok(msg != null && calc != null && msg.Repo == "Dom428/hallow-messages" && calc.Repo == "Dom428/hallow-calculator" && Setup.Find("HallowMessages") == msg && Setup.Find("Hallow Messages") == msg && Setup.Find("HallowCalculator") == calc, "1.28: Hallow Messages and Hallow Calculator in the catalogue with their repos");
            if (msg == null || calc == null) return;
            var two = new[] { msg, calc };
            Ok(msg.Icon == "comment" && calc.Icon == "calculator" && two.All(a => Icons.Get(a.Icon) != null), "1.28: icons comment / calculator, path data in Icons.g.cs");
            int iPr = Setup.Apps.IndexOf(Setup.Find("Printer"));
            Ok(Setup.Apps.IndexOf(msg) == iPr + 1 && Setup.Apps.IndexOf(calc) == iPr + 2 && Setup.Apps.IndexOf(calc) + 1 == Setup.Apps.IndexOf(Setup.Find("Toolkit")) && two.All(a => !a.IsToolkit), "1.28: after Printer, before Toolkit");
            Ok(Setup.Section("Messages") == "Home & life" && Setup.Section("Calculator") == "Everyday", "1.28: Messages under Home & life, Calculator under Everyday");
            Ok(msg.Desc.Contains("texts") && msg.Desc.Contains("calls") && msg.Desc.Contains("Hallow Remote 1.31") && msg.Desc.Contains("Remote for Android 1.8")
                && calc.Desc.Contains("12% of 84") && calc.Desc.Contains("programmer") && calc.Desc.Contains("units") && calc.Desc.Contains("gamer") && calc.Desc.Contains("mini window"), "1.28: descriptions (Messages: texts, calls, needs Hallow Remote 1.31 / Remote for Android 1.8; Calculator: natural input, programmer, units, gamer tools, mini window)");
            Ok(msg.Exe.EndsWith(@"Programs\Hallow Messages\HallowMessages.exe") && calc.Exe.EndsWith(@"Programs\Hallow Calculator\HallowCalculator.exe"), "1.28: installed to %LOCALAPPDATA%\\Programs\\Hallow Messages\\HallowMessages.exe and ...\\Hallow Calculator\\HallowCalculator.exe (their installers' folders)");
            foreach (var a in two)
            {
                var n = a.Name.ToLowerInvariant();
                var pf = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\src\icons\" + n + ".png")); byte[] png = File.Exists(pf) ? File.ReadAllBytes(pf) : null;
                Ok(png != null && png.Length > 24 && png[0] == 0x89 && png[1] == (byte)'P' && (png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19]) == 64 && (png[20] << 24 | png[21] << 16 | png[22] << 8 | png[23]) == 64, "1.28: src\\icons\\" + n + ".png is there (64 x 64 PNG like the others)");
                var ico = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\Hallow" + a.Name + @"\src\hallow.ico"));
                if (File.Exists(ico) && png != null) Ok(IcoFrame(File.ReadAllBytes(ico), 64) != null && IcoFrame(File.ReadAllBytes(ico), 64).SequenceEqual(png), "1.28: " + n + ".png is the 64 px frame of Hallow " + a.Name + "'s own hallow.ico");
            }
            Ok(!msg.NoTray && msg.CanStartWithWindows && !msg.OffersStartAtInstall, "1.28: Messages is a tray app - Start with Windows (--tray) under More; no tick box before installing (only Hallow Updates has that)");
            Ok(!calc.NoTray && calc.CanStartWithWindows && !calc.OffersStartAtInstall, "1.28.1: Calculator 1.1 has Start with Windows (--tray, its tray icon always shows); no tick box before installing");
            Ok(Cli.StartFlag(new[] { "--install", "Messages", "--start-with-windows" }, "messages") == null && msg.StartAfterInstall, "1.28: --install Messages --start-with-windows is accepted");
            var cf = Cli.StartFlag(new[] { "--install", "Calculator", "--start-with-windows" }, "Calculator");
            Ok(cf == null && calc.StartAfterInstall, "1.28.1: --install Calculator --start-with-windows is accepted");
            msg.StartAfterInstall = false; calc.StartAfterInstall = false;
            Ok(two.All(a => Uninstaller.QuitByCmdFirst(a) && Uninstaller.QuitAlways(a) && Uninstaller.QuitWaitMs(a) == 15000 && !Uninstaller.NeverForced(a) && Uninstaller.LocalDataDir(a) == null), "1.28: both hear \"--cmd quit\" first, always; 15 s wait; not never-forced; no second data folder");
            Ok(Uninstaller.IsBusyReply(msg, "error busy") && Uninstaller.IsBusyReply(msg, " error busy\r") && !Uninstaller.IsBusyReply(msg, "ok") && !Uninstaller.IsBusyReply(msg, "error busybody")
                && !Uninstaller.IsBusyReply(calc, "error busy") && !Uninstaller.IsBusyReply(calc, "ok"), "1.28: busy = Messages \"error busy\" (what its quit says while a text is being sent); Calculator never says busy to quit");

            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_RUNKEY", "HALLOW_SETUP_APPDATA", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP", "HALLOW_SETUP_PROGRAMDATA", "HALLOW_SETUP_REGROOT", "HALLOW_SETUP_PIPE" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var root = Path.Combine(tmp, "apps128"); var lo = Path.Combine(root, "local"); var ad = Path.Combine(root, "appdata"); var sm = Path.Combine(root, "startmenu"); var dt = Path.Combine(root, "desktop"); var pd = Path.Combine(root, "programdata");
            var fake = "HallowSetupTest-" + Guid.NewGuid().ToString("N");   // never created: every registry step finds nothing there
            try
            {
                foreach (var d in new[] { lo, ad, sm, dt, pd }) Directory.CreateDirectory(d);
                var vals = new Dictionary<string, string> { { "HALLOW_SETUP_API", "http://127.0.0.1:9/unused" }, { "HALLOW_SETUP_LOCAL", lo }, { "HALLOW_SETUP_RUNKEY", @"Software\" + fake + @"\Run" }, { "HALLOW_SETUP_APPDATA", ad },
                    { "HALLOW_SETUP_PROGRAMS", sm }, { "HALLOW_SETUP_DESKTOP", dt }, { "HALLOW_SETUP_PROGRAMDATA", pd }, { "HALLOW_SETUP_REGROOT", @"Software\" + fake }, { "HALLOW_SETUP_PIPE", fake } };
                foreach (var kv in vals) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
                Ok(Setup.TestMode && Uninstaller.TestGuard() == null, "1.28: test mode with every place pointing at temp folders / made-up keys");
                Ok(two.All(a => !a.StartsWithWindows && Uninstaller.DataDir(a) == Path.Combine(ad, "Hallow" + a.Name)), "1.28: no Start with Windows value read (the made-up key); settings in %APPDATA%\\HallowMessages / HallowCalculator");
                Ok(Uninstaller.PipeName(msg).StartsWith(fake + ".Messages.") && Uninstaller.PipeName(calc).StartsWith(fake + ".Calculator."), "1.28: family pipe names Messages / Calculator (HallowFamily.<App>.<user>)");
                Ok(two.All(a => Uninstaller.KeptFolders(a) != null && Uninstaller.KeptFolders(a).Count == 0 && Uninstaller.DataBlocked(a) == null), "1.28: neither keeps a folder on this PC (Messages never stores your texts here); their settings can go when ticked");
                var mn = Uninstaller.KeptNote(msg); var cn = Uninstaller.KeptNote(calc);
                Ok(mn != null && mn.Contains("texts stay on your phone") && mn.Contains("Forget all messages on this PC") && mn.Contains("Hallow Remote") && mn.Contains("quit first") && mn.Contains("sending a text") && mn.Contains("wait") && mn.Contains("pins and read marks"), "1.28: Messages' note - texts stay on the phone, Remote's copy until its Forget, quit first, wait while it sends, pins follow the tick");
                Ok(cn != null && cn.Contains("quit first") && cn.Contains("hotkey") && cn.Contains(Uninstaller.DataDir(calc)) && cn.Contains("history"), "1.28: Calculator's note - quit first (lets go of its hotkey), settings and history stay unless ticked");
                Ok(UninstallDialog.DataText(msg).StartsWith(Uninstaller.DataDir(msg)) && UninstallDialog.DataText(msg).Contains("pins and read marks") && UninstallDialog.DataText(msg).Contains("never your texts")
                    && UninstallDialog.DataText(calc).StartsWith(Uninstaller.DataDir(calc)) && UninstallDialog.DataText(calc).Contains("history tape")
                    && UninstallDialog.FooterText(msg) == "Everything removed goes to the Recycle Bin, so you can get it back." && UninstallDialog.FooterText(calc).Contains("Recycle Bin") && UninstallDialog.FooterText(calc).Contains("history tape"), "1.28: the tick box's line and the footer (Messages: pins and read marks, never texts; Calculator: history tape)");

                Func<HallowApp, bool, bool, UninstallResult> run = (a, withData, force) =>
                {
                    var prog = Path.Combine(lo, "Programs", a.Title); Directory.CreateDirectory(prog); File.WriteAllText(Path.Combine(prog, "Hallow" + a.Name + ".exe"), "not a real exe");
                    var data = Uninstaller.DataDir(a); Directory.CreateDirectory(data);
                    File.WriteAllText(Path.Combine(data, "settings.json"), a == msg ? "{\"Look\":\"follow\",\"Notices\":true}" : "{\"Look\":\"follow\",\"KeepHistory\":true}");
                    File.WriteAllText(Path.Combine(data, a == msg ? "local.json" : "history.json"), a == msg ? "{\"Pinned\":[\"made-up-id\"]}" : "[{\"In\":\"12% of 84\",\"Out\":\"10.08\"}]");
                    File.WriteAllText(Path.Combine(sm, a.Title + ".lnk"), "x"); File.WriteAllText(Path.Combine(dt, a.Title + ".lnk"), "x");
                    lock (Uninstaller.TestLog) Uninstaller.TestLog.Clear();
                    Uninstaller.RecordRecycle = true;
                    try { return Uninstaller.Uninstall(a, withData, force, p => { }); } finally { Uninstaller.RecordRecycle = false; }
                };
                Func<string> logText = () => string.Join(" | ", Uninstaller.TestLog.Select(l => l.Replace(root, "<tmp>")));
                foreach (var a in two)
                {
                    Uninstaller.TestCmdReply = "ok";
                    var r = run(a, false, false); var log = Uninstaller.TestLog.ToList(); var prog = Path.Combine(lo, "Programs", a.Title); var data = Uninstaller.DataDir(a);
                    int iQuit = log.IndexOf("run Hallow" + a.Name + ".exe --cmd quit"), iProg = log.IndexOf("recycle " + prog), iLnk = log.IndexOf("recycle " + Path.Combine(sm, a.Title + ".lnk"));
                    Ok(iQuit == 0 && iLnk > iQuit && iProg > iQuit && log.Count(l => l.StartsWith("run ")) == 1 && r.Ok && !r.Busy && !r.StillRunning, "1.28: " + a.Name + " - --cmd quit first, then shortcuts and program folder (" + logText() + ")");
                    Ok(!log.Contains("recycle " + data) && r.Message.Contains("Your settings stay in " + data), "1.28: " + a.Name + " - not ticked: settings stay, and it says so (" + r.Message.Replace(root, "<tmp>") + ")");
                    Ok(a == msg ? r.Message.StartsWith("Hallow Messages is uninstalled. Your texts are still on your phone.") : r.Message.StartsWith("Hallow Calculator is uninstalled."), "1.28: " + a.Name + " - the result says what stayed (" + r.Message.Replace(root, "<tmp>") + ")");
                    r = run(a, true, false); log = Uninstaller.TestLog.ToList();
                    Ok(r.Ok && log.IndexOf("recycle " + data) > log.IndexOf("recycle " + prog) && r.Message.Contains("Settings and data are in the Recycle Bin"), "1.28: " + a.Name + " - ticked: settings to the Recycle Bin after the program folder (" + logText() + ")");
                }
                // busy: Messages "error busy" (sending a text) - stop after quit, remove nothing, say wait (even with force)
                foreach (var force in new[] { false, true })
                {
                    Uninstaller.TestCmdReply = "error busy";
                    var rb = run(msg, true, force); var lb = Uninstaller.TestLog.ToList();
                    Ok(rb.Busy && !rb.Ok && !rb.StillRunning && rb.Message.Contains("wait") && rb.Message.Contains("sending a text") && rb.Message.Contains("nothing was removed") && lb.Count == 1 && lb[0] == "run HallowMessages.exe --cmd quit"
                        && File.Exists(Path.Combine(lo, "Programs", msg.Title, "HallowMessages.exe")), "1.28: Messages \"error busy\"" + (force ? " (even with force)" : "") + " - stops after quit, removes nothing, says wait (" + rb.Message + ")");
                }
                // Calculator answering "error busy" (its quit never does) doesn't stop the uninstall
                Uninstaller.TestCmdReply = "error busy";
                var rc = run(calc, false, false);
                Ok(rc.Ok && !rc.Busy && Uninstaller.TestLog.Contains("recycle " + Path.Combine(lo, "Programs", calc.Title)), "1.28: Calculator answering \"error busy\" doesn't stop the uninstall (" + logText() + ")");
                Uninstaller.TestCmdReply = null;
                Ok(Directory.Exists(Path.Combine(lo, "Programs", msg.Title)) && File.Exists(Path.Combine(Uninstaller.DataDir(msg), "local.json")) && File.Exists(Path.Combine(Uninstaller.DataDir(calc), "history.json")), "1.28: test mode deleted nothing (program folders and settings still on disk)");
            }
            finally
            {
                Uninstaller.RecordRecycle = false; Uninstaller.TestCmdReply = null; msg.StartAfterInstall = false; calc.StartAfterInstall = false;
                foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
            }
            Ok(Program.Version.CompareTo("1.28.1") >= 0, "1.28.1: the version is 1.28.1 or newer (" + Program.Version + ")");
        }

        static void CliTests(string tmp)        {
            // ---- the catalogue: every current family app or part
            NewApps119(tmp);
            NewApps120(tmp);
            NewApps121(tmp);
            NewApps122(tmp);
            NewApps123(tmp);
            NewApps125(tmp);
            NewApps126(tmp);
            NewApps127(tmp);
            NewApps128(tmp);
            NewApps129(tmp);   // v1.29: the catalogue vs. the repos, Shield in Install ticked, the 6-hour check, Known versions
            foreach (var n in new[] { "Hub", "Toolkit", "Mixer", "Overlay", "Remote", "Vault", "Clips", "Keys", "Assist", "Guard", "Tasks", "Browser", "VPN", "Torrents", "Financials", "Email", "Home", "Gear", "Capture", "Display", "Find", "Files", "Net", "Paint", "Notes", "Uninstall", "Doctor", "Updates", "Switch", "Clock", "Fonts", "Photos", "NAS", "Printer", "Messages", "Calculator" })
                Ok(Setup.Find(n) != null && Setup.Find(n).Repo == "Dom428/hallow-" + n.ToLowerInvariant(), "catalogue: Hallow " + n);
            Ok(Shield.Repo == "Dom428/hallow-shield", "catalogue: Hallow Shield (browser extension)");
            Ok(Setup.FindOther("Places") != null && Setup.FindOther("Places").Kind == "server" && Setup.FindOther("Authenticator") != null && Setup.FindOther("Authenticator").Kind == "phone", "catalogue: Places (NAS) and Authenticator (phone) listed, not installable");
            Ok(Setup.Apps.Select(a => a.Name).Distinct().Count() == Setup.Apps.Count && Setup.Apps.Last().IsToolkit, "catalogue: no duplicates, Toolkit last");
            Ok(Setup.Find("hub") == Setup.Find("Hub") && Setup.Find("Hallow Hub") == Setup.Find("Hub") && Setup.Find("HallowHub") == Setup.Find("Hub") && Setup.Find("\"Hallow Hub\"") == Setup.Find("Hub") && Setup.Find("nope") == null && Setup.Find("") == null, "names: hub / Hallow Hub / HallowHub");
            // ---- downloads only from the family's own GitHub releases
            Ok(Setup.AllowedDownload("https://github.com/Dom428/hallow-hub/releases/download/v2.17/Hallow.Hub.zip", "Dom428/hallow-hub"), "download: the app's own release asset is allowed");
            Ok(!Setup.AllowedDownload("https://github.com/Dom428/hallow-mixer/releases/download/v3/Hallow.Mixer.zip", "Dom428/hallow-hub"), "download: another repo's asset is refused");
            Ok(!Setup.AllowedDownload("https://example.com/Dom428/hallow-hub/releases/download/v2/x.zip", "Dom428/hallow-hub") && !Setup.AllowedDownload("http://github.com/Dom428/hallow-hub/releases/download/v2/x.zip", "Dom428/hallow-hub")
                && !Setup.AllowedDownload("https://github.com/Dom428/hallow-hub/archive/main.zip", "Dom428/hallow-hub") && !Setup.AllowedDownload("https://github.com.evil.example/Dom428/hallow-hub/releases/download/v2/x.zip", "Dom428/hallow-hub")
                && !Setup.AllowedDownload("https://github.com/Dom428/hallow-hub/releases/download/../../evil/x.zip", "Dom428/hallow-hub") && !Setup.AllowedDownload(null, "Dom428/hallow-hub"), "download: other hosts, plain http, source archives, look-alike hosts and .. are refused");
            Ok(!Setup.Succeeded("The download doesn't match GitHub's checksum - Hallow Hub not installed.") && Setup.Succeeded("Hallow Hub 2.17 is installed.") && Setup.Succeeded("Hallow Toolkit's installer is running - finish it in its window.") && !Setup.Succeeded("Hallow Hub's installer is still running."), "result: \"not installed\" isn't a success (it used to show green)");
            Ok(Cli.Check("Places", false).Item1 == 2 && Cli.Check("Authenticator", false).Item2.Contains("isn't a Windows app") && Cli.Check("Frobnicator", false).Item1 == 2 && Cli.Check("Setup", false).Item1 == 2 && Cli.Check("Hub", false) == null, "check: not Windows apps / unknown / Setup itself refused; Hub ok");
            Ok(Cli.WindowInstall(new[] { "--install", "Hub" }) == "Hub" && Cli.WindowInstall(new[] { "--install", "Hub", "--quiet" }) == null && Cli.WindowInstall(new[] { "--update", "Mixer" }) == "Mixer" && Cli.WindowInstall(new string[0]) == null, "window hand-off: --install <App> opens the window and installs it");

            // ---- the real exe against the stand-in
            var exe = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\HallowSetup.exe"));
            if (!File.Exists(exe)) { Ok(false, "HallowSetup.exe is built"); return; }
            var local = Path.Combine(tmp, "local"); Directory.CreateDirectory(local);
            using (var gh = new FakeGitHub())
            {
                var env = new Dictionary<string, string> { { "HALLOW_SETUP_API", gh.Url }, { "HALLOW_SETUP_LOCAL", local }, { "HALLOW_SETUP_TOOLKIT", Path.Combine(tmp, "toolkit") }, { "HALLOW_SETUP_RUNKEY", @"Software\HallowSetupTest\Run" } };
                var stub = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SetupTests.exe");   // any exe with a file version (Setup's own) stands in for the app
                gh.Release("Hub", "v1.0", AppZip("Hub", stub));
                gh.Release("Mixer", "v1.0", AppZip("Mixer", stub), "sha256:" + new string('0', 64));                                       // a wrong checksum
                gh.Release("Vault", "v1.0", AppZip("Vault", stub), null, "https://example.com/Hallow.Vault.zip");                          // not GitHub's own address
                gh.Release("Places", "v1.0", new byte[] { 1 });

                var r = Setup_(exe, "--list --json", env);
                Dictionary<string, object> list = null; try { list = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(r.Item2); } catch { }
                var items = list == null ? new Dictionary<string, object>[0] : ((System.Collections.ArrayList)list["items"]).Cast<Dictionary<string, object>>().ToArray();
                Ok(r.Item1 == 0 && items.Length == Setup.Apps.Count + 1 + Setup.Others.Count, "--list --json: every app, Shield and the other parts (" + items.Length + ")");
                Ok(items.Any(i => (string)i["name"] == "Hub" && (bool)i["installable"] && !(bool)i["installed"]) && items.Any(i => (string)i["name"] == "Places" && !(bool)i["installable"] && (string)i["kind"] == "server") && items.Any(i => (string)i["name"] == "Toolkit" && (bool)i["needsAdmin"]), "--list: installable / installed / kind / needsAdmin");
                Ok(!gh.Hits.Any(), "--list without --check doesn't go online");
                r = Setup_(exe, "--list --check", env);
                Ok(r.Item1 == 0 && r.Item2.Contains("Hub") && r.Item2.Contains("latest 1.0") && r.Item2.Contains("not a Windows app"), "--list --check: newest versions from the (stand-in) releases:\n" + r.Item2);

                var outFile = Path.Combine(tmp, "out.txt");
                r = Setup_(exe, "--install Hub --quiet --out \"" + outFile + "\"", env);
                var hubExe = Path.Combine(local, @"Programs\Hallow Hub\HallowHub.exe");
                Ok(r.Item1 == 0 && r.Item2.StartsWith("ok Hallow Hub 1.0 is installed.") && File.Exists(hubExe), "--install Hub --quiet: downloaded, checksum checked, its own Install.ps1 ran: " + r.Item2);
                Ok(File.Exists(outFile) && File.ReadAllText(outFile).Trim() == r.Item2, "--out: the same line in a file");
                int hits = gh.Hits.Count(h => h.StartsWith("/dl/"));
                r = Setup_(exe, "--update hallow-hub --quiet", env); Ok(r.Item1 == 2, "--update with a wrong name: exit 2 (" + r.Item2 + ")");
                r = Setup_(exe, "--update \"Hallow Hub\" --quiet", env);
                Ok(r.Item1 == 0 && r.Item2.Contains("is up to date") && gh.Hits.Count(h => h.StartsWith("/dl/")) == hits, "--update Hub: already newer than the release - nothing downloaded: " + r.Item2);
                r = Setup_(exe, "--install Hub --quiet --force", env);
                Ok(r.Item1 == 0 && gh.Hits.Count(h => h.StartsWith("/dl/")) == hits + 1, "--force reinstalls");

                r = Setup_(exe, "--install Mixer --quiet", env);
                Ok(r.Item1 == 1 && r.Item2.Contains("doesn't match GitHub's checksum") && !File.Exists(Path.Combine(local, @"Programs\Hallow Mixer\HallowMixer.exe")), "a wrong checksum: exit 1, nothing installed: " + r.Item2);
                r = Setup_(exe, "--install Vault --quiet", env);
                Ok(r.Item1 == 1 && r.Item2.Contains("isn't from its own GitHub releases") && !Directory.Exists(Path.Combine(local, @"Programs\Hallow Vault")), "a download address outside the family's releases: refused before downloading: " + r.Item2);
                r = Setup_(exe, "--update Clips --quiet", env); Ok(r.Item1 == 2 && r.Item2.Contains("isn't installed"), "--update of an app that isn't installed: exit 2");
                r = Setup_(exe, "--install Places --quiet", env); Ok(r.Item1 == 2 && r.Item2.Contains("isn't a Windows app") && !gh.Hits.Any(h => h.StartsWith("/dl/Places")), "--install Places: not a Windows app, exit 2, nothing downloaded");
                r = Setup_(exe, "--install Toolkit --quiet", env); Ok(r.Item1 == 3 && r.Item2.Contains("admin"), "--install Toolkit --quiet: needs the window (admin), exit 3");
                r = Setup_(exe, "--install Nothing --quiet", env); Ok(r.Item1 == 2 && r.Item2.Contains("Apps: Mixer, Hub"), "unknown app: exit 2 with the list");
                r = Setup_(exe, "--install", env); Ok(r.Item1 == 2 && r.Item2.StartsWith("error use:"), "--install without a name: usage");
                r = Setup_(exe, "--list --json", env);
                Ok(r.Item2.Contains("\"name\":\"Hub\",\"title\":\"Hallow Hub\",\"kind\":\"app\",\"installable\":true,\"repo\":\"Dom428/hallow-hub\",\"installed\":true,\"version\":\"" + Program.Version + "\""), "--list: Hub now installed (the stand-in has Setup's own version, " + Program.Version + ")");
                Ok(!gh.Hits.Any(h => !h.StartsWith("/repos/Dom428/hallow-") && !h.StartsWith("/dl/")), "only the family's release addresses were asked for");
            }

            // ---- the window at 1366x768: the app list scrolls, the buttons and the footer stay inside
            // v1.24: in full test mode - the local stand-in (Hub has a newer release, so a row shows Update; nothing goes online), a made-up
            // Run key and registry root (only read), temp folders
            var snap = Path.Combine(tmp, "snap");
            Tuple<int, string> s2;
            using (var gh2 = new FakeGitHub()) {
            gh2.Release("Hub", "v99.0", new byte[] { 1 });
            var senv = new Dictionary<string, string> { { "HALLOW_SETUP_API", gh2.Url }, { "HALLOW_SETUP_LOCAL", local }, { "HALLOW_SETUP_TOOLKIT", Path.Combine(tmp, "toolkit") },
                { "HALLOW_SETUP_RUNKEY", @"Software\HallowSetupTestNoSuchKey\Run" }, { "HALLOW_SETUP_REGROOT", @"Software\HallowSetupTestNoSuchKey" }, { "HALLOW_SHIELD_REGROOT", @"Software\HallowSetupTestNoSuchKey" },
                { "HALLOW_SETUP_APPDATA", Path.Combine(tmp, "snap-appdata") }, { "HALLOW_SETUP_PROGRAMS", Path.Combine(tmp, "snap-programs") }, { "HALLOW_SETUP_DESKTOP", Path.Combine(tmp, "snap-desktop") },
                { "HALLOW_SETUP_PROGRAMDATA", Path.Combine(tmp, "snap-programdata") }, { "HALLOW_SETUP_PIPE", "HallowSetupSnapTest" }, { "HALLOW_SETUP_DRYRUN", "1" } };
            s2 = Setup_(exe, "--snap \"" + snap + "\"", senv, 120000);
            Ok(!gh2.Hits.Any(h => h.StartsWith("/dl/")), "1.24: the snapshots download nothing");
            }
            var lay = File.Exists(Path.Combine(snap, "layout-728.txt")) ? File.ReadAllText(Path.Combine(snap, "layout-728.txt")) : "";
            Func<string, int> num = k => { var m = System.Text.RegularExpressions.Regex.Match(lay, k + "=(\\d+)"); return m.Success ? int.Parse(m.Groups[1].Value) : -1; };
            Ok(s2.Item1 == 0 && num("height") > 0 && num("scrollable") > 0 && num("viewport") > 150, "1366x768: the app list scrolls (" + lay + ")");
            Ok(num("buttons") > 0 && num("buttons") <= num("height") && num("footer") <= num("height") + 1, "1366x768: Install ticked / Check for updates and the footer are inside the window");
            Ok(num("rows") == Setup.Apps.Count + 1 + Setup.Others.Count, "1366x768: every app, Shield and the family parts are in the list (" + num("rows") + ")");
            Ok(num("sections") == Setup.Sections.Length + 2, "1.24: the catalogue is in " + Setup.Sections.Length + " sections plus 'Elsewhere in the family' and About (" + num("sections") + ")");
            Ok(num("right") > 0 && num("right") <= num("width"), "1.24: Install ticked is inside the window");
            foreach (var n in new[] { "main-narrow.png", "menu-main.png", @"light\main-narrow.png" }) Ok(File.Exists(Path.Combine(snap, n)), "1.24: snapshot " + n);
            CatalogueTests(tmp);
        }

        // v1.24: the sections and Open (test mode: nothing is started)
        static void CatalogueTests(string tmp)
        {
            Ok(Setup.Apps.All(a => Setup.Sections.Contains(Setup.Section(a.Name))) && Setup.Sections.Contains(Setup.Section("Shield")), "1.24: every app and Hallow Shield has a section");
            Ok(Setup.Section("Hub") == "Gaming" && Setup.Section("Toolkit") == "PC care" && Setup.Section("Keys") == "Privacy & security" && Setup.Section("Nothing") == "More", "1.24: sections - Hub in Gaming, Toolkit in PC care, an unknown app under More");
            Ok(Setup.Sections.All(s => Setup.Apps.Any(a => Setup.Section(a.Name) == s)), "1.24: no empty section");
            var names = new[] { "HALLOW_SETUP_API", "HALLOW_SETUP_LOCAL", "HALLOW_SETUP_TOOLKIT", "HALLOW_SETUP_PROGRAMS", "HALLOW_SETUP_DESKTOP" };
            var keep = names.ToDictionary(n => n, n => Environment.GetEnvironmentVariable(n));
            var lo = Path.Combine(tmp, "open-local"); var tk = Path.Combine(tmp, "open-toolkit"); var pr = Path.Combine(tmp, "open-programs"); var de = Path.Combine(tmp, "open-desktop");
            try
            {
                Environment.SetEnvironmentVariable("HALLOW_SETUP_API", "http://127.0.0.1:9/unused"); Environment.SetEnvironmentVariable("HALLOW_SETUP_LOCAL", lo); Environment.SetEnvironmentVariable("HALLOW_SETUP_TOOLKIT", tk);
                Environment.SetEnvironmentVariable("HALLOW_SETUP_PROGRAMS", pr); Environment.SetEnvironmentVariable("HALLOW_SETUP_DESKTOP", de);
                var hub = Setup.Find("Hub"); var tool = Setup.Find("Toolkit");
                Ok(Setup.Open(hub).Contains("isn't installed") && Setup.OpenTarget(hub) == null, "1.24: Open - not installed");
                Directory.CreateDirectory(Path.GetDirectoryName(hub.Exe)); File.WriteAllText(hub.Exe, "stand-in");
                Ok(Setup.OpenTarget(hub) == hub.Exe && Setup.Open(hub).StartsWith("Test run - would open HallowHub.exe"), "1.24: Open starts the app's own exe (test mode: nothing started)");
                Directory.CreateDirectory(tk); File.WriteAllText(tool.Exe, "# stand-in");
                Ok(Setup.OpenTarget(tool) == null && Setup.Open(tool).Contains("shortcut"), "1.24: Open Toolkit without a shortcut - says where it starts from");
                Directory.CreateDirectory(de); File.WriteAllText(Path.Combine(de, "Hallow Toolkit.lnk"), "stand-in");
                Ok(Setup.OpenTarget(tool) == Path.Combine(de, "Hallow Toolkit.lnk") && Setup.Open(tool).StartsWith("Test run"), "1.24: Open Toolkit uses its own shortcut (it starts as admin)");
            }
            finally { foreach (var kv in keep) Environment.SetEnvironmentVariable(kv.Key, kv.Value); }
        }
    }
}
