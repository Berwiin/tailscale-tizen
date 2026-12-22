using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using QRCoder;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Tizen.NUI.Components;
using Path = System.IO.Path;
using File = System.IO.File;
using Directory = System.IO.Directory;

namespace Tailscale
{
    class Program : NUIApplication
    {
        // Palette.
        private static readonly Color BgColor = new Color(30f / 255, 30f / 255, 30f / 255, 1.0f);
        private static readonly Color CardColor = new Color(45f / 255, 45f / 255, 45f / 255, 1.0f);
        private static readonly Color CardColorFocus = new Color(70f / 255, 70f / 255, 70f / 255, 1.0f);
        private static readonly Color TextPrimary = new Color(0.96f, 0.96f, 0.96f, 1.0f);
        private static readonly Color TextSecondary = new Color(0.65f, 0.65f, 0.65f, 1.0f);
        private static readonly Color GreenDot = new Color(0.30f, 0.82f, 0.41f, 1.0f);
        private static readonly Color GrayDot = new Color(0.55f, 0.55f, 0.55f, 1.0f);

        // Top-level views; exactly one is visible at a time.
        private View _loggedOutView;
        private View _qrView;
        private View _homeView;
        private View _aboutView;

        // Where we came from when the user opened About -- so Back returns the
        // user to the right place.
        private View _aboutBackTarget;

        // Logged-out widgets.
        private TextLabel _loggedOutStatus;
        private Button _logInBtn;
        private Button _aboutBtn;
        private Button _exitBtn;

        // About widgets.
        private TextLabel _aboutVersionLabel;
        private Button _aboutBackBtn;
        private string _tailscaledVersion = "(unknown)";
        private string _vpnProbe = "(vpnsvc not probed)";

        // QR widgets.
        private TextLabel _qrStatusLabel;
        private TextLabel _qrUrlLabel;
        private ImageView _qrImageView;

        // Home view widgets.
        private View _statusDot;
        private TextLabel _stateLabel;
        private TextLabel _hostnameLabel;
        private TextLabel _ipv4Label;
        private TextLabel _ipv6Label;
        private Button _connectBtn;
        private Button _exitNodeBtn;
        private Button _signOutBtn;

        private SynchronizationContext _uiCtx;

        private string _dataDir;

        private LocalApi _api;

        // Per-app routing: the UI edits this file, the engine's forwarder acts on it.
        private string _forwardsConfigPath;

        private View _forwardsView;
        private View _forwardsListCard;
        private Button _forwardsAddBtn;
        private TextLabel _forwardsMsg;
        private Button _forwardsClearBtn;
        private Button _forwardsBackBtn;

        // Backend state we track to drive the UI.
        private string _state = "";          // last seen IPN state name
        private string _authUrl;             // most recent BrowseToURL
        private bool _wantRunning;
        private bool _exitNodeOn;
        // Set true while a user-initiated login is pending; used to decide
        // between the "Logged out" view and the QR view when the bus says
        // NeedsLogin.
        private bool _userWantsQR;

        private DiagLog _diag;

        protected override void OnCreate()
        {
            base.OnCreate();
            _dataDir = Tizen.Applications.Application.Current.DirectoryInfo.Data;
            _forwardsConfigPath = Engine.ForwardsPath(_dataDir);
            _diag = new DiagLog(_dataDir, "ui");
            _uiCtx = SynchronizationContext.Current;
            Diag("OnCreate uiCtx=" + (_uiCtx?.GetType().Name ?? "null"));
            try { BuildUI(); Diag("UI built"); }
            catch (Exception ex) { Diag("UI build error: " + ex); }
            ProbeVpnService();
            Task.Run(BackendMain);
        }

        // ---- Diagnostics ------------------------------------------------------

        private void Diag(string s) => _diag?.Write(s);

        // ---- UI construction --------------------------------------------------

        private void BuildUI()
        {
            Window.Instance.BackgroundColor = BgColor;
            Window.Instance.KeyEvent += OnKeyEvent;

            _loggedOutView = BuildLoggedOutView();
            _qrView = BuildQRView();
            _homeView = BuildHomeView();
            _aboutView = BuildAboutView();
            _forwardsView = BuildForwardsView();

            Window.Instance.GetDefaultLayer().Add(_loggedOutView);
            Window.Instance.GetDefaultLayer().Add(_qrView);
            Window.Instance.GetDefaultLayer().Add(_homeView);
            Window.Instance.GetDefaultLayer().Add(_aboutView);
            Window.Instance.GetDefaultLayer().Add(_forwardsView);

            // Default state: nothing has come back from tailscaled yet -- show
            // logged-out so the user isn't staring at a blank screen.
            ShowOnly(_loggedOutView);
            FocusManager.Instance.SetCurrentFocusView(_logInBtn);
        }

        private View BuildLoggedOutView()
        {
            var v = NewVerticalStack();
            v.Add(NewLogo(720, 230));
            _loggedOutStatus = new TextLabel("Logged out")
            {
                TextColor = TextSecondary,
                PointSize = 28.0f,
                HorizontalAlignment = HorizontalAlignment.Center,
                MultiLine = true,
                WidthSpecification = 1500,
            };
            v.Add(_loggedOutStatus);

            _logInBtn = MakeButton("Log in", OnLogInClicked);
            _aboutBtn = MakeButton("About", (s, e) => ShowAbout(_loggedOutView));
            _exitBtn = MakeButton("Exit", (s, e) => Exit());
            v.Add(_logInBtn);
            v.Add(_aboutBtn);
            v.Add(_exitBtn);

            _logInBtn.DownFocusableView = _aboutBtn;
            _aboutBtn.UpFocusableView = _logInBtn;
            _aboutBtn.DownFocusableView = _exitBtn;
            _exitBtn.UpFocusableView = _aboutBtn;
            return v;
        }

        private View BuildAboutView()
        {
            var v = NewVerticalStack();
            v.Add(NewLogo(520, 166));

            var card = MakeCard();
            _aboutVersionLabel = new TextLabel
            {
                TextColor = TextSecondary,
                PointSize = 22.0f,
                HorizontalAlignment = HorizontalAlignment.Begin,
                MultiLine = true,
            };
            card.Add(_aboutVersionLabel);

            var blurb = new TextLabel
            {
                TextColor = TextSecondary,
                PointSize = 22.0f,
                HorizontalAlignment = HorizontalAlignment.Begin,
                MultiLine = true,
                Text = "This app advertises the TV as a Tailscale exit node so other devices on your tailnet can route traffic through it. It does not route the TV's own apps through Tailscale; it provides outbound networking to your tailnet, not VPN coverage for the TV.",
            };
            card.Add(blurb);

            v.Add(card);

            _aboutBackBtn = MakeButton("Back", (s, e) =>
            {
                if (_aboutBackTarget == _homeView)
                    RunOnUi(() => { ShowOnly(_homeView); FocusManager.Instance.SetCurrentFocusView(_connectBtn); });
                else
                    RunOnUi(() => { ShowOnly(_loggedOutView); FocusManager.Instance.SetCurrentFocusView(_logInBtn); });
            });
            v.Add(_aboutBackBtn);
            return v;
        }

        private void ShowAbout(View backTarget)
        {
            _aboutBackTarget = backTarget;
            RunOnUi(() =>
            {
                _aboutVersionLabel.Text =
                    "App version: 0.1.1\n" +
                    "Tailscale: " + _tailscaledVersion + "\n" +
                    _vpnProbe;
                ShowOnly(_aboutView);
                FocusManager.Instance.SetCurrentFocusView(_aboutBackBtn);
            });
        }

        private View BuildQRView()
        {
            var v = NewVerticalStack();
            v.Add(NewLogo(520, 166));

            _qrStatusLabel = new TextLabel("Tailscale is ready. Please log in at:")
            {
                TextColor = TextPrimary,
                PointSize = 26.0f,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            v.Add(_qrStatusLabel);

            _qrImageView = new ImageView
            {
                WidthSpecification = 520,
                HeightSpecification = 520,
            };
            v.Add(_qrImageView);

            _qrUrlLabel = new TextLabel
            {
                TextColor = TextSecondary,
                FontFamily = "monospace",
                PointSize = 18.0f,
                HorizontalAlignment = HorizontalAlignment.Center,
                MultiLine = true,
            };
            v.Add(_qrUrlLabel);
            return v;
        }

        private View BuildHomeView()
        {
            var v = NewVerticalStack();
            ((LinearLayout)v.Layout).VerticalAlignment = VerticalAlignment.Top;
            ((LinearLayout)v.Layout).Padding = new Extents(0, 0, 80, 80);

            v.Add(NewLogo(440, 140));

            // Status dot + state name on the same row.
            var statusRow = new View
            {
                Layout = new LinearLayout
                {
                    LinearOrientation = LinearLayout.Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    CellPadding = new Size2D(20, 0),
                },
            };
            _statusDot = new View
            {
                WidthSpecification = 26,
                HeightSpecification = 26,
                BackgroundColor = GrayDot,
                CornerRadius = new Vector4(13, 13, 13, 13),
            };
            statusRow.Add(_statusDot);
            _stateLabel = new TextLabel("Connecting…")
            {
                TextColor = TextPrimary,
                PointSize = 30.0f,
            };
            statusRow.Add(_stateLabel);
            v.Add(statusRow);

            var idCard = MakeCard();
            _hostnameLabel = NewRowLabel("", 32.0f, TextPrimary);
            _ipv4Label = NewRowLabel("", 22.0f, TextSecondary);
            _ipv6Label = NewRowLabel("", 22.0f, TextSecondary);
            idCard.Add(_hostnameLabel);
            idCard.Add(_ipv4Label);
            idCard.Add(_ipv6Label);
            v.Add(idCard);

            _connectBtn = MakeButton("Disconnect", OnConnectClicked);
            v.Add(_connectBtn);

            _exitNodeBtn = MakeButton("Advertise as exit node", OnExitNodeClicked);
            v.Add(_exitNodeBtn);

            var forwardsBtn = MakeButton("App routing (forwards)", (s, e) => ShowForwards());
            v.Add(forwardsBtn);

            _signOutBtn = MakeButton("Sign out", OnSignOutClicked);
            v.Add(_signOutBtn);

            var aboutFromHome = MakeButton("About", (s, e) => ShowAbout(_homeView));
            v.Add(aboutFromHome);

            _connectBtn.DownFocusableView = _exitNodeBtn;
            _exitNodeBtn.UpFocusableView = _connectBtn;
            _exitNodeBtn.DownFocusableView = forwardsBtn;
            forwardsBtn.UpFocusableView = _exitNodeBtn;
            forwardsBtn.DownFocusableView = _signOutBtn;
            _signOutBtn.UpFocusableView = forwardsBtn;
            _signOutBtn.DownFocusableView = aboutFromHome;
            aboutFromHome.UpFocusableView = _signOutBtn;
            return v;
        }

        // ---- Forwards (per-app routing) UI ----------------------------------

        private View BuildForwardsView()
        {
            var v = NewVerticalStack();
            ((LinearLayout)v.Layout).VerticalAlignment = VerticalAlignment.Top;
            ((LinearLayout)v.Layout).Padding = new Extents(0, 0, 80, 80);

            v.Add(NewLogo(440, 140));
            var title = new TextLabel("App routing (forwards)")
            {
                TextColor = TextPrimary,
                PointSize = 30.0f,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            v.Add(title);

            var hint = new TextLabel("Point an app at http://127.0.0.1:<port> to reach a tailnet service.")
            {
                TextColor = TextSecondary,
                PointSize = 20.0f,
                HorizontalAlignment = HorizontalAlignment.Center,
                MultiLine = true,
                WidthSpecification = 1100,
            };
            v.Add(hint);

            _forwardsListCard = MakeCard();
            v.Add(_forwardsListCard);

            _forwardsMsg = new TextLabel("")
            {
                TextColor = GreenDot,
                PointSize = 24.0f,
                HorizontalAlignment = HorizontalAlignment.Center,
                MultiLine = true,
                WidthSpecification = 1500,
            };
            v.Add(_forwardsMsg);

            _forwardsAddBtn = MakeButton("Find Jellyfin on my tailnet", OnFindJellyfin);
            v.Add(_forwardsAddBtn);

            _forwardsClearBtn = MakeButton("Remove all forwards", OnClearForwards);
            v.Add(_forwardsClearBtn);

            _forwardsBackBtn = MakeButton("Back", (s, e) =>
                RunOnUi(() => { ShowOnly(_homeView); FocusManager.Instance.SetCurrentFocusView(_connectBtn); }));
            v.Add(_forwardsBackBtn);

            _forwardsAddBtn.DownFocusableView = _forwardsClearBtn;
            _forwardsClearBtn.UpFocusableView = _forwardsAddBtn;
            _forwardsClearBtn.DownFocusableView = _forwardsBackBtn;
            _forwardsBackBtn.UpFocusableView = _forwardsClearBtn;
            return v;
        }

        private void ShowForwards()
        {
            RefreshForwardsList();
            RunOnUi(() =>
            {
                ShowOnly(_forwardsView);
                FocusManager.Instance.SetCurrentFocusView(_forwardsAddBtn);
            });
        }

        private async void RefreshForwardsList()
        {
            var entries = Forwarder.ReadConfig(_forwardsConfigPath);
            var up = new bool[entries.Count];
            for (int i = 0; i < up.Length; i++) up[i] = await Forwarder.IsListening(entries[i].LocalPort);
            RunOnUi(() =>
            {
                if (_forwardsListCard == null) return;
                while (_forwardsListCard.ChildCount > 0)
                    _forwardsListCard.Remove(_forwardsListCard.GetChildAt(0));

                if (entries.Count == 0)
                {
                    _forwardsListCard.Add(NewRowLabel("No forwards configured.", 24.0f, TextSecondary));
                    return;
                }
                for (int i = 0; i < up.Length; i++)
                {
                    var e = entries[i];
                    _forwardsListCard.Add(NewRowLabel(
                        $"127.0.0.1:{e.LocalPort}  ->  {e.TargetHost}:{e.TargetPort}", 26.0f, TextPrimary));
                    _forwardsListCard.Add(NewRowLabel(up[i] ? "   listening" : "   not listening", 20.0f,
                        up[i] ? GreenDot : TextSecondary));
                }
            });
        }

        private async void OnFindJellyfin(object sender, ClickedEventArgs e)
        {
            try
            {
                ShowForwardsMsg("Looking for Jellyfin on your tailnet…");
                var found = await JellyfinFinder.Find(await _api.Status(), Engine.SocksPort);
                Diag("jellyfin search: " + found.Count + " found");
                if (found.Count == 0)
                {
                    ShowForwardsMsg("No Jellyfin server answered on port 8096 or 30013. Is it online in Tailscale?");
                    return;
                }
                var entries = Forwarder.ReadConfig(_forwardsConfigPath);
                var urls = new StringBuilder();
                foreach (var f in found)
                {
                    var known = entries.Find(x => x.TargetHost == f.TargetHost && x.TargetPort == f.TargetPort);
                    if (known == null)
                    {
                        f.LocalPort = 8096;
                        while (entries.Exists(x => x.LocalPort == f.LocalPort)) f.LocalPort++;
                        entries.Add(f);
                        known = f;
                    }
                    urls.Append(urls.Length > 0 ? "  or  " : "").Append("http://127.0.0.1:").Append(known.LocalPort);
                }
                Forwarder.WriteConfig(_forwardsConfigPath, entries);
                await Task.Delay(3000); // the engine polls the file every 2 s
                ShowForwardsMsg("Found. In the Jellyfin app, connect to  " + urls);
            }
            catch (Exception ex)
            {
                Diag("OnFindJellyfin: " + ex);
                ShowForwardsMsg("Search failed: " + ex.Message);
            }
            RefreshForwardsList();
        }

        private void ShowForwardsMsg(string text) => RunOnUi(() => _forwardsMsg.Text = text);

        private async void OnClearForwards(object sender, ClickedEventArgs e)
        {
            try
            {
                Forwarder.WriteConfig(_forwardsConfigPath, new System.Collections.Generic.List<ForwardEntry>());
                ShowForwardsMsg("");
                await Task.Delay(2500);
            }
            catch (Exception ex) { Diag("OnClearForwards: " + ex.Message); }
            RefreshForwardsList();
        }

        private View NewVerticalStack() => new View
        {
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
            Layout = new LinearLayout
            {
                LinearOrientation = LinearLayout.Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                CellPadding = new Size2D(0, 24),
            },
        };

        private ImageView NewLogo(int w, int h) => new ImageView(GetResourcePath("tailscale-logo-white.svg"))
        {
            WidthSpecification = w,
            HeightSpecification = h,
        };

        private View MakeCard()
        {
            return new View
            {
                BackgroundColor = CardColor,
                CornerRadius = new Vector4(24, 24, 24, 24),
                Padding = new Extents(48, 48, 36, 36),
                WidthSpecification = 1100,
                Layout = new LinearLayout
                {
                    LinearOrientation = LinearLayout.Orientation.Vertical,
                    CellPadding = new Size2D(0, 14),
                },
            };
        }

        private TextLabel NewRowLabel(string text, float size, Color color) => new TextLabel(text)
        {
            TextColor = color,
            PointSize = size,
            HorizontalAlignment = HorizontalAlignment.Begin,
        };

        private Button MakeButton(string text, EventHandler<ClickedEventArgs> onClicked)
        {
            var btn = new Button
            {
                Text = text,
                Size = new Size(1100, 120),
                CornerRadius = 22,
                BackgroundColor = CardColor,
                Focusable = true,
            };
            btn.TextLabel.TextColor = TextPrimary;
            btn.TextLabel.PointSize = 26.0f;
            btn.FocusGained += (s, e) => { btn.BackgroundColor = CardColorFocus; };
            btn.FocusLost += (s, e) => { btn.BackgroundColor = CardColor; };
            btn.Clicked += onClicked;
            return btn;
        }

        private static string GetResourcePath(string name)
        {
            string dir = Tizen.Applications.Application.Current.DirectoryInfo.SharedResource;
            return Path.Combine(dir, name);
        }

        private void OnKeyEvent(object sender, Window.KeyEventArgs e)
        {
            if (e.Key.State != Key.StateType.Down) return;
            string name = e.Key.KeyPressedName;
            if (name == "XF86Back" || name == "Escape")
            {
                // From the Forwards screen, Back returns to Home instead of
                // quitting the app.
                if (_forwardsView != null && _forwardsView.Visibility)
                {
                    RunOnUi(() => { ShowOnly(_homeView); FocusManager.Instance.SetCurrentFocusView(_connectBtn); });
                    return;
                }
                Exit();
            }
        }

        // ---- Backend ----------------------------------------------------------

        private async Task BackendMain()
        {
            try
            {
                Engine engine = null;
#if TIZEN65
                // tailscaled runs in the package's service app, so it survives
                // this UI being closed or suspended (see EngineService.cs).
                try { EngineService.Launch(); Diag("service launch requested"); }
                catch (Exception ex) { Diag("service launch: " + ex.Message); }
                if (!await WaitForEngine(null, 30))
                {
                    Diag("service did not bring tailscaled up; running it in the UI app");
                    engine = HostEngine();
                }
#else
                engine = HostEngine();
#endif
                if (engine != null) await WaitForEngine(engine, int.MaxValue);

                _api = new LocalApi(Engine.SocketPath(_dataDir));
                while (true)
                {
                    // The bus closes when tailscaled restarts; just reconnect.
                    try { await WatchBus(); } catch (Exception ex) { Diag("WatchBus: " + ex.Message); }
                    await Task.Delay(1000);
                }
            }
            catch (Exception ex)
            {
                Diag("BackendMain error: " + ex);
                RunOnUi(() => _loggedOutStatus.Text = "Error: " + ex.Message);
            }
        }

        private Engine HostEngine()
        {
            var dirs = Tizen.Applications.Application.Current.DirectoryInfo;
            var engine = new Engine(_dataDir, new[]
            {
                Path.GetFullPath(Path.Combine(dirs.Resource, "..", "lib", "tailscaled")),
                Path.Combine(dirs.SharedResource, "tailscaled"),
            }, Diag);
            Task.Run(engine.Run);
            _diag.Serve();
            return engine;
        }

        // Waits for the LocalAPI socket, showing why if tailscaled can't start.
        private async Task<bool> WaitForEngine(Engine engine, int seconds)
        {
            RunOnUi(() => _loggedOutStatus.Text = "Starting Tailscale…");
            var start = DateTime.UtcNow;
            while (!await Engine.SocketAccepts(_dataDir))
            {
                if ((DateTime.UtcNow - start).TotalSeconds > seconds) return false;
                string error = engine?.LastError;
                if (error != null) RunOnUi(() => _loggedOutStatus.Text = "Error: " + error);
                await Task.Delay(500);
            }
            return true;
        }

        // ---- vpnservice probe (Partner-privilege validation) -----------------
        // capi-vpnsvc is the native Tizen VPN client. Its APIs need
        // http://tizen.org/privilege/vpnservice, a partner-level privilege — so vpnsvc_init
        // returning 0 (VPNSVC_ERROR_NONE) proves the running package actually unlocked the
        // privilege. Shown on the About screen as the acceptance signal.
        [DllImport("libcapi-vpnsvc.so.0", EntryPoint = "vpnsvc_init")]
        private static extern int vpnsvc_init(string name, out IntPtr handle);

        [DllImport("libcapi-vpnsvc.so.0", EntryPoint = "vpnsvc_deinit")]
        private static extern int vpnsvc_deinit(IntPtr handle);

        private void ProbeVpnService()
        {
            try
            {
                int rc = vpnsvc_init("tailscale0", out IntPtr handle);
                _vpnProbe = rc == 0
                    ? "vpnsvc_init: VPNSVC_ERROR_NONE (0) — privilege granted"
                    : "vpnsvc_init: error " + rc + " — privilege NOT granted";
                if (rc == 0 && handle != IntPtr.Zero)
                    vpnsvc_deinit(handle);
            }
            catch (Exception ex)
            {
                _vpnProbe = "vpnsvc probe failed to load: " + ex.Message;
            }
            Diag("VPNSVC " + _vpnProbe);
        }

        private async Task WatchBus()
        {
            Diag("opening watch-ipn-bus");

#if TIZEN65
            await _api.WatchIPNBus(7, OnNotify);
#else
            await foreach (var notify in _api.WatchIPNBus(mask: 7)) OnNotify(notify);
#endif
        }

        private void OnNotify(JsonNode notify)
        {
            string browseUrl = notify["BrowseToURL"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(browseUrl) && browseUrl != _authUrl)
            {
                _authUrl = browseUrl;
                Diag("BrowseToURL = " + browseUrl);
                if (_userWantsQR) ShowQR(browseUrl);
            }

            if (notify["Prefs"] is JsonNode prefsNode) ApplyPrefs(prefsNode);

            if (notify["State"] is JsonNode stateNode)
            {
                int s = stateNode.GetValue<int>();
                string name = StateName(s);
                Diag("ipn State=" + name + " (" + s + ")");
                _state = name;
                HandleState(name);
            }
        }

        private void ApplyPrefs(JsonNode prefs)
        {
            try
            {
                _wantRunning = prefs["WantRunning"]?.GetValue<bool>() ?? false;
                bool exit = false;
                if (prefs["AdvertiseRoutes"] is JsonArray routes)
                {
                    foreach (var r in routes)
                    {
                        string s = r?.GetValue<string>();
                        if (s == "0.0.0.0/0" || s == "::/0") { exit = true; break; }
                    }
                }
                _exitNodeOn = exit;
                Diag($"prefs WantRunning={_wantRunning} exitNodeOn={_exitNodeOn}");
                RunOnUi(UpdateButtonsForPrefs);
            }
            catch (Exception ex) { Diag("ApplyPrefs: " + ex.Message); }
        }

        private async void HandleState(string name)
        {
            switch (name)
            {
                case "NoState":
                case "NeedsLogin":
                    _userWantsQR = false; // sign-out / fresh start clears the QR intent
                    _authUrl = null;
                    RunOnUi(() =>
                    {
                        _loggedOutStatus.Text = "Logged out";
                        ShowOnly(_loggedOutView);
                        FocusManager.Instance.SetCurrentFocusView(_logInBtn);
                    });
                    break;

                case "Starting":
                case "Stopped":
                case "Running":
                    _userWantsQR = false;
                    RunOnUi(() => { if (_forwardsView == null || !_forwardsView.Visibility) ShowOnly(_homeView); });
                    UpdateStatusDot(name);
                    if (name == "Running" || name == "Stopped") await RefreshIdentity();
                    RunOnUi(() => { if (_forwardsView == null || !_forwardsView.Visibility) FocusManager.Instance.SetCurrentFocusView(_connectBtn); });
                    break;
            }
        }

        private void UpdateStatusDot(string name)
        {
            RunOnUi(() =>
            {
                _statusDot.BackgroundColor = name == "Running" ? GreenDot : GrayDot;
                _stateLabel.Text = name;
                _connectBtn.Text = name == "Running" ? "Disconnect" : "Connect";
            });
        }

        private async Task RefreshIdentity()
        {
            try
            {
                JsonNode status = await _api.Status();
                string ver = status["Version"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(ver)) _tailscaledVersion = ver;
                JsonNode self = status["Self"];
                string host = self?["HostName"]?.GetValue<string>() ?? "";
                string dns = self?["DNSName"]?.GetValue<string>() ?? "";
                string v4 = "", v6 = "";
                if (self?["TailscaleIPs"] is JsonArray ips)
                {
                    foreach (var ip in ips)
                    {
                        string s = ip?.GetValue<string>();
                        if (string.IsNullOrEmpty(s)) continue;
                        if (s.Contains(":")) v6 = s; else v4 = s;
                    }
                }
                string trimmed = !string.IsNullOrEmpty(dns) ? dns.TrimEnd('.') : host;
                RunOnUi(() =>
                {
                    _hostnameLabel.Text = trimmed;
                    _ipv4Label.Text = string.IsNullOrEmpty(v4) ? "" : v4;
                    _ipv6Label.Text = string.IsNullOrEmpty(v6) ? "" : v6;
                });
            }
            catch (Exception ex) { Diag("RefreshIdentity: " + ex.Message); }
        }

        private void UpdateButtonsForPrefs()
        {
            _connectBtn.Text = _wantRunning ? "Disconnect" : "Connect";
            _exitNodeBtn.Text = _exitNodeOn ? "Stop advertising as exit node" : "Advertise as exit node";
        }

        // ---- Button handlers ---------------------------------------------------

        private async void OnLogInClicked(object sender, ClickedEventArgs e)
        {
            try
            {
                Diag("log in button");
                _userWantsQR = true;
                RunOnUi(() => _loggedOutStatus.Text = "Requesting login URL…");
                var prefs = new JsonObject
                {
                    ["WantRunning"] = true,
                    ["WantRunningSet"] = true,
                    ["Hostname"] = "tizen-tv",
                    ["HostnameSet"] = true,
                    ["ControlURL"] = "https://controlplane.tailscale.com",
                    ["ControlURLSet"] = true,
                };
                await _api.EditPrefs(prefs);
                await _api.StartLoginInteractive();
            }
            catch (Exception ex)
            {
                Diag("OnLogInClicked: " + ex);
                RunOnUi(() => _loggedOutStatus.Text = "Error: " + ex.Message);
            }
        }

        private async void OnConnectClicked(object sender, ClickedEventArgs e)
        {
            try
            {
                bool desired = !_wantRunning;
                Diag("connect button: WantRunning=" + desired);
                var prefs = new JsonObject
                {
                    ["WantRunning"] = desired,
                    ["WantRunningSet"] = true,
                };
                await _api.EditPrefs(prefs);
            }
            catch (Exception ex) { Diag("OnConnectClicked: " + ex); }
        }

        private async void OnExitNodeClicked(object sender, ClickedEventArgs e)
        {
            try
            {
                bool desired = !_exitNodeOn;
                Diag("exit node button: advertising=" + desired);
                JsonArray routes = desired
                    ? new JsonArray("0.0.0.0/0", "::/0")
                    : new JsonArray();
                var prefs = new JsonObject
                {
                    ["AdvertiseRoutes"] = routes,
                    ["AdvertiseRoutesSet"] = true,
                };
                await _api.EditPrefs(prefs);
            }
            catch (Exception ex) { Diag("OnExitNodeClicked: " + ex); }
        }

        private async void OnSignOutClicked(object sender, ClickedEventArgs e)
        {
            try
            {
                Diag("sign out button");
                await _api.Logout();
            }
            catch (Exception ex) { Diag("OnSignOutClicked: " + ex); }
        }

        // ---- View transitions --------------------------------------------------

        private void ShowOnly(View v)
        {
            _loggedOutView.Hide();
            _qrView.Hide();
            _homeView.Hide();
            _aboutView.Hide();
            _forwardsView?.Hide();
            v.Show();
        }

        private void ShowQR(string url)
        {
            try
            {
                byte[] qrPng = MakeQR(url);
                string qrPath = Path.Combine(_dataDir, "auth-qr.png");
                File.WriteAllBytes(qrPath, qrPng);
                Diag($"qr generated {qrPng.Length}B at {qrPath}");
                RunOnUi(() =>
                {
                    _qrImageView.SetImage(qrPath);
                    _qrUrlLabel.Text = url;
                    ShowOnly(_qrView);
                });
            }
            catch (Exception ex) { Diag("ShowQR: " + ex); }
        }

        private static byte[] MakeQR(string text)
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            using var qr = new PngByteQRCode(data);
            return qr.GetGraphic(20, new byte[] { 0x14, 0x14, 0x14 }, new byte[] { 0xFF, 0xFF, 0xFF }, true);
        }

        private static string StateName(int s) => s switch
        {
            0 => "NoState",
            1 => "InUseOtherUser",
            2 => "NeedsLogin",
            3 => "NeedsMachineAuth",
            4 => "Stopped",
            5 => "Starting",
            6 => "Running",
            _ => s.ToString(),
        };

        private void RunOnUi(Action a)
        {
            if (_uiCtx == null) { try { a(); } catch (Exception ex) { Diag("ui (no ctx): " + ex); } return; }
            _uiCtx.Post(_ =>
            {
                try { a(); } catch (Exception ex) { Diag("ui post: " + ex); }
            }, null);
        }
    }

    // Kept out of Program so the service process never touches NUI, not even
    // through Program's static colours.
    static class Entry
    {
        static void Main(string[] args)
        {
#if TIZEN65
            if (EngineService.IsThisProcess()) { new EngineService().Run(args); return; }
#endif
            new Program().Run(args);
        }
    }
}
