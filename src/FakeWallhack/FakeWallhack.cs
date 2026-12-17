// FakeWallhack: bots seen through walls and the paths of their movements, for practising a move and for
// recording over running bots. Every bot gets a glowing copy of its model that follows it through a hidden
// relay prop, and is kept "spotted" so the radar shows it; paths are beams along the recorded route.
// Only the human player is sent the copies and beams: GOTV never gets them, so demos show ordinary bots.
// On: J (fw_wallhack) or its screen in FakeMimic's menu; by itself while FakeMimic records a movement or a take.
// Settings are kept in Documents\FakeDemo\wallhack.txt.
using System.Drawing;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Utils;
using FakeMimicApi;
using Microsoft.Extensions.Logging;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace FakeWallhack;

public class FakeWallhack : BasePlugin
{
    public override string ModuleName => "FakeWallhack";
    public override string ModuleVersion => GetType().Assembly.GetName().Version?.ToString(3) ?? "?";
    public override string ModuleAuthor => "fakedemo";
    public override string ModuleDescription => "Bots and their paths seen through walls (not in demos)";

    static readonly PluginCapability<IFakeMimicApi> FakeMimic = new(IFakeMimicApi.Capability);

    sealed class Glow
    {
        public required CBaseModelEntity Relay;
        public required CBaseModelEntity Copy;
        public required CCSPlayerPawn Pawn;
        public required string Model;
        public required Color Color;
        public int Alpha = 255;
    }

    static readonly string[] WhoNames = { "All", "Enemies", "Team" };
    static readonly string[] RangeNames = { "Any", "10 m", "20 m", "40 m" };
    static readonly float[] RangeUnits = { float.MaxValue, 394, 787, 1575 };   // 1 m ≈ 39.4 units
    static readonly (int T, int CT)[] Palettes =
    {
        (ApiColors.Orange, ApiColors.Blue), (ApiColors.Red, ApiColors.Teal),
        (ApiColors.Yellow, ApiColors.Green), (ApiColors.White, ApiColors.White), (ApiColors.Violet, ApiColors.Green),
    };
    // the last swatch is not a team pair: every bot glows in its own colour, the one of its path (Each bot)
    const int EachBotPalette = 4;

    readonly Dictionary<int, Glow> _glows = new();   // by bot slot
    readonly record struct OutlineRequest(CCSPlayerController Bot, CCSPlayerPawn Pawn, string Model, Color Color);
    readonly Queue<OutlineRequest> _outlineWork = new();
    readonly List<CBeam> _beams = new();
    string _beamsKey = "";
    bool _manual;                                     // J / menu
    int _auto;                                        // FakeMimic recordings and takes running
    IFakeMimicApi? _fm;
    int _tick;

    // settings
    bool _autoOn = true, _radar = true, _paths, _more, _progress;
    int _who, _range, _palette, _pathColor = 1, _width = 1, _style, _span;

    bool Wanted => _manual || (_autoOn && _auto > 0);
    int _tRgb = 0xff9f49, _ctRgb = 0x66baff;
    bool _custom;

    static string SettingsPath => Path.Combine(FakeDemoPaths.Root, "wallhack.txt");

    void LoadSettings()
    {
        try
        {
            var p = File.ReadAllText(SettingsPath).Split(' ').Select(int.Parse).ToArray();
            (_autoOn, _radar, _paths, _more) = (p[0] != 0, p[1] != 0, p[2] != 0, p[3] != 0);
            (_who, _range, _palette) = ((p[4] >= 0 && p[4] < WhoNames.Length ? p[4] : 0), Math.Clamp(p[5], 0, 3), Math.Clamp(p[6], 0, Palettes.Length - 1));
            if (p.Length < 11) return;   // older file: path settings at defaults
            (_pathColor, _width, _style, _progress) = (Math.Clamp(p[7], 0, 1), Math.Clamp(p[8], 0, 2), Math.Clamp(p[9], 0, 2), p[10] != 0);
            if (p.Length > 11) _span = Math.Clamp(p[11], 0, 2);
            if (p.Length >= 15) (_custom, _tRgb, _ctRgb) = (p[12] != 0, p[13] & 0xffffff, p[14] & 0xffffff);
        }
        catch (Exception) { /* no file: defaults */ }
    }

    void SaveSettings()
    {
        Directory.CreateDirectory(FakeDemoPaths.Root);
        int B(bool v) => v ? 1 : 0;
        File.WriteAllText(SettingsPath, $"{B(_autoOn)} {B(_radar)} {B(_paths)} {B(_more)} {_who} {_range} {_palette} {_pathColor} {_width} {_style} {B(_progress)} {_span} {B(_custom)} {_tRgb} {_ctRgb}");
    }

    public override void Load(bool hotReload)
    {
        LoadSettings();
        // every 2 s: a hot reload of this plugin, or of FakeMimic alone, hooks into the new FakeMimic again
        AddTimer(2f, Hook, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        RegisterListener<Listeners.OnMapStart>(_ => { _glows.Clear(); _outlineWork.Clear(); _beams.Clear(); _drawn.Clear(); _beamsKey = ""; _auto = 0; });
        var perf = new PerfLog("wh", "beams,glows", () => $"{_beams.Count},{_glows.Count}");
        RegisterListener<Listeners.OnTick>(() =>
        {
            perf.Begin();
            if (++_tick % 8 == 0) PerfSpikes.Time("wh", "outlines", Sync);
            // Do not batch prop spawning for all respawned bots in one server tick.
            if (_outlineWork.Count > 0) PerfSpikes.Time("wh", "outline build", BuildOneOutline);
            if (_paths && _tick % 32 == 0) PerfSpikes.Time("wh", "paths", SyncPaths);
            if (_tick % 2 == 0) PerfSpikes.Time("wh", "path progress", Progress);
            if (_tick % 2 == 0) PerfSpikes.Time("wh", "outline fade", Fade);
            PerfSpikes.Time("wh", "radar", Spot);
            if (_pending.Count > 0) PerfSpikes.Time("wh", "path beams", DrawPending);
            perf.End();
        });
        RegisterListener<Listeners.CheckTransmit>(infos =>
        {
            if (_glows.Count == 0 && _beams.Count == 0) return;
            foreach (var (info, player) in infos)
            {
                if (player is { IsValid: true, IsBot: false, IsHLTV: false }) continue;   // the one who plays
                foreach (var g in _glows.Values)
                {
                    info.TransmitEntities.Remove(g.Copy);
                    info.TransmitEntities.Remove(g.Relay);
                }
                foreach (var b in _beams) info.TransmitEntities.Remove(b);
            }
        });
    }

    public override void OnAllPluginsLoaded(bool hotReload) => Hook();

    // into FakeMimic's menu and events, once per FakeMimic instance (a hot reload of this plugin alone
    // does not call OnAllPluginsLoaded, so Load hooks too)
    Func<ApiMenuItem>? _menuRow;
    void BeginMovement(string _) => _auto++;
    void EndMovement(string _) => _auto = Math.Max(0, _auto - 1);
    void BeginTake(TakeInfo _) => _auto++;
    void EndTake(TakeInfo _) => _auto = Math.Max(0, _auto - 1);

    void Hook()
    {
        var fm = FakeMimic.Get();
        if (ReferenceEquals(fm, _fm)) return;
        Unhook();
        if (fm == null) return; // still works without FakeMimic (J)
        if (fm.Version != IFakeMimicApi.CurrentVersion)
        {
            Logger.LogWarning("FakeMimic API {Have}, FakeWallhack was built for {Want}: install matching versions", fm.Version, IFakeMimicApi.CurrentVersion);
            return;
        }
        _fm = fm;
        _menuRow = () => new ApiMenuItem("Wallhack ›", Screen) { Bind = "fm_open wallhack", Value = Wanted ? "on" : "off", On = Wanted };
        fm.AddMainMenuItem(_menuRow);
        fm.MapCleared += Redraw;
        fm.RecordingStarted += BeginMovement;
        fm.RecordingStopped += EndMovement;
        fm.TakeStarted += BeginTake;
        fm.TakeStopped += EndTake;
    }

    void Unhook()
    {
        if (_fm is not { } fm) return;
        fm.MapCleared -= Redraw;
        fm.RecordingStarted -= BeginMovement;
        fm.RecordingStopped -= EndMovement;
        fm.TakeStarted -= BeginTake;
        fm.TakeStopped -= EndTake;
        if (_menuRow != null) fm.RemoveMainMenuItem(_menuRow);
        _menuRow = null;
        _fm = null;
        _auto = 0;
    }

    public override void Unload(bool hotReload)
    {
        Unhook();
        foreach (var slot in _glows.Keys.ToList()) Remove(slot);
        ClearBeams();
    }

    void Toggle() => _manual = !_manual;

    // module screen in FakeMimic's menu: the main switch big on top, often changed below it,
    // set-once settings behind "Settings +"
    void Screen(CCSPlayerController p)
    {
        if (_fm == null) return;
        void Set(CCSPlayerController pl, Action change) { change(); SaveSettings(); Screen(pl); }
        if (_fm.DesktopAvailable) PublishSwitches();
        var rows = new List<ApiMenuItem>
        {
            new("Bots through walls", pl => { Toggle(); Screen(pl); }) { Bind = "fd_wallhack", Kind = ApiRowKind.BigToggle, On = _manual, Value = Wanted && !_manual ? "auto" : "" },
            new("Movement paths ›", PathsScreen) { Value = _paths ? "on" : "off", On = _paths, Divider = true },
            new("Who", _ => { }) { Kind = ApiRowKind.Choice, Options = WhoNames, Selected = _who, Choose = (pl, i) => Set(pl, () => _who = i) },
            // the HUD font has no ▾; opened, the settings are one block with this row as its top
            new("Settings", pl => Set(pl, () => _more = !_more)) { Value = _more ? "-" : "+", Divider = true, Nested = _more },
        };
        if (_more || _fm.DesktopAvailable)
            rows.AddRange(new ApiMenuItem[]
            {
                new("Range", _ => { }) { Kind = ApiRowKind.Choice, Options = RangeNames, Selected = _range, Choose = (pl, i) => Set(pl, () => _range = i), Nested = true },
                new("Colors T / CT", _ => { })
                {
                    Kind = ApiRowKind.Colors, Swatches = Palettes.Select(c => (c.T, c.CT)).ToList(), Selected = _palette,
                    Value = _palette == EachBotPalette ? "each bot" : "",
                    Choose = (pl, i) => Set(pl, () => { _palette = i; _custom = false; SyncPaths(); }), Nested = true,
                },
                new("Show on radar", pl => Set(pl, () => _radar = !_radar)) { Kind = ApiRowKind.Toggle, On = _radar, Nested = true },
                new("On when recording", pl => Set(pl, () => _autoOn = !_autoOn)) { Kind = ApiRowKind.Toggle, On = _autoOn, Nested = true },
            });
        if (!_fm.DesktopAvailable) { _fm.ShowMenu(p, "Wallhack", rows, pl => _fm.OpenModulesMenu(pl)); return; }
        var desktop = rows.Where((_, i) => i != 1 && i != 3).Concat(PathRows(Screen)).ToList();
        desktop[3] = desktop[3] with { Value = $"{_tRgb:X6}/{_ctRgb:X6}", Selected = _custom ? -1 : _palette };
        _fm.ShowDesktop(p, "Wallhack", _more ? rows : rows.Take(4).ToList(), pl => _fm.OpenModulesMenu(pl), "wall", desktop);
    }

    // the HUD localizes words that are game tokens ("Normal", "Style"), so other words are used
    static readonly string[] PathColorNames = { "By team", "Each bot" }, WidthNames = { "Thin", "Mid", "Thick" },
        StyleNames = { "Line", "Dashed", "Smooth" }, SpanNames = { "Short", "Mid", "Long" };
    static readonly float[] Widths = { 1.2f, 2.5f, 5f };

    List<ApiMenuItem> PathRows(Action<CCSPlayerController> redraw)
    {
        void Set(CCSPlayerController pl, Action change) { change(); SaveSettings(); SyncPaths(); redraw(pl); }
        return new List<ApiMenuItem>
        {
            new("Movement paths", pl => Set(pl, () => _paths = !_paths)) { Bind = "fw_paths", Kind = ApiRowKind.BigToggle, On = _paths },
            new("Color", _ => { }) { Kind = ApiRowKind.Choice, Options = PathColorNames, Selected = _pathColor, Choose = (pl, i) => Set(pl, () => _pathColor = i), Divider = true },
            new("Width", _ => { }) { Kind = ApiRowKind.Choice, Options = WidthNames, Selected = _width, Choose = (pl, i) => Set(pl, () => _width = i) },
            new("Line look", _ => { }) { Kind = ApiRowKind.Choice, Options = StyleNames, Selected = _style, Choose = (pl, i) => Set(pl, () => _style = i) },
            // as HLAE's campath, in the bot's own colour: bright at the bot, darker further away in time
            new("Progress: bright at the bot", pl => Set(pl, () => _progress = !_progress)) { Bind = "fw_progress", Kind = ApiRowKind.Toggle, On = _progress, Divider = true },
            new("Progress length", _ => { }) { Kind = ApiRowKind.Choice, Options = SpanNames, Selected = _span, Choose = (pl, i) => Set(pl, () => _span = i) },
        };
    }

    void PathsScreen(CCSPlayerController p)
    {
        _fm?.ShowMenu(p, "Paths", PathRows(PathsScreen), Screen);
    }

    string Describe() => _manual ? "bots glow through walls (J to turn off)"
        : _autoOn ? "bots glow only while you record or a demo records" : "wallhack off";

    static CCSPlayerController? Human() =>
        FakeDemoPlayers.All().FirstOrDefault(p => p is { IsValid: true, IsBot: false, IsHLTV: false });

    Color TeamColor(int team)
    {
        if (_custom) return Color.FromArgb(unchecked((int)0xff000000) | (team == 3 ? _ctRgb : _tRgb));
        var pal = Palettes[_palette == EachBotPalette ? 0 : _palette];
        return ApiColors.Rgb[team == 3 ? pal.CT : pal.T];
    }

    // the bot's place among the bots by slot: its outline (last swatch) and its path (Each bot) share a colour
    Color EachColor(CCSPlayerController bot)
    {
        var n = FakeDemoPlayers.All().Where(p => p is { IsValid: true, IsBot: true, IsHLTV: false }).Select(p => p.Slot)
            .OrderBy(x => x).ToList().IndexOf(bot.Slot);
        return ApiColors.Rgb[BotColors[Math.Max(0, n) % BotColors.Length]];
    }

    // "who" without the range: also decides whose paths are drawn
    bool Picked(CCSPlayerController bot, CCSPlayerController? human) => _who switch
    {
        1 => human == null || bot.TeamNum != human.TeamNum,
        2 => human != null && bot.TeamNum == human.TeamNum,
        _ => true,
    };

    // a few times a second: glows follow the wanted state, the filters, the bots' lives and model changes
    void Sync()
    {
        _outlineWork.Clear();
        var keep = new HashSet<int>();
        if (Wanted)
        {
            var players = FakeDemoPlayers.All();
            var human = players.FirstOrDefault(p => p is { IsValid: true, IsBot: false, IsHLTV: false });
            var bots = players.Where(p => p is { IsValid: true, IsBot: true, IsHLTV: false }).OrderBy(p => p.Slot).ToArray();
            var eye = human?.PlayerPawn.Value?.AbsOrigin;
            for (var i = 0; i < bots.Length; i++)
            {
                var bot = bots[i];
                if (!bot.PawnIsAlive) continue;
                // A replay start can reset both the pawn and its model. Build the outline after both settle.
                if (_fm?.IsPreparingBotModel(bot.Slot) == true) continue;
                if (bot.PlayerPawn.Value is not { IsValid: true } pawn || !Picked(bot, human)) continue;
                if (AlphaAt(eye, pawn) == 0) continue;
                var model = pawn.CBodyComponent?.SceneNode?.GetSkeletonInstance().ModelState.ModelName ?? "";
                if (model.Length == 0) continue;
                keep.Add(bot.Slot);
                var color = _palette == EachBotPalette ? ApiColors.Rgb[BotColors[i % BotColors.Length]] : TeamColor(bot.TeamNum);
                if (_glows.TryGetValue(bot.Slot, out var g) && g.Pawn.IsValid && g.Pawn.Handle == pawn.Handle && g.Model == model
                    && g.Color == color && g.Copy.IsValid && g.Relay.IsValid) continue;
                Remove(bot.Slot);
                _outlineWork.Enqueue(new(bot, pawn, model, color));
            }
        }
        foreach (var slot in _glows.Keys.Where(s => !keep.Contains(s)).ToList()) Remove(slot);
    }

    void BuildOneOutline()
    {
        if (!Wanted) { _outlineWork.Clear(); return; }
        while (_outlineWork.TryDequeue(out var req))
        {
            if (req.Bot is not { IsValid: true, PawnIsAlive: true } bot ||
                bot.PlayerPawn.Value is not { IsValid: true } pawn || !req.Pawn.IsValid || pawn.Handle != req.Pawn.Handle ||
                _fm?.IsPreparingBotModel(bot.Slot) == true || _glows.ContainsKey(bot.Slot) ||
                pawn.CBodyComponent?.SceneNode?.GetSkeletonInstance().ModelState.ModelName != req.Model) continue;
            var made = Make(pawn, req.Model, req.Color);
            if (made != null) _glows[bot.Slot] = made;
            return; // even if creation failed, spend at most one spawn attempt per tick
        }
    }

    // with a range the outline fades out over its last FadePart instead of going off at the edge
    const float FadePart = 0.4f;

    int AlphaAt(Vector? eye, CCSPlayerPawn pawn)
    {
        if (_range == 0 || eye == null || pawn.AbsOrigin == null) return 255;
        var range = RangeUnits[_range];
        var t = (range - Distance(eye, pawn.AbsOrigin)) / (range * FadePart);
        return (int)(Math.Clamp(t, 0f, 1f) * 255);
    }

    // every other tick: the outlines' brightness follows the distance (a new glow is made by Sync)
    void Fade()
    {
        if (_glows.Count == 0) return;
        var eye = _range != 0 && _forceAlpha < 0 ? Human()?.PlayerPawn.Value?.AbsOrigin : null;
        foreach (var g in _glows.Values)
        {
            if (!g.Pawn.IsValid || !g.Copy.IsValid) continue;
            var a = _forceAlpha >= 0 ? _forceAlpha : AlphaAt(eye, g.Pawn);
            if (Math.Abs(a - g.Alpha) < 6 && a is not (0 or 255)) continue;
            if (a == g.Alpha) continue;
            g.Alpha = a;
            g.Copy.Glow.GlowColorOverride = Color.FromArgb(a, g.Color);
            // m_Glow is an embedded struct: name the field in it, at the struct's offset (the plain
            // "m_Glow" change was "not resolved" and never reached the client)
            Utilities.SetStateChanged(g.Copy, "CGlowProperty", "m_glowColorOverride", Schema.GetSchemaOffset("CBaseModelEntity", "m_Glow"));
        }
    }

    int _forceAlpha = -1;

    [ConsoleCommand("fw_alpha", "fw_alpha <0-255 | -1> - force the outlines' alpha (debug)")]
    public void CmdAlpha(CCSPlayerController? caller, CommandInfo cmd)
    {
        _forceAlpha = int.TryParse(cmd.ArgByIndex(1), out var a) ? Math.Clamp(a, -1, 255) : -1;
        cmd.ReplyToCommand($"[Wallhack] alpha {(_forceAlpha < 0 ? "by distance" : _forceAlpha)}");
    }

    static float Distance(Vector a, Vector b)
    {
        float x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
        return MathF.Sqrt(x * x + y * y + z * z);
    }

    static Glow? Make(CCSPlayerPawn pawn, string model, Color color)
    {
        var relay = Utilities.CreateEntityByName<CBaseModelEntity>("prop_dynamic");
        var copy = Utilities.CreateEntityByName<CBaseModelEntity>("prop_dynamic");
        if (relay == null || copy == null)
        {
            if (relay is { IsValid: true }) relay.Remove();
            if (copy is { IsValid: true }) copy.Remove();
            return null;
        }
        // SetModel after the spawn (before it the engine asserts; the spawn prints "no model name", harmless)
        relay.Spawnflags = 256u;   // no collisions
        relay.RenderMode = RenderMode_t.kRenderNone;
        relay.DispatchSpawn();
        relay.SetModel(model);
        copy.Spawnflags = 256u;
        copy.DispatchSpawn();
        copy.SetModel(model);
        // after the spawn: the spawn resets m_Glow
        copy.Glow.GlowColorOverride = color;
        copy.Glow.GlowRange = 5000;
        copy.Glow.GlowRangeMin = 0;
        copy.Glow.GlowTeam = -1;
        copy.Glow.GlowType = 3;    // outline through walls
        Utilities.SetStateChanged(copy, "CBaseModelEntity", "m_Glow");
        relay.AcceptInput("FollowEntity", pawn, relay, "!activator");
        copy.AcceptInput("FollowEntity", relay, copy, "!activator");
        return new Glow { Relay = relay, Copy = copy, Pawn = pawn, Model = model, Color = color };
    }

    // after FakeMimic's map reset the game no longer shows the outlines and beams made before it
    void Redraw()
    {
        _outlineWork.Clear();
        foreach (var slot in _glows.Keys.ToList()) Remove(slot);
        ClearBeams();
        _beamsKey = "";
        Sync();
        SyncPaths();
    }

    void Remove(int slot)
    {
        if (!_glows.Remove(slot, out var g)) return;
        if (g.Copy.IsValid) g.Copy.Remove();
        if (g.Relay.IsValid) g.Relay.Remove();
    }

    // ---------------- movement paths ----------------
    // The route is the bot's real position of every tick, thinned to the points where it bends by more than
    // Tolerance units (Douglas-Peucker): curves stay where they really were, straight runs are one beam.
    const int MaxSegmentsPerPath = 160;
    const float Tolerance = 2f;
    static readonly int[] BotColors = { ApiColors.Orange, ApiColors.Blue, ApiColors.Red, ApiColors.Teal, ApiColors.Yellow, ApiColors.Green, ApiColors.Violet, ApiColors.White };
    // Progress: the path keeps the bot's colour; bright at the bot (a whitish head on the piece it is on),
    // darker the further away in time: ahead over ProgressSpan of the movement, behind twice as fast
    // beams add light, so a darker colour is fainter: MaxDim keeps the far part visible (35 % bright)
    // Progress length (Short / Mid / Long): the part of the movement ahead that fades, and its least ticks
    static readonly float[] ProgressSpan = { 0.15f, 0.3f, 0.6f }, MinSpanTicks = { 32, 64, 128 };
    const float MaxDim = 0.65f;
    const int ProgressSteps = 20;

    // a drawn path: its beams with the ticks each spans, where the bot is in it
    sealed class Drawn
    {
        public required ApiReplay R;
        public required Color Color;
        public required int Ticks;
        public readonly List<(CBeam Beam, int From, int To)> Segments = new();
        public readonly List<Color> Shown = new();
    }

    readonly List<Drawn> _drawn = new();

    // twice a second: redrawn only when the assignments, their edits, the filter or the path settings change
    void SyncPaths()
    {
        // Turning paths off still removes their entities immediately via the toggle.
        // Idle ticks must not enumerate players or format a cache key for disabled paths.
        if (!_paths || _fm is not { } mimic)
        {
            if (_beams.Count > 0 || _pending.Count > 0 || _drawn.Count > 0) ClearBeams();
            _beamsKey = "";
            return;
        }
        var shown = new List<ApiReplay>();
        var human = Human();
        foreach (var r in mimic.Replays)
            if (Utilities.GetPlayerFromSlot(r.BotSlot) is { IsValid: true } bot && Picked(bot, human) && r.Path.Count > 1)
                shown.Add(r);
        var key = string.Join("|", shown.Select(r => $"{r.Name}:{r.BotSlot}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(r.Path)}"))
            + $"#{_palette}{_pathColor}{_width}{_style}#{_custom}:{_tRgb}:{_ctRgb}#"
            + string.Join(",", FakeDemoPlayers.All().Where(p => p is { IsValid: true, IsBot: true }).Select(p => p.Slot));   // a bot joined: colours move
        if (key == _beamsKey) return;
        _beamsKey = key;
        ClearBeams();
        foreach (var r in shown)
        {
            var g = Geometry(r);
            var d = new Drawn { R = r, Color = _pathColor == 1 && Utilities.GetPlayerFromSlot(r.BotSlot) is { IsValid: true } owner ? EachColor(owner) : TeamColor(r.Team), Ticks = g.Ticks };
            foreach (var piece in g.Pieces) _pending.Enqueue((d, piece.A, piece.B, piece.From, piece.To));
            // the start stands out: a gold post where the bot begins
            Beam(g.Start, g.Start with { Z = g.Start.Z + 72 }, Color.FromArgb(255, 228, 174, 57));
            _drawn.Add(d);
        }
        Progress();
    }

    // Every loop start the game drops all beams (FakeMimic's map reset) and the paths are drawn again: reading
    // the recordings, thinning, smoothing and making every beam in one tick took up to 174 ms. Now a path's
    // pieces are worked out once (until its edits or the line look change) and the beams are made
    // BeamsPerTick a tick
    const int BeamsPerTick = 40;
    record PathGeometry(List<(System.Numerics.Vector3 A, System.Numerics.Vector3 B, int From, int To)> Pieces, System.Numerics.Vector3 Start, int Ticks);
    readonly Dictionary<string, PathGeometry> _geometry = new();
    readonly Queue<(Drawn D, System.Numerics.Vector3 A, System.Numerics.Vector3 B, int From, int To)> _pending = new();

    PathGeometry Geometry(ApiReplay r)
    {
        var key = $"{r.Name}:{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(r.Path)}:{_style}";
        if (_geometry.TryGetValue(key, out var known)) return known;
        if (_geometry.Count > 64) _geometry.Clear();
        // every tick of the movement as it plays now (edits applied); the coarse Path if it is gone
        var pts = r.TickPositions ?? _fm!.Route(_fm.Folder, r.Name)?.Frames.Select(f => f.Pos).ToList() ?? r.Path;
        var keep = Thin(pts);
        var pieces = new List<(System.Numerics.Vector3, System.Numerics.Vector3, int, int)>();
        if (_style == 2)
        {
            var poly = SmoothPath(pts, keep);
            for (var i = 1; i < poly.Count; i++) pieces.Add((poly[i - 1].Pos, poly[i].Pos, (int)poly[i - 1].Tick, (int)MathF.Ceiling(poly[i].Tick)));
        }
        else
            for (var i = 1; i < keep.Count; i++)
            {
                var (from, to) = (keep[i - 1], keep[i]);
                var (a, b) = (pts[from], pts[to]);
                if (_style == 1) b = a + (b - a) * 0.55f;   // dashed: the first half of each piece
                pieces.Add((a, b, from, to));
            }
        return _geometry[key] = new PathGeometry(pieces, pts[0], pts.Count);
    }

    void DrawPending()
    {
        for (var n = 0; n < BeamsPerTick && _pending.Count > 0; n++)
        {
            var (d, a, b, from, to) = _pending.Dequeue();
            if (!_drawn.Contains(d)) continue;   // cleared meanwhile
            if (Beam(a, b, d.Color) is { } beam) { d.Segments.Add((beam, from, to)); d.Shown.Add(d.Color); }
        }
    }

    // Smooth: the kept points with their corners cut (Chaikin: every piece gives way to points at 1/4 and 3/4
    // of it), up to SmoothPasses times while the path stays within SmoothBudget beams. A curve through the
    // points themselves kept a sharp turn sharp. Each point carries its tick for Progress
    const int SmoothPasses = 4, SmoothBudget = 480;

    static List<(System.Numerics.Vector3 Pos, float Tick)> SmoothPath(IReadOnlyList<System.Numerics.Vector3> pts, List<int> keep)
    {
        var poly = keep.Select(k => (pts[k], (float)k)).ToList();
        for (var pass = 0; pass < SmoothPasses && poly.Count > 2 && (poly.Count - 1) * 2 <= SmoothBudget; pass++)
        {
            var next = new List<(System.Numerics.Vector3, float)>(poly.Count * 2) { poly[0] };
            for (var i = 1; i < poly.Count; i++)
            {
                var (a, ta) = poly[i - 1]; var (b, tb) = poly[i];
                next.Add((a * 0.75f + b * 0.25f, ta * 0.75f + tb * 0.25f));
                next.Add((a * 0.25f + b * 0.75f, ta * 0.25f + tb * 0.75f));
            }
            next.Add(poly[^1]);
            poly = Merge(next);
        }
        return poly;
    }

    // points where the path hardly turns (under ~1.8 degrees) are dropped: straight runs cost no beams,
    // so the corners get the passes
    static List<(System.Numerics.Vector3 Pos, float Tick)> Merge(List<(System.Numerics.Vector3 Pos, float Tick)> poly)
    {
        var list = new List<(System.Numerics.Vector3 Pos, float Tick)> { poly[0] };
        for (var i = 1; i < poly.Count - 1; i++)
        {
            var u = poly[i].Pos - list[^1].Pos; var v = poly[i + 1].Pos - poly[i].Pos;
            if (u.LengthSquared() < 1e-4f) continue;
            if (v.LengthSquared() > 1e-4f && System.Numerics.Vector3.Dot(System.Numerics.Vector3.Normalize(u), System.Numerics.Vector3.Normalize(v)) > 0.9995f) continue;
            list.Add(poly[i]);
        }
        list.Add(poly[^1]);
        return list;
    }

    // the indices of the points to keep: Douglas-Peucker with Tolerance, raised until the path fits its beams
    static List<int> Thin(IReadOnlyList<System.Numerics.Vector3> pts)
    {
        for (var tol = Tolerance; ; tol *= 1.5f)
        {
            var keep = new bool[pts.Count];
            keep[0] = keep[^1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (lo, hi) = stack.Pop();
                if (hi - lo < 2) continue;
                var (best, bd) = (-1, tol);
                for (var i = lo + 1; i < hi; i++)
                {
                    var dd = DistanceToSegment(pts[i], pts[lo], pts[hi]);
                    if (dd > bd) (best, bd) = (i, dd);
                }
                if (best < 0) continue;
                keep[best] = true;
                stack.Push((lo, best));
                stack.Push((best, hi));
            }
            var list = Enumerable.Range(0, pts.Count).Where(i => keep[i]).ToList();
            if (list.Count - 1 <= MaxSegmentsPerPath || pts.Count < 3) return list;
        }
    }

    static float DistanceToSegment(System.Numerics.Vector3 p, System.Numerics.Vector3 a, System.Numerics.Vector3 b)
    {
        var ab = b - a;
        var len = ab.LengthSquared();
        var t = len < 1e-4f ? 0 : Math.Clamp(System.Numerics.Vector3.Dot(p - a, ab) / len, 0f, 1f);
        return System.Numerics.Vector3.Distance(p, a + ab * t);
    }

    // every 2 ticks: with Progress each piece is shaded by how far in time it is from the tick the bot plays
    // (the plain path colour when off or when the bot plays nothing)
    void Progress()
    {
        foreach (var d in _drawn)
        {
            var now = _progress && _fm != null ? _fm.ReplayTick(d.R.BotSlot) : -1;
            var span = Math.Max(MinSpanTicks[_span], d.Ticks * ProgressSpan[_span]);
            for (var k = 0; k < d.Segments.Count; k++)
            {
                var (beam, from, to) = d.Segments[k];
                var c = d.Color;
                if (now >= 0)
                {
                    var far = from > now ? (from - now) / span : to < now ? (now - to) / (span / 2) : -1f;
                    c = far < 0 ? Mix(d.Color, Color.White, 0.5f)
                        : Mix(d.Color, Color.Black, MaxDim * MathF.Round(Math.Min(far, 1f) * ProgressSteps) / ProgressSteps);
                }
                if (c == d.Shown[k] || !beam.IsValid) continue;
                d.Shown[k] = c;
                beam.Render = c;
                Utilities.SetStateChanged(beam, "CBaseModelEntity", "m_clrRender");
            }
        }
    }

    static Color Mix(Color a, Color b, float t) => Color.FromArgb(255,
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    CBeam? Beam(System.Numerics.Vector3 a, System.Numerics.Vector3 b, Color color)
    {
        var beam = Utilities.CreateEntityByName<CBeam>("beam");
        if (beam == null) return null;
        beam.Render = color;
        beam.Width = Widths[_width];
        beam.Teleport(new Vector(a.X, a.Y, a.Z + 4), new QAngle(0, 0, 0), new Vector(0, 0, 0));
        beam.EndPos.X = b.X;
        beam.EndPos.Y = b.Y;
        beam.EndPos.Z = b.Z + 4;
        beam.DispatchSpawn();
        _beams.Add(beam);
        return beam;
    }

    void ClearBeams()
    {
        _pending.Clear();
        foreach (var b in _beams.Where(b => b.IsValid)) b.Remove();
        _beams.Clear();
        _drawn.Clear();
    }

    // every tick: the game clears "spotted" for bots out of sight, the radar would drop them
    void Spot()
    {
        if (!_radar) return;
        foreach (var g in _glows.Values)
        {
            if (!g.Pawn.IsValid) continue;
            var st = g.Pawn.EntitySpottedState;
            if (st.Spotted && st.SpottedByMask[0] == uint.MaxValue) continue;
            st.Spotted = true;
            st.SpottedByMask[0] = uint.MaxValue;
            st.SpottedByMask[1] = uint.MaxValue;
            // the fields live in an embedded struct: name them in it, at the struct's offset in the pawn
            var at = Schema.GetSchemaOffset("CCSPlayerPawn", "m_entitySpottedState");
            Utilities.SetStateChanged(g.Pawn, "EntitySpottedState_t", "m_bSpotted", at);
            Utilities.SetStateChanged(g.Pawn, "EntitySpottedState_t", "m_bSpottedByMask", at);
        }
    }

    [ConsoleCommand("fw_rgb", "fw_rgb <T RGB integer> <CT RGB integer>")]
    public void CmdRgb(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (!int.TryParse(cmd.ArgByIndex(1), out int t) || !int.TryParse(cmd.ArgByIndex(2), out int ct)
            || t is < 0 or > 0xffffff || ct is < 0 or > 0xffffff) return;
        (_custom, _palette, _tRgb, _ctRgb) = (true, 0, t, ct);
        SaveSettings();
        SyncPaths();
    }

    // Echo the authoritative state even when a switch was changed by a game bind.
    void PublishSwitches() => Server.PrintToConsole($"FWBUTTONS {(_manual ? 1 : 0)}{(_paths ? 1 : 0)}{(_progress ? 1 : 0)}");

    [ConsoleCommand("fw_buttons", "Current overlay tool switches")]
    public void CmdButtons(CCSPlayerController? caller, CommandInfo cmd) => PublishSwitches();

    [ConsoleCommand("fw_wallhack", "fw_wallhack - bots through walls on / off (key J)")]
    public void CmdWallhack(CCSPlayerController? caller, CommandInfo cmd)
    {
        Toggle();
        PublishSwitches();
        cmd.ReplyToCommand("[Wallhack] " + Describe());
        (caller ?? Human())?.PrintToCenter(_manual ? "Wallhack ON" : "Wallhack OFF");
    }

    [ConsoleCommand("fw_paths", "fw_paths - movement paths on / off")]
    public void CmdPaths(CCSPlayerController? caller, CommandInfo cmd)
    {
        _paths = !_paths;
        PublishSwitches();
        SaveSettings();
        SyncPaths();
        (caller ?? Human())?.PrintToCenter(_paths ? "Paths ON" : "Paths OFF");
    }

    [ConsoleCommand("fw_progress", "fw_progress - path colours by how far the bot is (Progress) on / off")]
    public void CmdProgress(CCSPlayerController? caller, CommandInfo cmd)
    {
        _progress = !_progress;
        PublishSwitches();
        SaveSettings();
        Progress();
        (caller ?? Human())?.PrintToCenter(_progress ? "Path progress ON" : "Path progress OFF");
    }

    [ConsoleCommand("fw_glows", "fw_glows - glowing copies and path beams (debug)")]
    public void CmdGlows(CCSPlayerController? caller, CommandInfo cmd)
    {
        foreach (var (slot, g) in _glows)
        {
            var o = g.Copy.AbsOrigin;
            cmd.ReplyToCommand($"[Wallhack] slot {slot}: copy #{g.Copy.Index} at {o?.X:0},{o?.Y:0},{o?.Z:0} glowtype={g.Copy.Glow.GlowType} alpha={g.Alpha}");
        }
        cmd.ReplyToCommand($"[Wallhack] {_glows.Count} glows, {_beams.Count} path beams, who={WhoNames[_who]} range={RangeNames[_range]}");
    }
}
