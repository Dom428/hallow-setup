// Hallow Setup - one window to install, update and start-with-Windows the Hallow family:
// Mixer, Hub, Vault, Overlay, Remote, Clips, Keys, Assist, Guard, Tasks, Browser, VPN, Torrents, Financials, Home, Email, Gear, Capture, Display, Find, Files, Net, Paint, Notes, Uninstall, Doctor, Updates, Switch, Clock, Fonts, Photos, NAS, Printer, Messages, Calculator and Toolkit. Nothing is downloaded until you click Install or Update.
// v1.3: Uninstall per app (Uninstall.cs, UninstallDialog.cs).
// v1.4: Hallow Assist in the list.
// v1.5: Hallow Guard in the list.
// v1.6: Hallow Shield (browser extension) in the list: install / update its unpacked folder, open the browsers'
//       extension pages when you click, uninstall to the Recycle Bin (Shield.cs).
// v1.8: the window fits the screen: never taller than the monitor's working area and kept on it, the app list scrolls,
//       and the Shield steps scroll into view when they open. Shield 1.6+: its Hallow family bridge is registered
//       (per user) after Shield is unpacked (Shield.cs).
// v1.10: light and dark mode - follows the mode picked in Hallow Toolkit (theme.json), or Setup's own Look (Follow Hallow /
//       Light / Dark, at the bottom right); changes live (Look.cs).
// v1.13: Hallow VPN in the list; its uninstall removes the per-user "Hallow VPN" connection and offers to remove its kill switch (UAC).
// v1.14: Hallow Torrents in the list; its uninstall removes its per-user .torrent / magnet handler (only where it points at Hallow Torrents).
// v1.15: Hallow Financials in the list; its uninstall never touches its encrypted vault (like Hallow Keys').
// v1.16: Hallow Home in the list; uninstalling it leaves Home Assistant on the NAS alone (and moves its live-view WebView2 cache to the Recycle Bin with the data).
// v1.17: Hallow Email in the list; uninstalling it never touches mail on the servers (and moves its WebView2 scratch folder to the Recycle Bin with the data).
// v1.18: --install / --update <App> and --list for Hub and Remote (Cli.cs); Hallow Gear in the list, Places and Authenticator shown (not Windows apps);
//       downloads only from the family's own GitHub release addresses; the window can be resized / maximised.
// v1.19: Hallow Capture and Hallow Display in the list; uninstalling Capture deletes its clipboard history for good (its captures folder
//       stays), and Display is asked to quit (pipe, else "--cmd quit") and given 30 s to put every display change back first.
// v1.20: Hallow Find in the list; uninstalling it sends "--cmd quit" first and always deletes its file index (%LOCALAPPDATA%\HallowFind)
//       for good - its settings (%APPDATA%\HallowFind) follow "Also remove my settings and data" like every app's.
// v1.21: Hallow Files in the list (no Start with Windows - it's windowed, like Browser); uninstalling it runs "HallowFiles.exe --cmd quit",
//       then "HallowFiles.exe --undo-default-fm" (File Explorer opens folders again) before the program folder goes.
// v1.22: Hallow Net (Start with Windows --tray), Hallow Paint, Hallow Notes and Hallow Uninstall (windowed: no Start with Windows) in the list;
//       each hears "--cmd quit" first when uninstalled. Net's history goes for good; Notes' backups of unsaved text and Uninstall's
//       registry backups only when "Also remove my settings and data" is ticked; Hallow Uninstall busy removing = wait, never forced.
// v1.23: Hallow Doctor and Hallow Fonts (windowed: no Start with Windows), Hallow Updates, Hallow Switch and Hallow Clock (Start with Windows
//       --tray) in the list; each hears "--cmd quit" first when uninstalled. Doctor / Updates / Fonts busy = wait; Doctor's dumps and reports,
//       Updates' history, Clock's alarms and Fonts' collections go only when "Also remove my settings and data" is ticked (the dialog says so).
// v1.24: a cleaner, calmer look matching Hallow Hub - a top bar, the catalogue in sections with calm rows (icon, name, one line, one action:
//       Install / Update / Open; Start with Windows, Reinstall and Uninstall under each row's More), Look in the top bar's More menu, a slim status bar.
// v1.25: Hallow Photos (a tray app: Start with Windows --tray) in the list, under Home & life. Its photo library and NAS copy are never
//       touched; its receive.json always goes so Hallow Remote stops taking photos; settings, index and thumbnails only when ticked.
// v1.26: Hallow Updates' row offers "Start it in the tray with Windows" before it's installed (off by default; turned on once the
//       install worked - the same Run value as its own Settings > Tray switch), and --install Updates --start-with-windows does the same.
// v1.27: Hallow NAS (Home & life) and Hallow Printer (Everyday) in the list - tray apps (Start with Windows --tray). Each hears "--cmd quit"
//       first when uninstalled; busy (NAS updating the NAS, Printer fixing a printer or scanning) = wait. Nothing on the NAS changes;
//       Windows' printers and the saved scans stay.
// v1.28: Hallow Messages (Home & life; a tray app, Start with Windows --tray; needs Hallow Remote 1.31) and Hallow Calculator (Everyday;
//       a window - no Start with Windows) in the list. Both hear "--cmd quit" first when uninstalled; Messages sending a text = wait.
// v1.29: the catalogue caught up (each app's newest version as Known, shorter descriptions); Hallow Shield can be ticked for Install
//       ticked (ticked by itself when an update is out); GitHub is asked again every 6 hours while the window stays open; when GitHub
//       can't be reached, the versions this Setup knows show what's newer than this PC's.
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("Hallow Setup")]
[assembly: AssemblyProduct("Hallow Setup")]
[assembly: AssemblyDescription("Install and update the Hallow apps")]
[assembly: AssemblyVersion("1.36.0.0")]
[assembly: AssemblyFileVersion("1.36.0.0")]

namespace HallowSetup
{
    public static class Program
    {
        public const string Version = "1.36";
        public static string AccentHex = "#F07820";
        static string ThemeXaml;
        // v1.10: Theme.xaml in light or dark with the Hallow accent picked in Hallow Toolkit (if any)
        static ResourceDictionary LoadTheme(bool light)
        {
            Look.Light = light; AccentHex = Setup.Accent() ?? "#F07820";
            return (ResourceDictionary)XamlReader.Parse(Look.Theme(ThemeXaml, AccentHex, light));
        }
        public static void ApplyTheme(bool light)
        {
            var md = Application.Current.Resources.MergedDictionaries; var d = LoadTheme(light);
            if (md.Count > 0) md[0] = d; else md.Add(d);
        }
        [STAThread]
        public static void Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            string xaml;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowSetup.Theme.xaml")) using (var r = new System.IO.StreamReader(s)) xaml = r.ReadToEnd();
            ThemeXaml = xaml;
            app.Resources.MergedDictionaries.Add(LoadTheme(Look.CurrentLight()));   // v1.10: light or dark, and the Hallow accent
            if (Cli.Wants(args))   // v1.18: --list / --install <App> / --update <App> (Cli.cs)
            {
                var code = Cli.Run(args); if (code != null) { Environment.ExitCode = code.Value; return; }
            }
            int ti = Array.IndexOf(args, "--test-install");   // developer tests only (needs the HALLOW_SETUP_API stand-in): install one app, write the result to a file
            if (ti >= 0 && ti + 2 < args.Length && Setup.TestMode)
            {
                var a = Setup.Apps.FirstOrDefault(x => string.Equals(x.Name, args[ti + 1], StringComparison.OrdinalIgnoreCase)); string res;
                try { if (a != null && Array.IndexOf(args, "--start-with-windows") >= 0) a.StartAfterInstall = true; res = a == null ? "no such app" : Setup.InstallAndStart(a, p => { }); } catch (Exception e) { res = "Install failed: " + e.Message; }
                System.IO.File.WriteAllText(args[ti + 2], res); return;
            }
            int mi = Array.IndexOf(args, "--test-install-all");   // developer tests only: install several, one after another
            if (mi >= 0 && mi + 2 < args.Length && Setup.TestMode)
            {
                var names = args[mi + 1].Split(',');
                var list = Setup.Apps.Where(x => names.Any(n => string.Equals(n, x.Name, StringComparison.OrdinalIgnoreCase))).ToList();
                System.IO.File.WriteAllLines(args[mi + 2], Setup.InstallMany(list, p => { })); return;
            }
            int ui = Array.IndexOf(args, "--test-selfupdate");   // developer tests only
            if (ui >= 0 && ui + 1 < args.Length && Setup.TestMode)
            {
                Setup.CheckSelf(); string r;
                try { r = "newer=" + Setup.SelfNewer() + " " + (Setup.SelfNewer() ? Setup.UpdateSelf(p => { }) ?? "started" : "-"); } catch (Exception e) { r = "failed: " + e.Message; }
                System.IO.File.WriteAllText(args[ui + 1], r); return;
            }
            int xi = Array.IndexOf(args, "--test-uninstall");   // developer tests only (all the test folders must be set): uninstall <app> <data 0/1> <force 0/1> <out>
            if (xi >= 0 && xi + 4 < args.Length && Setup.TestMode)
            {
                var a = Setup.Apps.FirstOrDefault(x => string.Equals(x.Name, args[xi + 1], StringComparison.OrdinalIgnoreCase)); string res;
                try { var r = a == null ? null : Uninstaller.Uninstall(a, args[xi + 2] == "1", args[xi + 3] == "1", p => { }); res = r == null ? "no such app" : (r.StillRunning ? "STILLRUNNING " : r.Ok ? "OK " : "FAIL ") + r.Message; }
                catch (Exception e) { res = "EXC " + e.Message; }
                System.IO.File.WriteAllText(args[xi + 4], res); return;
            }
            // v1.6 developer tests only (need the HALLOW_SETUP_API stand-in and HALLOW_SETUP_LOCAL): Hallow Shield
            int hi = Array.IndexOf(args, "--test-shield");   // --test-shield <chrome|firefox|versions|uninstall|open> <out>
            if (hi >= 0 && hi + 2 < args.Length && Setup.TestMode)
            {
                string res; var what = args[hi + 1];
                try
                {
                    if (what == "versions") { Shield.CheckLatest(); res = "latest=" + Setup.Show(Shield.Latest) + " installed=" + Setup.Show(Shield.InstalledVersion("chrome")) + " update=" + Shield.UpdateAvailable("chrome"); }
                    else if (what == "uninstall") res = Shield.Uninstall("chrome");
                    else if (what == "open") { string copied = null; res = string.Join("\n", Shield.Browsers.Select(b => Shield.OpenExtensions(b, t => copied = t, false) + " | copied=" + copied)); }
                    else res = Shield.Install(what, p => { });
                }
                catch (Exception e) { res = "EXC " + e.Message; }
                System.IO.File.WriteAllText(args[hi + 2], res); return;
            }
            int si = Array.IndexOf(args, "--snap");
            if (si >= 0 && si + 1 < args.Length)   // v1.10: every window in dark (the folder) and light (its "light" subfolder)
            {
                Snap.On = true; ApplyTheme(false); var sw = new MainWindow(); sw.SnapAll(args[si + 1]);
                sw.Redraw(true); sw.SnapAll(System.IO.Path.Combine(args[si + 1], "light")); return;   // the same window switched live
            }
            var w = new MainWindow(); w.StartWith = Cli.WindowInstall(args);
            if (w.StartWith != null) Cli.StartFlag(args, w.StartWith);   // v1.26: --start-with-windows (an app without one just installs)
            app.Run(w);
        }
    }

    public class MainWindow : Window
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        static SolidColorBrush B(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        StackPanel rows; TextBlock status; Button checkBtn, tickedBtn, selfBtn; bool busy;
        ScrollViewer scroll; FrameworkElement stepsPanel; bool scrollToSteps;
        DockPanel rootPanel; FrameworkElement statusBar;   // v1.24: top bar, the catalogue, a slim status bar
        readonly System.Collections.Generic.Dictionary<HallowApp, FrameworkElement> rowOf = new System.Collections.Generic.Dictionary<HallowApp, FrameworkElement>();
        public string StartWith;   // v1.18: --install <App>: install it as soon as the window is open (asked for by Hub / Remote)

        public MainWindow()
        {
            Title = "Hallow Setup"; Width = 760; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.CanResize; MinWidth = 600; MinHeight = 400;   // v1.18: resizable / maximisable
            Background = (Brush)FindResource("Bg"); Foreground = (Brush)FindResource("Text"); FontFamily = new FontFamily("Segoe UI"); FontSize = 12.5;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { Icon = AppIcon(); } catch { }
            SourceInitialized += (s, e) => { Look.TitleBar(this); FitToScreen(); };
            SizeChanged += (s, e) => KeepOnScreen();   // v1.8: taller content (the Shield steps) never pushes the window off the screen
            Content = Build(); Refresh();
            if (!Snap.On) Loaded += (s, e) => { if (StartWith != null) InstallNamed(StartWith); else Check(); };
            if (!Snap.On)   // v1.10: light / dark (and the accent) change live: theme.json, Setup's Look and Windows' setting, checked every 2 s
            {
                var tm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                tm.Tick += (s, e) => { Retheme(false); AutoRecheck(); }; tm.Start();   // v1.29: and GitHub again every 6 hours while the window is open
            }
        }
        static ImageSource AppIcon()
        {
            var ico = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            return Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }

        // v1.24: the modern Hallow look (as Hallow Hub 2.28) - a top bar (Check for updates and a More menu with the Look), the page title
        // with Install ticked, the catalogue in sections (calm rows: icon, name, one line, one action, the rest under each row's More),
        // and a slim status bar. v1.8: the catalogue scrolls when the screen is too short for it.
        UIElement Build()
        {
            var root = new DockPanel(); rootPanel = root;
            Brush muted = (Brush)FindResource("Muted"), line = (Brush)FindResource("Line");
            // ---- the top bar
            var bar = new Border { BorderBrush = line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(20, 0, 12, 0), Height = 52 };
            var bdp = new DockPanel { LastChildFill = true };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // v1.1: "Update Hallow Setup" appears here when a newer Setup is out
            selfBtn = new Button { Content = "Update Hallow Setup", Style = (Style)FindResource("Accent"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            selfBtn.Click += (s, e) => UpdateSelf();
            right.Children.Add(selfBtn);
            checkBtn = new Button { Content = "Check for updates", Style = (Style)FindResource("Ghost"), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Ask GitHub for the newest version of every app - nothing is downloaded" };
            checkBtn.Click += (s, e) => Check();
            right.Children.Add(checkBtn);
            var more = new Button { Content = "More", Tag = "icon", Style = (Style)FindResource("Ghost"), Width = 34, Height = 32, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "More - light or dark" };
            more.Click += (s, e) => ShowMenu(more, MainMenu());
            right.Children.Add(more);
            DockPanel.SetDock(right, Dock.Right); bdp.Children.Add(right);
            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            try { brand.Children.Add(new Image { Source = AppIcon(), Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }); } catch { }
            brand.Children.Add(new TextBlock { Text = "HALLOW", FontSize = 17, FontWeight = FontWeights.Bold, Foreground = B(Look.TextAccent(Program.AccentHex)), VerticalAlignment = VerticalAlignment.Center });
            brand.Children.Add(new TextBlock { Text = " SETUP", FontSize = 17, VerticalAlignment = VerticalAlignment.Center });
            bdp.Children.Add(brand);
            bar.Child = bdp; DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            // ---- the slim status bar: what's happening (left), the version and the icon credit (right)
            var sb = new Border { BorderBrush = line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 7, 20, 8) };
            var sdp = new DockPanel();
            var foot = new TextBlock { Text = "Hallow Setup " + Program.Version + "  ·  icons: Font Awesome Free (CC BY 4.0)", Foreground = muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            DockPanel.SetDock(foot, Dock.Right); sdp.Children.Add(foot);
            status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = muted };
            sdp.Children.Add(status);
            sb.Child = sdp; statusBar = sb; DockPanel.SetDock(sb, Dock.Bottom); root.Children.Add(sb);
            // ---- the page title, with Install ticked (the one big action)
            var head = new DockPanel { Margin = new Thickness(24, 18, 24, 14) };
            tickedBtn = new Button { Content = "Install ticked", Style = (Style)FindResource("Accent"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), ToolTip = "Install or update every ticked app, one after another" };
            tickedBtn.Click += (s, e) => InstallTicked();
            DockPanel.SetDock(tickedBtn, Dock.Right); head.Children.Add(tickedBtn);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(new TextBlock { Text = "Hallow apps", FontSize = 22, FontWeight = FontWeights.SemiBold });
            titles.Children.Add(new TextBlock { Text = "Install, update and start the Hallow apps. Each download is checked against GitHub's checksum before its own installer runs as you.",
                Foreground = muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            head.Children.Add(titles);
            DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
            // ---- the catalogue
            rows = new StackPanel { Margin = new Thickness(24, 2, 14, 12) };
            scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            root.Children.Add(scroll);
            return root;
        }
        // v1.24: a More menu under its button
        static void ShowMenu(FrameworkElement at, ContextMenu m)
        {
            m.PlacementTarget = at; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.IsOpen = true;
        }
        static MenuItem Item(string header, string icon, bool enabled, Action click)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled };
            if (icon != null) { var ic = Icons.Make(icon, 13, null); ic.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Text"); mi.Icon = ic; }
            if (click != null) mi.Click += (s, e) => click();
            return mi;
        }
        Separator Sep() { return new Separator { Style = (Style)FindResource("MenuSep") }; }

        // v1.10: redraws the window when the mode or the accent changed (force = Setup's own Look was just picked)
        bool? lastBad;
        void Retheme(bool force)
        {
            bool light; string acc;
            try { light = Look.CurrentLight(); acc = Setup.Accent() ?? "#F07820"; } catch { return; }
            if (!force && light == Look.Light && acc == Program.AccentHex) return;
            Redraw(light);
        }
        public void Redraw(bool light)
        {
            try
            {
                var off = scroll != null ? scroll.VerticalOffset : 0; var st = status != null ? status.Text : ""; var bad = lastBad;
                Program.ApplyTheme(light);
                Background = (Brush)FindResource("Bg"); Foreground = (Brush)FindResource("Text");
                Content = Build(); Refresh(); checkBtn.IsEnabled = !busy;
                if (bad.HasValue) Say(st, bad.Value); else { status.Text = st; status.Foreground = (Brush)FindResource("Muted"); }
                if (scroll != null) scroll.ScrollToVerticalOffset(off);
                Look.TitleBar(this);
            }
            catch { }
        }
        // v1.10: Look - Follow Hallow / Light / Dark (saved in %APPDATA%\HallowSetup\settings.json); v1.24: in the top bar's More menu
        ContextMenu MainMenu()
        {
            var m = new ContextMenu();
            var keys = new[] { "follow", "light", "dark" }; var names = new[] { "Look: Follow Hallow", "Look: Light", "Look: Dark" };
            var cur = Look.AppLook(Look.SettingsFile);
            for (int i = 0; i < keys.Length; i++)
            {
                var k = keys[i];
                var mi = Item(names[i], null, true, () =>
                {
                    try { Look.SaveAppLook(Look.SettingsFile, k); } catch (Exception ex) { Say("Couldn't save the look: " + ex.Message, true); return; }
                    Dispatcher.BeginInvoke(new Action(() => Retheme(true)));
                });
                mi.IsChecked = k == cur;
                if (k == "follow") mi.ToolTip = "Light or dark - Follow Hallow uses the mode picked in Hallow Toolkit";
                m.Items.Add(mi);
            }
            return m;
        }

        void Refresh()
        {
            rows.Children.Clear(); rowOf.Clear(); stepsPanel = null;
            // v1.24: in sections (Setup.Sections; an app without one goes under "More"); Hallow Shield in its own section
            var sections = Setup.Sections.Concat(Setup.Apps.Select(x => Setup.Section(x.Name))).Distinct().ToList();
            foreach (var sec in sections)
            {
                var list = new StackPanel();
                foreach (var a in Setup.Apps.Where(x => Setup.Section(x.Name) == sec)) { var r = Row(a); rowOf[a] = r; list.Children.Add(r); }
                if (Setup.Section("Shield") == sec) list.Children.Add(ShieldRow());
                if (list.Children.Count > 0) rows.Children.Add(SectionCard(sec, null, list));
            }
            rows.Children.Add(OthersSection());   // v1.18
            rows.Children.Add(AboutSection());    // v1.24.1
            UpdateTickedButton();
            if (scrollToSteps && stepsPanel != null) { scrollToSteps = false; var el = stepsPanel; Dispatcher.BeginInvoke(new Action(() => ScrollIntoView(el)), System.Windows.Threading.DispatcherPriority.Loaded); }
            if (selfBtn != null) { selfBtn.Visibility = Setup.SelfNewer() ? Visibility.Visible : Visibility.Collapsed; selfBtn.Content = "Update Hallow Setup to " + Setup.Show(Setup.Self.Latest); selfBtn.IsEnabled = !busy; }
        }
        void UpdateTickedButton()
        {
            if (tickedBtn == null) return; var n = Setup.Apps.Count(x => x.Ticked) + (Shield.Ticked ? 1 : 0);   // v1.29: Shield too
            tickedBtn.Content = n == 0 ? "Install ticked" : "Install ticked (" + n + ")"; tickedBtn.IsEnabled = n > 0 && !busy;
        }
        // v1.1: install every ticked app, one after another
        void InstallTicked()
        {
            var list = Setup.Apps.Where(x => x.Ticked).ToList(); var sh = Shield.Ticked; if (busy || list.Count == 0 && !sh) return;
            var tk = list.Any(x => x.IsToolkit) && !Setup.DryRun;
            var names = Setup.TickedOrder(list, sh).Select(n => n == "Shield" ? Shield.Title : Setup.Find(n).Title);   // v1.29: Shield first, Toolkit last
            if (MessageBox.Show(this, "Install or update " + string.Join(", ", names) + "?" + (sh ? "\n\nHallow Shield: then click the reload arrow on its card in your browser's extensions page." : "") + (tk ? "\n\nHallow Toolkit installs as admin, so Windows will ask you to allow it." : ""), "Hallow Setup", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            busy = true; Refresh(); checkBtn.IsEnabled = false;
            new Thread(() =>
            {
                var res = Setup.InstallMany(list, sh, p => Dispatcher.BeginInvoke(new Action(() => { status.Text = p; status.Foreground = (Brush)FindResource("Muted"); })));
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false; checkBtn.IsEnabled = true; foreach (var a in list) a.Ticked = false;
                    if (sh) { Shield.Ticked = false; if (Shield.Succeeded(res[0])) Shield.JustInstalled = true; }   // the "load it in your browser" steps open
                    Refresh();
                    var bad = res.Count(r => !Setup.Succeeded(r) && !Shield.Succeeded(r));
                    Say(bad == 0 ? "Done: " + string.Join("  ", res) : bad + " of " + res.Count + " didn't install: " + string.Join("  ", res), bad > 0);
                }));
            }) { IsBackground = true }.Start();
        }
        void UpdateSelf()
        {
            if (busy || MessageBox.Show(this, "Update Hallow Setup to " + Setup.Show(Setup.Self.Latest) + "?\n\nIt downloads from GitHub, checks the file, and reopens by itself.", "Hallow Setup", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            busy = true; Refresh();
            new Thread(() =>
            {
                string err; try { err = Setup.UpdateSelf(p => Dispatcher.BeginInvoke(new Action(() => status.Text = p))); } catch (Exception e) { err = "Update failed: " + e.Message; }
                Dispatcher.BeginInvoke(new Action(() => { busy = false; if (err == null) Application.Current.Shutdown(); else { Refresh(); Say(err, !err.StartsWith("TEST")); } }));
            }) { IsBackground = true }.Start();
        }
        // ---- v1.24: the catalogue - sections with a small uppercase label over a calm card of rows
        FrameworkElement SectionCard(string title, string note, UIElement body)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
            var head = new TextBlock { FontSize = 11, Margin = new Thickness(4, 0, 0, 8), Foreground = (Brush)FindResource("Muted"), TextTrimming = TextTrimming.CharacterEllipsis };
            head.Inlines.Add(new System.Windows.Documents.Run(title.ToUpperInvariant()) { FontWeight = FontWeights.SemiBold });
            if (note != null) head.Inlines.Add(new System.Windows.Documents.Run("   " + note));
            sp.Children.Add(head);
            sp.Children.Add(new Border { Background = (Brush)FindResource("Panel"), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), Child = body });
            return sp;
        }
        // one row: [tick] [icon] [name + one muted line] [the one action] [More]; the row fills a little on hover
        Border RowShell(UIElement tick, UIElement icon, UIElement text, UIElement action, UIElement more)
        {
            var g = new Grid();
            foreach (var w in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var cells = new[] { tick, icon, text, action, more };
            for (int i = 0; i < cells.Length; i++) { var c = cells[i] ?? new Border(); Grid.SetColumn(c, i); g.Children.Add(c); }
            var row = new Border { Background = Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 6, 8), Child = g, MinHeight = 52 };
            row.MouseEnter += (s, e) => row.Background = (Brush)FindResource("PanelHi");
            row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
            return row;
        }
        FrameworkElement TickBox(HallowApp a)
        {
            if (a == null) return new Border { Width = 16, Margin = new Thickness(0, 0, 14, 0) };   // lines up with the tick boxes
            // v1.1: tick it to include it in "Install ticked"
            var tick = new SwitchBox { IsChecked = a.Ticked, IsEnabled = !busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), ToolTip = "Include in Install ticked" };
            tick.Click += (s, e) => { a.Ticked = tick.IsChecked == true; UpdateTickedButton(); };
            return tick;
        }
        // v1.29: Hallow Shield can be ticked for Install ticked too (its Chrome / Edge / Brave copy; ticked by itself when an update is out)
        FrameworkElement ShieldTickBox(bool installed)
        {
            var tick = new SwitchBox { IsChecked = Shield.Ticked, IsEnabled = !busy, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
                ToolTip = installed ? "Include in Install ticked (updates the Chrome / Edge / Brave copy)" : "Include in Install ticked (the Chrome / Edge / Brave copy)" };
            System.Windows.Automation.AutomationProperties.SetName(tick, "Include Hallow Shield in Install ticked");
            tick.Click += (s, e) => { Shield.Ticked = tick.IsChecked == true; UpdateTickedButton(); };
            return tick;
        }
        FrameworkElement IconCell(string name, string fa) { var icon = AppIconFor(name, fa); icon.Margin = new Thickness(0, 0, 12, 0); icon.VerticalAlignment = VerticalAlignment.Center; return icon; }
        // the name with a short muted state after it, and one line under it (the whole text in its tooltip)
        FrameworkElement TextCell(string title, System.Collections.Generic.IEnumerable<System.Windows.Documents.Inline> state, string line, object tip)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
            name.Inlines.Add(new System.Windows.Documents.Run(title) { FontWeight = FontWeights.SemiBold, FontSize = 13.5 });
            foreach (var r in state) name.Inlines.Add(r);
            sp.Children.Add(name);
            sp.Children.Add(new TextBlock { Text = line, Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), ToolTip = tip ?? line });
            return sp;
        }
        System.Windows.Documents.Run Meta(string text, Brush b = null) { return new System.Windows.Documents.Run(text) { Foreground = b ?? (Brush)FindResource("Muted"), FontSize = 11.5 }; }
        const string Dot = "  ·  ";
        Button ActBtn(string label, bool filled, bool enabled, Action click, string tip = null)
        {
            var b = new Button { Content = label, Style = (Style)FindResource(filled ? "Accent" : "Btn"), MinWidth = 96, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
            b.Click += (s, e) => click(); return b;
        }
        FrameworkElement MoreButton(string title, Func<ContextMenu> menu)
        {
            if (menu == null) return new Border { Width = 32, Margin = new Thickness(6, 0, 0, 0) };   // keeps the column
            var b = new Button { Content = "More", Tag = "icon", Style = (Style)FindResource("Ghost"), Width = 32, Height = 30, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "More for " + title };
            b.Click += (s, e) => ShowMenu(b, menu());
            return b;
        }

        FrameworkElement Row(HallowApp a)
        {
            var installed = a.Installed; var iv = a.InstalledVersion;
            var state = new System.Collections.Generic.List<System.Windows.Documents.Inline>();
            if (!installed) { state.Add(Meta("   Not installed")); if (a.NewestKnown != null) state.Add(Meta(Dot + "latest " + Setup.Show(a.NewestKnown))); }   // v1.29: the known version until GitHub answers
            else
            {
                state.Add(Meta("   " + Setup.Show(iv)));
                if (a.UpdateAvailable) state.Add(Meta(Dot + Setup.Show(a.Latest) + " is out", B(Look.Green)));
                else if (a.KnownNewer) state.Add(Meta(Dot + a.Known + " is out", B(Look.Green)));   // v1.29: GitHub hasn't answered - what this Setup knows
                else if (a.Latest != null) state.Add(Meta(Dot + "up to date"));
                if (a.Running) state.Add(Meta(Dot + "running"));
                if (!a.IsToolkit && !a.NoTray && a.StartsWithWindows) state.Add(Meta(Dot + "starts with Windows"));
            }
            // the one action: Install, Update (filled) or Open
            Button act;
            if (!installed) act = ActBtn("Install", false, !busy, () => Install(a));   // quiet: the filled accent is for Update and Install ticked
            else if (a.UpdateAvailable || a.KnownNewer) act = ActBtn("Update", true, !busy, () => Install(a));
            else act = ActBtn("Open", false, true, () => OpenApp(a), a.IsToolkit ? "Opens Hallow Toolkit from its shortcut (Windows asks you - it runs as admin)" : "Start " + a.Title);
            var text = TextCell(a.Title, state, a.Desc, null);
            if (!installed && a.OffersStartAtInstall && a.CanStartWithWindows) ((StackPanel)text).Children.Add(StartAtInstallBox(a));   // v1.26
            return RowShell(TickBox(a), IconCell(a.Name, a.Icon), text, act, MoreButton(a.Title, installed ? (Func<ContextMenu>)(() => AppMenu(a)) : null));
        }
        // v1.26: before Hallow Updates is installed - the choice to start it in the tray with Windows (unticked; applied after a good install)
        CheckBox StartAtInstallBox(HallowApp a)
        {
            var cb = new SwitchBox { Content = new TextBlock { Text = "Start it in the tray with Windows", FontSize = 11.5, TextWrapping = TextWrapping.Wrap }, IsChecked = a.StartAfterInstall, IsEnabled = !busy, Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "After installing, " + a.Title + " starts in the tray when you sign in (checks once a day, never during a game). Change it later in its Settings > Tray or under More here." };
            System.Windows.Automation.AutomationProperties.SetName(cb, "Start " + a.Title + " in the tray with Windows");
            cb.Click += (s, e) => { a.StartAfterInstall = cb.IsChecked == true; };
            return cb;
        }
        // the rest of an installed app's actions: Start with Windows, Open (when the action is Update), Reinstall, Uninstall
        ContextMenu AppMenu(HallowApp a)
        {
            var m = new ContextMenu();
            if (a.UpdateAvailable) m.Items.Add(Item("Open", "arrow-up-right-from-square", true, () => OpenApp(a)));
            if (a.IsToolkit) m.Items.Add(Item("Starts from its own shortcut", null, false, null));
            else if (a.NoTray) m.Items.Add(Item("Opens from its shortcut - no Start with Windows", null, false, null));
            else
            {
                var sw = Item("Start with Windows", null, !busy, null); sw.IsCheckable = true; sw.IsChecked = a.StartsWithWindows;
                sw.ToolTip = "Starts " + a.Title + " in the tray when you sign in (its own Start with Windows setting)";
                sw.Click += (s, e) =>
                {
                    try { a.SetStartWithWindows(sw.IsChecked); Refresh(); Say(a.Title + (sw.IsChecked ? " starts with Windows (in the tray)." : " no longer starts with Windows."), false); }
                    catch (Exception ex) { Say("Couldn't change that: " + ex.Message, true); }
                };
                m.Items.Add(sw);
            }
            m.Items.Add(Sep());
            if (!a.UpdateAvailable)
            {
                if (a.Latest != null) m.Items.Add(Item("Up to date (" + Setup.Show(a.Latest) + ")", "check", false, null));
                else m.Items.Add(Item("Reinstall", "arrows-rotate", !busy, () => Install(a)));
            }
            m.Items.Add(Item("Uninstall...", "trash-can", !busy, () => Uninstall(a)));
            return m;
        }
        void OpenApp(HallowApp a)
        {
            try { var m = Setup.Open(a); Say(m, m.StartsWith("Open Hallow Toolkit") || m.EndsWith("isn't installed.")); }
            catch (Exception e) { Say("Couldn't open " + a.Title + ": " + e.Message, true); }
        }
        // v1.7: each app's own icon (64 px PNGs built in), or its Font Awesome glyph if one is missing
        static readonly System.Collections.Generic.Dictionary<string, ImageSource> appIcons = new System.Collections.Generic.Dictionary<string, ImageSource>();
        static FrameworkElement AppIconFor(string name, string fa)
        {
            ImageSource src;
            if (!appIcons.TryGetValue(name, out src))
            {
                try
                {
                    using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("HallowSetup.icon." + name.ToLowerInvariant() + ".png"))
                        if (st != null) { var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = st; bi.EndInit(); bi.Freeze(); src = bi; }
                }
                catch { src = null; }
                appIcons[name] = src;
            }
            if (src == null) { var p = Icons.Make(fa, 24, B(Look.TextAccent(Program.AccentHex))); return new Border { Width = 32, Height = 32, Child = p }; }
            var img = new Image { Source = src, Width = 32, Height = 32, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }
        void Say(string text, bool bad) { lastBad = bad; status.Text = text; status.Foreground = bad ? B(Look.Amber) : B(Look.Green); }

        // ---- v1.18: the family parts that aren't Windows apps (Places on the NAS, Authenticator on the phone): listed, with their page
        FrameworkElement OthersSection()
        {
            var list = new StackPanel();
            foreach (var o in Setup.Others)
            {
                var oo = o;
                var state = new System.Collections.Generic.List<System.Windows.Documents.Inline> { Meta(o.Kind == "server" ? "   On your NAS" : "   On your phone") };
                if (o.Latest != null) state.Add(Meta(Dot + "latest " + Setup.Show(o.Latest)));
                var act = ActBtn("Open its page", false, true, () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(oo.Url) { UseShellExecute = true }); } catch (Exception ex) { Say("Couldn't open " + oo.Url + ": " + ex.Message, true); } }, o.Url);
                list.Children.Add(RowShell(TickBox(null), IconCell(o.Name, o.Icon), TextCell(o.Title, state, o.Desc, null), act, MoreButton(o.Title, null)));
            }
            return SectionCard("Elsewhere in the family", "not Windows apps, so nothing to install here", list);
        }
        // v1.24.1: About - the one place that names what Hallow Setup is built on (each app lists its own parts in its Settings > About)
        FrameworkElement AboutSection()
        {
            var sp = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
            foreach (var part in new[] {
                "GitHub releases - where every Hallow app, Hallow Shield and Hallow Setup itself are downloaded from, each checked against its checksum",
                "Each app's own installer (Install.ps1) - runs as you; only Hallow Toolkit asks for admin",
                "Hallow Places - OwnTracks on the phones, Docker on your NAS (its NAS-DEPLOY.md has the steps)",
                "Font Awesome Free - icons (CC BY 4.0)",
                "Each Hallow app lists the services and parts that power it under its own Settings > About" })
                sp.Children.Add(new TextBlock { Text = "\u2022  " + part, Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
            return SectionCard("About Hallow Setup " + Program.Version, "what powers it", sp);
        }

        // ---- v1.6: Hallow Shield, the browser extension: its unpacked folder, and the steps to load it in a browser
        bool shieldSteps;
        FrameworkElement ShieldRow()
        {
            var outer = new StackPanel();
            var installed = Shield.Installed("chrome"); var iv = Shield.InstalledVersion("chrome"); var upd = Shield.UpdateAvailable("chrome") || Shield.KnownNewer;   // v1.29: or newer than this PC's by what Setup knows
            var upToDate = installed && Shield.Latest != null && iv != null && !(Shield.Latest > iv);
            var open = shieldSteps || Shield.JustInstalled;
            Action toggle = () => { shieldSteps = !open; Shield.JustInstalled = false; scrollToSteps = !open; Refresh(); };
            var state = new System.Collections.Generic.List<System.Windows.Documents.Inline>();
            if (!installed) { state.Add(Meta("   Not installed")); if (Shield.NewestKnown != null) state.Add(Meta(Dot + "latest " + Setup.Show(Shield.NewestKnown))); }
            else
            {
                state.Add(Meta("   " + Setup.Show(iv)));
                if (upd) state.Add(Meta(Dot + Setup.Show(Shield.NewestKnown) + " is out", B(Look.Green)));
                else if (upToDate) state.Add(Meta(Dot + "up to date"));
            }
            Button act;
            if (!installed) act = ActBtn("Install", false, !busy, () => InstallShield("chrome"));
            else if (upd) act = ActBtn("Update", true, !busy, () => InstallShield("chrome"));
            else act = ActBtn(open ? "Hide steps" : "Load in browser", false, !busy, toggle, "How to load the folder in Chrome, Edge or Brave");
            Func<ContextMenu> menu = null;
            if (installed) menu = () =>
            {
                var m = new ContextMenu();
                if (upd) m.Items.Add(Item(open ? "Hide steps" : "Load in browser", null, !busy, toggle));
                if (upToDate) m.Items.Add(Item("Up to date (" + Setup.Show(Shield.Latest) + ")", "check", false, null));
                else if (!upd) m.Items.Add(Item("Reinstall", "arrows-rotate", !busy, () => InstallShield("chrome")));
                m.Items.Add(Sep());
                var un = Item("Uninstall...", "trash-can", !busy, UninstallShield); un.ToolTip = "Move Hallow Shield's folder to the Recycle Bin"; m.Items.Add(un);
                return m;
            };
            outer.Children.Add(RowShell(ShieldTickBox(installed), IconCell("Shield", "shield-halved"), TextCell("Hallow Shield", state, "Browser extension: ad, tracker and cookie-banner blocker for Chrome, Edge and Brave",
                "Ad, tracker and cookie-banner blocker for Chrome, Edge and Brave - unpacked into " + Shield.Dir("chrome")), act, MoreButton("Hallow Shield", menu)));
            if (installed && open) { outer.Children.Add(ShieldSteps()); stepsPanel = outer; }
            return outer;
        }
        UIElement ShieldSteps()
        {
            var sp = new StackPanel { Margin = new Thickness(84, 2, 16, 10) };   // v1.24: lined up with the row's text
            sp.Children.Add(new TextBlock { Text = "Load it in your browser (once):", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            sp.Children.Add(new TextBlock { Text = "1.  Open the browser's extensions page:", Foreground = (Brush)FindResource("Muted") });
            var wrap = new WrapPanel { Margin = new Thickness(18, 4, 0, 6) };
            foreach (var b in Shield.Browsers)
            {
                var br = b; var btn = new Button { Content = "Open " + b.Name + " extensions", Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 8, 4), ToolTip = "Starts " + b.Name + " with " + b.Url + " (and copies the address)" };
                btn.Click += (s, e) => { var m = Shield.OpenExtensions(br, t => Clipboard.SetText(t)); Say(m, m.Contains("isn't installed") || m.StartsWith("Couldn't")); };
                wrap.Children.Add(btn);
            }
            sp.Children.Add(wrap);
            var line2 = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var copy = new Button { Content = "Copy folder path", Style = (Style)FindResource("Btn"), ToolTip = Shield.Dir("chrome") };
            copy.Click += (s, e) => { try { Clipboard.SetText(Shield.Dir("chrome")); Say("Copied " + Shield.Dir("chrome") + " - paste it into the Load unpacked folder picker.", false); } catch (Exception ex) { Say("Couldn't copy: " + ex.Message, true); } };
            DockPanel.SetDock(copy, Dock.Right); line2.Children.Add(copy);
            line2.Children.Add(new TextBlock { Text = "2.  " + Shield.Steps, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            sp.Children.Add(line2);
            sp.Children.Add(new TextBlock { Text = "Shield keeps its settings, My filters and stats in the browser, not in this folder, so updating replaces the folder safely.", Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });
            // v1.8: Shield 1.6 has a fixed extension ID (for the family bridge): the browser sees it as a new extension
            var iv = Shield.InstalledVersion("chrome");
            if (iv != null && iv >= new Version(1, 6)) sp.Children.Add(new TextBlock { Text = "Coming from Shield 1.5 or older? 1.6 has a fixed extension ID, so the browser treats it as a new extension: remove the old Shield card, then Load unpacked again (or click reload, then remove the old card if two show). Its settings and stats start fresh - export My filters first (Shield options, My filters, Export).", Foreground = B(Look.Amber), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            // v1.8: Shield 1.6+ brings the Hallow family bridge (registered for this user when Shield is unpacked)
            if (Shield.BridgeRegistered()) sp.Children.Add(new TextBlock { Text = "The Hallow family bridge is registered: turn on \"Share counts with Hallow apps on this PC\" in Shield's options (Stats) to show what Shield blocked in Hallow Hub and Remote. It stays off until you turn it on.", Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            // Firefox: secondary (it only keeps an unsigned add-on until it restarts)
            var ff = new DockPanel();
            var ffBtn = new Button { Content = Shield.Installed("firefox") ? "Update the Firefox copy" : "Get the Firefox copy", Style = (Style)FindResource("Btn"), IsEnabled = !busy, ToolTip = Shield.Dir("firefox") };
            ffBtn.Click += (s, e) => InstallShield("firefox");
            DockPanel.SetDock(ffBtn, Dock.Right); ff.Children.Add(ffBtn);
            ff.Children.Add(new TextBlock { Text = Shield.FirefoxSteps, Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            sp.Children.Add(ff);
            return sp;
        }
        void InstallShield(string browser)
        {
            if (busy) return;
            busy = true; Refresh(); checkBtn.IsEnabled = false;
            new Thread(() =>
            {
                string msg; bool ok;
                try { msg = Shield.Install(browser, p => Dispatcher.BeginInvoke(new Action(() => { status.Text = p; status.Foreground = (Brush)FindResource("Muted"); }))); ok = msg.Contains(" is in ") || msg.Contains("test run"); }
                catch (Exception e) { msg = "Install failed: " + e.Message; ok = false; }
                Dispatcher.BeginInvoke(new Action(() => { busy = false; checkBtn.IsEnabled = true; if (ok && browser == "chrome") { shieldSteps = true; scrollToSteps = true; } Refresh(); Say(msg + (ok && browser == "chrome" ? " Now load it in your browser - the steps are below." : ""), !ok); }));
            }) { IsBackground = true }.Start();
        }
        void UninstallShield()
        {
            if (busy || MessageBox.Show(this, "Move Hallow Shield's folder (" + Shield.Dir("chrome") + ") to the Recycle Bin?\n\nThe browser can't load Shield without it: remove Shield's card on the extensions page too. Your Shield settings live in the browser and stay there until you remove the card.", "Uninstall Hallow Shield", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var m = Shield.Uninstall("chrome"); shieldSteps = false; Refresh(); Say(m, !m.Contains("Recycle Bin."));
        }

        // ---- v1.8: never taller than the screen, and kept on it ----
        // the working area (taskbar left out) of the monitor the window is on, in WPF units
        Rect WorkArea()
        {
            try
            {
                var h = new WindowInteropHelper(this).Handle;
                var src = h == IntPtr.Zero ? null : PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    var wa = System.Windows.Forms.Screen.FromHandle(h).WorkingArea; var m = src.CompositionTarget.TransformFromDevice;
                    return new Rect(m.Transform(new Point(wa.Left, wa.Top)), m.Transform(new Point(wa.Right, wa.Bottom)));
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }
        void FitToScreen()
        {
            var wa = WorkArea(); MaxHeight = wa.Height;
            var h = Math.Min(ActualHeight > 0 ? ActualHeight : wa.Height, wa.Height);
            Top = wa.Top + (wa.Height - h) / 2; Left = Math.Max(wa.Left, wa.Left + (wa.Width - Width) / 2);
        }
        void KeepOnScreen()
        {
            if (Snap.On || WindowState != WindowState.Normal || double.IsNaN(Top) || double.IsNaN(Left)) return;
            var wa = WorkArea(); if (MaxHeight != wa.Height) MaxHeight = wa.Height;
            var h = ActualHeight > 0 ? ActualHeight : Height; var w = ActualWidth > 0 ? ActualWidth : Width;
            if (Top + h > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - h);
            if (Top < wa.Top) Top = wa.Top;
            if (Left + w > wa.Right) Left = Math.Max(wa.Left, wa.Right - w);
            if (Left < wa.Left) Left = wa.Left;
        }
        // scrolls the list so the element (the Shield card with its steps) is in view: its bottom, and its top if it fits
        void ScrollIntoView(FrameworkElement el)
        {
            try
            {
                if (scroll == null || el == null || !el.IsDescendantOf(rows)) return;
                scroll.UpdateLayout();
                var top = el.TransformToAncestor(rows).Transform(new Point(0, 0)).Y; var bottom = top + el.ActualHeight; var view = scroll.ViewportHeight;
                var off = scroll.VerticalOffset;
                if (bottom > off + view) off = bottom - view;
                if (top < off) off = top;
                scroll.ScrollToVerticalOffset(Math.Max(0, off)); scroll.UpdateLayout();
            }
            catch { }
        }

        void Check()
        {
            if (busy) return; busy = true; checkBtn.IsEnabled = false; Say("Checking GitHub for the newest versions...", false); status.Foreground = (Brush)FindResource("Muted");
            new Thread(() =>
            {
                Setup.CheckLatest(); Setup.CheckSelf(); Shield.CheckLatest(); Setup.CheckOthers();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    Setup.TickUpdates(false);   // updates are ticked for Install ticked (v1.29: Hallow Shield's too)
                    busy = false; checkBtn.IsEnabled = true; lastCheck = DateTime.Now; Refresh(); Summary();
                }));
            }) { IsBackground = true }.Start();
        }
        void Summary()
        {
            var known = Setup.Apps.Count(x => x.Latest != null); var upd = Setup.Apps.Count(x => x.UpdateAvailable) + (Shield.UpdateAvailable("chrome") ? 1 : 0);
            if (known == 0)
            {
                var older = Setup.OlderThanKnown();   // v1.29: what this Setup knows is newer
                Say("Couldn't reach GitHub - versions shown are the ones on this PC" + (older.Count == 0 ? "." : ". Newer ones this Setup knows of: " + string.Join(", ", older) + "."), true);
            }
            else Say(upd == 0 ? "Everything installed is up to date." : upd + " update" + (upd == 1 ? "" : "s") + " available.", false);
        }
        void Install(HallowApp a)
        {
            if (busy) return;
            if (a.IsToolkit && !Setup.DryRun && MessageBox.Show(this, "Hallow Toolkit installs as admin, so Windows will ask you to allow it. Continue?", "Hallow Setup", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            busy = true; Refresh(); checkBtn.IsEnabled = false;
            new Thread(() =>
            {
                string msg; bool ok;
                try { msg = Setup.InstallAndStart(a, p => Dispatcher.BeginInvoke(new Action(() => { status.Text = p; status.Foreground = (Brush)FindResource("Muted"); }))); ok = Setup.Succeeded(msg); }
                catch (Exception e) { msg = "Install failed: " + e.Message; ok = false; }
                Dispatcher.BeginInvoke(new Action(() => { busy = false; checkBtn.IsEnabled = true; Refresh(); Say(msg, !ok); }));
            }) { IsBackground = true }.Start();
        }

        // ---- v1.18: --install <App> from Hub / Remote: the same as clicking its Install / Update button (Shield: its Chrome copy)
        void InstallNamed(string name)
        {
            var c = Cli.Check(name, false);
            if (c != null) { Say(c.Item2, true); return; }
            var a = Setup.Find(name);
            if (a == null) { Say("Installing Hallow Shield (asked for by another Hallow app)...", false); InstallShield("chrome"); return; }
            Say((a.Installed ? "Updating " : "Installing ") + a.Title + " (asked for by another Hallow app)...", false);
            Install(a); ScrollTo(a);
        }
        void ScrollTo(HallowApp a)
        {
            FrameworkElement el; if (a == null || !rowOf.TryGetValue(a, out el)) return;   // v1.24: rows sit in sections
            Dispatcher.BeginInvoke(new Action(() => ScrollIntoView(el)), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ---- v1.3: uninstall one app (asks first; settings and data only when ticked, to the Recycle Bin)
        void Uninstall(HallowApp a)
        {
            if (busy) return;
            if (a.IsToolkit) { UninstallToolkit(); return; }
            bool withData; if (!UninstallDialog.Ask(this, a, out withData)) return;
            RunUninstall(a, withData, false);
        }
        void RunUninstall(HallowApp a, bool withData, bool force)
        {
            busy = true; Refresh(); checkBtn.IsEnabled = false;
            new Thread(() =>
            {
                UninstallResult r;
                try { r = Uninstaller.Uninstall(a, withData, force, p => Dispatcher.BeginInvoke(new Action(() => { status.Text = p; status.Foreground = (Brush)FindResource("Muted"); }))); }
                catch (Exception e) { r = new UninstallResult { Message = "Uninstall failed: " + e.Message }; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false; checkBtn.IsEnabled = true; a.Ticked = false; Refresh();
                    if (r.StillRunning)
                    {
                        if (MessageBox.Show(this, a.Title + " didn't close when asked.\n\nClose it anyway and uninstall? Anything it hasn't saved yet is lost." + (a.Name == "Files" ? "\n\nHallow Files waits for a copy or move to finish before it closes - closing it now can stop one halfway (Windows keeps what was already copied)." : a.Name == "Paint" ? "\n\nHallow Paint puts unsaved pictures in its recovery folder when it quits - closing it now loses the ones it hasn't written yet." : a.Name == "Notes" ? "\n\nHallow Notes backs up unsaved tabs every few seconds - closing it now can lose what you typed since the last backup." : a.Name == "Clock" ? "\n\nHallow Clock saves your alarms, timers and reminders when it quits - closing it now can lose a change from the last moments." : a.Name == "Photos" ? "\n\nHallow Photos can't be asked to quit by another app yet. Closing it is safe for your photos: anything it was still sorting stays in the library's staging folder, and nothing in your library or on your NAS is removed." : a.Name == "NAS" ? "\n\nIf Hallow NAS was changing something on your NAS, closing it now can leave that step half-way - open Hallow NAS again afterwards and use Roll back if a service doesn't come up. Nothing on the NAS is removed." : a.Name == "Printer" ? "\n\nYour printers and saved scans aren't touched. A scan that wasn't saved yet is lost." : a.Name == "Messages" ? "\n\nYour texts stay on your phone. A text it was still sending may not go - check it on your phone afterwards." : ""),"Hallow Setup", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes) RunUninstall(a, withData, true);
                        else Say(a.Title + " is still installed - " + (a.Name == "Calculator" ? "close its window (or Quit in its tray menu)" : a.NoTray ? "close its window" : "close it from its tray icon") + ", then click Uninstall again.", true);   // v1.22: windowed apps have no tray icon
                        return;
                    }
                    Say(r.Message, !r.Ok);
                }));
            }) { IsBackground = true }.Start();
        }
        // Hallow Toolkit installs as admin: start its own uninstaller (Windows asks you), or say how to remove it
        void UninstallToolkit()
        {
            if (Uninstaller.ToolkitUninstaller() != null)
            {
                if (MessageBox.Show(this, "Hallow Toolkit uninstalls as admin, so Hallow Setup starts its own uninstaller and Windows asks you to allow it.\n\nContinue?", "Uninstall Hallow Toolkit", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                try { var m = Uninstaller.StartToolkitUninstaller(); Say(m, m.StartsWith("Cancelled")); } catch (Exception e) { Say("Couldn't start Hallow Toolkit's uninstaller: " + e.Message, true); }
                return;
            }
            if (MessageBox.Show(this, "Hallow Toolkit doesn't have its own uninstaller yet, and it changes Windows settings as admin, so Hallow Setup doesn't remove it for you.\n\n" +
                "To remove it: open Hallow Toolkit, undo the tweaks you want back and turn off its weekly clean-up, then delete " + Setup.ToolkitDir + " and its Desktop and Start menu shortcuts.\n\nOpen its folder now?",
                "Uninstall Hallow Toolkit", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + Setup.ToolkitDir + "\""); } catch { }
        }

        // ---- v1.29: while the window stays open, GitHub is asked again every 6 hours (only release info - nothing is downloaded or
        // installed). A newly found update - an app's or Hallow Shield's - is ticked for Install ticked and named in the status bar.
        DateTime lastCheck = DateTime.Now;
        void AutoRecheck()
        {
            if (busy || !Setup.RecheckDue(lastCheck, DateTime.Now)) return;
            lastCheck = DateTime.Now; busy = true;
            new Thread(() =>
            {
                Setup.CheckLatest(); Setup.CheckSelf(); Shield.CheckLatest(); Setup.CheckOthers();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var found = Setup.TickUpdates(true);
                    busy = false; Refresh();
                    if (found.Count > 0) Say(Setup.NewlyOutText(found), false);
                }));
            }) { IsBackground = true }.Start();
        }

        bool snapChecked;   // v1.24: the light pass reuses the dark pass's (stand-in) versions
        public void SnapAll(string dir)
        {
            if (Setup.TestMode && !snapChecked) { snapChecked = true; Setup.CheckLatest(); Setup.CheckSelf(); Shield.CheckLatest(); foreach (var a in Setup.Apps) a.Ticked = a.UpdateAvailable || !a.Installed && !a.IsToolkit; Shield.Ticked = Shield.UpdateAvailable("chrome"); }   // only against the test stand-in, never GitHub
            Refresh(); if (Setup.TestMode) Summary(); else Say("Snapshot - versions on this PC only.", false);
            scroll.ScrollToVerticalOffset(0); Snap.Save(this, System.IO.Path.Combine(dir, "main.png"), 760, 0);
            string layout = null;   // v1.18: what the tests check - the list scrolls and the buttons / footer are inside the 1366x768 window
            Snap.Save(this, System.IO.Path.Combine(dir, "main-728.png"), 760, 728 - 31, () =>
            {
                scroll.ScrollToVerticalOffset(0); scroll.UpdateLayout();
                var root = rootPanel; Func<FrameworkElement, double> bottomOf = el => el.TransformToAncestor(root).Transform(new Point(0, el.ActualHeight)).Y;
                Func<FrameworkElement, double> rightOf = el => el.TransformToAncestor(root).Transform(new Point(el.ActualWidth, 0)).X;
                // v1.24: rows = every app row, Shield's and the family parts'; sections = the labelled cards
                layout = "height=" + root.ActualHeight.ToString("0") + " scrollable=" + scroll.ScrollableHeight.ToString("0") + " viewport=" + scroll.ViewportHeight.ToString("0") +
                    " buttons=" + Math.Max(bottomOf(checkBtn), bottomOf(tickedBtn)).ToString("0") + " footer=" + bottomOf(statusBar).ToString("0") +
                    " rows=" + (rowOf.Count + 1 + Setup.Others.Count) + " sections=" + rows.Children.Count + " width=" + root.ActualWidth.ToString("0") + " right=" + rightOf(tickedBtn).ToString("0");
            });
            if (layout != null) System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "layout-728.txt"), layout);   // v1.18: on a 1366x768 screen (728 px working area less the title bar): the list scrolls, the buttons stay
            Snap.Save(this, System.IO.Path.Combine(dir, "main-728-end.png"), 760, 728 - 31, () => { scroll.UpdateLayout(); scroll.ScrollToEnd(); });
            // v1.24: the narrowest window (MinWidth) - nothing clips or overlaps
            Snap.Save(this, System.IO.Path.Combine(dir, "main-narrow.png"), MinWidth, 728 - 31, () => { scroll.ScrollToVerticalOffset(0); });
            Snap.Save(this, System.IO.Path.Combine(dir, "main-narrow-end.png"), MinWidth, 728 - 31, () => { scroll.UpdateLayout(); scroll.ScrollToEnd(); });
            Snap.Save(this, System.IO.Path.Combine(dir, "main-narrow-full.png"), MinWidth, 0);   // v1.27: the whole list at the narrowest width (every row, the middle sections too)
            // v1.24: the More menus (drawn in a plain window - nothing is clicked)
            var inst = Setup.Apps.FirstOrDefault(x => x.Installed && !x.IsToolkit && !x.NoTray);
            var menus = new System.Collections.Generic.List<Tuple<string, ContextMenu>> { Tuple.Create("menu-main", MainMenu()) };
            if (inst != null) menus.Add(Tuple.Create("menu-" + inst.Name, AppMenu(inst)));
            foreach (var mm in menus)
                try
                {
                    var items = new StackPanel(); var list = mm.Item2.Items.Cast<object>().ToList(); mm.Item2.Items.Clear(); foreach (var it in list) items.Children.Add((UIElement)it);   // a menu can't sit in a window: its items, in a look-alike frame
                    var frame = new Border { Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(4), Child = items, HorizontalAlignment = HorizontalAlignment.Left };
                    var mw = new Window { Background = Background, Foreground = Foreground, FontFamily = FontFamily, FontSize = FontSize, Content = new Border { Padding = new Thickness(12), Child = frame } };
                    Snap.Save(mw, System.IO.Path.Combine(dir, mm.Item1 + ".png"), 340, 0);
                }
                catch { }
            // v1.6: the Shield row with its "load it in your browser" steps
            if (Shield.Installed("chrome")) { Shield.JustInstalled = true; Refresh(); Say("Hallow Shield " + Setup.Show(Shield.InstalledVersion("chrome")) + " for Chrome / Edge / Brave is in " + Shield.Dir("chrome") + ".", false); Snap.Save(this, System.IO.Path.Combine(dir, "shield.png"), 760, 0);
                // v1.8: as on a 1920x1080 screen (1032 px working area) and a 1366x768 one (728 px), less the title bar: the list scrolls, the steps in view
                foreach (var wa in new[] { 1032, 728 }) { var el = stepsPanel; Snap.Save(this, System.IO.Path.Combine(dir, "shield-" + wa + ".png"), 760, wa - 31, () => ScrollIntoView(el)); }
                Shield.JustInstalled = false; }
            foreach (var a in Setup.Apps.Where(x => x.Installed && !x.IsToolkit))   // v1.3: the uninstall dialog (nothing is removed)
            { CheckBox data; Snap.Save(UninstallDialog.Build(null, a, out data), System.IO.Path.Combine(dir, "uninstall-" + a.Name + ".png"), 540, 0); }
        }
    }
}
