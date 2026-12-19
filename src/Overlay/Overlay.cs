// FakeDemoOverlay - the FakeMimic menu (H) in a window over CS2 instead of the in-game HUD (prototype).
// A borderless always-on-top window that never takes the focus (CS2 keeps the keyboard) with the
// Windows acrylic blur behind it; menu.html draws the screens. The plugin prints each screen to the
// console as JSON (fm_overlay 1), read here over netcon; clicks go back as console commands.
// CS2 must run "Fullscreen windowed" or windowed: nothing is drawn over exclusive fullscreen.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--portraits") { Portraits.Extract(args[1]); return; }   // check without the game UI
        Application.EnableVisualStyles();
        Application.Run(new OverlayForm());
    }
}

class OverlayForm : Form
{
    readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Transparent };
    readonly Netcon _nc;
    readonly OverlayForm? _main;
    OverlayForm? _side;
    OverlayForm? _notice;
    readonly System.Collections.Generic.Dictionary<string, OverlayForm> _panels = new();
    string? _scene, _layout, _portraits;
    bool _blur = true;
    bool _previewSizing, _scalePreviewActive;
    Point? _resizeOrigin;
    Rectangle? _anchor;
    OverlayForm? _requester;
    DateTime _requestUntil;
    string? _switches;
    string? _lastPanels;
    bool? _muteWhenUnfocused;
    bool _audioLease;
    DateTime _audioQueryDue;
    static readonly Regex AudioMuteReply = new(@"^\s*""?snd_mute_losefocus""?\s*=\s*""?(true|false|[01])\b", RegexOptions.IgnoreCase);

    string PanelState() => "{\"openedPanels\":[" + string.Join(",", _panels
        .Where(p => p.Value._open || p.Value._pending != null).Select(p => "\"" + p.Key + "\"")) + "],\"openedModule\":" +
        (_side != null && (_side._open || _side._pending != null) && Regex.IsMatch(_side._module ?? "", "^fm_open [a-z]+$")
            ? "\"" + _side._module + "\"" : "null") + "}";

    void PublishPanels()
    {
        var json = PanelState();
        if (json == _lastPanels) return;
        _lastPanels = json;
        if (_ready) _web.CoreWebView2.PostWebMessageAsJson(json);
        if (_side?._ready == true) _side._web.CoreWebView2.PostWebMessageAsJson(json);
        foreach (var panel in _panels.Values)
            if (panel._ready) panel._web.CoreWebView2.PostWebMessageAsJson(json);
    }

    void BroadcastScale(string json)
    {
        void Post(OverlayForm? form)
        {
            if (form is { _ready: true, _open: true, IsDisposed: false } && form._module != "settings")
                form._web.CoreWebView2.PostWebMessageAsJson(json);
        }
        Post(this);
        Post(_side);
        foreach (var panel in _panels.Values) Post(panel);
    }

    void CancelScalePreview()
    {
        if (!_scalePreviewActive) return;
        _scalePreviewActive = false;
        BroadcastScale("{\"cancelScale\":true}");
    }

    void Panel(string name, bool show, OverlayForm? origin = null)
    {
        if (!_panels.TryGetValue(name, out var panel))
        {
            if (!show || _scene == null) return;
            _panels[name] = panel = new OverlayForm(this);
            panel.Show();
            panel.Hide();
        }
        if (!show || _scene == null) panel.Dismiss();
        else
        {
            if (origin != null && !panel._open) panel._anchor = origin.MenuBounds;
            panel.Display("{\"panel\":\"" + name + "\"," + _scene.Substring(1), name);
        }
        PublishPanels();
    }
    bool _ready, _place;
    string? _pending, _module;
    Rectangle _game;
    Point _requested;
    readonly System.Windows.Forms.Timer _drag = new() { Interval = 8 };
    Point _dragFrom, _dragWin;
    bool _open;
    bool _escapeDown;
    bool _editingKey, _editingText;
    bool _popup;
    Form? _picker;
    FactionPreviewWindow? _faction;
    Rectangle _factionRow;
    KeyBindings? _keys;
    FileSystemWatcher? _keyWatcher;
    Native.KeyboardHook? _keyboard;
    IntPtr _keyboardHook;

    public OverlayForm(OverlayForm? main = null)
    {
        _main = main;
        _nc = main?._nc ?? new Netcon();
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;          // GDI black has alpha 0: the acrylic shows through
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-4000, -4000);
        Size = new Size(330, 420);
        Controls.Add(_web);
        _drag.Tick += (_, _) => DragTick();
        _focus.Tick += (_, _) => FollowGame();
        Load += async (_, _) => await Init();
    }

    // shown only while the game is the active window (alt-tab, minimized: hidden)
    readonly System.Windows.Forms.Timer _focus = new() { Interval = 100 };
    DateTime _nextOrderRepair;
    static readonly bool Always = Environment.GetEnvironmentVariable("FAKEDEMO_OVERLAY_ALWAYS") == "1";   // screenshots in development

    void FollowGame()
    {
        if (_faction?.Visible == true && (!Visible || !_popup || !_factionRow.Contains(Cursor.Position)))
            HideFaction();
        if ((_main ?? this)._picker != null) { HideFaction(); return; }
        var fg = Native.GetForegroundWindow();
        var root = _main ?? this;
        if (_main == null && _audioLease && fg != Handle && fg != _side?.Handle &&
            !_panels.Values.Any(p => p.Handle == fg)) SetAudioLease(false);
        var gameHasFocus = Native.IsGame(fg);
        var want = _open && !_place && (fg == root.Handle || fg == _glass.Handle || fg == root._side?.Handle ||
            root._panels.Values.Any(p => p.Handle == fg) || gameHasFocus || Always);
        if (want != Visible)
        {
            if (want)
            {
                if (_blur && !_previewSizing) Native.ShowWindow(_glass.Handle, Native.SW_SHOWNOACTIVATE);
                Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
            }
            else { HideFaction(); Hide(); _glass.Hide(); }
        }
        if (_main == null && gameHasFocus) RepairWindowOrder(fg);
    }

    void RepairWindowOrder(IntPtr game)
    {
        if (DateTime.UtcNow < _nextOrderRepair) return;
        bool IsCovered(OverlayForm? f) => f != null && f._open && f.Visible && f.IsHandleCreated &&
            (Native.IsStackedAbove(game, f.Handle) ||
             f._glass.Visible && f._glass.IsHandleCreated && Native.IsStackedAbove(game, f._glass.Handle));
        if (!IsCovered(this) && !IsCovered(_side) && !IsCovered(_notice) && !_panels.Values.Any(IsCovered)) return;
        if (Native.GetForegroundWindow() != game) return; // do not interfere with a capture or another app
        _nextOrderRepair = DateTime.UtcNow.AddMilliseconds(450);
        var windows = new HashSet<IntPtr>();
        void Add(OverlayForm? f)
        {
            if (f == null || !f._open || !f.Visible || !f.IsHandleCreated) return;
            windows.Add(f.Handle);
            if (f._glass.Visible && f._glass.IsHandleCreated) windows.Add(f._glass.Handle);
        }
        Add(this); Add(_side); Add(_notice);
        foreach (var panel in _panels.Values) Add(panel);
        // ShareX/focus transitions can leave a visible topmost overlay behind another topmost window.
        // Restore only our own windows, preserving their relative order; never take the keyboard.
        Native.RestoreOverlayOrder(windows, game);
    }

    // the page window holds the menu plus a margin for its shadow; the menu's place inside it
    readonly GlassForm _glass = new();
    Rectangle _menu = new(17, 17, 322, 400);
    int _radius = 14;

    Point MenuAt => new(Left + _menu.X, Top + _menu.Y);
    Rectangle MenuBounds => new(MenuAt, _menu.Size);
    void PlaceMenu(Point p) => Location = new Point(p.X - _menu.X, p.Y - _menu.Y);

    Point Inside(Point p) => new(
        Math.Max(_game.Left, Math.Min(p.X, _game.Right - _menu.Width)),
        Math.Max(_game.Top, Math.Min(p.Y, _game.Bottom - _menu.Height)));

    // Prefer a free neighbouring edge. When space is tight, count the opener twice.
    static Point Adjacent(Rectangle game, Rectangle origin, Size size, Rectangle[] occupied)
    {
        int x = origin.X, y = origin.Y;
        var choices = new[] {
            new Point(origin.Right + 12, y), new Point(origin.Left - size.Width - 12, y),
            new Point(x, origin.Bottom + 12), new Point(x, origin.Top - size.Height - 12),
            new Point(origin.Right + 12, game.Top), new Point(origin.Left - size.Width - 12, game.Top),
            new Point(origin.Right + 12, game.Bottom - size.Height), new Point(origin.Left - size.Width - 12, game.Bottom - size.Height)
        };
        Point Bound(Point p) => new(Math.Max(game.Left, Math.Min(p.X, game.Right - size.Width)),
            Math.Max(game.Top, Math.Min(p.Y, game.Bottom - size.Height)));
        long Area(Point p, Rectangle other)
        {
            var intersection = Rectangle.Intersect(other, new Rectangle(p, size));
            return (long)intersection.Width * intersection.Height;
        }
        return choices.Select(Bound).OrderBy(p => 2 * Area(p, origin) +
            occupied.Where(other => other != origin).Sum(other => Area(p, other))).First();
    }

    Point InitialPosition()
    {
        if (_main != null && (_anchor.HasValue || _requested.X < 0))
        {
            var origin = _anchor ?? _main.MenuBounds;
            var occupied = _main._panels.Values.Cast<OverlayForm?>().Concat(new[] { _main, _main._side })
                .Where(form => form != null && form != this && form._open)
                .Select(form => form!.MenuBounds).ToArray();
            return Adjacent(_game, origin, _menu.Size, occupied);
        }
        return Inside(new Point(_game.Left + _game.Width * _requested.X / 200, _game.Top + _game.Height * _requested.Y / 200));
    }

    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); FitGlass(); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); FitGlass(); }

    void FitGlass()
    {
        if (!_glass.IsHandleCreated) return;
        _glass.Fit(new Rectangle(Left + _menu.X, Top + _menu.Y, _menu.Width, _menu.Height), _radius);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.Accent(Handle, Native.AccentTransparent);   // per-pixel alpha, no blur: smooth corners, shadow
    }

    // a click on the window must not take the focus from the game
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }

    async Task Init()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FakeDemo", "overlay");
        var env = _main?._web.CoreWebView2.Environment ?? await CoreWebView2Environment.CreateAsync(null, data);
        await _web.EnsureCoreWebView2Async(env);
        var s = _web.CoreWebView2.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsStatusBarEnabled = false;
        _web.CoreWebView2.WebMessageReceived += (_, a) => FromPage(a.TryGetWebMessageAsString());
        var catalog = Environment.GetEnvironmentVariable("FAKEDEMO_KEYS");
        if (_main == null && !string.IsNullOrEmpty(catalog))
        {
            try
            {
                _keys = KeyBindings.Load(catalog);
                _keyWatcher = new FileSystemWatcher(Path.GetDirectoryName(_keys.File), Path.GetFileName(_keys.File))
                    { SynchronizingObject = this };
                _keyWatcher.Changed += (_, _) => SyncKeys();
                _keyWatcher.Created += (_, _) => SyncKeys();
                _keyWatcher.Renamed += (_, _) => SyncKeys();
                _keyWatcher.EnableRaisingEvents = true;
                FormClosed += (_, _) => _keyWatcher.Dispose();
            }
            catch (Exception) { _keys = null; }
        }
        var portraits = Path.Combine(data, "portraits");
        _portraits = portraits;
        Directory.CreateDirectory(portraits);
        _web.CoreWebView2.SetVirtualHostNameToFolderMapping("fm.portraits", portraits, CoreWebView2HostResourceAccessKind.Allow);
        if (_main == null) _ = Task.Run(() => Portraits.Extract(portraits));
        _web.CoreWebView2.Navigate(new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "menu.html")).AbsoluteUri);
        _glass.Show();
        Owner = _glass;   // an owned window stays above its owner: the page over the blur
        Hide();
        _glass.Hide();
        _focus.Start();
        if (_main != null) return;
        _nc.Line += l => BeginInvoke((Action)(() => FromGame(l)));
        _nc.Gone += () => BeginInvoke((Action)Close);
        _nc.Start("fm_overlay 1");
        _keyboard = OnKeyboard;
        _keyboardHook = Native.InstallKeyboardHook(_keyboard);
    }

    // CS2 keeps the keyboard when the menu has no text field. Consume only Escape,
    // while this menu is visible in CS2 or its own window, so the pause menu stays closed.
    IntPtr OnKeyboard(int code, IntPtr message, IntPtr key)
    {
        if (code < 0 || Marshal.ReadInt32(key) != (int)Keys.Escape)
            return Native.CallNextHookEx(IntPtr.Zero, code, message, key);

        var down = message.ToInt32() is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
        if (_escapeDown)
        {
            _escapeDown = down;
            return new IntPtr(1);
        }

        if (down && _picker != null)
        {
            _escapeDown = true;
            BeginInvoke((Action)(() => _picker?.Close()));
            return new IntPtr(1);
        }
        if (down && ((_open && Visible) || _side?.Visible == true))
        {
            var foreground = Native.GetForegroundWindow();
            var active = _panels.Values.FirstOrDefault(p => p._open && p.Handle == foreground)
                ?? (_side?.Handle == foreground ? _side : this);
            if (foreground == active.Handle || Native.IsGame(foreground))
            {
                _escapeDown = true;
                BeginInvoke((Action)(() => {
                    var popup = _popup ? this : _side?._popup == true ? _side : _panels.Values.FirstOrDefault(p => p._popup);
                    if (popup != null) popup._web.CoreWebView2.PostWebMessageAsJson("{\"closePopup\":true}");
                    else if (active._editingKey) active._web.CoreWebView2.PostWebMessageAsJson("{\"cancelKey\":true}");
                    else if (_editingKey) _web.CoreWebView2.PostWebMessageAsJson("{\"cancelKey\":true}");
                    else if (_side?._editingKey == true) _side._web.CoreWebView2.PostWebMessageAsJson("{\"cancelKey\":true}");
                    else active._web.CoreWebView2.PostWebMessageAsJson("{\"escape\":true}");
                }));
                return new IntPtr(1);
            }
        }

        return Native.CallNextHookEx(IntPtr.Zero, code, message, key);
    }

    // ---- game -> page ----
    readonly StringBuilder _json = new();

    void FromGame(string line)
    {
        var audio = AudioMuteReply.Match(line);
        if (audio.Success && !_audioLease)
        {
            var value = audio.Groups[1].Value;
            _muteWhenUnfocused = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        var marker = line.IndexOf("FWBUTTONS ", StringComparison.Ordinal);
        if (marker >= 0 && line.Length >= marker + 13)
        {
            var bits = line.Substring(marker + 10, 3);
            if (!bits.All(c => c == '0' || c == '1')) return;
            _switches = "{\"switches\":\"" + bits + "\"}";
            if (_panels.TryGetValue("tools", out var tools) && tools._ready)
                tools._web.CoreWebView2.PostWebMessageAsJson(_switches);
            if (_side?._ready == true) _side._web.CoreWebView2.PostWebMessageAsJson(_switches);
            return;
        }
        var at = line.IndexOf("FMUI", StringComparison.Ordinal);
        if (at < 0 || line.Length < at + 6) return;
        _json.Append(line.Substring(at + 6));
        if (line[at + 4] != '.') return;
        var json = _json.ToString();
        _json.Clear();
        if (json.StartsWith("{\"cursorTick\":"))
        {
            if (_panels.TryGetValue("timeline", out var timeline) && timeline._open)
                timeline._web.CoreWebView2.PostWebMessageAsJson(json);
            return;
        }
        if (json.StartsWith("{\"notice\":"))
        {
            if (_notice == null)
            {
                _notice = new OverlayForm(this);
                _notice.Show();
                _notice.Hide();
            }
            _notice.Display(json, "notice");
            return;
        }
        if (json.Contains("\"hideMain\":true")) { Dismiss(); return; }
        if (json.Contains("\"fallback\":true")) { Dismiss(); _side?.Dismiss(); _notice?.Dismiss(); PublishPanels(); return; }
        if (json.Contains("\"closed\":true"))
        {
            Dismiss();
            _side?.Dismiss();
            PublishPanels();
            CenterCursor();
            return;
        }
        var module = Regex.Match(json, "\"module\":\"([^\"]*)\"");
        if (json.IndexOf("\"dialog\":{", StringComparison.Ordinal) >= 0)
        {
            var owner = _requestUntil >= DateTime.UtcNow && _requester is { _open: true }
                ? _requester : module.Success ? _side : this;
            _requester = null;
            if (owner?._open == true && owner._ready)
            {
                owner._web.CoreWebView2.PostWebMessageAsJson(json);
                return;
            }
        }
        if (module.Success)
        {
            if (_side == null)
            {
                _side = new OverlayForm(this);
                _side.Show();
                _side.Hide();
            }
            var key = module.Groups[1].Value;
            if (_requester != null && _requester != _side && _requestUntil >= DateTime.UtcNow &&
                (!_side._open || _side._module != key))
                _side._anchor = _requester.MenuBounds;
            _requester = null;
            _side.Display(json, key);
            PublishPanels();
            return;
        }
        if (!json.Contains("\"companion\":true")) { _side?.Dismiss(); PublishPanels(); }
        _scene = json.Contains("\"view\":\"scene\"") ? json : null;
        foreach (var pair in _panels)
            if (pair.Value._open || pair.Value._pending != null) Panel(pair.Key, _scene != null);
        Display(json, null);
    }

    void Dismiss()
    {
        HideFaction();
        if (_module == "settings") _main?.CancelScalePreview();
        else if (_main == null) _scalePreviewActive = false;
        foreach (var p in _panels.Values) p.Dismiss();
        if (_main == null) PublishPanels();
        _scene = _layout = null;
        _anchor = null;
        _requester = null;
        _pending = null;
        if (!_open) return;
        _open = _place = _editingKey = _editingText = _popup = _previewSizing = false;
        _drag.Stop();
        GiveBackKeyboard();
        _web.CoreWebView2.PostWebMessageAsJson("{\"closed\":true}");
        Hide();
        _glass.Hide();
    }

    void Display(string json, string? module)
    {
        if (!_ready) { _pending = json; _module = module; return; }
        // A refresh of a search or timeline field must not send its keystrokes to CS2.
        // The WebView releases text focus when a field is left or its screen actually changes.
        if (module != _module) _editingText = false;
        if (!_editingKey && !_editingText && !json.Contains("\"ask\":\"")) GiveBackKeyboard();
        if (!_open || module != _module)
        {
            _drag.Stop();
            _layout = null;
            _module = module;
            _game = Native.GameRect();
            _requested = new Point(Int(json, "x"), Int(json, "y"));
            _open = _place = true;
            PlaceMenu(InitialPosition());
        }
        if (!(_main ?? this)._audioLease && json.Contains("\"rows\":")) (_main ?? this).QueryAudioFocusPreference();
        _web.CoreWebView2?.PostWebMessageAsJson(json);
    }

    void QueryAudioFocusPreference()
    {
        if (DateTime.UtcNow < _audioQueryDue) return;
        _audioQueryDue = DateTime.UtcNow.AddSeconds(5);
        _nc.Send("snd_mute_losefocus");
    }

    void SetAudioLease(bool take)
    {
        if (take == _audioLease || take && _muteWhenUnfocused != true) return;
        try
        {
            _nc.SendChecked(take ? "snd_mute_losefocus 0" : "snd_mute_losefocus 1");
            _audioLease = take;
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    // the game takes the mouse back a moment after the menu closes (FakeMimic waits for this); a cursor
    // away from the middle (after an alt-tab) turned the view by that distance
    static void CenterCursor()
    {
        if (!Native.IsGame(Native.GetForegroundWindow())) return;
        var g = Native.GameRect();
        Cursor.Position = new Point(g.Left + g.Width / 2, g.Top + g.Height / 2);
    }

    static int Int(string json, string key)
    {
        var m = Regex.Match(json, "\"" + key + "\":(-?\\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value) : 100;
    }

    // ---- page -> game ----
    void SyncKeys(string? edit = null, bool initial = false, OverlayForm? requester = null, int? request = null)
    {
        if (_keys == null) return;
        try
        {
            if (_keys.Sync(_nc.SendChecked, edit, _nc.ReadBindings) || initial || edit != null)
            {
                var page = _keys.Page();
                void Publish(OverlayForm p)
                {
                    if (p._ready && !p.IsDisposed)
                        p._web.CoreWebView2.PostWebMessageAsJson(p == requester ? _keys.Page(bindRequest: request) : page);
                }
                Publish(this);
                if (_side != null) Publish(_side);
                foreach (var p in _panels.Values) Publish(p);
            }
        }
        catch (Exception ex)
        {
            if (requester?._ready == true && !requester.IsDisposed)
                requester._web.CoreWebView2.PostWebMessageAsJson(_keys.Page(
                    ex is InvalidOperationException || ex.InnerException is AggregateException ? ex.Message :
                    "Не удалось обновить клавиши. Проверьте подключение и доступ к файлам.", request));
        }
    }

    // WebView2 can abort the browser EyeDropper immediately on WS_EX_NOACTIVATE.
    // Freeze only the game client, sample in memory, discard on selection or cancellation.
    void PickColor()
    {
        var root = _main ?? this;
        if (root._picker != null) return;
        var area = Native.GameRect();
        if (area.Width <= 0 || area.Height <= 0 || !Visible) return;
        string? rgb = null;
        try
        {
            using var frame = new Bitmap(area.Width, area.Height);
            using (var g = Graphics.FromImage(frame))
                g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            using var picker = new Form {
                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true,
                StartPosition = FormStartPosition.Manual, Bounds = area, BackgroundImage = frame,
                BackgroundImageLayout = ImageLayout.None, Cursor = Cursors.Cross, KeyPreview = true
            };
            root._picker = picker;
            picker.MouseDown += (_, e) => {
                if (e.Button == MouseButtons.Left && frame.Width > e.X && frame.Height > e.Y && e.X >= 0 && e.Y >= 0)
                    rgb = (frame.GetPixel(e.X, e.Y).ToArgb() & 0xffffff).ToString("X6");
            };
            picker.MouseUp += (_, _) => picker.Close();
            picker.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) picker.Close(); };
            picker.Deactivate += (_, _) => picker.Close();
            picker.Shown += (_, _) => _web.CoreWebView2.PostWebMessageAsJson("{\"sampling\":true}");
            picker.ShowDialog(this);
        }
        catch (Exception) { rgb = "error"; }
        finally { root._picker = null; }
        if (_open && !IsDisposed) _web.CoreWebView2.PostWebMessageAsJson("{\"sample\":\"" + rgb + "\"}");
        GiveBackKeyboard();
    }

    void HideFaction()
    {
        if (_faction?.Visible == true) _faction.Hide();
    }

    void ShowFaction(string json)
    {
        if (!_open || !Visible || !_popup || _portraits == null || json.Length > 16000) return;
        try
        {
            var data = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 16000, RecursionLimit = 12 }
                .Deserialize<FactionPreview>(json);
            if (data == null || data.cards == null || data.cards.Length is < 1 or > 96 ||
                data.capacity < data.cards.Length || data.capacity > 96 || data.title == null || data.title.Length > 100 ||
                new[] { data.x, data.y, data.w, data.h }.Any(n => double.IsNaN(n) || Math.Abs(n) > 16000) ||
                data.w < 1 || data.h < 1 ||
                data.cards.Any(c => c == null || c.name == null || c.name.Length > 100 || c.portrait == null ||
                    !Regex.IsMatch(c.portrait, @"\A[a-zA-Z0-9_-]{0,80}\z")))
            { HideFaction(); return; }
            var dpi = DeviceDpi / 96.0;
            var row = _web.RectangleToScreen(new Rectangle((int)Math.Floor(data.x * dpi), (int)Math.Floor(data.y * dpi),
                (int)Math.Ceiling(data.w * dpi), (int)Math.Ceiling(data.h * dpi)));
            _factionRow = Rectangle.Intersect(row, MenuBounds);
            if (!_factionRow.Contains(Cursor.Position)) { HideFaction(); return; }
            var root = _main ?? this;
            var occupied = root._panels.Values.Cast<OverlayForm?>().Concat(new[] { root, root._side })
                .Where(f => f != null && f._open && f.Visible).Select(f => f!.MenuBounds).ToArray();
            _faction ??= new FactionPreviewWindow();
            _faction.Open(this, MenuBounds, occupied, data, _portraits);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
        { HideFaction(); }
    }

    async void FromPage(string msg)
    {
        if (msg == "keys")
        {
            _ready = true;
            if (_main == null) SyncKeys(initial: true);
            else if (_main._keys != null) _web.CoreWebView2.PostWebMessageAsJson(_main._keys.Page());
            _web.CoreWebView2.PostWebMessageAsJson((_main ?? this).PanelState());
            if (_main?._switches is string switches) _web.CoreWebView2.PostWebMessageAsJson(switches);
            if (_pending != null) { Display(_pending, _module); _pending = null; }
        }
        else if (msg == "quiet" && _module == "notice") Dismiss();
        else if (_open && _portraits != null && Regex.IsMatch(msg, @"^thumbnail [a-z0-9_-]{2,160}$"))
        {
            var name = msg.Substring(10);
            var file = Path.Combine(_portraits, name + ".png");
            var found = await Task.Run(() => Portraits.Thumbnail(name, file));
            if (!IsDisposed && _open)
                _web.CoreWebView2.PostWebMessageAsJson("{\"thumbnail\":\"" + name + "\",\"found\":" + (found ? "true" : "false") + "}");
        }
        else if (msg == "configs" && _open)
        {
            var profile = Environment.GetEnvironmentVariable("FAKEDEMO_DATA");
            var dir = Path.Combine(string.IsNullOrEmpty(profile)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FakeDemo")
                : Path.GetFullPath(profile), "configs");
            if (Directory.Exists(dir)) System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
        }
        else if (Regex.IsMatch(msg, @"^notify [012]$"))
        {
            _nc.NoticeMode = msg[7] - '0';
            if (_open) _nc.Send("fm_overlay 1 " + _nc.NoticeMode);
        }
        else if (_open && Regex.IsMatch(msg, @"^panel (timeline|tools|group|settings) [012]$"))
        {
            var args = msg.Split(' ');
            var root = _main ?? this;
            var opened = root._panels.TryGetValue(args[1], out var current) && (current._open || current._pending != null);
            var show = args[2] == "2" || args[2] == "1" && !opened;
            root.Panel(args[1], show, args[2] == "1" ? this : null);
            if (args[1] == "tools" && show) _nc.Send("fw_buttons");
        }
        else if (_open && _module == "settings" && _main is OverlayForm scaleRoot &&
            Regex.IsMatch(msg, @"^(?:previewScale|commitScale) (?:[6-9][0-9]|1[0-4][0-9]|150)$"))
        {
            var args = msg.Split(' ');
            scaleRoot._scalePreviewActive = args[0] == "previewScale";
            scaleRoot.BroadcastScale("{\"" + args[0] + "\":" + args[1] + "}");
        }
        else if (msg == "cancelScale" && _module == "settings") _main?.CancelScalePreview();
        else if (_open && _module != "notice" && !_previewSizing && Regex.IsMatch(msg, @"^previewBounds [0-9]{2,5} [0-9]{2,5}$"))
        {
            var args = msg.Split(' ');
            var dpi = DeviceDpi / 96.0;
            _previewSizing = true;
            _glass.Hide(); // the independent acrylic shape must not lag behind the compositor preview
            var maxW = Math.Max(Width, _game.Width + 160);
            var maxH = Math.Max(Height, _game.Height + 160);
            SetBounds(Left, Top, Math.Min(maxW, Math.Max(Width, (int)Math.Ceiling(int.Parse(args[1]) * dpi))),
                Math.Min(maxH, Math.Max(Height, (int)Math.Ceiling(int.Parse(args[2]) * dpi))));
        }
        else if (msg == "previewBoundsEnd" && _previewSizing)
        {
            _previewSizing = false;
            FitGlass();
            if (_open && _blur && Visible) Native.ShowWindow(_glass.Handle, Native.SW_SHOWNOACTIVATE);
        }
        else if (msg == "popup" || msg == "dismissPopup")
        {
            _popup = msg == "popup";
            if (!_popup) HideFaction();
        }
        else if (msg == "factionHide") HideFaction();
        else if (msg.StartsWith("factionShow ", StringComparison.Ordinal)) ShowFaction(msg.Substring(12));
        else if (msg == "eyedropper" && _open) BeginInvoke((Action)PickColor);
        else if (msg == "resize") _resizeOrigin = MenuAt;
        else if (msg == "resized") { _resizeOrigin = null; ReportPosition(); }
        else if (msg.StartsWith("layout ") && _open)
        {
            var args = msg.Split(' ');
            var reset = args.Length > 5 && args[5] == "reset";
            if (_layout != args[1] || reset)
            {
                var preserve = _layout != null && !reset && args.Length > 5 && args[5] == "here";
                _layout = args[1];
                _requested = new Point(int.Parse(args[2]), int.Parse(args[3]));
                _place = !preserve;
            }
            _blur = args[4] == "1";
            if (!_blur) _glass.Hide();
            else if (Visible && !_previewSizing && !_glass.Visible) Native.ShowWindow(_glass.Handle, Native.SW_SHOWNOACTIVATE);
        }
        else if (msg == "capture")
        {
            var other = _main ?? _side;
            if (other?._editingKey == true)
            {
                other._editingKey = false;
                other._web.CoreWebView2.PostWebMessageAsJson("{\"releaseKey\":true}");
                other.GiveBackKeyboard();
            }
            _editingKey = true;
            TakeKeyboard();
        }
        else if (msg == "release") { _editingKey = _editingText = false; GiveBackKeyboard(); }
        else if (msg.StartsWith("bind ") && _editingKey && _open)
        {
            int end = msg.IndexOf(' ', 5);
            if (end > 5 && int.TryParse(msg.Substring(5, end - 5), out int request))
                (_main ?? this).SyncKeys(msg.Substring(end + 1), requester: this, request: request);
        }
        else if (msg.StartsWith("cmd ") && _open)
        {
            if (msg.StartsWith("cmd fm_click "))
            {
                var root = _main ?? this;
                root._requester = this;
                root._requestUntil = DateTime.UtcNow.AddSeconds(1);
            }
            _nc.Send(msg.Substring(4));
        }
        else if (msg.StartsWith("size "))
        {
            // size <page w h> <menu x y w h> <corner radius>, CSS pixels; the menu keeps its place on screen
            var dpi = DeviceDpi / 96.0;
            var v = msg.Split(' ').Skip(1).Select(s => (int)Math.Round(double.Parse(s, System.Globalization.CultureInfo.InvariantCulture) * dpi)).ToArray();
            var at = MenuAt;
            if (_resizeOrigin is Point start && v.Length >= 9) at = new Point(start.X + v[7], start.Y + v[8]);
            _menu = new Rectangle(v[2], v[3], v[4], v[5]);
            _radius = v[6];
            if (_open) at = _place ? InitialPosition() : Inside(at);
            SetBounds(at.X - _menu.X, at.Y - _menu.Y, v[0], v[1]);
            FitGlass();
            if (_place)
            {
                _place = false;
                if (_anchor.HasValue) { _anchor = null; ReportPosition(); }
                FollowGame();
            }
        }
        else if (msg == "focus" && _open) { _editingText = true; TakeKeyboard(); }
        else if (msg.StartsWith("dialogText ", StringComparison.Ordinal))
        {
            var end = msg.IndexOf(' ', 11);
            if (end > 11 && int.TryParse(msg.Substring(11, end - 11), out var revision))
            {
                var text = new string(msg.Substring(end + 1).Where(c => c != '"' && c != ';' && !char.IsControl(c)).ToArray()).Trim();
                _nc.Send($"fm_dialogtext {revision} \"{text}\"");
                _editingText = false;
                GiveBackKeyboard();
            }
        }
        else if (msg.StartsWith("text "))
        {
            // the console line must stay one command with one quoted argument
            var text = new string(msg.Substring(5).Where(c => c != '"' && c != ';' && !char.IsControl(c)).ToArray()).Trim();
            _nc.Send($"fm_text \"{text}\"");
            _editingText = false;
            GiveBackKeyboard();
        }
        else if (msg == "drag")
        {
            _dragFrom = Cursor.Position; _dragWin = MenuAt;
            _drag.Start();
        }
    }

    // A text field needs the keyboard, which stays with the game (the window never activates on a click):
    // the window is made the foreground one for the field. Windows lets only the foreground process do
    // that, so the call runs attached to the game's input thread
    void TakeKeyboard()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == Handle) { _web.Focus(); return; }
        if (!Native.IsGame(foreground)) return;
        var root = _main ?? this;
        root.SetAudioLease(true);
        Native.ForceForeground(Handle);
        _web.Focus();
        if (Native.GetForegroundWindow() != Handle) root.SetAudioLease(false);
    }

    void GiveBackKeyboard()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == Handle || foreground == _glass.Handle)
        {
            Native.GiveBackKeyboard();
            if (Native.IsGame(Native.GetForegroundWindow())) (_main ?? this).SetAudioLease(false);
        }
    }

    // the page only says the drag began: the window follows the real cursor until the button is up
    void DragTick()
    {
        if ((MouseButtons & MouseButtons.Left) == 0)
        {
            _drag.Stop();
            var g = Native.GameRect();
            if (g.Width > 0 && g.Height > 0)
            {
                ReportPosition();
                if (_main == null || _main._side == this) _nc.Send(PositionCommand(g));
            }
            return;
        }
        DragTo(Cursor.Position);
    }

    void DragTo(Point c) =>
        PlaceMenu(Inside(new Point(_dragWin.X + c.X - _dragFrom.X, _dragWin.Y + c.Y - _dragFrom.Y)));

    void ReportPosition()
    {
        if (!_open || _game.Width <= 0 || _game.Height <= 0) return;
        _web.CoreWebView2.PostWebMessageAsJson($"{{\"position\":[{Step(MenuAt.X-_game.Left,_game.Width)},{Step(MenuAt.Y-_game.Top,_game.Height)}]}}");
    }

    string PositionCommand(Rectangle g)
    {
        var m = MenuAt;
        return $"fm_menupos {Step(m.X - g.Left, g.Width)} {Step(m.Y - g.Top, g.Height)}" + (_main == null ? "" : " module");
    }

    static int Step(int offset, int length) => Math.Max(0, Math.Min(200, (offset * 200 + length / 2) / length));

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_keyboardHook != IntPtr.Zero) Native.UnhookWindowsHookEx(_keyboardHook);
        _faction?.Dispose();
        _drag.Dispose();
        _focus.Dispose();
        _side?.Close();
        _notice?.Close();
        foreach (var p in _panels.Values) p.Close();
        if (_main == null) { SetAudioLease(false); _nc.Stop(); }
        base.OnFormClosed(e);
    }
}

// The blur under the menu: a window of its own cut to the menu's rounded shape. A window region has no
// anti-aliasing, so this one is 1 px inside the menu's edge and its stepped corners stay under the
// page's border; the page window above it is not cut and draws the smooth corners and the shadow.
// (Acrylic turned flat grey whenever the window shrank on Windows 10: the plain blur.)
class GlassForm : Form
{
    Size _shapeSize;
    int _shapeDiameter = -1;

    public GlassForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;          // GDI black has alpha 0: the blur shows through
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-4000, -4000);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _shapeDiameter = -1;
        Native.Accent(Handle, Native.AccentBlur);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }

    public void Fit(Rectangle menu, int radius)
    {
        var r = Rectangle.Inflate(menu, -1, -1);
        if (r.Width <= 0 || r.Height <= 0) return;
        if (Bounds != r) Bounds = r;
        var d = Math.Max(0, radius - 1) * 2;
        if (_shapeSize == r.Size && _shapeDiameter == d) return;
        var region = Native.CreateRoundRectRgn(0, 0, r.Width + 1, r.Height + 1, d, d);
        if (region == IntPtr.Zero) return;
        if (Native.SetWindowRgn(Handle, region, true) != 0) (_shapeSize, _shapeDiameter) = (r.Size, d);
        else Native.DeleteObject(region);
    }
}

// the game's console over netcon: port and password from the running cs2's command line
class Netcon
{
    public event Action<string>? Line;
    public event Action? Gone;
    TcpClient? _client;
    NetworkStream? _st;
    volatile bool _stop;

    public void Start(string hello) => new Thread(() => Run(hello)) { IsBackground = true }.Start();
    public void Stop() { _stop = true; _client?.Close(); }

    public void Send(string cmd)
    {
        try { SendChecked(cmd); }
        catch (Exception) { /* reconnects */ }
    }

    public void SendChecked(string cmd)
    {
        var b = Encoding.UTF8.GetBytes(cmd + "\n");
        lock (this) (_st ?? throw new IOException()).Write(b, 0, b.Length);
    }

    static readonly Regex BindingLine = new(@"\Abind \[player 0\]: ""([^""]+)"" = ""(.*)""\z", RegexOptions.CultureInvariant);
    public Dictionary<string, string> ReadBindings(string[] keys)
    {
        if (keys.Length == 0) return new(StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var nonce = "FD_BINDS_" + Guid.NewGuid().ToString("N");
        var done = new System.Threading.Tasks.TaskCompletionSource<bool>();
        bool started = false;
        void Observe(string line)
        {
            if (line == nonce + "_BEGIN") { started = true; return; }
            if (!started) return;
            if (line == nonce + "_END") { started = false; done.TrySetResult(true); return; }
            var m = BindingLine.Match(line);
            if (m.Success && allowed.Contains(m.Groups[1].Value))
                result[m.Groups[1].Value] = m.Groups[2].Value;
        }
        Line += Observe;
        try
        {
            // The console processes a single ordered batch; the reply proves real client binds, not just a socket write.
            SendChecked("echo " + nonce + "_BEGIN\n" + string.Join("\n", keys.Select(k => $"bind \"{k}\"")) +
                "\necho " + nonce + "_END");
            if (!done.Task.Wait(850) || result.Count != allowed.Count)
                throw new IOException("CS2 did not return all bindings.");
            return result;
        }
        finally { Line -= Observe; }
    }

    // The hello goes every few seconds for as long as this runs: the console answers long before a map is
    // loaded (FakeMimic, which knows the command, loads with the first map), and FakeMimic takes the menu
    // back into the game's HUD when the hellos stop (this window closed or crashed).
    public volatile int NoticeMode;
    void Hello(string hello)
    {
        new Thread(() =>
        {
            var client = _client;
            while (!_stop && client == _client)
            {
                Send(hello + " " + NoticeMode);
                Thread.Sleep(3000);
            }
        }) { IsBackground = true }.Start();
    }

    void Run(string hello)
    {
        var seen = false;
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!_stop)
        {
            var cl = CommandLine();
            // the game closed, or never came (the launcher gave up)
            if (cl == null)
            {
                if (seen || waited.Elapsed.TotalMinutes > 6) { Gone?.Invoke(); return; }
                Thread.Sleep(2000);
                continue;
            }
            seen = true;
            var m = Regex.Match(cl, @"-netconport\s+(\d+)(?:.*?-netconpassword\s+(\S+))?");
            if (!m.Success) { Thread.Sleep(2000); continue; }
            try
            {
                _client = new TcpClient();
                _client.Connect("127.0.0.1", int.Parse(m.Groups[1].Value));
                _st = _client.GetStream();
                if (m.Groups[2].Success) Send("PASS " + m.Groups[2].Value);
                Hello(hello);
                var buf = new byte[65536];
                var decoder = Encoding.UTF8.GetDecoder();
                var chars = new char[Encoding.UTF8.GetMaxCharCount(buf.Length)];
                var pending = new StringBuilder();
                int n;
                while (!_stop && (n = _st.Read(buf, 0, buf.Length)) > 0)
                {
                    pending.Append(chars, 0, decoder.GetChars(buf, 0, n, chars, 0, false));
                    var text = pending.ToString();
                    var end = text.LastIndexOf('\n');
                    if (end < 0) continue;
                    foreach (var l in text.Substring(0, end).Split('\n')) Line?.Invoke(l.TrimEnd('\r'));
                    pending.Clear().Append(text.Substring(end + 1));
                }
            }
            catch (Exception) { /* game not ready or closed */ }
            _client?.Close();
            Thread.Sleep(1000);
        }
    }

    static string? CommandLine()
    {
        using var q = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='cs2.exe'");
        return q.Get().Cast<ManagementObject>().Select(o => o["CommandLine"] as string).FirstOrDefault(c => c != null);
    }
}

static class Native
{
    public const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;
    public const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, SW_SHOWNOACTIVATE = 4;
    public const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    const int WH_KEYBOARD_LL = 13;

    public delegate IntPtr KeyboardHook(int code, IntPtr message, IntPtr key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int type, KeyboardHook callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr key);

    public static IntPtr InstallKeyboardHook(KeyboardHook callback) =>
        SetWindowsHookEx(WH_KEYBOARD_LL, callback, GetModuleHandle(null), 0);

    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int State, Flags, Color, Anim; }
    [StructLayout(LayoutKind.Sequential)] struct CompositionData { public int Attribute; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref CompositionData d);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint command);
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    const uint GW_HWNDNEXT = 2, GW_HWNDPREV = 3;
    const uint KeepGeometryAndFocus = 0x0001 | 0x0002 | 0x0010 | 0x0200; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
    static readonly IntPtr HwndTopmost = new IntPtr(-1);

    public static bool IsStackedAbove(IntPtr upper, IntPtr lower)
    {
        for (int i = 0; lower != IntPtr.Zero && i < 512; i++)
        {
            lower = GetWindow(lower, GW_HWNDPREV);
            if (lower == upper && upper != IntPtr.Zero) return true;
        }
        return false;
    }

    public static void RestoreOverlayOrder(HashSet<IntPtr> windows, IntPtr game)
    {
        var order = new List<IntPtr>();
        var next = GetTopWindow(IntPtr.Zero);
        for (int i = 0; next != IntPtr.Zero && i < 512 && order.Count < windows.Count; i++)
        {
            if (windows.Contains(next)) order.Add(next);
            next = GetWindow(next, GW_HWNDNEXT);
        }
        for (int i = order.Count - 1; i >= 0 && GetForegroundWindow() == game; i--)
            SetWindowPos(order[i], HwndTopmost, 0, 0, 0, 0, KeepGeometryAndFocus);
    }

    static int _gamePid;

    public static bool IsGame(IntPtr h)
    {
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == _gamePid) return true;
        try { if (System.Diagnostics.Process.GetProcessById(pid).ProcessName != "cs2") return false; }
        catch (Exception) { return false; }
        _gamePid = pid;
        return true;
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    static IntPtr _gameWindow;   // the one that had the keyboard before a text field took it

    // the foreground window may hand the foreground on; attached to its input thread, this process may too
    public static void ForceForeground(IntPtr h)
    {
        var fg = GetForegroundWindow();
        if (IsGame(fg)) _gameWindow = fg;
        var other = GetWindowThreadProcessId(fg, out _);
        var self = GetCurrentThreadId();
        var attached = other != self && AttachThreadInput(self, other, true);
        SetForegroundWindow(h);
        if (attached) AttachThreadInput(self, other, false);
    }

    // after Enter / Esc in a text field the game gets the keyboard back
    public static void GiveBackKeyboard()
    {
        var game = _gameWindow;
        _gameWindow = IntPtr.Zero;
        if (game == IntPtr.Zero || SetForegroundWindow(game)) return;

        var thread = GetWindowThreadProcessId(game, out _);
        var self = GetCurrentThreadId();
        if (thread == 0 || !AttachThreadInput(self, thread, true)) return;
        try { SetForegroundWindow(game); }
        finally { AttachThreadInput(self, thread, false); }
    }

    public const int AccentTransparent = 2, AccentBlur = 3;

    // DWM composition of the window: 2 = per-pixel alpha only, 3 = blur behind (the page draws the tint)
    public static void Accent(IntPtr h, int state)
    {
        var accent = new AccentPolicy { State = state, Flags = 2, Color = 0 };
        var size = Marshal.SizeOf(accent);
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new CompositionData { Attribute = 19, Data = ptr, Size = size };
            SetWindowCompositionAttribute(h, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    // the game's picture on screen (its client area)
    public static Rectangle GameRect()
    {
        var p = System.Diagnostics.Process.GetProcessesByName("cs2").FirstOrDefault(x => x.MainWindowHandle != IntPtr.Zero);
        if (p == null) return Screen.PrimaryScreen.Bounds;
        GetClientRect(p.MainWindowHandle, out var r);
        var o = new POINT();
        ClientToScreen(p.MainWindowHandle, ref o);
        return new Rectangle(o.X, o.Y, r.R - r.L, r.B - r.T);
    }
}
