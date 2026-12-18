using System;
using System.Collections.Generic;
using OmegaTube.Config;
using OmegaTube.Data;
using OmegaTube.Ui;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace OmegaTube
{
    public class App : NUIApplication
    {
        private const uint HoldMs = 450;   // OK held this long is a hold (a tap lasts 60 to 120 ms)

        private readonly List<Screen> stack = new List<Screen>();
        private IModal dialog;   // open modal (question, "Save to..."): gets every key
        private Splash splash;          // launch screen: keys wait until it is gone
        private uint pressedAt;         // time of the first press of the key held down, for KeyReleased
        private string downKey;         // that key (a key that repeats while held sends more presses)
        private Timer holdTimer;        // OK down on a video card, until its release or HoldMs (PressCard)
        private Action holdTap, holdHeld;
        private bool heldOk;            // the menu opened with OK still down: its repeats are not presses
        private TextLabel toast;        // Toast: a line over whatever is on screen
        private Timer toastTimer;
        private string keyDevice;       // where the last key came from, logged when it changes

        public AppConfig Config { get; private set; }
        // The interface plugin that stopped the previous start (Omega was used instead), or null.
        public string PluginFallback { get; private set; }
        public HomeScreen Home { get; private set; }
        // Latest GitHub release when newer than this build ({"version","url","notes"...}), else null.
        public object NewRelease { get; set; }
        public IntPtr EcoreWindow { get; private set; }
        // A key came up, and how long it was down (ms). Screens only get presses: OK held on the keyboard listens here.
        public static event Action<string, uint> KeyReleased;
        // What the key being handled types on a USB or Bluetooth keyboard: "" for the remote's keys and for keys
        // that type nothing. The on-screen keyboards add it to their text.
        public static string KeyText { get; private set; } = "";

        protected override void OnCreate()
        {
            base.OnCreate();
            BugReport.Init(DirectoryInfo.Data);
            UiGuard.Init(this);

            Window window = Window.Instance;
            // Keep browsing opaque; the player clears the background for the video plane.
            window.BackgroundColor = Color.Black;
            window.KeyEvent += OnKeyEvent;
            MediaKeyGrabber.GrabMediaKeys(window);

            try
            {
                // Managed first: the UI language for the report screen if the core does not load.
                Config = AppConfig.Load(DirectoryInfo.Data);
                Ui.KeyLayouts.Config = Config;
                FeedFilter.Config = Config;
                Plugins.PluginStore.Init(DirectoryInfo.Data);
                if (Plugins.PluginStore.LastStartFailed(out string failedPlugin) && failedPlugin == Config.UiStyle)
                {
                    // The previous launch with this plugin never reached the home: Omega this time.
                    Tizen.Log.Error("OmegaTube", "plugin " + failedPlugin + " stopped the last start: Omega");
                    PluginFallback = failedPlugin;
                    Config.UiStyle = "omega";
                    Config.Save();
                }
                Ui.Theme.Apply(Config.UiStyle);
                if (Ui.Theme.Active != "omega")
                {
                    Plugins.PluginStore.Starting(Ui.Theme.Active);
                }
                NativeCore.RegisterResolver();  // load the core under UEP on Tizen 5.5 (#15)
                EnableDevLog();                 // needs the core's functions bound
                NativeCore.Init(DirectoryInfo.Data);
                BugReport.CoreLoaded = true;
                LocalStore.Init(DirectoryInfo.Data);
                DeArrow.Init(Config);
                NativeCore.SetLocale(Config.Language, Config.Region);
                EcoreWindow = GetEcoreWindow(window);
                Home = new HomeScreen(this);
                Push(Home);
            }
            catch (Exception e)
            {
                // Typically libomegacore.so failing to load on a TV we never tested: say so instead of
                // dropping back to the TV's menu.
                Tizen.Log.Error("OmegaTube", "startup: " + e);
                if (BugReport.CoreLoaded)
                {
                    NativeCore.Log("startup: " + e);
                }
                PushReport(BugReport.Describe(e), true);
                return;
            }

            string crash = BugReport.TakeCrash();
            splash = new Splash(() => Home.HasContent);
            splash.Closed += () => UiGuard.Run("splash closed", () =>
            {
                splash = null;
                Plugins.PluginStore.Started();
                if (PluginFallback != null)
                {
                    NativeCore.Log("plugin " + PluginFallback + " stopped the last start: back to Omega");
                }
                if (crash != null && !ShowingReport)
                {
                    PushReport(crash, false);
                }
            });
            window.Add(splash);
            UiGuard.Fire("remote config", RefreshRemote);
        }

        // Dev builds only: res/dev.json is generated by scripts/build-app.sh when OMEGA_DEV_LOG=host:port
        // is set, and mirrors the core log to that UDP listener (scripts/serve-test-media.sh).
        private void EnableDevLog()
        {
            try
            {
                string path = System.IO.Path.Combine(DirectoryInfo.Resource, "dev.json");
                if (!System.IO.File.Exists(path))
                {
                    return;
                }
                object dev = Util.Json.Parse(System.IO.File.ReadAllText(path));
                string host = Util.Json.Str(dev, "logHost");
                if (host.Length > 0)
                {
                    NativeCore.LogInitUdp(host, (int)Util.Json.Num(dev, "logPort", 5555));
                }
                string pluginIndex = Util.Json.Str(dev, "pluginIndex");
                if (pluginIndex.Length > 0)
                {
                    Plugins.PluginStore.UseDevIndex(pluginIndex);   // local plugins in the official list
                }
            }
            catch (Exception e)
            {
                Tizen.Log.Error("OmegaTube", "dev.json: " + e.Message);
            }
        }

        // Remote config (InnerTube clients...) then the GitHub release check, off the UI thread.
        private async System.Threading.Tasks.Task RefreshRemote()
        {
            await System.Threading.Tasks.Task.Run(() => YouTube.Call(NativeCore.ConfigRefresh()));
            await Plugins.PluginStore.RefreshIndex();   // which plugins are official (Settings › Interface)
            if (!Config.CheckUpdates)
            {
                return;
            }
            object update = await System.Threading.Tasks.Task.Run(() => YouTube.Call(NativeCore.UpdateCheck()));
            if (Util.Json.Bool(update, "available"))
            {
                NewRelease = update;
                Home.ShowUpdate(Util.Json.Str(update, "version"), Util.Json.Str(update, "url"));
            }
        }

        public void Push(Screen screen)
        {
            Screen top = stack.Count > 0 ? stack[stack.Count - 1] : null;
            if (top != null)
            {
                top.OnHide();
                top.Root.Hide();
            }
            stack.Add(screen);
            Window.Instance.Add(screen.Root);
            try
            {
                screen.OnShow();
            }
            catch (Exception)
            {
                // Half-shown screen: take it back off so the caller's error report lands on a sane stack.
                stack.Remove(screen);
                Window.Instance.Remove(screen.Root);
                if (top != null)
                {
                    top.Root.Show();
                    try
                    {
                        top.OnShow();
                    }
                    catch (Exception again)
                    {
                        Tizen.Log.Error("OmegaTube", "re-show after failed push: " + again.Message);
                    }
                }
                throw;
            }
        }

        private bool ShowingReport => stack.Count > 0 && (stack[stack.Count - 1] is ReportScreen || stack[stack.Count - 1] is SafeErrorScreen);
        private bool reporting;

        // A UI error caught by UiGuard: shown as a bug report over the current screen; Back returns to the app.
        // While a report is on screen further errors are only logged (no report loops).
        public void ShowError(string where, Exception e)
        {
            if (reporting || ShowingReport)
            {
                return;
            }
            reporting = true;
            try
            {
                if (splash != null)
                {
                    splash.Hide();   // it keeps the remote otherwise
                    splash = null;
                }
                if (dialog != null)
                {
                    Window.Instance.Remove((View)dialog);
                    dialog = null;
                }
                PushReport(BugReport.Describe(e) + "\n(in " + where + ")", false, true);
            }
            finally
            {
                reporting = false;
            }
        }

        // The full report screen, or the bare SafeErrorScreen when that one cannot be built on this TV.
        private void PushReport(string text, bool fatal, bool recovered = false)
        {
            try
            {
                Push(new ReportScreen(this, text, fatal, recovered));
                return;
            }
            catch (Exception e)
            {
                Tizen.Log.Error("OmegaTube", "report screen: " + e);
                text += "\n\nreport screen: " + e.GetType().Name + ": " + e.Message;
            }
            try
            {
                Push(new SafeErrorScreen(this, text, fatal));
            }
            catch (Exception e)
            {
                Tizen.Log.Error("OmegaTube", "safe error screen: " + e);
            }
        }

        public void Pop()
        {
            if (stack.Count <= 1)
            {
                Confirm(I18n.T("Do you want to quit OmegaTube?"), Exit);
                return;
            }
            Screen top = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            top.OnHide();
            Window.Instance.Remove(top.Root);
            top.Root.Dispose();
            Screen below = stack[stack.Count - 1];
            below.Root.Show();
            below.OnShow();
        }

        // A screen rebuilding itself: on the stack (Replace) or hosted beside the home rail.
        public void ReplaceScreen(Screen old, Screen replacement)
        {
            if (stack.Count > 0 && stack[stack.Count - 1] == old)
            {
                Replace(replacement);
            }
            else
            {
                Home.ReplaceEmbedded(old, replacement);
            }
        }

        // Swaps the top screen (e.g. the player moving on to the next video).
        public void Replace(Screen screen)
        {
            if (stack.Count == 0)
            {
                Push(screen);
                return;
            }
            Screen top = stack[stack.Count - 1];
            stack.RemoveAt(stack.Count - 1);
            top.OnHide();
            Window.Instance.Remove(top.Root);
            top.Root.Dispose();
            stack.Add(screen);
            Window.Instance.Add(screen.Root);
            screen.OnShow();
        }

        // A playlist card opens the list to pick from; a mix (endless) plays right away.
        // Yes / No question over the current screen; onYes runs after it closes (see ConfirmDialog for the rest).
        public void Confirm(string question, Action onYes, string detail = null, string yesLabel = null,
                            string noLabel = null, Action onNo = null)
        {
            if (dialog != null)
            {
                onNo?.Invoke();
                return;
            }
            ShowModal(new ConfirmDialog(question, onYes, detail, yesLabel, noLabel, onNo));
        }

        // Opens a modal over the current screen; false (and the modal is disposed) when one is already open.
        public bool ShowModal<T>(T modal) where T : View, IModal
        {
            if (dialog != null)
            {
                modal.Dispose();
                return false;
            }
            dialog = modal;
            modal.Closed += () => dialog = null;
            Window.Instance.Add(modal);
            return true;
        }

        // "Save to..." menu of a video (Watch later, the account's playlists, a new playlist). toast: shows the
        // outcome on the calling screen.
        public void SaveToPlaylist(VideoItem video, Action<string> toast)
        {
            if (!YouTube.SignedIn())
            {
                toast(I18n.T("Sign in (Account menu) to save videos"));
                return;
            }
            ShowModal(new SaveToPlaylistDialog(this, video, toast));
        }

        // OK on a video card: a tap plays it (play), held opens its menu (VideoMenu); playlists and mixes have no
        // menu and play at once. The remote sends one press and one release however long OK is down, so the
        // release decides (HandleKey), and the menu opens as soon as HoldMs has passed. changed: the menu changed
        // the watched state or blocked the channel (the screen redraws its bars, a feed that leaves such videos out
        // takes them out). channel: offer "Go to channel".
        public void PressCard(VideoItem item, Action play, Action changed, bool channel = true)
        {
            if (item.IsList)
            {
                play();
                return;
            }
            holdTap = play;
            holdHeld = () => ShowModal(new VideoMenu(this, item, changed, channel));
            holdTimer = new Timer(HoldMs);
            holdTimer.Tick += (s, e) => UiGuard.Tick("App.hold", () =>
            {
                heldOk = true;
                EndHold(holdHeld);
                return false;
            });
            holdTimer.Start();
        }

        // run: the tap, the menu, or null when another key cancelled the press.
        private void EndHold(Action run)
        {
            holdTimer.Stop();
            holdTimer = null;
            holdTap = holdHeld = null;
            run?.Invoke();
        }

        // A short line at the top of the screen for a couple of seconds, over any screen or modal (the player's
        // look: dark in every interface).
        public void Toast(string text)
        {
            if (toast == null)
            {
                toast = Widgets.Label("", Theme.Player.TitleSize - 2, Theme.Player.Text, 0, 0);
                toast.BackgroundColor = new Color(0.09f, 0.09f, 0.09f, 0.9f);
                Widgets.Round(toast, 12);
                toast.ParentOrigin = Tizen.NUI.ParentOrigin.TopLeft;
                toast.PivotPoint = Tizen.NUI.PivotPoint.TopCenter;
                toast.PositionUsesPivotPoint = true;
                toast.Position = new Position(960, 70);
                Window.Instance.Add(toast);
                toastTimer = new Timer(2000);
                toastTimer.Tick += (s, e) => UiGuard.Tick("App.toast", () =>
                {
                    toast.Hide();
                    return false;
                });
            }
            toast.Text = "   " + text + "   ";
            toast.Show();
            toast.RaiseToTop();
            toastTimer.Stop();
            toastTimer.Start();
        }

        // startMs >= 0: start there (e.g. where the home's video preview was); -1: the usual resume point.
        public void Play(VideoItem item, long startMs = -1)
        {
            if (item.Music && Config.Player.MusicPlayer)
            {
                Push(new MusicScreen(this, item, startMs));   // songs and albums alike: the queue plays the list
                return;
            }
            if (item.Kind == "playlist")
            {
                Push(new PlaylistScreen(this, item));
                return;
            }
            Push(new PlayerScreen(this, item, startMs));
        }

        private void OnKeyEvent(object sender, Window.KeyEventArgs e)
        {
            UiGuard.Run("key", () => HandleKey(e));
        }

        private void HandleKey(Window.KeyEventArgs e)
        {
            // The keypad's Enter does what Enter does.
            string key = e.Key.KeyPressedName == "KP_Enter" ? "Return" : e.Key.KeyPressedName;
            if (e.Key.State == Key.StateType.Up)
            {
                uint heldMs = e.Key.Time - pressedAt;
                if (key == "Return")
                {
                    heldOk = false;
                    if (holdTimer != null)
                    {
                        EndHold(heldMs < HoldMs ? holdTap : holdHeld);
                    }
                }
                KeyReleased?.Invoke(key, heldMs);
                if (key == downKey)
                {
                    downKey = null;   // typing fast on a keyboard, the previous key may come up after the next went down
                }
                return;
            }
            bool repeat = key == downKey;
            if (!repeat)
            {
                downKey = key;
                pressedAt = e.Key.Time;
            }
            if (e.Key.State != Key.StateType.Down || stack.Count == 0 || splash != null)
            {
                return;
            }
            // A keyboard repeats Enter and Esc while held: one search, Send or Back per press, like the remote.
            if (repeat && (key == "Return" || key == "Escape"))
            {
                return;
            }
            KeyText = TypedText(e.Key, key);
            LogKeyDevice(e.Key, key);
            UiWork.KeyPressed();   // deferred card filling yields to navigation
            if (key == "Return" && heldOk)
            {
                return;   // OK repeating while held (a keyboard, the emulator): the first press counts
            }
            if (holdTimer != null)
            {
                if (key == "Return")
                {
                    return;
                }
                EndHold(null);   // another key while OK is down forgets the press; Back does nothing else
                if (key == "XF86Back" || key == "Escape")
                {
                    return;
                }
            }
            if (dialog != null)
            {
                dialog.OnKey(key);
                return;
            }
            if (!stack[stack.Count - 1].OnKey(key) && (key == "XF86Back" || key == "Escape"))
            {
                Pop();
            }
        }

        // The name says which key it is, the string what it types in the TV's keyboard layout (Shift, other
        // alphabets). Digits are left out: the remote's number keys may carry one too, and they are typed by name.
        private static string TypedText(Key k, string name)
        {
            if (name.Length == 1 && char.IsDigit(name[0]))
            {
                return "";
            }
            string s;
            try
            {
                s = k.KeyString ?? "";
            }
            catch (Exception)
            {
                return "";   // hidden (in-house) in API 6: should a TV lack it, the remote must keep working
            }
            foreach (char c in s)
            {
                if (char.IsControl(c))
                {
                    return "";   // Enter, Backspace, Tab, Esc, Ctrl + a letter
                }
            }
            return s;
        }

        // Once per change of device (remote, keyboard): what the TVs send is only known from their logs. The name is
        // quoted so that bug reports mask it, a Bluetooth keyboard's may be its owner's.
        private void LogKeyDevice(Key k, string name)
        {
            if (!BugReport.CoreLoaded || k.DeviceName == keyDevice)
            {
                return;
            }
            keyDevice = k.DeviceName;
            NativeCore.Log("keys from '" + keyDevice + "' (" + k.DeviceClass + "): " + name);
        }

        protected override void OnResume()
        {
            downKey = null;   // a key that came up while the app was away sent nothing
            if (stack.Count > 0)
            {
                stack[stack.Count - 1].OnResume();
            }
            base.OnResume();
        }

        protected override void OnPause()
        {
            if (stack.Count > 0)
            {
                stack[stack.Count - 1].OnPause();
            }
            base.OnPause();
        }

        protected override void OnTerminate()
        {
            MediaKeyGrabber.ReleaseMediaKeys();
            while (stack.Count > 1)
            {
                Pop();   // never reaches the quit question (the last screen stays)
            }
            base.OnTerminate();
        }

        // Ecore_Wl2_Window* of the NUI window. TizenFX 8 keeps the accessor internal, so go through reflection.
        public static IntPtr GetEcoreWindow(Window window)
        {
            var method = typeof(Window).GetMethod("GetNativeWindowHandler",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            return method != null ? (IntPtr)method.Invoke(window, null) : IntPtr.Zero;
        }

        private static void Main(string[] args)
        {
            new App().Run(args);
        }
    }
}
