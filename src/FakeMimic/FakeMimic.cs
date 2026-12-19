// FakeMimic - Bot Mimic for CS2 fake demos.
// Records the local player and replays recordings on bots, all starting on the same tick,
// so enemies come out exactly on time. Recording and replay run on CS2-Bot-Controller
// (engine level: movement, view, buttons incl. shooting, subtick input); FakeMimic adds
// files, folders, weapon switching, the shared start and the menu.
//
// H opens the menu (fm_menu); while it is open, 1-9 pick items (aliases fm_d1..fm_d9).
// Console:
//   fm_rec [name]            start recording yourself (default name m1, m2, ...)
//   fm_stop                  stop recording and save (data/<map>/<folder>/<name>.fmr)
//   fm_list                  recordings in the current folder and which bot plays them
//   fm_assign <name> <t|ct>  add a bot of that team that will play <name>
//   fm_go                    respawn every assigned bot and start all replays together
//   fm_halt                  stop all replays (bots freeze where they are)
//   fm_clear                 forget all assignments
//   fm_kickall               remove every bot, GOTV stays (BACKSPACE runs it)
//   fm_del <name>            delete a recording
//   fm_take                  start a take (bots + demo), again to stop; fm_path <name> shows a route
// Takes, timing, path preview, recording over replays, path transform and deaths: FakeMimic.Features.cs
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using BotControllerApi;
using FakeMimicApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Extensions;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.ValveConstants.Protobuf;

namespace FakeMimic;

// one recording as stored on disk: CS2-Bot-Controller buffers plus what the bot must carry
public class Recording
{
    public readonly record struct WeaponAmmo(int Clip, int Reserve);

    public int Team;
    public List<string> Weapons = new();
    public Dictionary<string, WeaponAmmo> StartingAmmo = new();
    public ReplayTick[] Ticks = Array.Empty<ReplayTick>();
    public SubtickMove[] Subs = Array.Empty<SubtickMove>();
    public ReplayCommandFrame[] Commands = Array.Empty<ReplayCommandFrame>();
    // what was bought while recording: the tick from the start and the item to give ("weapon_ak47")
    public List<(int Tick, string Item)> Buys = new();
    // Null means the recording predates inventory tracking and needs the legacy active-weapon inference.
    public List<(int Tick, string Item)>? GunGrants;
    public List<(int Tick, string Item)>? GunDrops;
    public readonly record struct GrantFinish(int Paint, float Wear, int Stat);
    public Dictionary<int, GrantFinish> GrantFinishes = new();
    public List<(int Tick, string Change)> SkinChanges = new();
    // CS2-Bot-Controller's input history (0.8.0+, opaque bytes): each command's random seed, attack timing
    // and interpolation, so the bot's bullets spread like the player's and the server rewinds the others
    // the way the player saw them. Empty for older recordings: the bot then shoots with its own spread.
    public byte[] History = Array.Empty<byte>();
    // the player's health and armor when the recording started: the bot gets the same ("HPAR" section)
    public int Health = 100, Armor;

    // FMR2 stores the byte size of each CS2-Bot-Controller struct. FMR1 and early FMR2
    // use the old subtick layout. Optional sections are tagged so readers can stop at an unknown section.
    const string Magic = "FMR2", MagicV1 = "FMR1", BuysMark = "BUYS", HistoryMark = "HIST", HealthMark = "HPAR", AmmoMark = "AMMO";
    const int LegacySubtickSize = 28;   // Bot Controller < 0.9 used a 32-bit button mask.

    static int[] StructSizes() => [Unsafe.SizeOf<ReplayTick>(), Unsafe.SizeOf<SubtickMove>(), Unsafe.SizeOf<ReplayCommandFrame>()];

    public void Save(string path) => StorageFiles.Write(path, WriteTo);
    internal void WriteTo(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic);
        foreach (var size in StructSizes()) w.Write(size);
        w.Write(Team);
        w.Write(Weapons.Count);
        foreach (var s in Weapons) w.Write(s);
        Write(w, Ticks);
        Write(w, Subs);
        Write(w, Commands);
        if (Buys.Count > 0)
        {
            w.Write(BuysMark);
            w.Write(Buys.Count);
            foreach (var (tick, item) in Buys) { w.Write(tick); w.Write(item); }
        }
        if (History.Length > 0)
        {
            w.Write(HistoryMark);
            w.Write(History.Length);
            w.Write(History);
        }
        w.Write(HealthMark);
        w.Write(Health);
        w.Write(Armor);
        if (StartingAmmo.Count > 0)
        {
            w.Write(AmmoMark);
            w.Write(StartingAmmo.Count);
            foreach (var (item, ammo) in StartingAmmo)
            {
                w.Write(item);
                w.Write(ammo.Clip);
                w.Write(ammo.Reserve);
            }
        }
        // Keep newer optional sections after the original sections.
        if (GunGrants is { } grants)
        {
            w.Write("GUNS");
            w.Write(grants.Count);
            foreach (var (tick, item) in grants) { w.Write(tick); w.Write(item); }
        }
        if (GunDrops is { Count: > 0 } drops)
        {
            w.Write("DRPS");
            w.Write(drops.Count);
            foreach (var (tick, item) in drops) { w.Write(tick); w.Write(item); }
        }
        if (GrantFinishes.Count > 0)
        {
            w.Write("GSKN");
            w.Write(GrantFinishes.Count);
            foreach (var (index, finish) in GrantFinishes)
            {
                w.Write(index); w.Write(finish.Paint); w.Write(finish.Wear); w.Write(finish.Stat);
            }
        }
        if (SkinChanges.Count > 0)
        {
            w.Write("SKIN");
            w.Write(SkinChanges.Count);
            foreach (var (tick, change) in SkinChanges) { w.Write(tick); w.Write(change); }
        }
    }

    public static Recording Load(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        var magic = r.ReadString();
        bool legacySubticks = magic == MagicV1;
        if (magic == Magic)
        {
            var sizes = StructSizes();
            int tickSize = r.ReadInt32(), subtickSize = r.ReadInt32(), commandSize = r.ReadInt32();
            legacySubticks = subtickSize == LegacySubtickSize;
            if (tickSize != sizes[0] || commandSize != sizes[2] || (subtickSize != sizes[1] && !legacySubticks))
                throw new InvalidDataException($"{Path.GetFileName(path)}: recorded with another CS2-Bot-Controller version, re-record it");
        }
        else if (magic != MagicV1) throw new InvalidDataException($"{path}: not a FakeMimic recording");
        var rec = new Recording { Team = r.ReadInt32() };
        // Even an empty BinaryWriter string needs one length byte.
        for (int i = ReadCount(r, 1); i > 0; i--) rec.Weapons.Add(r.ReadString());
        rec.Ticks = Read<ReplayTick>(r);
        rec.Subs = legacySubticks ? ReadLegacySubticks(r) : Read<SubtickMove>(r);
        rec.Commands = Read<ReplayCommandFrame>(r);
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            var mark = r.ReadString();
            if (mark == BuysMark)
                for (int i = ReadCount(r, 5); i > 0; i--) rec.Buys.Add((r.ReadInt32(), r.ReadString()));
            else if (mark == HistoryMark)
            {
                int count = r.ReadInt32();
                if (count < 0 || count > r.BaseStream.Length - r.BaseStream.Position)
                    throw new InvalidDataException($"{Path.GetFileName(path)}: incomplete input history");
                rec.History = r.ReadBytes(count);
            }
            else if (mark == HealthMark) (rec.Health, rec.Armor) = (r.ReadInt32(), r.ReadInt32());
            else if (mark == AmmoMark)
                for (int i = ReadCount(r, 9); i > 0; i--)
                    rec.StartingAmmo[r.ReadString()] = new(r.ReadInt32(), r.ReadInt32());
            else if (mark == "GUNS")
            {
                var count = r.ReadInt32();
                if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / 5)
                    throw new InvalidDataException("Invalid gun acquisition count");
                rec.GunGrants = new(count);
                var previous = -1;
                for (int i = 0; i < count; ++i)
                {
                    var tick = r.ReadInt32();
                    var item = r.ReadString();
                    if (tick < previous || tick < 0 || tick >= rec.Ticks.Length || !FakeMimic.IsTrackedGun(item))
                        throw new InvalidDataException("Invalid gun acquisition");
                    rec.GunGrants.Add((tick, item));
                    previous = tick;
                }
            }
            else if (mark == "SKIN")
            {
                var count = r.ReadInt32();
                if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / 5)
                    throw new InvalidDataException("Invalid skin change count");
                var previous = -1;
                for (int i = 0; i < count; ++i)
                {
                    var tick = r.ReadInt32();
                    var change = r.ReadString();
                    if (tick < previous || tick < 0 || tick >= rec.Ticks.Length || !FakeMimic.TryReadGunSkinChange(change, out _, out _))
                        throw new InvalidDataException("Invalid skin change");
                    rec.SkinChanges.Add((tick, change));
                    previous = tick;
                }
            }
            else if (mark == "DRPS")
            {
                var count = r.ReadInt32();
                if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / 5)
                    throw new InvalidDataException("Invalid gun drop count");
                rec.GunDrops = new(count);
                var previous = -1;
                for (int i = 0; i < count; ++i)
                {
                    var tick = r.ReadInt32();
                    var item = r.ReadString();
                    if (tick < previous || tick < 0 || tick >= rec.Ticks.Length || !FakeMimic.IsTrackedGun(item))
                        throw new InvalidDataException("Invalid gun drop");
                    rec.GunDrops.Add((tick, item));
                    previous = tick;
                }
            }
            else if (mark == "GSKN")
            {
                var count = r.ReadInt32();
                if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / 16 || count > (rec.GunGrants?.Count ?? 0))
                    throw new InvalidDataException("Invalid gun skin count");
                for (int i = 0; i < count; ++i)
                {
                    var grantIndex = r.ReadInt32();
                    var finish = new GrantFinish(r.ReadInt32(), r.ReadSingle(), r.ReadInt32());
                    if (grantIndex < 0 || grantIndex >= rec.GunGrants!.Count || finish.Paint <= 0 ||
                        !float.IsFinite(finish.Wear) || finish.Wear < 0 || finish.Wear > 1 || finish.Stat < -1 ||
                        !rec.GrantFinishes.TryAdd(grantIndex, finish))
                        throw new InvalidDataException("Invalid gun skin");
                }
            }
            else break;   // a section of a newer FakeMimic
        }
        // Older FMR saved only DesignerName. When the first tick proves the exact variant
        // of a verified shared class, repair the starting item and its ammo in memory.
        if (rec.Ticks.Length > 0 && LegacyStartingVariant(rec.Ticks[0].WeaponDefIndex) is { } variant &&
            !rec.Weapons.Contains(variant.Exact) && rec.Weapons.IndexOf(variant.Shared) is >= 0 and var index)
        {
            rec.Weapons[index] = variant.Exact;
            if (rec.StartingAmmo.Remove(variant.Shared, out var ammo))
                rec.StartingAmmo.TryAdd(variant.Exact, ammo);
        }
        return rec;
    }

    internal static bool IsLegacySharedClass(string item) =>
        item is "weapon_m4a1" or "weapon_hkp2000" or "weapon_deagle";

    internal static (string Shared, string Exact)? LegacyStartingVariant(int firstWeaponDef) => firstWeaponDef switch
    {
        60 => ("weapon_m4a1", "weapon_m4a1_silencer"),
        61 => ("weapon_hkp2000", "weapon_usp_silencer"),
        64 => ("weapon_deagle", "weapon_revolver"),
        _ => null,
    };

    static SubtickMove[] ReadLegacySubticks(BinaryReader r)
    {
        var moves = new SubtickMove[ReadCount(r, LegacySubtickSize)];
        for (int i = 0; i < moves.Length; i++)
        {
            moves[i] = new SubtickMove
            {
                When = r.ReadSingle(),
                Button = r.ReadUInt32(),
                Pressed = r.ReadSingle(),
                AnalogForward = r.ReadSingle(),
                AnalogLeft = r.ReadSingle(),
                PitchDelta = r.ReadSingle(),
                YawDelta = r.ReadSingle()
            };
        }
        return moves;
    }

    // the structs are blittable (sequential, Pack = 4), so they go to disk as raw bytes
    static void Write<T>(BinaryWriter w, T[] items) where T : struct
    {
        w.Write(items.Length);
        w.Write(MemoryMarshal.AsBytes(items.AsSpan()));
    }

    static T[] Read<T>(BinaryReader r) where T : struct
    {
        var items = new T[ReadCount(r, Unsafe.SizeOf<T>())];
        r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(items.AsSpan()));
        return items;
    }

    static int ReadCount(BinaryReader r, int width)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / width)
            throw new InvalidDataException("Incomplete recording block");
        return count;
    }

    public float Seconds => Ticks.Length / 64f;
}

class Replay
{
    public required string Name;
    public required Recording Rec;
    public RecordingEdits Edits = new();   // timing, path transform, deaths (FakeMimic.Features.cs)
    public CCSPlayerController? Bot;
    public bool Running;      // StartReplay was called and the end was not reached yet
    public bool WaitingToStart;
    public int ResumeFailures, ResumeAfterTick;
    public int WrongWeapon;   // ticks the bot has held another weapon than the recording
    public List<(int Tick, string Item)> Buys = new();   // of the prepared recording
    public int NextBuy, NextGunGrant, NextGunDrop;
    public int NextSkinChange;
    public bool Ended;        // played to the end since the last start
    public bool DiedThisPass; // a death can end a loop pass without completing the recording
    public int Length;        // ticks of the prepared recording
    public int PrimaryWeapon, PistolWeapon;
    public HashSet<string>? ModWeaponBases;
    public int StartOffset;   // scene-relative delay after removing a common empty lead-in
    public Recording? Prepared;   // as it plays since the last start
    public int[]? Map;            // tick of Prepared for each loaded tick (after a collision), null: the same
    public int PausedAt = -1;     // stopped in front of a player: the tick to go on from
    public int BrakeTo = -1;      // braking: the tick to go on from once stopped
    public int ClearSince = -1;   // server tick since which its way is clear (paused)
}

public partial class FakeMimic : BasePlugin
{
    public override string ModuleName => "FakeMimic";
    // package version from VERSION (Directory.Build.props)
    public override string ModuleVersion => GetType().Assembly.GetName().Version?.ToString(3) ?? "?";
    public override string ModuleAuthor => "fakedemo";
    public override string ModuleDescription => "Record your movement and replay it on bots";

    const string Ext = ".fmr";
    static readonly PluginCapability<IBotControllerApi> BotController = new("botcontroller:api");
    IBotControllerApi? _bc;

    string? _recName;
    CCSPlayerController? _recPlayer;
    List<string>? _recWeapons;
    Dictionary<string, Recording.WeaponAmmo>? _recStartingAmmo;
    readonly List<Replay> _replays = new();

    // recordings live in Documents/FakeDemo/recordings/<map>/<folder>/<name>.fmr; a folder is one moment of the movie
    string _category = "default";

    string MapRoot
    {
        get
        {
            var d = Path.Combine(FakeDemoPaths.Recordings, Server.MapName);
            Directory.CreateDirectory(d);
            return d;
        }
    }

    string MapDir
    {
        get
        {
            var d = Path.Combine(MapRoot, _category);
            Directory.CreateDirectory(d);
            return d;
        }
    }

    IEnumerable<string> Categories() =>
        Directory.GetDirectories(MapRoot).Select(Path.GetFileName).OfType<string>().Append(_category).Distinct().Order();

    public override void Load(bool hotReload)
    {
        _perf = new PerfLog("fm", "bots,playing,entities", () =>
            $"{FakeDemoPlayers.All().Count(p => p is { IsValid: true, IsBot: true, IsHLTV: false })},{_replays.Count(r => r.Running)},{Utilities.GetAllEntities().Count()}");
        RegisterListener<Listeners.OnTick>(() => { _perf.Begin(); try { OnTick(); } finally { _perf.End(); } });
        RegisterListener<Listeners.OnMapStart>(_ =>
        {
            CancelAssignments(removeSpawn: false);
            _cfgMenuKeys = null;
            _category = "default";
            _recPage = 0;
            _undo = null;
            _loopGen++;
            _looping = _starting = false;
            _loopRound = null;
            _botSkins.Clear();
            _gloveOverrides.Clear();
            _modGiven.Clear();
            _modOf.Clear();
            _recName = null; _recPlayer = null; _recBuys = null; (_overwrite, _parked) = (null, null);
            ++_takeGeneration; _take = null; _takeInfo = null; _takeCommandIssued = false;
            _replays.Clear(); _botsPreparingModels.Clear(); _menu = null; _hud = null;
            _companion = null;
            _mainHidden = false;
            // create the (hidden) HUD while the map loads: the first creation loads the panorama
            // layout and froze the game for ~0.5 s when it happened on the first H press
            AddTimer(2f, () => { Hud(); CaptureOfficeWindows(); });
            // after fd_fake.cfg (gamemode_custom_server.cfg) has set the respawn cvars
            AddTimer(3f, TakeOverRespawn);
        });
        RegisterListener<Listeners.OnCustomHudClicked>(OnHudClicked);
        LoadMenuPrefs();
        LoadBotsPrefs();
        LoadAutoBot();
        LoadCollidePrefs();
        LoadModels();
        InitSkins();
        RegisterListener<Listeners.OnEntityDeleted>(entity =>
        {
            var handle = entity.EntityHandle.Raw;
            _botSkins.Remove(handle);
            _modGiven.Remove(handle);
            _modOf.Remove(handle);
        });
        PerfSpikes.Time("fm", "load: weapon selection", InitWeaponSelection);
        // JIT the cold replay path while the plugin loads, without touching any game entities.
        foreach (Delegate method in new Delegate[] { Play, Go, ClearMap, ClearPaths, KeepWeapon, Prepare,
                     WithMissingGuns, LoadBotReplay, EquipBots, EquipRecordedLoadout, ApplyModel, ApplySkins,
                     GiveItem, SetHealth, ShowGiven, RefreshReplayGun, DressOwnedReplayGrant, BuildMainMenu })
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.Method.MethodHandle);
        _ = Task.Run(PrimeOverlayPayload);  // pure serializer metadata, off the game thread
        if (hotReload)
        {
            AddTimer(1f, TakeOverRespawn);   // no map start after a hot reload
            AddTimer(1f, CaptureOfficeWindows);
            // the menu panel of the previous instance would stay on screen with nobody driving it
            foreach (var old in Utilities.FindAllEntitiesByDesignerName<CCSCustomHudLayout>("custom_hud_layout")) old.Remove();
        }
        RegisterApi();
        // the layout is a resource: it must be precached on map load or the entity rejects it
        RegisterListener<Listeners.OnServerPrecacheResources>(m =>
        {
            m.AddResource(HudLayout);
            foreach (var model in _models) m.AddResource(model);
            Logger.LogInformation("precached HUD layout and {Count} character models", _models.Count);
        });
        AddCommandListener("say", OnSay);
        AddCommandListener("quit", OnQuit);
        AddCommandListener("exit", OnQuit);
        AddCommandListener("say_team", OnSay);
        // own configs: a row like a module's (the main screen is full, they share "Modules ›")
        _addonItems.Insert(0, () => new ApiMenuItem("Configs ›", ConfigsMenu) { Bind = "fm_open configs", Value = OwnCfgs().Count.ToString() });
        _addonItems.Insert(1, () => new ApiMenuItem("Skins ›", pl => SkinsMenu(pl, null)) { Bind = "fm_open skins", Value = _you.Empty ? "" : "on" });
        LoadModWeapons();
        if (_modWeapons.Count > 0)
            _addonItems.Insert(2, () => new ApiMenuItem("Mod weapons ›", ModWeaponsMenu) { Bind = "fm_open mods", Value = _modWeapons.Count.ToString() });
    }

    public override void OnAllPluginsLoaded(bool hotReload)
    {
        _bc = BotController.Get();
        if (_bc == null) Logger.LogError("CS2-Bot-Controller API not found: turn plugins on with the FakeDemo launcher");
        Logger.LogInformation("FakeMimic {Version}, data in {Root}", ModuleVersion, FakeDemoPaths.Root);
    }

    static CCSPlayerController? LocalHuman() =>
        FakeDemoPlayers.All().FirstOrDefault(p => p is { IsValid: true, IsBot: false, IsHLTV: false });

    // replay drives movement, view, buttons and weapon switches; purchases are given here (and a wrong
    // weapon fixed), and a bot that reached the end is frozen in place (otherwise its AI walks away)
    (bool Active, string? MovementName) _announcedRecording;
    bool _sentCursor;
    void OnTick()
    {
        var state = (Active: _recName != null || _take != null, MovementName: _recName);
        if (_announcedRecording != state && Overlay)
        {
            _announcedRecording = state;
            EmitNotice(state.Active ? "REC" : "");
        }
        PerfSpikes.Time("fm", "menu", () => { CheckOverlay(); WaitCapture(); ShowGiven(); });
        if (_bc == null) return;
        if (_recGunGrants != null) CaptureGunGrants();
        if (_inOverlay && (_menu?.Main == true || _companion != null) && (Server.TickCount & 7) == 0)
        {
            var running = _replays.FirstOrDefault(r => r.Running && r.Bot is { IsValid: true });
            if (running != null || _sentCursor)
            {
                _sentCursor = running != null;
                var tick = running == null ? -1 : running.StartOffset + Math.Max(0, Cursor(running));
                EmitRaw($"{{\"cursorTick\":{tick}}}");
            }
        }
        foreach (var r in _replays)
        {
            if (!r.Running || r.Bot is not { IsValid: true }) continue;
            var slot = r.Bot.Slot;
            if (r.PausedAt >= 0)
            {
                if (_collide) StepBack(r);
                if (!_collide || MayResume(r)) Resume(r);
                continue;
            }
            if (!_bc.IsReplaying(slot))
            {
                if (r.BrakeTo >= 0) { Pause(r, r.BrakeTo); continue; }   // braked to a stop in front of a player
                r.Running = false;
                r.Ended = true;
                PerfSpikes.Time("fm", $"replay end / loop restart ({r.Name})", () => OnReplayEnd(r));
                continue;
            }
            if (_collide && (r.BrakeTo < 0 ? CheckCollision(r) : StopBraking(r))) continue;
            // purchases BuyLeadTicks before the recorded one: the player had the weapon in hand a tick before
            // item_purchase came, and CS2-Bot-Controller picks up the recorded weapon only in the tick it changed
            // (a weapon given later stayed in the bag: the bot shot the whole movement with its pistol)
            if (r.NextBuy < r.Buys.Count)
            {
                var at = Cursor(r) + BuyLeadTicks;
                while (r.NextBuy < r.Buys.Count && r.Buys[r.NextBuy].Tick <= at)
                {
                    var item = PlaybackWeapon(r, r.Buys[r.NextBuy++].Item);
                    PerfSpikes.Time("fm", $"bot buys {item}", () => Buy(r.Bot, item));
                }
            }
            PlayGunDrops(r);
            PlayGunSkinChanges(r);
            PlayGunGrants(r);
            PerfSpikes.Time("fm", "bot weapon check", () => KeepWeapon(r, slot));
        }
        if (_loopRound != null) CheckLoopEnd();
    }

    // a given weapon reaches the inventory a tick later; the recorded switch must find it there
    const int BuyLeadTicks = 6;
    // a switch later than the recording's delays every shot of that weapon by as much (it is being drawn)
    const int WrongWeaponTicks = 1, SelectTries = 128;

    // The replay selects the recorded weapon itself in the tick the recording changed it, but a weapon bought
    // during the replay stayed in the bag (the bot shot the whole movement with its pistol), and
    // SwitchBotWeapon and a "use" command are refused while replaying. A bot still holding another weapon a
    // few ticks later gets it through the game's own CCSPlayer_WeaponServices::SelectItem, the function
    // CS2-Bot-Controller switches with (signature from its gamedata.json, kept up to date with CS2).
    void KeepWeapon(Replay r, int slot)
    {
        if (!_bc!.TryGetReplayTick(slot, out var tick) || tick.WeaponDefIndex <= 0)
        {
            r.WrongWeapon = 0;
            return;
        }
        var wanted = tick.WeaponDefIndex;
        if ((r.PrimaryWeapon != 0 || r.PistolWeapon != 0) &&
            GunName(wanted) is { } recorded && r.ModWeaponBases?.Contains(recorded) != true)
        {
            var replacement = Pistols.Contains(recorded) ? r.PistolWeapon : Primary(recorded) ? r.PrimaryWeapon : 0;
            if (replacement > 0) wanted = replacement;
        }
        if (_bc.BotActiveWeaponDef(slot) == wanted) { r.WrongWeapon = 0; return; }
        if (++r.WrongWeapon < WrongWeaponTicks) return;
        // a bought weapon reaches the bot's inventory some ticks after it was given: looked for every tick
        var ws = r.Bot!.PlayerPawn.Value?.WeaponServices;
        if (ws == null) return;
        CBasePlayerWeapon? weapon = null;
        foreach (var handle in ws.MyWeapons)
        {
            var item = handle.Value;
            if (item is not { IsValid: true } || item.AttributeManager.Item.ItemDefinitionIndex != wanted)
                continue;
            weapon = item;
            break;
        }
        if (r.WrongWeapon > WrongWeaponTicks + SelectTries) return;
        // the recording holds a gun the bot never got: a purchase without item_purchase or a weapon picked up
        // from the ground. Given once, as a purchase; the next ticks select it
        if (weapon == null)
        {
            if (r.Prepared?.GunGrants == null && r.WrongWeapon == WrongWeaponTicks && GunName(wanted) is { } name)
                Buy(r.Bot, name);
            return;
        }
        SelectItem(ws, weapon);
    }

    // item definition index -> gun (CsItem does not follow the indexes: its 9 is the bump mine)
    static readonly Dictionary<int, string> Guns = new()
    {
        [1] = "deagle", [2] = "elite", [3] = "fiveseven", [4] = "glock", [7] = "ak47", [8] = "aug", [9] = "awp",
        [10] = "famas", [11] = "g3sg1", [13] = "galilar", [14] = "m249", [16] = "m4a1", [17] = "mac10", [19] = "p90",
        [23] = "mp5sd", [24] = "ump45", [25] = "xm1014", [26] = "bizon", [27] = "mag7", [28] = "negev", [29] = "sawedoff",
        [30] = "tec9", [32] = "hkp2000", [33] = "mp7", [34] = "mp9", [35] = "nova", [36] = "p250", [38] = "scar20",
        [39] = "sg556", [40] = "ssg08", [60] = "m4a1_silencer", [61] = "usp_silencer", [63] = "cz75a", [64] = "revolver",
    };

    static string? GunName(int def) => Guns.TryGetValue(def, out var n) ? "weapon_" + n : null;

    static int ValidSlotReplacement(int def, bool pistol) => GunName(def) is { } name &&
        (pistol ? Pistols.Contains(name) : Primary(name)) ? def : 0;

    static string PlaybackWeapon(Replay r, string item) => PlaybackWeapon(item, r.PrimaryWeapon, r.PistolWeapon);

    static string PlaybackWeapon(string item, int primary, int pistol)
    {
        var (original, mod) = SplitItem(item);
        if (mod != null) return item;
        var def = Pistols.Contains(original) ? pistol : Primary(original) ? primary : 0;
        return GunName(def) ?? item;
    }

    // the purchases plus a purchase for every gun the recording takes in hand without having it (bought
    // without item_purchase, picked up), so it is given BuyLeadTicks early like a purchase
    static List<(int Tick, string Item)> WithMissingGuns(Recording rec)
    {
        // by class: a mod weapon ("weapon_negev:minigun") holds its base class's definition in the ticks, and the
        // plain gun must not be bought over it
        if (rec.GunGrants != null) return rec.Buys;
        var have = rec.Weapons.Select(w => SplitItem(w).Base).ToHashSet();
        var buys = rec.Buys.ToList();
        for (int i = 0, next = 0, last = -1; i < rec.Ticks.Length; i++)
        {
            for (; next < rec.Buys.Count && rec.Buys[next].Tick <= i; next++) have.Add(SplitItem(rec.Buys[next].Item).Base);
            var def = rec.Ticks[i].WeaponDefIndex;
            if (def == last) continue;
            last = def;
            if (GunName(def) is { } name && have.Add(name)) buys.Add((i, name));
        }
        return buys.OrderBy(b => b.Tick).ToList();
    }

    MemoryFunctionVoid<nint, nint, int>? _selectItem;

    void InitWeaponSelection()
    {
        try
        {
            // Resolve the signature during plugin load, before the first replay needs to switch weapons.
            _selectItem = new MemoryFunctionVoid<nint, nint, int>(SelectItemSignature());
        }
        catch (Exception e)
        {
            Logger.LogError("weapon switch during replay unavailable: {Error}", e.Message);
        }
    }

    void SelectItem(CPlayer_WeaponServices ws, CBasePlayerWeapon weapon)
    {
        try
        {
            _selectItem?.Invoke(ws.Handle, weapon.Handle, 0);
        }
        catch (Exception e)
        {
            _selectItem = null;   // a failed call must not repeat every tick
            Logger.LogError("weapon switch during replay unavailable: {Error}", e.Message);
        }
    }

    // "CCSPlayer_WeaponServices::SelectItem" from addons/BotController/gamedata.json
    static string SelectItemSignature()
    {
        var gamedata = Path.Combine(Server.GameDirectory, "csgo", "addons", "BotController", "gamedata.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(gamedata));
        return doc.RootElement.GetProperty("CCSPlayer_WeaponServices::SelectItem").GetProperty("signatures").GetProperty("windows").GetString()!;
    }

    // ---------------- purchases ----------------
    // Recorded from item_purchase while the player records; on replay the bot gets the item at the same
    // tick. A rifle or pistol replaces the one in its slot, as buying does (the old one is removed, not dropped).
    static readonly HashSet<string> Pistols = new()
    {
        "weapon_glock", "weapon_hkp2000", "weapon_usp_silencer", "weapon_p250", "weapon_fiveseven", "weapon_tec9",
        "weapon_cz75a", "weapon_deagle", "weapon_elite", "weapon_revolver",
    };

    static bool Primary(string w) => w.StartsWith("weapon_") && !Pistols.Contains(w) && !w.Contains("knife") && !w.Contains("bayonet")
        && w is not ("weapon_taser" or "weapon_c4" or "weapon_hegrenade" or "weapon_flashbang" or "weapon_smokegrenade"
            or "weapon_molotov" or "weapon_incgrenade" or "weapon_decoy");

    int _recStartTick;
    List<(int Tick, string Item)>? _recBuys;

    // endless money: 65535 is the game's ceiling, so the account is topped up after every purchase
    [GameEventHandler]
    public HookResult OnPurchaseRefill(EventItemPurchase ev, GameEventInfo info)
    {
        if (ev.Userid is { IsValid: true, IsBot: false } p)
            Server.NextFrame(() =>
            {
                if (p.IsValid && p.InGameMoneyServices is { } m)
                {
                    m.Account = 65535;
                    Utilities.SetStateChanged(p, "CCSPlayerController", "m_pInGameMoneyServices");
                }
            });
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnPurchase(EventItemPurchase ev, GameEventInfo info)
    {
        if (_recName == null || _recBuys == null || ev.Userid != _recPlayer) return HookResult.Continue;
        var item = ev.Weapon.StartsWith("weapon_") || ev.Weapon.StartsWith("item_") ? ev.Weapon : "weapon_" + ev.Weapon;
        // Inventory is authoritative for stock guns, including purchases that report only a shared class.
        if (_recGunGrants != null && IsTrackedGun(item)) return HookResult.Continue;
        _recBuys.Add((Server.TickCount - _recStartTick, item));
        Server.PrintToConsole($"[FM] recorded purchase '{ev.Weapon}' -> {item} at tick {_recBuys[^1].Tick}");
        return HookResult.Continue;
    }

    // fm_impacts 1: where every bullet lands, with the shooter's replay tick (checks that a replay spreads like the recording)
    bool _impacts;

    [ConsoleCommand("fm_impacts", "fm_impacts <0|1> - print where bullets land (debug)")]
    public void CmdImpacts(CCSPlayerController? caller, CommandInfo cmd) => _impacts = cmd.ArgByIndex(1) != "0";

    [GameEventHandler]
    public HookResult OnImpact(EventBulletImpact ev, GameEventInfo info)
    {
        if (!_impacts || ev.Userid is not { IsValid: true } p) return HookResult.Continue;
        var tick = _recName != null && p == _recPlayer ? Server.TickCount - _recStartTick : _bc?.IsReplaying(p.Slot) == true ? _bc.ReplayCursor(p.Slot) : -1;
        Server.PrintToConsole($"[FM] impact {p.PlayerName} tick={tick} at {ev.X:0.0} {ev.Y:0.0} {ev.Z:0.0}");
        return HookResult.Continue;
    }

    void Buy(CCSPlayerController bot, string item, Recording.GrantFinish? finish = null)
    {
        if (bot.PlayerPawn.Value?.WeaponServices is not { } ws) return;
        var (bas, sub) = SplitItem(item);
        // a mod weapon also replaces one of its own class (a grenade, the knife: the game keeps one of a class)
        bool Same(string held) => Primary(bas) ? Primary(held) : Pistols.Contains(bas) && Pistols.Contains(held)
            || sub != null && (held == bas || bas == "weapon_knife" && IsKnife(held));
        // removed at once: RemoveItemByDesignerName took 7 ticks, and meanwhile the new weapon lay on the
        // ground (hanging in the air in front of the bot, "[F] swap to AWP" for the player near it) until the
        // slot was free
        foreach (var held in ws.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true }
            && w.OwnerEntity.Value is { IsValid: true } && Same(w.DesignerName)).ToList())
            held!.Remove();
        // a mod one the next frame: removed things go only at its end, and a grenade of the same class given
        // in the same frame was refused (as in the Mod weapons menu)
        if (sub != null) { Server.NextFrame(() => { if (bot.IsValid) Hide(bot, GiveItem(bot, item)); }); return; }
        Hide(bot, GiveItem(bot, item), dressStock: IsTrackedGun(bas), finish: finish);
    }

    void Hide(CCSPlayerController bot, nint given, bool dressStock = false, Recording.GrantFinish? finish = null)
    {
        if (given == 0) return;
        // it still reaches the inventory a tick later: invisible until it is in the bot's weapons
        var weapon = new CBasePlayerWeapon(given);
        weapon.RenderMode = RenderMode_t.kRenderTransAlpha;
        weapon.Render = System.Drawing.Color.FromArgb(0, weapon.Render);
        Utilities.SetStateChanged(weapon, "CBaseModelEntity", "m_nRenderMode");
        Utilities.SetStateChanged(weapon, "CBaseModelEntity", "m_clrRender");
        _hiddenGiven.Add(new HiddenGiven(bot, weapon, Server.TickCount, dressStock, finish));
    }

    class HiddenGiven(CCSPlayerController bot, CBasePlayerWeapon weapon, int tick, bool dressStock, Recording.GrantFinish? finish)
    {
        public CCSPlayerController Bot = bot;
        public CBasePlayerWeapon Weapon = weapon;
        public int Tick = tick, Owned = -1;
        public bool DressStock = dressStock;
        public Recording.GrantFinish? Finish = finish;
    }

    readonly List<HiddenGiven> _hiddenGiven = new();
    // shown some ticks after it reached the bot: right away it still flashed for a frame where it was made
    const int HiddenGivenMaxTicks = 32, ShowGivenAfterTicks = 3;

    void ShowGiven()
    {
        _hiddenGiven.RemoveAll(h =>
        {
            if (!h.Weapon.IsValid) return true;
            if (h.Owned < 0 && h.Bot.IsValid && h.Bot.PlayerPawn.Value?.WeaponServices?.MyWeapons.Any(w => w.Value?.Handle == h.Weapon.Handle) == true)
            {
                h.Owned = Server.TickCount;
                if (h.DressStock)
                {
                    var def = h.Weapon.AttributeManager.Item.ItemDefinitionIndex;
                    var finish = h.Finish;
                    if (finish == null && SetOf(h.Bot) is { } set && set.Guns.TryGetValue(def, out var paint))
                        finish = new(paint, set.WearOf(def), set.StatOf(def));
                    if (def == 2 && finish is { Paint: > 0 } visible &&
                        h.Bot.PlayerPawn.Value is { IsValid: true, WeaponServices: { } ownedSlots } pawn &&
                        h.Weapon.OwnerEntity.Value?.Handle == pawn.Handle)
                    {
                        // Dual Berettas can cache their default client material while the grant is hidden.
                        // Replace it before making it visible, using the same refresh as timed skin
                        // changes. This is not a recorded grant/drop and leaves no old world item.
                        RefreshReplayGun(h.Bot, ownedSlots, h.Weapon, (visible.Paint, visible.Wear, visible.Stat));
                        return true;
                    }
                    DressOwnedReplayGrant(h.Bot, h.Weapon, finish);
                }
            }
            var ready = h.Owned >= 0 && Server.TickCount - h.Owned >= ShowGivenAfterTicks;
            if (!ready && Server.TickCount - h.Tick < HiddenGivenMaxTicks) return false;
            h.Weapon.RenderMode = RenderMode_t.kRenderNormal;
            h.Weapon.Render = System.Drawing.Color.FromArgb(255, h.Weapon.Render);
            Utilities.SetStateChanged(h.Weapon, "CBaseModelEntity", "m_nRenderMode");
            Utilities.SetStateChanged(h.Weapon, "CBaseModelEntity", "m_clrRender");
            return true;
        });
    }

    // ---------------- actions (shared by console commands and the menu) ----------------

    string PathOf(string name) => Path.Combine(MapDir, name + Ext);

    IEnumerable<string> Names() =>
        Directory.GetFiles(MapDir, "*" + Ext).OrderByDescending(File.GetCreationTimeUtc)   // newest first (a rename keeps the date)
            .Select(Path.GetFileNameWithoutExtension).OfType<string>();

    string NextName()
    {
        var names = Names().Concat(Directory.EnumerateFiles(MapDir, "*.fme").Select(Path.GetFileNameWithoutExtension))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var i = 1;
        while (names.Contains($"m{i}")) i++;
        return $"m{i}";
    }

    string StartRec(string name)
    {
        if (_bc == null) return "CS2-Bot-Controller is not installed";
        if (_recName != null) return $"already recording '{_recName}'";
        if (!StorageFiles.SafeName(name)) return "invalid movement name";
        if (_overwrite != name && (File.Exists(PathOf(name)) || File.Exists(EditsPathOf(name)))) return $"'{name}' already exists";
        var p = LocalHuman();
        var pawn = p?.PlayerPawn.Value;
        if (p == null || pawn == null || !p.PawnIsAlive) return "you must be alive";

        _recWeapons = new();
        _recStartingAmmo = new();
        foreach (var handle in pawn.WeaponServices!.MyWeapons)
        {
            if (handle.Value is not { IsValid: true } weapon) continue;
            var item = ItemOf(weapon);
            _recWeapons.Add(item);
            if (weapon.As<CCSWeaponBase>().VData is { MaxClip1: > 0 } && weapon.Clip1 >= 0)
                _recStartingAmmo[item] = new(weapon.Clip1, weapon.ReserveAmmo[0]);
        }
        (_recHealth, _recArmor) = (Math.Max(1, pawn.Health), pawn.ArmorValue);
        if (!_bc.SetReplayPawn(p.Slot, pawn.Handle) || !_bc.StartRecord(p.Slot)) return "recording did not start";
        _recName = name;
        _recStartTick = Server.TickCount;
        _recBuys = new();
        StartGunCapture(pawn);
        StartGunSkinCapture();
        _api?.RaiseRecording(name, true);
        _recPlayer = p;
        return $"recording '{name}'...";
    }

    sealed record UnwrittenMovement(string Name, string? RecoveryFile, Recording? InMemory);
    readonly Stack<UnwrittenMovement> _unwrittenMovements = new();

    string KeepUnwrittenMovement(string name, Recording rec)
    {
        try
        {
            var dir = Path.Combine(FakeDemoPaths.Recordings, "_pending");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{name}-{Guid.NewGuid():N}.fmr");
            StorageFiles.Write(file, rec.WriteTo, replace: false);
            _unwrittenMovements.Push(new(name, file, null));
            return $" Recovery: recordings/_pending/{Path.GetFileName(file)}. Use fm_savepending.";
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex))
        {
            _unwrittenMovements.Push(new(name, null, rec));
            return $" Kept in memory until the game closes; use fm_savepending. Recovery file failed: {ex.Message}";
        }
    }

    string SavePendingMovement(string? requested)
    {
        if (!_unwrittenMovements.TryPeek(out var queued)) return "no pending movement from this session";
        if (_recName != null || _take != null) return "stop the active recording first";
        var name = string.IsNullOrWhiteSpace(requested) ? NextName() : requested;
        if (!StorageFiles.SafeName(name)) return "invalid movement name";
        if (File.Exists(PathOf(name)) || File.Exists(EditsPathOf(name))) return $"'{name}' already exists";
        try
        {
            var rec = queued.InMemory ?? Recording.Load(queued.RecoveryFile!);
            StorageFiles.Write(PathOf(name), rec.WriteTo, replace: false);
            _unwrittenMovements.Pop();
            if (queued.RecoveryFile != null)
                try { File.Delete(queued.RecoveryFile); }
                catch (Exception ex) when (StorageFiles.IsFailure(ex)) { return $"saved pending '{queued.Name}' as '{name}'; recovery copy kept: {ex.Message}"; }
            return $"saved pending '{queued.Name}' as '{name}'";
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex))
        { return $"pending movement still not saved: {ex.Message}"; }
    }

    [ConsoleCommand("fm_savepending", "fm_savepending [name] - save the last failed movement as a new recording")]
    public void CmdSavePending(CCSPlayerController? caller, CommandInfo cmd) =>
        cmd.ReplyToCommand("[FM] " + SavePendingMovement(cmd.ArgCount > 1 ? cmd.ArgByIndex(1) : null));

    string StopRec()
    {
        if (_recName == null || _bc == null) return "not recording";
        var name = _recName;
        var player = _recPlayer!;
        var again = _overwrite == name;
        string message;
        Recording? captured = null, saved = null;
        try
        {
            _bc.StopRecord(player.Slot);
            var (ticks, subs, commands) = _bc.GetRecordedMotionExtended(player.Slot);
            var rec = captured = new Recording
            {
                Team = player.TeamNum, Weapons = _recWeapons ?? new(), Ticks = ticks, Subs = subs, Commands = commands,
                StartingAmmo = _recStartingAmmo ?? new(),
                GunDrops = _recGunDrops?.Where(g => g.Tick < ticks.Length).ToList(),
                GrantFinishes = _recGrantFinishes.Where(x => _recGunGrants![x.Key].Tick < ticks.Length).ToDictionary(),
                SkinChanges = _copySkins ? _recSkinChanges.Where(x => x.Tick < ticks.Length).ToList() : new(),
                Buys = _recBuys ?? new(), GunGrants = _recGunGrants?.Where(g => g.Tick < ticks.Length).ToList(), History = _bc.GetRecordedInputHistory(player.Slot), Health = _recHealth, Armor = _recArmor,
            };
            using var tx = new StorageFiles();
            tx.StageWrite(PathOf(name), rec.WriteTo, replace: again);
            if (again)
            {
                var e = EditsOf(name);
                (e.Dx, e.Dy, e.Dz, e.Yaw) = (0, 0, 0, 0);
                tx.StageText(EditsPathOf(name), e.Serialize());
            }
            tx.Commit();
            saved = rec;
            message = $"saved '{name}': {rec.Seconds:0.0} s" + (rec.Buys.Count > 0 ? $", {rec.Buys.Count} purchase(s)" : "");
            if (!again) message += RememberSkins(name);
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex) || ex is FormatException)
        {
            message = saved == null ? $"stopped; could not save '{name}': {ex.Message}"
                : $"saved '{name}'; could not save appearance: {ex.Message}";
            if (saved == null && captured != null) message += KeepUnwrittenMovement(name, captured);
        }
        finally
        {
            _recName = null;
            _recPlayer = null;
            _recBuys = null;
            ClearGunCapture();
            EndOverwrite();
            _api?.RaiseRecording(name, false);
        }
        if (saved != null)
        {
            if (again) Reload(name);
            else AutoBot(name, saved.Team);
        }
        return message;
    }

    // the health and armor the recording started with (an older recording: 100, none)
    static void SetHealth(CCSPlayerController bot, int health, int armor)
    {
        if (bot.PlayerPawn.Value is not { IsValid: true } pawn) return;
        pawn.Health = health;
        pawn.ArmorValue = armor;
        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_iHealth");
        Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_ArmorValue");
    }

    // Cancel (F7, the menu) or the player died: nothing is saved
    string CancelRec(string why)
    {
        if (_recName == null || _bc == null) return "not recording";
        var name = _recName;
        try { _bc.StopRecord(_recPlayer!.Slot); }
        finally
        {
            _recName = null;
            _recPlayer = null;
        ClearGunCapture();
            _recBuys = null;
            EndOverwrite();
            _api?.RaiseRecording(name, false);
        }
        return $"'{name}' {why}: not saved";
    }

    // re-recording a movement: its own bot is taken out of the run (it would play the old path) and back after
    string? _overwrite;
    Replay? _parked;
    int _recHealth = 100, _recArmor;

    void EndOverwrite()
    {
        if (_parked != null && _parked.Bot is { IsValid: true }) _replays.Add(_parked);
        (_overwrite, _parked) = (null, null);
    }

    void ReRecord(CCSPlayerController p, string name)
    {
        if (_recName != null || _take != null) { Say(p, "stop the recording first"); return; }
        _overwrite = name;
        _parked = _replays.FirstOrDefault(r => r.Name == name);
        if (_parked != null) _replays.Remove(_parked);
        var msg = _replays.Count > 0 ? RecordOver(name) : StartRec(name) + " H > 1 to save, F7 to cancel";
        if (_recName == null && _replays.Count == 0) EndOverwrite();   // did not start
        Say(p, $"re-recording '{name}' (its settings and skins stay): {msg}");
        if (_menu != null) CloseMenu(p);
    }

    // adds a bot of the team; the result arrives later through report. One at a time: two at once both
    // took the first new bot (the second movement then did not load on it)
    readonly Queue<Action> _assignQueue = new();
    bool _assigning;
    int _assignGeneration;
    Action? _cancelAssignSpawn;

    void CancelAssignments(bool removeSpawn = true)
    {
        ++_assignGeneration;
        _assignQueue.Clear();
        _assigning = false;
        var cancel = _cancelAssignSpawn;
        _cancelAssignSpawn = null;
        if (removeSpawn) cancel?.Invoke();
    }

    void Assign(string name, string team, Action<string> report, Action<RecordingEdits>? configure = null,
        bool equipOnAssign = false, bool persistModel = true, Action<bool>? completed = null)
    {
        var generation = _assignGeneration;
        var map = Server.MapName;
        var folder = _category;
        bool Current() => generation == _assignGeneration && map == Server.MapName && folder == _category;
        _assignQueue.Enqueue(() =>
        {
            bool reported = false;
            void Done(bool ok, string detail)
            {
                if (reported || !Current()) return;
                reported = true;
                try { report(detail); completed?.Invoke(ok); }
                catch (Exception ex) { Logger.LogWarning(ex, "Assignment result for {Movement}", name); }
                finally { if (Current()) { _cancelAssignSpawn = null; _assigning = false; NextAssign(); } }
            }
            void Guard(Action action)
            {
                if (!Current() || reported) return;
                try { action(); }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Could not assign {Movement}", name);
                    Done(false, $"could not assign '{name}': {ex.Message}");
                }
            }
            Guard(() => AssignNow(name, team, Done, Guard, configure, equipOnAssign, persistModel));
        });
        NextAssign();
    }

    void NextAssign()
    {
        if (_assigning || _assignQueue.Count == 0) return;
        _assigning = true;
        _assignQueue.Dequeue()();
    }

    const float BotJoinStep = 0.25f;
    const int BotJoinTries = 12;
    const int BotQuotaWrapped = 64;

    void AssignNow(string name, string team, Action<bool, string> report, Action<Action> guard,
        Action<RecordingEdits>? configure, bool equipOnAssign, bool persistModel)
    {
        if (team is not ("ct" or "t")) { report(false, "unknown bot team"); return; }
        if (!StorageFiles.SafeName(name) || !File.Exists(PathOf(name))) { report(false, $"no recording '{name}'"); return; }
        var rec = Recording.Load(PathOf(name));
        var target = team == "ct" ? 3 : 2;
        bool IsBot(CCSPlayerController p) => p is { IsValid: true, IsBot: true, IsHLTV: false };
        var before = FakeDemoPlayers.All().Where(IsBot).Select(p => p.EntityHandle.Raw).ToHashSet();
        Server.ExecuteCommand($"bot_join_after_player 0; bot_add_{team}; incrementvar bot_quota 0 64 -1");
        var spawned = FakeDemoPlayers.All().Where(p => IsBot(p) && p.TeamNum == target && !before.Contains(p.EntityHandle.Raw)).Take(2).ToArray();
        if (spawned.Length == 1)
        {
            // Only retire a bot actually observed during our command. A late ambiguous bot is not
            // safe to kick: it may belong to a different tool (even if it joined the same team).
            var handle = spawned[0].EntityHandle.Raw;
            var map = Server.MapName;
            _cancelAssignSpawn = () =>
            {
                if (map != Server.MapName) return;
                var bot = FakeDemoPlayers.All().FirstOrDefault(p => IsBot(p) && p.EntityHandle.Raw == handle);
                if (bot != null && !_replays.Any(x => x.Bot is { IsValid: true } owner && owner.EntityHandle.Raw == handle))
                    Kick([bot]);
            };
        }
        void Unwrap()
        {
            if ((CounterStrikeSharp.API.Modules.Cvars.ConVar.Find("bot_quota")?.GetPrimitiveValue<int>() ?? 0) >= BotQuotaWrapped)
                Server.ExecuteCommand($"bot_quota {before.Count + 1}");
        }
        Server.NextFrame(() => guard(Unwrap));
        void Look(int tries) => guard(() =>
        {
            Unwrap();
            var candidates = FakeDemoPlayers.All().Where(p => IsBot(p) && p.TeamNum == target && !before.Contains(p.EntityHandle.Raw)).Take(2).ToArray();
            if (candidates.Length == 0 && tries > 1) { AddTimer(BotJoinStep, () => Look(tries - 1)); return; }
            if (candidates.Length != 1)
            {
                if (candidates.Length == 0) Server.ExecuteCommand($"bot_quota {FakeDemoPlayers.All().Count(IsBot)}");
                report(false, candidates.Length == 0 ? $"no new {team.ToUpperInvariant()} bot" : "multiple new bots on the requested team; assignment was not guessed");
                return;
            }
            var bot = candidates[0];
            try
            {
                if (!File.Exists(PathOf(name))) throw new IOException("recording no longer exists");
                var edits = EditsOf(name);
                var oldModel = edits.Model;
                configure?.Invoke(edits);
                _bc?.Lock(bot.Slot, LockKind.All);
                if (persistModel && oldModel != edits.Model) edits.Save(EditsPathOf(name));
                var old = _replays.Where(x => x.Name == name && x.Bot is { IsValid: true } && x.Bot.EntityHandle.Raw != bot.EntityHandle.Raw)
                    .Select(x => x.Bot!).ToList();
                if (old.Count > 0) Kick(old);
                _replays.RemoveAll(x => x.Name == name);
                var replay = new Replay { Name = name, Rec = rec, Edits = edits, Bot = bot };
                _replays.Add(replay);
                ApplyBotDisplayName(replay);
                if (equipOnAssign) PrepareAutoBotLoadout(replay);
            }
            catch
            {
                if (!_replays.Any(x => x.Bot is { IsValid: true } b && b.EntityHandle.Raw == bot.EntityHandle.Raw)) Kick([bot]);
                throw;
            }
            report(true, $"{bot.PlayerName} ({team.ToUpperInvariant()}) plays '{name}'");
        });
        AddTimer(BotJoinStep, () => Look(BotJoinTries));
    }

    // Respawn every assigned bot, then (all bots in the same steps): model, weapons, replay start.
    // Weapons go on after the model has settled: given in the respawn tick, holstered weapons sat
    // wrong on a T bot playing a CT recording until it dropped and picked them up again.
    const float ModelDelay = 0.2f, WeaponsDelay = 0.35f, StartDelay = 0.5f;
    // At most eight groups (one bot each up to eight, two each for sixteen).
    const int SetupTicks = 8;
    const float TickSeconds = 1 / 64f;

    // ---------------- playing: once or in a loop ----------------
    // A setting of the start, not of a movement: in a loop every bot starts again together, after the
    // last active movement has ended or its bot has died, and LoopPause has passed. Takes and recording
    // over the bots always run once (Go). Kept in Documents\FakeDemo\bots.txt.
    const float LoopPause = 1f;
    bool _loop;
    int _loopGen;        // a newer start / stop cancels the pending restart
    sealed record LoopRound(int Generation, Replay[] Bots, bool Preview);
    LoopRound? _loopRound;
    bool _looping;       // between two passes the bots stand, but playing is still on
    bool _starting;      // Go was called, the replays start after StartDelay
    readonly HashSet<int> _botsPreparingModels = new();

    string BotsPrefsPath => Path.Combine(FakeDemoPaths.Root, "bots.txt");

    void LoadBotsPrefs()
    {
        try { _loop = File.ReadAllText(BotsPrefsPath).Trim() == "loop"; }
        catch (Exception) { /* no file: once */ }
    }

    void SetLoop(bool loop)
    {
        _loop = loop;
        Directory.CreateDirectory(FakeDemoPaths.Root);
        File.WriteAllText(BotsPrefsPath, loop ? "loop" : "once");
    }

    static int PlaybackLead(IEnumerable<Replay> replays) => replays
        .Where(r => r.Bot is { IsValid: true }).Select(r => Math.Max(0, r.Edits.OffsetTicks)).DefaultIfEmpty(0).Min();

    string Play(Action? onStarted = null) => PlayRound(onStarted, preview: false);

    string PlayRound(Action? onStarted, bool preview)
    {
        if (_bc == null) return "CS2-Bot-Controller is not installed";
        var msg = Go(onStarted);
        if ((!_loop && !preview) || _replays.Count == 0) return msg;
        _loopRound = new(_loopGen, _replays.ToArray(), preview);
        _looping = true;
        return msg + ", in a loop";
    }

    void CheckLoopEnd()
    {
        if (_loopRound is not { } round || _starting) return;
        if (round.Generation != _loopGen || (!round.Preview && !_loop))
        { _loopRound = null; _looping = false; return; }
        if (round.Bots.Any(r => r.Bot is { IsValid: true } && (r.Running || r.WaitingToStart))) return;
        _loopRound = null;
        if (round.Bots.Any(r => (!r.Ended && !r.DiedThisPass) || r.Bot is not { IsValid: true } || !_replays.Contains(r)))
        {
            _looping = false;
            Server.PrintToConsole("[FM] loop stopped: a bot was removed or its replay failed");
            if (round.Preview) _api?.RaiseBotsStopped();
            return;
        }
        AddTimer(LoopPause, () =>
        {
            if (round.Generation != _loopGen) return;
            if (!round.Preview && !_loop) { _looping = false; return; }
            var p = LocalHuman();
            PlayRound(p == null ? null : () => Reshow(p, "FakeMimic", MainMenu), round.Preview);
        });
    }

    // A take refers to the current map's folder and a precise set of actors. Preview never changes the
    // normal Once/Loop preference, and applying a captured model never rewrites the movement's FME.
    string PlaySetup(string folder, IReadOnlyList<TakeBot> bots, Action? started)
    {
        if (_bc == null) return "CS2-Bot-Controller is not installed";
        if (_recName != null || _take != null) return "stop the recording before previewing";
        if (!StorageFiles.SafeName(folder) || bots.Count == 0 || bots.Any(b => b.Team is not (2 or 3) ||
                !StorageFiles.SafeName(b.Recording) ||
                !File.Exists(Path.Combine(MapRoot, folder, b.Recording + Ext))) ||
            bots.Select(b => b.Recording).Distinct(StringComparer.OrdinalIgnoreCase).Count() != bots.Count)
            return "preview unavailable: the take's movement setup is incomplete";

        var now = _replays.Where(r => r.Bot is { IsValid: true }).Select(r => (r.Name, (int)r.Bot!.TeamNum, WornModel(r)))
            .OrderBy(x => x.Item1, StringComparer.OrdinalIgnoreCase);
        var wanted = bots.Select(b => (b.Recording, b.Team, b.Model)).OrderBy(x => x.Recording, StringComparer.OrdinalIgnoreCase);
        if (folder == _category && now.SequenceEqual(wanted))
            return PlayRound(started, preview: true);

        // Cancel before changing folders. Do not remove ordinary game bots belonging to another tool.
        Clear();
        if (folder != _category) SetFolder(folder);
        var gen = _loopGen;
        _looping = true; // allow Halt even while the preview is waiting for its bots
        void Next(int i)
        {
            if (gen != _loopGen) return;
            if (i == bots.Count) { PlayRound(started, preview: true); return; }
            var actor = bots[i];
            Assign(actor.Recording, actor.Team == 3 ? "ct" : "t",
                text => Server.PrintToConsole("[FM] preview: " + text),
                edits => edits.Model = actor.Model, persistModel: false, completed: ok =>
                {
                    if (gen != _loopGen) return;
                    if (ok) AddTimer(0.3f, () => Next(i + 1));
                    else Clear();
                });
        }
        AddTimer(0.5f, () => Next(0));
        return $"setting up {bots.Count} bot(s) of this demo, then they play it in a loop";
    }

    string Go(Action? onStarted = null)
    {
        if (_bc == null) return "CS2-Bot-Controller is not installed";
        var gen = ++_loopGen;
        _loopRound = null;
        _looping = false;
        _starting = true;
        _replays.RemoveAll(r => r.Bot is not { IsValid: true });
        _botsPreparingModels.Clear();
        ClearPaths();
        PerfSpikes.Time("fm", "start: clear map", ClearMap);   // the map as it was before the last run
        var bc = _bc;
        var replays = _replays.ToArray();
        var lead = PlaybackLead(replays);
        foreach (var r in replays)
        {
            r.StartOffset = Math.Max(0, r.Edits.OffsetTicks) - lead;
            r.PrimaryWeapon = ValidSlotReplacement(r.Edits.PrimaryReplacement, pistol: false);
            r.PistolWeapon = ValidSlotReplacement(r.Edits.PistolReplacement, pistol: true);
            r.ModWeaponBases = (r.PrimaryWeapon != 0 || r.PistolWeapon != 0)
                ? r.Rec.Weapons.Concat(r.Rec.Buys.Select(b => b.Item)).Select(SplitItem)
                    .Where(w => w.Sub != null).Select(w => w.Base).ToHashSet(StringComparer.Ordinal)
                : null;
            var slot = r.Bot!.Slot;
            _botsPreparingModels.Add(slot);
            bc.StopReplay(slot);
            bc.Lock(slot, LockKind.All);
            r.Running = r.WaitingToStart = r.Ended = r.DiedThisPass = false;
            r.Prepared = null;
            (r.PausedAt, r.BrakeTo) = (-1, -1);
        }
        // A take starts recording next frame and must already have all its pawns.
        // For normal playback keep the reset, each spawn and the final start on separate ticks.
        var batch = Math.Max(1, (replays.Length + SetupTicks - 1) / SetupTicks);
        for (int i = 0; i < replays.Length; i += batch)
        {
            var group = replays[i..Math.Min(i + batch, replays.Length)];
            int step = i / batch;
            void RespawnGroup()
            {
                if (gen != _loopGen) return;
                PerfSpikes.Time("fm", "start: respawn bots", () =>
                {
                    foreach (var r in group)
                    {
                        if (r.Bot is not { IsValid: true } bot) continue;
                        bot.Respawn();
                        r.DiedThisPass = false; // ignore deaths of the previous pawn during staggered setup
                        bc.Lock(bot.Slot, LockKind.All);
                    }
                });
            }
            if (_take != null) RespawnGroup();
            else AddTimer((step + 2) * TickSeconds, RespawnGroup);
            // Load each group's data after its model settles. Only StartReplay must be simultaneous.
            AddTimer(ModelDelay + (step + 1) * TickSeconds, () =>
            {
                if (gen != _loopGen) return;
                foreach (var r in group) LoadBotReplay(bc, r);
            });
            AddTimer(WeaponsDelay + step * TickSeconds, () =>
            {
                if (gen == _loopGen) PerfSpikes.Time("fm", "start: weapons", () => EquipBots(group));
            });
        }
        AddTimer(ModelDelay, () =>
        {
            if (gen != _loopGen) return;
            try
            {
                PerfSpikes.Time("fm", "start: models and skins", () =>
                {
                    foreach (var r in replays) { ApplyModel(r.Bot!, r.Edits); ApplySkins(r.Bot!, r.Edits); }
                });
            }
            finally { _botsPreparingModels.Clear(); }
        });
        AddTimer(StartDelay, () =>
        {
            if (gen != _loopGen) return;
            _starting = false;
            foreach (var r in replays)
            {
                if (r.DiedThisPass || r.Prepared == null || r.Bot is not { IsValid: true, PawnIsAlive: true } bot ||
                    bot.PlayerPawn.Value is not { IsValid: true } pawn) continue;
                // the weapons were given a moment ago and are still being drawn: a shot in the first second was lost
                foreach (var h in pawn.WeaponServices?.MyWeapons.ToList() ?? new())
                {
                    if (h.Value is not { IsValid: true } w) continue;
                    w.NextPrimaryAttackTick = Server.TickCount;
                    w.NextSecondaryAttackTick = Server.TickCount;
                    Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_nNextPrimaryAttackTick");
                    Utilities.SetStateChanged(w, "CBasePlayerWeapon", "m_nNextSecondaryAttackTick");
                }
                // a later start keeps the bot frozen at its spawn until its time comes
                void Start()
                {
                    if (gen != _loopGen) return;
                    r.WaitingToStart = false;
                    if (r.DiedThisPass || bot is not { IsValid: true, PawnIsAlive: true } || !_replays.Contains(r)) return;
                    _bc.Unlock(bot.Slot, LockKind.All);
                    r.Running = _bc.StartReplay(bot.Slot);
                    if (!r.Running)
                    {
                        _bc.Lock(bot.Slot, LockKind.All);
                        Server.PrintToConsole($"[FM] replay '{r.Name}' did not start on {bot.PlayerName}");
                    }
                }
                if (r.StartOffset > 0)
                {
                    r.WaitingToStart = true;
                    AddTimer(r.StartOffset / (float)TicksPerSecond, Start);
                }
                else Start();
            }
            onStarted?.Invoke();
        });
        return $"go: {_replays.Count} replays";
    }

    static void LoadBotReplay(IBotControllerApi bc, Replay r)
    {
        if (r.Bot is not { IsValid: true } bot || bot.PlayerPawn.Value is not { } pawn) return;
        var rec = Prepare(r.Rec, r.Edits);
        r.Buys = WithMissingGuns(rec);
        if (!bc.SetReplayPawn(bot.Slot, pawn.Handle))
        {
            Server.PrintToConsole($"[FM] replay '{r.Name}' did not load on {bot.PlayerName}");
            return;
        }
        // Fall back to playback without history for recordings from another controller build.
        var load = System.Diagnostics.Stopwatch.StartNew();
        var withHistory = rec.History.Length > 0 && bc.LoadReplay(bot.Slot, rec.Ticks, rec.Subs, rec.Commands, rec.History);
        var loaded = withHistory || bc.LoadReplay(bot.Slot, rec.Ticks, rec.Subs, rec.Commands);
        PerfSpikes.Note("fm", $"start: load replay '{r.Name}' ({rec.Ticks.Length} ticks)", load.Elapsed.TotalMilliseconds);
        if (!loaded)
        {
            Server.PrintToConsole($"[FM] replay '{r.Name}' did not load on {bot.PlayerName}");
            return;
        }
        if (rec.History.Length > 0 && !withHistory) Server.PrintToConsole($"[FM] '{r.Name}': input history not taken");
        (r.WrongWeapon, r.NextBuy, r.NextGunGrant, r.Ended, r.Length) = (0, 0, 0, false, rec.Ticks.Length);
        r.NextGunDrop = 0;
        (r.Prepared, r.Map) = (rec, null);
        r.NextSkinChange = 0;
    }

    void EquipBots(Replay[] group)
    {
        foreach (var r in group)
        {
            if (r.Bot is not { IsValid: true } bot) continue;
            EquipRecordedLoadout(r, bot);
            SetHealth(bot, r.Rec.Health, r.Rec.Armor);
        }
    }

    void EquipRecordedLoadout(Replay r, CCSPlayerController bot)
    {
        bot.RemoveWeapons();
        foreach (var item in r.Rec.Weapons)
        {
            var replacement = PlaybackWeapon(r, item);
            var handle = GiveItem(bot, replacement);
            if (handle == 0 || !r.Rec.StartingAmmo.TryGetValue(item, out var ammo)) continue;
            var weapon = new CBasePlayerWeapon(handle);
            if (!weapon.IsValid) continue;
            var clipLimit = weapon.As<CCSWeaponBase>().VData?.MaxClip1 ?? ammo.Clip;
            weapon.Clip1 = replacement == item || clipLimit <= 0 ? ammo.Clip : Math.Min(ammo.Clip, clipLimit);
            weapon.ReserveAmmo[0] = ammo.Reserve;
            Utilities.SetStateChanged(weapon, "CBasePlayerWeapon", "m_iClip1");
            Utilities.SetStateChanged(weapon, "CBasePlayerWeapon", "m_pReserveAmmo");
        }
    }

    string Halt()
    {
        CancelAssignments();
        _loopGen++;
        _loopRound = null;
        _starting = false;
        _botsPreparingModels.Clear();
        _looping = false;
        foreach (var r in _replays.Where(r => r.Bot is { IsValid: true }))
        {
            _bc?.StopReplay(r.Bot!.Slot);
            _bc?.Lock(r.Bot!.Slot, LockKind.All);
            r.Running = r.WaitingToStart = false;
            (r.PausedAt, r.BrakeTo) = (-1, -1);
        }
        _api?.RaiseBotsStopped();
        return "replays stopped";
    }

    string Clear()
    {
        Halt();
        // their bots go too
        var bots = _replays.Where(r => r.Bot is { IsValid: true }).Select(r => r.Bot!).ToList();
        Kick(bots);
        _replays.Clear();
        return bots.Count > 0 ? $"assignments cleared, {bots.Count} bot(s) removed" : "assignments cleared";
    }

    string Delete(string name)
    {
        if (!File.Exists(PathOf(name))) return $"no recording '{name}'";
        using (var tx = new StorageFiles())
        {
            tx.StageRemove(PathOf(name));
            if (File.Exists(EditsPathOf(name))) tx.StageRemove(EditsPathOf(name));
            tx.Commit();
        }
        // the bot that played it goes too
        var bots = _replays.Where(r => r.Name == name && r.Bot is { IsValid: true }).Select(r => r.Bot!).ToList();
        _replays.RemoveAll(r => r.Name == name);
        Kick(bots);
        return $"deleted '{name}'" + (bots.Count > 0 ? " and its bot" : "");
    }

    // bot_kick "<name>" skipped some bots without a word, and kickid lowers bot_quota only sometimes (the
    // game then adds a new bot in the kicked one's place): kickid, then the quota set to the bots that stay
    void Kick(List<CCSPlayerController> bots)
    {
        if (bots.Count == 0) return;
        foreach (var b in bots) _bc?.StopReplay(b.Slot);
        var kicked = bots.Select(b => b.Slot).ToHashSet();
        var stay = FakeDemoPlayers.All().Count(p => p is { IsValid: true, IsBot: true, IsHLTV: false } && !kicked.Contains(p.Slot));
        Server.ExecuteCommand(string.Join("; ", bots.Select(b => $"kickid {b.UserId}")) + $"; bot_quota {stay}");
    }

    string Rename(string from, string to)
    {
        Rename(from, to, out var message);
        return message;
    }

    bool Rename(string from, string to, out string message)
    {
        if (!File.Exists(PathOf(from))) { message = $"no recording '{from}'"; return false; }
        if (!StorageFiles.SafeName(to)) { message = "invalid movement name"; return false; }
        if (File.Exists(PathOf(to)) || File.Exists(EditsPathOf(to))) { message = $"'{to}' already exists"; return false; }
        using (var tx = new StorageFiles())
        {
            tx.StageMove(PathOf(from), PathOf(to));
            if (File.Exists(EditsPathOf(from))) tx.StageMove(EditsPathOf(from), EditsPathOf(to));
            tx.Commit();
        }
        foreach (var r in _replays.Where(r => r.Name == from))
        {
            r.Name = to;
            ApplyBotDisplayName(r);
        }
        message = $"renamed to '{to}'";
        return true;
    }

    static string CleanBotName(string text)
    {
        string safe = new string(text.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        if (safe.Length > 31) safe = safe[..31];
        while (System.Text.Encoding.UTF8.GetByteCount(safe) > 31) safe = safe[..^1];
        return safe.TrimEnd();
    }

    static void ApplyBotDisplayName(Replay replay)
    {
        if (replay.Bot is not { IsValid: true, IsBot: true } bot) return;
        var name = CleanBotName(replay.Edits.BotName);
        if (name.Length == 0) name = CleanBotName(replay.Name);
        if (name.Length == 0 || bot.PlayerName == name) return;
        bot.PlayerName = name;
        Utilities.SetStateChanged(bot, "CBasePlayerController", "m_iszPlayerName");
    }

    void ChangeMovementBotName(CCSPlayerController p, string name, string text)
    {
        var path = PathOf(name);
        if (!File.Exists(path)) { Say(p, $"no recording '{name}'"); MainMenu(p); return; }
        var e = EditsOf(name);
        e.BotName = CleanBotName(text);
        e.Save(EditsPathOf(name));
        foreach (var replay in _replays.Where(r => r.Name == name))
        {
            replay.Edits.BotName = e.BotName;
            ApplyBotDisplayName(replay);
        }
        Say(p, e.BotName.Length == 0 ? $"bot uses movement name '{name}'" : $"bot name: {e.BotName}");
        MainMenu(p);
    }

    string Describe(string name)
    {
        var r = _replays.FirstOrDefault(x => x.Name == name);
        return r?.Bot is { IsValid: true } b ? $"{name} -> {b.PlayerName}" : name;
    }

    // ---------------- menu (H) ----------------
    // Valve custom HUD (custom_hud_layout, Aug 2026): panorama/layout/custom_game/fm_menu.vxml
    // (source in src/hud_source, compiled with Workshop Tools, installed by plugins_on.ps1).
    // While the menu is open the player gets a mouse cursor and clicks arrive in OnCustomHudClicked.
    // Digits work too: fd_user.cfg binds 1-9 to aliases fm_d1..fm_d9, which the plugin points to
    // fm_k1..fm_k9 while the menu is open and back to slot1..slot9 after (on a listen server the
    // plugin and the client share one console).

    // the entity takes the source name (.xml); ".vxml" is rejected as an invalid resource name
    // fm_hud_file switches it for layout development (a new file name is never a cached one)
    static string HudLayout = "panorama/layout/custom_game/fm_menu.xml";

    // Accent: salmon row (stop, delete); the rest as in ApiMenuItem
    record MenuItem(string Text, Action<CCSPlayerController> Pick, bool Accent = false)
    {
        public string? Picture { get; init; }
        public string[]? Pictures { get; init; }
        public object? Look { get; init; }
        public string? Bind { get; init; }
        public string? Movement { get; init; } // inline team buttons in the overlay; digits still open details
        public Action<CCSPlayerController>? FolderDelete { get; init; }
        public ApiRowKind Kind { get; init; }
        public bool Nested { get; init; }
        public bool Divider { get; init; }
        public bool On { get; init; }
        public string? Value { get; init; }
        public IReadOnlyList<string>? Options { get; init; }
        public IReadOnlyList<(int A, int B)>? Swatches { get; init; }
        public IReadOnlyList<ApiCard>? Cards { get; init; }
        public ApiTone Tone { get; init; }
        public bool Faded { get; init; }
        public int Selected { get; init; }
        public Action<CCSPlayerController, int>? Choose { get; init; }
        public int Count => Kind switch
        {
            ApiRowKind.Choice or ApiRowKind.Stars => Options?.Count ?? 0,
            ApiRowKind.Colors => Swatches?.Count ?? 0,
            ApiRowKind.Cards => Cards?.Count ?? 0,
            _ => 0,
        };
    }
    // Close (9) on the main menu, "← Back" when Back is set
    record Menu(string Title, List<MenuItem> Items, bool Main = false, Action<CCSPlayerController>? Back = null, string? Module = null)
    {
        public string View { get; init; } = "";
        public List<MenuItem>? Desktop { get; init; }
        public string[]? Names { get; init; }
        public int Revision { get; init; }
        public ApiContextDialog? Dialog { get; init; }
    }
    int _revision;
    Menu? _companion;
    bool _mainHidden;
    string? _openingModule;

    const int RowOptions = 5;   // segments (stars) per row in the layout
    const int RowSwatches = 5;  // colour swatches per row
    const int RowCards = 4;     // portrait cards per row

    Menu? _menu;
    CCSCustomHudLayout? _hud;
    bool _swapB;
    Action<CCSPlayerController, string>? _awaitText;   // next chat line goes here (names)

    int _noticeMode; // 0: WebView2, 1: chat, 2: silent. Keep HUD fallback when overlay disconnects.
    void Say(CCSPlayerController p, string msg)
    {
        if (!Overlay || _noticeMode == 1) p.PrintToChat($" {ChatColors.Green}[FM]{ChatColors.Default} {msg}");
        else if (_noticeMode == 0) EmitNotice(Plain(msg));
    }

    void EmitNotice(string notice) => EmitRaw(System.Text.Json.JsonSerializer.Serialize(new
    {
        notice,
        recording = _recName != null || _take != null,
        recordingName = _recName,
    }));

    void SetDigits(bool menu)
    {
        var cmds = Enumerable.Range(1, 9).Select(i => $"alias fm_d{i} {(menu ? "fm_k" : "slot")}{i}");
        Server.ExecuteCommand(string.Join("; ", cmds));
    }

    // one HUD entity per map, created on first use
    CCSCustomHudLayout? Hud()
    {
        if (_hud is { IsValid: true }) return _hud;
        _hud = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
        if (_hud == null) return null;
        foreach (var k in _applied.Keys.ToList())
        {
            if (k[0] is 'w' or 'c') _applied.Remove(k);   // swatch colours, portraits: none in a new layout
            else _applied[k] = k switch { "posx" => "X100", "posy" => "Y100", "poss" => "S0", _ => "V0" };
        }
        _cls.Clear();
        var kv = new CEntityKeyValues();
        kv.SetString("layout", HudLayout);
        _hud.DispatchSpawn(kv);
        return _hud;
    }

    static string Plain(string text) => System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");

    void Show(CCSPlayerController p, Menu m)
    {
        m = m with { Revision = ++_revision };
        if (m.Module == null && !m.Main && (_openingModule ?? _pickedMenu?.Module) is { } module)
            m = m with { Module = module };
        if (m.Module == null || !Overlay) { _companion = null; _mainHidden = false; }
        // the same screen shown again from one of its rows (a switch flipped): no entrance
        var update = _picking != null && _picking == m.Title && !_settingsOpen;
        _menu = m;
        SetDigits(true);
        var hud = Hud();
        if (hud == null) { Say(p, "custom HUD could not be created"); return; }
        hud.SetDialogVariableString("menu", "title", Plain(m.Title));
        for (var i = 1; i <= 9; i++)
        {
            var item = i < 9 && i <= m.Items.Count ? m.Items[i - 1] : null;
            // digits are drawn as key hints by the layout, so the text has no number
            var text = i == 9 ? (m.Main ? "Close" : m.Back != null ? "← Back" : "") : item != null ? Plain(item.Text) : "";
            hud.SetDialogVariableString("menu", $"t{i}", text);
            Cls(hud, $"b{i}", "Empty", text.Length == 0);
            Cls(hud, $"b{i}", "Accent", item?.Accent == true);
            if (i == 9) continue;
            var kind = item?.Kind ?? ApiRowKind.Button;
            Cls(hud, $"r{i}", "Tog", kind is ApiRowKind.Toggle or ApiRowKind.BigToggle);
            Cls(hud, $"r{i}", "Big", kind is ApiRowKind.BigToggle or ApiRowKind.Primary);
            Cls(hud, $"r{i}", "Prim", kind == ApiRowKind.Primary);
            Cls(hud, $"r{i}", "On", item?.On == true);
            Cls(hud, $"r{i}", "Seg", kind is ApiRowKind.Choice or ApiRowKind.Stars);
            Cls(hud, $"r{i}", "Stars", kind == ApiRowKind.Stars);
            Cls(hud, $"r{i}", "Pal", kind == ApiRowKind.Colors);
            Cls(hud, $"r{i}", "Crd", kind == ApiRowKind.Cards);
            Cls(hud, $"r{i}", "Info", kind == ApiRowKind.Info);
            Cls(hud, $"r{i}", "Faded", item?.Faded == true);
            foreach (var tone in new[] { ApiTone.Good, ApiTone.Ok, ApiTone.Bad, ApiTone.Gold })
                Cls(hud, $"r{i}", $"T{tone}", item?.Tone == tone);
            for (var k = 0; k < RowCards; k++)
            {
                var card = kind == ApiRowKind.Cards && item!.Cards != null && k < item.Cards.Count ? item.Cards[k] : null;
                Cls(hud, $"c{i}_{k}", "Empty", card == null);
                if (card == null) continue;
                Cls(hud, $"c{i}_{k}", "Sel", item!.Selected == k);
                Cls(hud, $"c{i}_{k}", "CT", card.Team == 3);
                hud.SetDialogVariableString("menu", $"cn{i}_{k}", card.Title);
                hud.SetDialogVariableString("menu", $"cs{i}_{k}", card.Subtitle);
                SetOnly(hud, $"c{i}_{k}p", "P_" + Portrait(card.Model, card.Team));
            }
            bool NestedAt(int n) => n >= 1 && n <= Math.Min(8, m.Items.Count) && m.Items[n - 1].Nested;
            var nested = NestedAt(i);
            Cls(hud, $"r{i}", "Sub", nested);
            Cls(hud, $"r{i}", "SubFirst", nested && !NestedAt(i - 1));
            Cls(hud, $"r{i}", "SubLast", nested && !NestedAt(i + 1));
            Cls(hud, $"r{i}", "Divider", item?.Divider == true);
            hud.SetDialogVariableString("menu", $"val{i}", item?.Value ?? "");
            Cls(hud, $"r{i}", "HasVal", !string.IsNullOrEmpty(item?.Value));
            for (var k = 0; k < RowOptions; k++)
            {
                var used = item != null && k < item.Count;
                var segs = kind is ApiRowKind.Choice or ApiRowKind.Stars;
                if (segs) hud.SetDialogVariableString("menu", $"o{i}_{k}", used ? item!.Options![k] : "");
                Cls(hud, $"o{i}_{k}", "Empty", !used || !segs);
                Cls(hud, $"o{i}_{k}", "Sel", used && kind == ApiRowKind.Choice && item!.Selected == k);
                Cls(hud, $"o{i}_{k}", "Lit", used && kind == ApiRowKind.Stars && k <= item!.Selected);
                if (k >= RowSwatches) continue;
                Cls(hud, $"w{i}_{k}", "Empty", !used || kind != ApiRowKind.Colors);
                Cls(hud, $"w{i}_{k}", "Sel", used && item!.Selected == k);
                if (used && kind == ApiRowKind.Colors)
                {
                    SetOnly(hud, $"w{i}_{k}a", $"C{item!.Swatches![k].A}");
                    SetOnly(hud, $"w{i}_{k}b", $"C{item.Swatches[k].B}");
                }
            }
        }
        ApplyMenuPrefs(hud);
        if (!update) Swap(hud);   // replay the rows' entrance: opening and switching look the same
        _settingsOpen = false;
        hud.SetHasClass("menu", "Settings", false);
        _inOverlay = Overlay;
        hud.SetHasClass("menu", "Hidden", _inOverlay);
        StartCapture(p);   // with the overlay too: the game frees the cursor
        if (_inOverlay)
        {
            if (m.Module != null && _companion == null && !_mainHidden)
            {
                _companion = _pickedMenu is { Main: true } ? _pickedMenu : BuildMainMenu();
                Emit(_companion, companion: true);
            }
            Emit(m);
        }
    }

    // ---------------- overlay ----------------
    // The menu is drawn by FakeDemoOverlay.exe, a window over the game that the launcher starts, instead of
    // the HUD. Each screen goes to the console as JSON in chunks ("FMUI+ part" ... "FMUI. last part"), which
    // the overlay reads over netcon; its clicks come back as the same fm_click / fm_k commands.
    // The overlay sends fm_overlay 1 every few seconds; without it for OverlayTimeout the menu goes back
    // into the HUD (the window was closed or crashed: an open menu would have been invisible).
    bool _overlayWanted, _inOverlay;
    long _overlaySeen = -1;
    const int OverlayTimeoutMs = 10000;
    const int ChunkLength = 400;

    bool Overlay => _overlayWanted && _overlaySeen >= 0 && Environment.TickCount64 - _overlaySeen < OverlayTimeoutMs;

    // every tick: an open menu shown in a window that stopped answering comes back in the HUD
    void CheckOverlay()
    {
        if (!_inOverlay || Overlay) return;
        _inOverlay = false;
        if (_menu != null && LocalHuman() is { } p) Show(p, _menu);
    }

    void Emit(Menu m, bool companion = false) => EmitRaw(SerializeOverlayPayload(m, companion));

    void PrimeOverlayPayload()
    {
        try
        {
            // The same JSON contract as a real menu, but this fixture contains no engine
            // objects, recording names, input hooks, filesystem work or network writes.
            var sample = new Menu("", new()
            {
                new MenuItem("", _ => { }) { Kind = ApiRowKind.Choice, Options = new[] { "" },
                    Pictures = new[] { "" }, Swatches = new[] { (0, 0) }, Cards = new[] { new ApiCard("", 0, "", "") } },
            });
            _ = SerializeOverlayPayload(sample, companion: false, prime: true);
        }
        catch (Exception ex) { Logger.LogDebug(ex, "overlay serializer prewarm unavailable"); }
    }

    string SerializeOverlayPayload(Menu m, bool companion, bool prime = false)
    {
        var (x, y) = prime ? (0, 0) : m.Module == null ? (_menuX, _menuY) : _modulePositions.GetValueOrDefault(m.Module, (-1, -1));
        return System.Text.Json.JsonSerializer.Serialize(new
        {
            title = Plain(m.Title),
            dialog = !prime && !companion ? m.Dialog : null,
            module = m.Module, companion, view = m.View, revision = m.Revision,
            scene = prime ? new object[] { new { name = "", team = 0, offset = 0, die = false, duration = 0,
                equipment = new List<string>(), cursor = (int?)0, model = "", portrait = "" } } : m.Names?.Select(SceneRow),
            folder = !prime && m.Main ? _category : null,
            loop = !prime && _loop, map = prime ? "" : Server.MapName, recording = !prime && (_recName != null || _take != null),
            recordingName = prime ? null : _recName,
            playbackLead = !prime && m.Main ? PlaybackLead(_replays) : 0,
            close = m.Main ? "Close" : m.Back != null ? "← Back" : "",
            backCloses = !prime && m.Back == BackFromModule
                || m.View == "wall" && m.Title == "Wallhack"
                || m.View == "demos" && m.Title == "Demos",
            x, y, s = prime ? 0 : _menuS,
            ask = !prime && !companion && _awaitText != null ? _askPrompt ?? "" : null,   // a text field on top; Enter sends fm_text
            rows = (m.Desktop ?? m.Items).Select(i => new
            {
                t = Plain(i.Text), kind = i.Movement != null ? "Movement" : i.Kind.ToString(), accent = i.Accent, on = i.On, val = i.Value, bind = i.Bind,
                folderDelete = i.FolderDelete != null ? true : (bool?)null,
                opts = i.Movement != null ? TeamOptions : i.Options, sel = i.Movement != null ? AssignedTeamIndex(i.Movement) : i.Selected,
                sub = i.Nested, div = i.Divider, faded = i.Faded, tone = i.Tone.ToString(),
                sw = i.Swatches?.Select(w => new[] { w.A, w.B }),
                picture = i.Picture, pictures = i.Pictures, look = i.Look,
                cards = i.Cards?.Select(c => new { t = c.Title, s = c.Subtitle, p = prime ? "" : Portrait(c.Model, c.Team), ct = c.Team == 3 }),
            }),
        });
    }

    static void EmitRaw(string json)
    {
        for (var i = 0; i < json.Length; i += ChunkLength)
            Server.PrintToConsole((i + ChunkLength >= json.Length ? "FMUI. " : "FMUI+ ") + json.Substring(i, Math.Min(ChunkLength, json.Length - i)));
    }

    [ConsoleCommand("fm_overlay", "fm_overlay <0|1> - draw the menu in the overlay window instead of the HUD")]
    public void CmdOverlay(CCSPlayerController? caller, CommandInfo cmd)
    {
        var was = Overlay;
        if (cmd.ArgCount > 2 && int.TryParse(cmd.ArgByIndex(2), out int mode) && mode is >= 0 and <= 2)
            _noticeMode = mode;
        _overlayWanted = cmd.ArgByIndex(1) != "0";
        _overlaySeen = Environment.TickCount64;
        if (Overlay == was) return;   // the overlay's regular hello: nothing changes
        if (!Overlay && _inOverlay) EmitRaw("{\"fallback\":true}");
        cmd.ReplyToCommand($"[FM] overlay {(Overlay ? "on" : "off")}");
        var p = caller ?? LocalHuman();
        if (_menu != null && p != null)
        {
            // A main menu built while Panorama owned the cursor has no desktop tabs.
            if (Overlay && _menu.Main) MainMenu(p);
            else Show(p, _menu);
        }
    }

    // the settings window's example button: a fixed sample through Say, so it follows the notice mode
    [ConsoleCommand("fm_notice_example", "fm_notice_example - show the example notice")]
    public void CmdNoticeExample(CCSPlayerController? caller, CommandInfo cmd)
    {
        if ((caller ?? LocalHuman()) is { } p) Say(p, "✓ Мувмент «Вход» сохранён");
    }

    [ConsoleCommand("fm_menupos", "fm_menupos <x> <y> [module] - menu position, 0..200 each (100 = crosshair)")]
    public void CmdMenuPos(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (!int.TryParse(cmd.ArgByIndex(1), out var x) || !int.TryParse(cmd.ArgByIndex(2), out var y)) return;
        var pos = (Math.Clamp(x, 0, PosSteps), Math.Clamp(y, 0, PosSteps));
        if (cmd.ArgCount > 3 && cmd.ArgByIndex(3) == "module")
        {
            if (!_inOverlay || _menu?.Module is not { } module) return;
            _modulePositions[module] = pos;
            SaveMenuPrefs();
            return;
        }
        (_menuX, _menuY) = pos;
        SaveMenuPrefs();
        if (_hud is { IsValid: true }) ApplyMenuPrefs(_hud);
    }

    [ConsoleCommand("fm_menusize", "fm_menusize <0..40> - menu size (0 = compact)")]
    public void CmdMenuSize(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (!int.TryParse(cmd.ArgByIndex(1), out var s)) return;
        _menuS = Math.Clamp(s, MinOverlaySize, SliderSteps);
        SaveMenuPrefs();
        if (_hud is { IsValid: true }) ApplyMenuPrefs(_hud);
    }

    // portrait class of a model: agents/models/tm_leet/tm_leet_varianta.vmdl -> tm_leet_varianta (fm_menu.css
    // has P_<name> for every agent with a portrait in the game), the team's default without a model
    // a model without a portrait (or none known) takes the first agent of its faction, then of its team
    const string DefaultPortrait = "default";   // the game's "map-based agent" picture, for the Default choice

    string Portrait(string model, int team)
    {
        if (model == DefaultPortrait) return team == 3 ? "ct_map_based" : "t_map_based";
        var name = string.IsNullOrEmpty(model) ? "" : Path.GetFileNameWithoutExtension(model);
        var names = _models.Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(n => n != "tm_leet_variantk").ToList();
        if (names.Contains(name)) return name;
        var faction = name.Length > 0 ? names.FirstOrDefault(n => n.StartsWith(name.Split("_variant")[0])) : null;
        return faction ?? names.FirstOrDefault(n => n.StartsWith(team == 3 ? "ctm_" : "tm_")) ?? (team == 3 ? "ct_map_based" : "t_map_based");
    }

    // classes on the layout as last sent: a screen update sends only what changed
    readonly Dictionary<(string, string), bool> _cls = new();

    void Cls(CCSCustomHudLayout hud, string panel, string cls, bool on)
    {
        if (_cls.TryGetValue((panel, cls), out var was) && was == on) return;
        hud.SetHasClass(panel, cls, on);
        _cls[(panel, cls)] = on;
    }

    // The layout replays the rows' entrance (keyframes) whenever the class on #menu switches between
    // SwapA and SwapB, in the same tick as the new texts: on every opening and every screen change.
    void Swap(CCSCustomHudLayout hud)
    {
        _swapB = !_swapB;
        hud.SetHasClass("menu", "SwapA", !_swapB);
        hud.SetHasClass("menu", "SwapB", _swapB);
    }

    // A mouse still moving when H was pressed turned the view by 1-11° when the menu closed (or later): the
    // game holds back the movement that was under way when the cursor was freed and applies it when the
    // mouse comes back. The menu shows at once, but the cursor is freed only when the view stopped turning
    // (the mouse is still), at most CaptureWaitMs later; until then the mouse still turns the view.
    // Real milliseconds, not ticks: in slow motion 20 ticks were over a second
    CCSPlayerController? _captureFor;
    QAngle? _captureView;
    long _captureSince, _stillSince;
    const int CaptureWaitMs = 120, CaptureStillMs = 25;
    const float StillDegrees = 0.01f;

    void StartCapture(CCSPlayerController p)
    {
        if (_captureFor != null) return;   // already waiting; the menu was only redrawn
        if (_capturing) { _hud?.SetInputCaptureEnabled(p, true); return; }
        (_captureFor, _captureView, _captureSince, _stillSince) = (p, null, Environment.TickCount64, -1);
    }

    bool _capturing;

    void WaitCapture()
    {
        if (_captureFor is not { } p) return;
        if (!p.IsValid || _menu == null || _hud is not { IsValid: true } hud) { _captureFor = null; return; }
        var v = p.PlayerPawn.Value?.V_angle;
        var still = v != null && _captureView != null
            && Math.Abs(v.X - _captureView.X) < StillDegrees && Math.Abs(v.Y - _captureView.Y) < StillDegrees;
        var now = Environment.TickCount64;
        if (!still) _stillSince = -1;
        else if (_stillSince < 0) _stillSince = now;
        if (v != null) _captureView = new QAngle(v.X, v.Y, v.Z);
        if ((_stillSince < 0 || now - _stillSince < CaptureStillMs) && now - _captureSince < CaptureWaitMs) return;
        hud.SetInputCaptureEnabled(p, true);
        _capturing = true;
        _captureFor = null;
    }

    void CloseMenu(CCSPlayerController p)
    {
        _captureFor = null;
        _capturing = false;
        _menu = null;
        _companion = null;
        _mainHidden = false;
        ClearTextPrompt();
        if (_grid != 0) SetGrid(0);
        SetDigits(false);
        var overlay = _inOverlay;
        if (overlay) EmitRaw("{\"closed\":true}");
        _inOverlay = false;
        if (_hud is not { IsValid: true }) return;
        _hud.SetHasClass("menu", "Hidden", true);
        if (!overlay) { _hud.SetInputCaptureEnabled(p, false); return; }
        // the overlay puts the cursor in the middle of the game first (after an alt-tab it was elsewhere,
        // and the game turned the view by the distance when it took the mouse back)
        Task.Delay(OverlayCenterMs).ContinueWith(_ => Server.NextFrame(() =>
        {
            if (_menu == null && p.IsValid && _hud is { IsValid: true } hud) hud.SetInputCaptureEnabled(p, false);
        }));
    }

    const int OverlayCenterMs = 40;

    // Layout development: a changed vxml_c / vcss_c is never read again while the game runs (not on a
    // map load, not with resource_repeated_reload), so each build gets a new file name
    // (tools\build_hud.ps1 -Name fm_menuN -Live) and this points the plugin at it for the next map load.
    [ConsoleCommand("fm_hud_file", "fm_hud_file <name> - use panorama/layout/custom_game/<name>.xml from the next map load (development)")]
    public void CmdHudFile(CCSPlayerController? caller, CommandInfo cmd)
    {
        HudLayout = $"panorama/layout/custom_game/{cmd.ArgByIndex(1)}.xml";
        cmd.ReplyToCommand($"[FM] menu layout {HudLayout} from the next map load");
    }

    [ConsoleCommand("fm_cls", "fm_cls <panel id> <class> <0|1> - set a class on the menu layout (debug)")]
    public void CmdCls(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (_hud is not { IsValid: true }) { cmd.ReplyToCommand("[FM] no HUD entity"); return; }
        _hud.SetHasClass(cmd.ArgByIndex(1), cmd.ArgByIndex(2), cmd.ArgByIndex(3) != "0");
        cmd.ReplyToCommand($"[FM] {cmd.ArgByIndex(1)}.{cmd.ArgByIndex(2)} = {cmd.ArgByIndex(3) != "0"}");
    }

    [ConsoleCommand("fm_click", "fm_click <button id> - click a menu button, e.g. bg (gear), sb, sx12 (debug)")]
    public void CmdClick(CCSPlayerController? caller, CommandInfo cmd)
    {
        var p = caller ?? LocalHuman();
        if (p == null || _hud is not { IsValid: true }) { cmd.ReplyToCommand("[FM] no player or HUD"); return; }
        var id = cmd.ArgByIndex(1);
        if (id == "main")
        {
            if (!_inOverlay || _companion == null || _menu?.Module == null) return;
            id = cmd.ArgByIndex(2);
            if (id == "b9")
            {
                _companion = null;
                _mainHidden = true;
                EmitRaw("{\"hideMain\":true}");
                return;
            }
            // Dispatch against exactly the rows the user saw, including folder choices.
            var active = _menu;
            _menu = _companion;
            try { OnHudClicked(p, _hud, id); }
            finally { if (_menu != null && _menu == _companion) _menu = active; }
            return;
        }
        if (id == "module")
        {
            if (!_inOverlay || _menu?.Module == null) return;
            id = cmd.ArgByIndex(2);
            if (id == "close")
            {
                ClearTextPrompt();
                if (_mainHidden) CloseMenu(p); else MainMenu(p);
                return;
            }
        }
        OnHudClicked(p, _hud, id);
    }

    [ConsoleCommand("fm_hudinfo", "fm_hudinfo - state of the menu HUD entity (debug)")]
    public void CmdHudInfo(CCSPlayerController? caller, CommandInfo cmd)
    {
        var h = _hud;
        if (h is not { IsValid: true }) { cmd.ReplyToCommand("[FM] no HUD entity"); return; }
        var g = h.GlobalLayoutState;
        cmd.ReplyToCommand($"[FM] hud #{h.Index} " +
                           $"classes={g.HasClasses.Count} vars={g.DialogVariableStrings.Count} players={h.PlayerLayoutStates.Count}");
    }

    void OnHudClicked(CCSPlayerController player, CCSCustomHudLayout layout, string buttonId)
    {
        if (_hud == null || layout.Index != _hud.Index) return;
        if (_inOverlay && buttonId.StartsWith("ui_")) { DesktopClick(player, buttonId); return; }
        switch (buttonId)
        {
            case "bg": ShowSettings(!_settingsOpen); return;   // gear in the header
            case "sb": ShowSettings(false); return;            // Back on the settings screen
            case "bm": SetGrid(_grid == 1 ? 0 : 1); return;     // move: the grid of cells over the screen
            case "bz": SetGrid(_grid == 2 ? 0 : 2); return;     // size
        }
        // grid cells g<col>_<row>
        if (buttonId.Length >= 4 && buttonId[0] == 'g' && buttonId.IndexOf('_') is > 1 and var u
            && int.TryParse(buttonId[1..u], out var col) && int.TryParse(buttonId[(u + 1)..], out var row))
        {
            GridClick(col, row);
            return;
        }
        // slider segments: sx0..sx40, sy0..sy40, ss0..ss40 (a position step is 1/5 of a slider step)
        if (buttonId.Length >= 3 && buttonId[0] == 's' && int.TryParse(buttonId[2..], out var v))
        {
            switch (buttonId[1])
            {
                case 'x': _menuX = v * PosPerSlider; break;
                case 'y': _menuY = v * PosPerSlider; break;
                case 's': _menuS = v; break;
                default: return;
            }
            SaveMenuPrefs();
            ApplyMenuPrefs(_hud);
            return;
        }
        if (_inOverlay && buttonId is ['q', >= '1' and <= '8', '_', '0' or '1']
            && _menu?.Items.ElementAtOrDefault(buttonId[1] - '1')?.Movement is { } name)
        {
            AssignDefaultBot(player, name, buttonId[3] == '0' ? "t" : "ct", fromList: true);
            return;
        }
        // segments o<row>_<n>, swatches w<row>_<n>
        if (buttonId.Length == 4 && buttonId[0] is 'o' or 'w' or 'c' && buttonId[2] == '_')
        {
            Choose(player, buttonId[1] - '0', buttonId[3] - '0');
            return;
        }
        // menu rows are b1..b9; the heading of a choice is not a button (its digit still picks the next one)
        if (buttonId.Length == 2 && buttonId[0] == 'b')
        {
            var n = buttonId[1] - '0';
            if (_menu != null && n >= 1 && n <= Math.Min(8, _menu.Items.Count)
                && (_menu.Items[n - 1].Count > 0 || _menu.Items[n - 1].Kind == ApiRowKind.Info)) return;
            Pick(player, n);
        }
    }

    // ---------------- window position / size (Settings screen, remembered between sessions) ----------------
    // The HUD reports clicks only (no drag, no scripts), so each slider is a bar + knob with SliderSteps+1
    // invisible buttons over it (sx0..sx40 ...): a click jumps the knob there. The CSS has a class
    // per step: X0..X200 / Y0..Y200 move wrapper panels (0.5% of the screen each, 100 = crosshair),
    // S0..S40 scale, V0..V40 on the slider itself draws fill and knob. Move / Size in the header: StartDrag.

    const int SliderSteps = 40, PosSteps = 200, PosPerSlider = PosSteps / SliderSteps;
    const string PrefsVersion = "v3", PrefsVersion2 = "v2";
    int _menuX = 100, _menuY = 100, _menuS = 0;   // default: top-left corner on the crosshair, compact
    // the overlay goes smaller than the HUD (40% instead of 70%): below 0 the HUD stays at its smallest
    const int MinOverlaySize = -20;
    bool _settingsOpen;

    // classes currently on each panel, so only the changed ones are switched (the layout starts with these)
    readonly Dictionary<string, string> _applied = new()
    {
        ["posx"] = "X100", ["posy"] = "Y100", ["poss"] = "S0", ["slx"] = "V0", ["sly"] = "V0", ["sls"] = "V0",
    };

    string PrefsPath => Path.Combine(FakeDemoPaths.Root, "menu.txt");
    Dictionary<string, (int X, int Y)> _modulePositions = new();
    static readonly System.Text.Json.JsonSerializerOptions PositionJson = new() { IncludeFields = true };

    void LoadMenuPrefs()
    {
        try
        {
            var p = File.ReadAllText(PrefsPath).Split(' ', 5);
            // v2 had 40 position steps; older 11-step files keep the defaults
            var k = p[0] == PrefsVersion ? 1 : p[0] == PrefsVersion2 ? PosPerSlider : 0;
            if (k == 0) return;
            int P(string s) => Math.Clamp(int.Parse(s) * k, 0, PosSteps);
            (_menuX, _menuY, _menuS) = (P(p[1]), P(p[2]), Math.Clamp(int.Parse(p[3]), MinOverlaySize, SliderSteps));
            if (p.Length == 5 && k == 1)
                _modulePositions = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, (int, int)>>(p[4], PositionJson) ?? new();
        }
        catch (Exception) { /* no file: defaults */ }
    }

    void SaveMenuPrefs()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PrefsPath)!);
        var modules = System.Text.Json.JsonSerializer.Serialize(_modulePositions, PositionJson);
        File.WriteAllText(PrefsPath, $"{PrefsVersion} {_menuX} {_menuY} {_menuS} {modules}");
    }

    void SetOnly(CCSCustomHudLayout hud, string panel, string cls)
    {
        if (_applied.TryGetValue(panel, out var old) && old == cls) return;
        if (old != null) hud.SetHasClass(panel, old, false);
        hud.SetHasClass(panel, cls, true);
        _applied[panel] = cls;
    }

    void ApplyMenuPrefs(CCSCustomHudLayout hud)
    {
        foreach (var (key, value, wrapper, cls, per) in new[] { ('x', _menuX, "posx", "X", PosPerSlider), ('y', _menuY, "posy", "Y", PosPerSlider), ('s', Math.Max(0, _menuS), "poss", "S", 1) })
        {
            SetOnly(hud, wrapper, $"{cls}{value}");
            SetOnly(hud, $"sl{key}", $"V{(value + per / 2) / per}");
            hud.SetDialogVariableString("menu", $"v{key}", per == 1 ? $"{value * 2.5:0.#}%" : $"{value * 0.5:0.#}%");
        }
        SetOnly(hud, "grid", $"S{Math.Max(0, _menuS)}");   // the outline shown while moving has the menu's size
    }

    // ---------------- Move / Size by a click ----------------
    // The HUD reports clicks only, so Move / Size in the header show 20 x 20 invisible cells over the screen
    // (g<col>_<row>, 96 x 54 px = 10 position steps each): Move puts the menu's top-left corner on the
    // clicked cell, Size scales the menu so its right edge reaches it. The same header button again cancels.
    int _grid;   // 0 none, 1 moving, 2 sizing

    void SetGrid(int mode)
    {
        _grid = mode;
        if (_hud is not { IsValid: true }) return;
        _hud.SetHasClass("root", "Moving", mode == 1);
        _hud.SetHasClass("root", "Sizing", mode == 2);
        _hud.SetDialogVariableString("root", "gridhint", mode == 1 ? "Click where the menu's top-left corner goes  ·  the same button again cancels"
            : mode == 2 ? "Click where the menu's right edge goes  ·  the same button again cancels" : "");
    }

    void GridClick(int col, int row)
    {
        if (_hud is not { IsValid: true }) return;
        if (_grid == 1) (_menuX, _menuY) = (Math.Clamp(col * 10, 0, PosSteps), Math.Clamp(row * 10, 0, PosSteps));
        else if (_grid == 2)
        {
            // the right edge of the clicked cell becomes the menu's right edge (9.6 px a step, 460 px at scale 1)
            var width = (col + 1) * 96f - _menuX * 9.6f;
            _menuS = Math.Clamp((int)MathF.Round((width / 460f - 0.7f) / 0.015f), 0, SliderSteps);
        }
        SaveMenuPrefs();
        ApplyMenuPrefs(_hud);
        SetGrid(0);
    }

    void ShowSettings(bool open)
    {
        if (_hud is not { IsValid: true }) return;
        Swap(_hud);
        _settingsOpen = open;
        _hud.SetHasClass("menu", "Settings", open);
        _hud.SetDialogVariableString("menu", "title", open ? "Settings" : Plain(_menu?.Title ?? ""));
    }

    void Pick(CCSPlayerController p, int n)
    {
        if (_menu == null) return;
        if (n == 9)
        {
            if (_menu.Main) CloseMenu(p);
            else if (_menu.Back != null) Run(p, _menu.Back);
            return;
        }
        if (n > _menu.Items.Count) return;
        var item = _menu.Items[n - 1];
        if (item.Kind == ApiRowKind.Info) return;
        if (item.Count > 0) Choose(p, n, (item.Selected + 1) % item.Count);   // a digit on a choice: the next one
        else Run(p, item.Pick);
    }

    void Choose(CCSPlayerController p, int n, int option)
    {
        if (_menu == null || n < 1 || n > _menu.Items.Count) return;
        var item = _menu.Items[n - 1];
        if (item.Choose == null || option < 0 || option >= item.Count) return;
        Run(p, pl => item.Choose(pl, option));
    }

    string? _picking;   // title of the screen whose row is being run
    Menu? _pickedMenu;

    // the action may open another screen (Show keeps the menu and replays the entrance) or the same one
    // again (updated in place); if it shows none (an action, a name asked in chat), the menu closes
    void Run(CCSPlayerController p, Action<CCSPlayerController> action, bool direct = false)
    {
        _pickedMenu = direct ? null : _menu;
        _picking = _pickedMenu?.Title;
        _menu = null;
        ClearTextPrompt();
        try { action(p); }
        catch (FormatException ex) { Say(p, ex.Message); MainMenu(p); }
        finally { _picking = null; _pickedMenu = null; }
        if (_menu == null) CloseMenu(p);
    }

    bool _awaitRaw;   // free text (a note), not a name

    string? _askPrompt;   // shown above the text field of the menu window
    Action<CCSPlayerController>? _textReturn;

    // In the menu window the question is a screen of its own with a text field (Enter sends fm_text); in
    // the HUD the answer is typed in chat
    void AskText(CCSPlayerController p, string prompt, Action<CCSPlayerController, string> then, bool raw = false, ApiContextDialog? dialog = null)
    {
        var source = _pickedMenu;
        void Return(CCSPlayerController pl)
        {
            if (source == null) MainMenu(pl);
            else Show(pl, source);
        }
        void Cancel(CCSPlayerController pl) { Say(pl, "cancelled"); Return(pl); }

        SetTextPrompt(prompt, then, raw, Return);
        Show(p, new Menu(prompt, new List<MenuItem> { new("Cancel", Cancel) }, Back: Cancel) { Dialog = dialog });
        if (!Overlay) Say(p, prompt + " (type it in chat, empty = cancel)");
    }

    void SetTextPrompt(string prompt, Action<CCSPlayerController, string> then, bool raw, Action<CCSPlayerController> onReturn)
    {
        (_awaitText, _awaitRaw, _askPrompt, _textReturn) = (then, raw, prompt, onReturn);
    }

    void ClearTextPrompt() => (_awaitText, _askPrompt, _textReturn) = (null, null, null);

    HookResult OnSay(CCSPlayerController? p, CommandInfo cmd)
    {
        if (_awaitText == null || p == null) return HookResult.Continue;
        // the whole line: "say a b" from the console arrives as two arguments, from the chat as one quoted
        Answer(p, cmd.ArgString.Trim().Trim('"').Trim());
        return HookResult.Handled;   // the name does not appear in chat
    }

    [ConsoleCommand("fm_text", "fm_text <text> - the answer typed in the menu window")]
    public void CmdText(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (_awaitText == null || (caller ?? LocalHuman()) is not { } p) return;
        Answer(p, cmd.ArgString.Trim().Trim('"').Trim());
    }

    [ConsoleCommand("fm_dialogtext", "fm_dialogtext <revision> <text>")]
    public void CmdDialogText(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (!_inOverlay || _awaitText == null || _menu?.Dialog?.Input == null ||
            !int.TryParse(cmd.ArgByIndex(1), out var revision) || revision != _menu.Revision ||
            (caller ?? LocalHuman()) is not { } p) return;
        Answer(p, cmd.ArgByIndex(2).Trim());
    }

    void Answer(CCSPlayerController p, string text)
    {
        var then = _awaitText!;
        var screen = _menu;
        var onReturn = _textReturn;
        // Names are file components: letters (including Cyrillic), digits, underscores and hyphens.
        var clean = _awaitRaw ? text : new string(text.Where(c => char.IsLetterOrDigit(c) || c is '_' or '-').ToArray());
        ClearTextPrompt();
        if (clean.Length == 0) { Say(p, "cancelled"); onReturn?.Invoke(p); return; }
        _openingModule = screen?.Module;
        try { then(p, clean); }
        finally { _openingModule = null; }
        if (_menu == screen) onReturn?.Invoke(p);
    }

    // Folder on top (recent folders as segments), then one big button for what to do now (record, or stop
    // the recording / take that runs), the bots, the take, and the modules below a line
    void MainMenu(CCSPlayerController p) => Show(p, BuildMainMenu());

    Menu BuildMainMenu()
    {
        var recent = RecentFolders();
        var many = recent.Count > ShownFolders;
        var shown = recent.Take(ShownFolders).ToList();
        var items = new List<MenuItem>
        {
            new("Folder", _ => { })
            {
                Bind = "fm_open folders", Kind = ApiRowKind.Choice, Options = shown.Append(many ? "All ›" : "+ New").ToList(), Selected = 0,
                Choose = (pl, i) =>
                {
                    if (i < shown.Count) { if (SetFolder(shown[i], pl)) Say(pl, $"folder: {shown[i]}"); MainMenu(pl); }
                    else if (many) CategoriesMenu(pl);
                    else NewFolder(pl);
                },
            },
        };
        if (_take != null)
            items.Add(new($"Stop and save demo '{_take}'", pl => { Say(pl, StopTake()); MainMenu(pl); }, Accent: true) { Bind = "fm_take", Kind = ApiRowKind.Primary, Value = "REC" });
        else if (_recName != null)
            items.Add(new($"Stop and save '{_recName}'", pl => { Say(pl, StopRec()); MainMenu(pl); }, Accent: true) { Bind = "fm_rectoggle", Kind = ApiRowKind.Primary, Value = "REC" });
        else
            // with bots assigned they start in the same tick as the recording, so it lines up with them later
            items.Add(new("Record new movement", NewMovementMenu) { Bind = "fm_rectoggle", Kind = ApiRowKind.Primary });
        var names = Names().ToArray();
        items.Add(new("Movements ›", RecordingsMenu) { Bind = "fm_open movements", Value = names.Length.ToString() });

        // Off / Once / Loop: starting and how, in one row; the segment of what plays now is lit
        var assigned = _replays.Count(r => r.Bot is { IsValid: true });
        var playing = _replays.Any(r => r.Running || r.WaitingToStart) || _looping || _starting;
        items.Add(new("Bots play", _ => { })
        {
            Kind = ApiRowKind.Choice, Options = new[] { "Off", "Once", "Loop" }, Selected = !playing ? 0 : _loop ? 2 : 1,
            Bind = "fm_bots", Value = $"{assigned} assigned", Divider = true,
            Choose = (pl, i) =>
            {
                if (i == 0) Say(pl, Halt());
                else if (assigned == 0) Say(pl, "no bots assigned: Movements › a movement › Assign to a bot");
                else
                {
                    SetLoop(i == 2);
                    // the bots start half a second later: the menu stays and shows it then
                    Say(pl, Play(() => Reshow(pl, "FakeMimic", MainMenu)));
                    _api?.RaiseBotsStarted();
                }
                MainMenu(pl);
            },
        });
        items.Add(new("Collisions", _ => { })
        {
            Bind = "fm_collisions", Kind = ApiRowKind.Choice, Options = new[] { "Off", "On" }, Selected = _collide ? 1 : 0,
            Choose = (pl, i) =>
            {
                SetCollide(i == 1);
                Say(pl, _collide ? "collisions on: a bot stops in front of you and goes on when you step aside" : "collisions off: bots go through players");
                MainMenu(pl);
            },
        });
        items.Add(new("God mode", _ => { })
        {
            Bind = "fd_god", Kind = ApiRowKind.Choice, Options = GodNames, Selected = _god,
            Choose = (pl, i) => { SetGod(pl, i); MainMenu(pl); },
        });
        // while something records, its Cancel takes this row (a demo cannot start then anyway)
        if (_take != null)
            items.Add(new($"Cancel demo (delete it)", pl => { Say(pl, CancelTake("cancelled")); MainMenu(pl); }, Accent: true) { Bind = "fm_cancel" });
        else if (_recName != null)
            items.Add(new($"Cancel '{_recName}' (don't save)", pl => { Say(pl, CancelRec("cancelled")); MainMenu(pl); }, Accent: true) { Bind = "fm_cancel" });
        else
            items.Add(new("Record demo (bots play)", pl => Say(pl, StartTake())) { Bind = "fm_take" });

        // modules (FakeDirector, FakeWallhack, ...): one row each, each opens its own screen;
        // more than fit go behind one "Modules" row
        var free = 8 - items.Count;
        var rows = AddonRows();
        var modules = rows.Count <= free ? rows : new() { new("Modules ›", ModulesMenu) { Bind = "fm_open modules" } };
        if (modules.Count > 0) modules[0] = modules[0] with { Divider = true };
        items.AddRange(modules);
        return new Menu("FakeMimic", items, Main: true) {
            View = "scene", Names = names, Revision = ++_revision,
            Desktop = items.Take(7).Concat(rows).Append(AutoBotRow() with {
                Choose = (pl, i) => { SetAutoBot(i); MainMenu(pl); }
            }).ToList()
        };
    }

    // a row of a module that was unloaded (hot reload) throws: left out instead of breaking the screen
    List<MenuItem> AddonRows()
    {
        var rows = new List<MenuItem>();
        foreach (var a in _addonItems.ToList())
        {
            try
            {
                var row = FromApi(a());
                rows.Add(row with { Pick = p =>
                {
                    _openingModule = row.Bind ?? row.Text;
                    try { row.Pick(p); }
                    finally { _openingModule = null; }
                } });
            }
            catch (Exception) { _addonItems.Remove(a); }
        }
        return rows;
    }

    // The WebView2 tools panel is the parent of desktop modules. Keep Modules on the HUD only.
    void BackFromModule(CCSPlayerController p)
    {
        if (!Overlay) ModulesMenu(p);
        else if (!_mainHidden) MainMenu(p);
        // When the user already closed the scene, Run closes the remaining module.
    }

    void ModulesMenu(CCSPlayerController p)
    {
        var items = AddonRows().Take(8).ToList();
        Show(p, new Menu("Modules", items, Back: MainMenu, Module: "modules"));
    }

    // ---------------- folders ----------------
    // The main menu shows the current folder and the ones used before it (Documents\FakeDemo\recordings\<map>\recent.txt);
    // with more folders than fit, the last segment opens all of them.
    const int ShownFolders = 3;

    string RecentPath => Path.Combine(MapRoot, "recent.txt");

    // every folder of the map, the current one first, then by last use, then the rest by name
    List<string> RecentFolders()
    {
        var all = Categories().ToList();
        var list = new List<string> { _category };
        try { list.AddRange(File.ReadAllLines(RecentPath).Where(all.Contains)); }
        catch (Exception) { /* no file yet */ }
        list.AddRange(all);
        return list.Distinct().ToList();
    }

    bool SetFolder(string folder, CCSPlayerController? player = null)
    {
        if (folder != _category)
        {
            if (_recName != null || _take != null)
            {
                if (player != null) Say(player, "stop the recording before opening another folder");
                return false;
            }
            Clear();
        }
        _recPage = 0;
        _category = folder;
        Directory.CreateDirectory(MapDir);
        File.WriteAllLines(RecentPath, RecentFolders());
        return true;
    }

    void NewFolder(CCSPlayerController p) => NewFolder(p, MainMenu);

    void NewFolder(CCSPlayerController p, Action<CCSPlayerController> back) =>
        AskText(p, "folder name (one moment = one folder)",
            (pl, n) => { if (SetFolder(n, pl)) Say(pl, $"folder: {n}"); back(pl); },
            dialog: new("Новая папка", "Создать", Input: "name"));

    // a name is optional: 1 records under the next free default name (m1, m2, ...), or a name typed in
    // chat while this screen is open starts the recording under that name
    void NewMovementMenu(CCSPlayerController p)
    {
        var name = NextName();
        void Record(CCSPlayerController pl, string n)
        {
            Say(pl, _replays.Count > 0 ? RecordOver(n) : StartRec(n) + " H > 1 to stop");
            if (_menu != null) CloseMenu(pl);   // typed in chat: the menu is still open
        }
        // set before Show: the menu window draws a text field for it
        SetTextPrompt("or type your own name", Record, false, MainMenu);
        Show(p, new Menu("New movement", new List<MenuItem>
        {
            new($"Record as '{name}'", pl => Record(pl, name)),
            new("← Back", MainMenu),
        }, Back: MainMenu) { Dialog = new("Новый мувмент", "Начать запись", Value: name, Input: "name") });
        Say(p, Overlay ? $"1 = record as '{name}', or type a name above" : $"1 = record as '{name}', or type your own name in chat");
    }

    // Rename / Delete act on the current folder. A rename takes its demos along (takes/<map>/<folder> and
    // the folder in takes.json, or Demos lost them); a delete sends the movements to the Recycle Bin and
    // leaves the demos (they still play with Watch)
    void RenameFolder(CCSPlayerController p, string name, int page) => AskText(p, $"new name for folder '{name}'", (pl, n) =>
    {
        Say(pl, RenameFolder(name, n));
        CategoriesMenu(pl, page);
    }, dialog: new("Переименовать папку", "Сохранить", Value: name, Input: "name"));

    string RenameFolder(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return "same name";
        if (!StorageFiles.SafeName(to)) return "invalid folder name";
        if (_recName != null || _take != null) return "stop the recording first";
        var dir = Path.Combine(MapRoot, from);
        var dest = Path.Combine(MapRoot, to);
        var takes = Path.Combine(FakeDemoPaths.Takes, Server.MapName, from);
        var moved = Path.Combine(FakeDemoPaths.Takes, Server.MapName, to);
        var selected = _category == from ? to : _category;
        try
        {
            return TakeStorage.Locked(() =>
            {
                if (Directory.Exists(dest) || File.Exists(dest) || Directory.Exists(moved) || File.Exists(moved))
                    return $"folder '{to}' already exists";
                using var tx = new StorageFiles();
                if (Directory.Exists(takes))
                {
                    var log = Path.Combine(takes, "takes.json");
                    if (File.Exists(log))
                    {
                        var rows = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(log)) as System.Text.Json.Nodes.JsonArray
                            ?? throw new InvalidDataException($"Invalid demo journal: {log}");
                        bool changed = false;
                        foreach (var node in rows)
                        {
                            if (node is not System.Text.Json.Nodes.JsonObject row) throw new InvalidDataException($"Invalid demo journal: {log}");
                            if (row["Folder"] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var previous) && previous == from)
                            { row["Folder"] = to; changed = true; }
                        }
                        if (changed) tx.StageText(log, rows.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    }
                }
                tx.StageText(RecentPath, string.Join(Environment.NewLine, RecentFolders().Select(f => f == from ? to : f).Prepend(selected).Distinct())
                    + Environment.NewLine);
                if (Directory.Exists(dir)) tx.StageMove(dir, dest, directory: true);
                if (Directory.Exists(takes)) tx.StageMove(takes, moved, directory: true);
                tx.Commit();
                if (_category != selected) CancelAssignments();
                _category = selected;
                return $"folder '{from}' renamed to '{to}'";
            });
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex) || ex is System.Text.Json.JsonException)
        { return $"could not rename folder '{from}': {ex.Message}"; }
    }

    void DeleteFolderMenu(CCSPlayerController p, string name, Action<CCSPlayerController> back, int page)
    {
        var root = MapRoot;
        var path = Path.Combine(root, name);
        var count = Directory.Exists(path) ? Directory.EnumerateFiles(path, "*" + Ext).Count() : 0;
        Show(p, new Menu($"Delete folder '{name}'?", new List<MenuItem>
        {
            new($"Delete {count} movement(s)", pl => {
                if (MapRoot != root) { Say(pl, "Map changed, nothing deleted"); CategoriesMenu(pl, page); return; }
                try { Say(pl, DeleteFolder(name)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { Say(pl, $"Could not delete '{name}': {ex.Message}"); }
                CategoriesMenu(pl, page);
            }, Accent: true),
            new("← Back", back),
        }, Back: back) { Dialog = new($"Удалить «{name}»?", "Удалить папку", $"Мувментов в папке: {count}. Демки останутся.", Danger: true) });
    }

    string DeleteFolder(string name)
    {
        if (_recName != null || _take != null) return "stop the recording first";
        var dir = Path.Combine(MapRoot, name);
        // Remove the folder first; a failed recycle must not kick assigned bots.
        if (Directory.Exists(dir))
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        if (name == _category)
        {
            Clear();
            _category = Categories().FirstOrDefault(c => c != name) ?? "default";
        }
        File.WriteAllLines(RecentPath, RecentFolders());
        return $"folder '{name}' moved to the Recycle Bin, now in '{_category}'";
    }

    // all folders of the map, by name, 6 per page
    void CategoriesMenu(CCSPlayerController p) => CategoriesMenu(p, 0);

    void CategoriesMenu(CCSPlayerController p, int page)
    {
        var entries = new List<MenuItem>
        {
            new("+ New folder", pl => NewFolder(pl, player => CategoriesMenu(player, page))),
        };
        bool VisibleFolder(string name)
        {
            if (name != "default") return true;
            var recordings = Path.Combine(MapRoot, name);
            var takes = Path.Combine(FakeDemoPaths.Takes, Server.MapName, name);
            return (Directory.Exists(recordings) && Directory.EnumerateFileSystemEntries(recordings).Any()) ||
                (Directory.Exists(takes) && Directory.EnumerateFileSystemEntries(takes).Any());
        }
        entries.AddRange(Categories().Where(VisibleFolder).Select(c => new MenuItem(c, pl => FolderActions(pl, c, page))
            {
                Value = c == _category ? "current" : null,
                On = c == _category,
                FolderDelete = pl => DeleteFolderMenu(pl, c, who => CategoriesMenu(who, page), page),
            }));
        ShowPaged(p, $"Folders on {Server.MapName}", entries, page, CategoriesMenu, MainMenu);
    }

    void FolderActions(CCSPlayerController p, string name, int page)
    {
        void Back(CCSPlayerController pl) => CategoriesMenu(pl, page);
        var items = new List<MenuItem>
        {
            new("Open folder", pl => { if (SetFolder(name, pl)) Say(pl, $"folder: {name}"); MainMenu(pl); }),
            new("Rename folder", pl => RenameFolder(pl, name, page)),
            new("Delete folder…", pl => DeleteFolderMenu(pl, name, who => FolderActions(who, name, page), page), Accent: true),
        };
        Show(p, new Menu("Folder · " + name, items, Back: Back) { View = "list", Desktop = items });
    }

    string RecordingsTitle => $"Movements in {_category}";

    // the page is remembered: back from a movement's screen returns to the same page
    int _recPage;
    void RecordingsMenu(CCSPlayerController p) => RecordingsMenu(p, _recPage);

    void RecordingsMenu(CCSPlayerController p, int page)
    {
        _recPage = page;
        var entries = Names().Select(n => new MenuItem(Describe(n), pl => RecordingMenu(pl, n))
        {
            Movement = n,
        }).ToList();
        entries.Insert(0, new("Clear assignments", pl => { Say(pl, Clear()); RecordingsMenu(pl); }));
        entries.Insert(1, AutoBotRow());
        ShowPaged(p, RecordingsTitle, entries, page, RecordingsMenu, MainMenu);
    }

    // something finished later (a bot joined, bots started): update the screen in place if it is still open
    void Reshow(CCSPlayerController p, string title, Action<CCSPlayerController> screen)
    {
        if (_menu?.Title != title || p is not { IsValid: true }) return;
        _picking = title;
        try { screen(p); }
        finally { _picking = null; }
    }

    static readonly string[] TeamOptions = { "T", "CT" };

    int AssignedTeamIndex(string name)
    {
        var team = _replays.FirstOrDefault(r => r.Name == name && r.Bot is { IsValid: true })?.Bot?.TeamNum;
        return team is 2 or 3 ? team.Value - 2 : -1;
    }

    void RecordingMenu(CCSPlayerController p, string name)
    {
        Show(p, new Menu(Describe(name), new List<MenuItem>
        {
            new("Assign to a bot", _ => { })
            {
                Kind = ApiRowKind.Choice, Options = TeamOptions, Selected = AssignedTeamIndex(name),
                Choose = (pl, i) => AssignDefaultBot(pl, name, i == 0 ? "t" : "ct"),
            },
            new("Choose bot model ›", pl => PlayOnBotMenu(pl, name)),
            new("Skins of its bot ›", pl => SkinsMenu(pl, name)) { Value = EditsOf(name).Skins == "" ? "" : "on" },
            new($"Timing: {DescribeOffset(EditsOf(name).OffsetTicks)}", pl => TimingMenu(pl, name)),
            new("Path and death", pl => PathMenu(pl, name)),
            new("Re-record (keep settings, skins)", pl => ReRecord(pl, name)),
            new("Rename", pl => AskText(pl, "new name", (pl2, n) =>
            {
                var renamed = Rename(name, n, out var result);
                Say(pl2, result);
                RecordingMenu(pl2, renamed ? n : name);
            }, dialog: new("Переименовать мувмент", "Сохранить", Value: name, Input: "name"))),
            new("Delete", pl =>
            {
                if (!Overlay) { Say(pl, Delete(name)); RecordingsMenu(pl); return; }
                var folder = MapDir;
                Show(pl, new Menu($"Delete {name}?", new() { new("Delete movement", who =>
                {
                    if (folder == MapDir) Say(who, Delete(name));
                    RecordingsMenu(who);
                }, Accent: true) }, Back: who => RecordingMenu(who, name))
                { Dialog = new($"Удалить «{name}»?", "Удалить", $"Папка: {_category}.", Danger: true, Enter: true) });
            }, Accent: true),
        }, Back: RecordingsMenu));
    }

    [ConsoleCommand("fm_open", "fm_open <section> - open a menu section")]
    public void CmdOpen(CCSPlayerController? caller, CommandInfo cmd)
    {
        if ((caller ?? LocalHuman()) is not { } p || cmd.ArgCount < 2) return;
        var section = cmd.ArgByIndex(1);
        Action<CCSPlayerController>? open = section switch
        {
            "folders" => CategoriesMenu,
            "movements" => RecordingsMenu,
            "recording" => RecordingOptions,
            "modules" => ModulesMenu,
            _ => AddonRows().FirstOrDefault(row => row.Bind == "fm_open " + section)?.Pick,
        };
        if (open != null) Run(p, open, direct: true);
    }

    [ConsoleCommand("fm_menu", "fm_menu - open / close the FakeMimic menu")]
    public void CmdMenu(CCSPlayerController? caller, CommandInfo cmd)
    {
        var p = caller ?? LocalHuman();
        if (p == null) return;
        if (_menu != null) CloseMenu(p); else MainMenu(p);
    }

    [ConsoleCommand("fm_back", "fm_back - cancel input, go back, or close the main menu")]
    public void CmdBack(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (_menu is not { } menu || (caller ?? LocalHuman()) is not { } p) return;
        if (_awaitText != null) { Answer(p, ""); return; }
        if (_settingsOpen) { ShowSettings(false); return; }
        if (_grid != 0) { SetGrid(0); return; }
        if (menu.Main) { CloseMenu(p); return; }
        Run(p, menu.Back ?? menu.Items.LastOrDefault(item => item.Text == "← Back")?.Pick ?? MainMenu);
    }

    [ConsoleCommand("fm_k1", "")] public void K1(CCSPlayerController? c, CommandInfo _) => PickFor(c, 1);
    [ConsoleCommand("fm_k2", "")] public void K2(CCSPlayerController? c, CommandInfo _) => PickFor(c, 2);
    [ConsoleCommand("fm_k3", "")] public void K3(CCSPlayerController? c, CommandInfo _) => PickFor(c, 3);
    [ConsoleCommand("fm_k4", "")] public void K4(CCSPlayerController? c, CommandInfo _) => PickFor(c, 4);
    [ConsoleCommand("fm_k5", "")] public void K5(CCSPlayerController? c, CommandInfo _) => PickFor(c, 5);
    [ConsoleCommand("fm_k6", "")] public void K6(CCSPlayerController? c, CommandInfo _) => PickFor(c, 6);
    [ConsoleCommand("fm_k7", "")] public void K7(CCSPlayerController? c, CommandInfo _) => PickFor(c, 7);
    [ConsoleCommand("fm_k8", "")] public void K8(CCSPlayerController? c, CommandInfo _) => PickFor(c, 8);
    [ConsoleCommand("fm_k9", "")] public void K9(CCSPlayerController? c, CommandInfo _) => PickFor(c, 9);

    void PickFor(CCSPlayerController? c, int n)
    {
        var p = c ?? LocalHuman();
        if (p != null) Pick(p, n);
    }

    // ---------------- console commands ----------------

    [ConsoleCommand("fm_rec", "fm_rec [name] - start recording yourself")]
    public void CmdRec(CCSPlayerController? caller, CommandInfo cmd)
    {
        var name = cmd.ArgByIndex(1);
        cmd.ReplyToCommand("[FM] " + StartRec(string.IsNullOrWhiteSpace(name) ? NextName() : name));
    }

    [ConsoleCommand("fm_stop", "fm_stop - stop recording and save")]
    public void CmdStop(CCSPlayerController? caller, CommandInfo cmd) => cmd.ReplyToCommand("[FM] " + StopRec());

    [ConsoleCommand("fm_list", "fm_list - recordings for this map")]
    public void CmdList(CCSPlayerController? caller, CommandInfo cmd)
    {
        foreach (var n in Names()) cmd.ReplyToCommand("[FM] " + Describe(n));
    }

    [ConsoleCommand("fm_assign", "fm_assign <name> <t|ct> - a new bot will play the recording")]
    public void CmdAssign(CCSPlayerController? caller, CommandInfo cmd)
    {
        var team = cmd.ArgByIndex(2).ToLowerInvariant();
        if (team != "t" && team != "ct") { cmd.ReplyToCommand("usage: fm_assign <name> <t|ct>"); return; }
        Assign(cmd.ArgByIndex(1), team, s => Server.PrintToConsole("[FM] " + s));
    }

    [ConsoleCommand("fm_go", "fm_go - respawn assigned bots and start all replays")]
    public void CmdGo(CCSPlayerController? caller, CommandInfo cmd)
    {
        cmd.ReplyToCommand("[FM] " + Play());
        _api?.RaiseBotsStarted();
    }

    // ---------------- one key per action (keys are set in the launcher) ----------------

    void Tell(CCSPlayerController? caller, string center, string chat)
    {
        var p = caller ?? LocalHuman();
        if (p == null) return;
        if (!Overlay) p.PrintToCenter(center);
        Say(p, chat);
    }

    [ConsoleCommand("fm_rectoggle", "fm_rectoggle - record a movement under the next free name / stop and save it")]
    public void CmdRecToggle(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (_recName != null) { Tell(caller, "Movement recording", StopRec()); return; }
        var name = NextName();
        // over bots the recording starts with them, half a second later
        if (_replays.Count > 0) { Tell(caller, $"REC {name}", RecordOver(name)); return; }
        var msg = StartRec(name);
        Tell(caller, _recName != null ? $"REC {name}" : "Not recording", msg);
    }

    [ConsoleCommand("fm_cancel", "fm_cancel - cancel the movement or demo being recorded (nothing is saved)")]
    public void CmdCancel(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (_recName != null) Tell(caller, "Movement cancelled", CancelRec("cancelled"));
        else if (_take != null) Tell(caller, "Demo cancelled", CancelTake("cancelled"));
        else Tell(caller, "Not recording", "nothing is recording");
    }

    // ---------------- lag check (F6) ----------------
    // fm_lag: the launcher sees the line in perf\marks.txt, writes perf\lag_<time>.txt with the likely
    // causes and sends them back with fm_note
    PerfLog _perf = null!;

    [ConsoleCommand("fm_lag", "fm_lag - mark a lag: the launcher looks at the last 30 s and names likely causes")]
    public void CmdLag(CCSPlayerController? caller, CommandInfo cmd)
    {
        try
        {
            Directory.CreateDirectory(FakeDemoPaths.Perf);
            if (PerfSpikes.Session is not { } session) return;
            File.AppendAllText(Path.Combine(FakeDemoPaths.Perf, "marks.txt"),
                $"{DateTimeOffset.UtcNow:O},{session},{Environment.ProcessId}\n");
        }
        catch (Exception e) { Server.PrintToConsole($"[FM] lag mark not written: {e.Message}"); return; }
        if ((caller ?? LocalHuman()) is { } p) Say(p, "lag marked, the launcher looks at the last 30 s...");
    }

    [ConsoleCommand("fm_note", "fm_note <text> - a line in your chat (the launcher's lag check)")]
    public void CmdNote(CCSPlayerController? caller, CommandInfo cmd)
    {
        if ((caller ?? LocalHuman()) is { } p) Say(p, cmd.ArgString.Trim().Trim('"'));
    }

    [ConsoleCommand("fm_bots", "fm_bots - start the assigned bots (Once / Loop as set) or stop them")]
    public void CmdBots(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (_replays.Any(r => r.Running || r.WaitingToStart) || _looping || _starting) { Tell(caller, "Bots stopped", Halt()); return; }
        if (!_replays.Any(r => r.Bot is { IsValid: true })) { Tell(caller, "No bots assigned", "no bots assigned: Movements › a movement › Assign to a bot"); return; }
        Tell(caller, _loop ? "Bots: loop" : "Bots: once", Play());
        _api?.RaiseBotsStarted();
    }

    [ConsoleCommand("fm_loop", "fm_loop - bots play once / in a loop (restarts them if they play)")]
    public void CmdLoop(CCSPlayerController? caller, CommandInfo cmd)
    {
        SetLoop(!_loop);
        var playing = _replays.Any(r => r.Running || r.WaitingToStart) || _looping || _starting;
        Tell(caller, _loop ? "Bots play: Loop" : "Bots play: Once", playing ? Play() : $"bots will play {(_loop ? "in a loop" : "once")}");
        if (playing) _api?.RaiseBotsStarted();
    }

    [ConsoleCommand("fm_halt", "fm_halt - stop all replays")]
    public void CmdHalt(CCSPlayerController? caller, CommandInfo cmd) => cmd.ReplyToCommand("[FM] " + Halt());

    [ConsoleCommand("fm_clear", "fm_clear - forget all assignments")]
    public void CmdClear(CCSPlayerController? caller, CommandInfo cmd) => cmd.ReplyToCommand("[FM] " + Clear());

    [ConsoleCommand("fm_del", "fm_del <name> - delete a recording")]
    public void CmdDel(CCSPlayerController? caller, CommandInfo cmd) => cmd.ReplyToCommand("[FM] " + Delete(cmd.ArgByIndex(1)));

    // BACKSPACE (fd_botkick) kicks the cfg's named bots, then this, then bot_quota 0. FakeMimic's bots get
    // random names, and lowering bot_quota while any bot is left kicks GOTV too, so they go here at once
    [ConsoleCommand("fm_kickall", "fm_kickall - remove every bot (GOTV stays)")]
    public void CmdKickAll(CCSPlayerController? caller, CommandInfo cmd)
    {
        Halt();
        _replays.Clear();
        // through Kick: it sets bot_quota too, a plain disconnect left the quota and the game added a new bot
        Kick(FakeDemoPlayers.All().Where(p => p is { IsValid: true, IsBot: true, IsHLTV: false }).ToList());
    }

    [ConsoleCommand("fm_where", "fm_where - positions of all players (debug)")]
    public void CmdWhere(CCSPlayerController? caller, CommandInfo cmd)
    {
        foreach (var p in FakeDemoPlayers.All().Where(p => p is { IsValid: true, IsHLTV: false }))
        {
            var o = p.PlayerPawn.Value?.AbsOrigin;
            var r = _replays.FirstOrDefault(x => x.Bot is { IsValid: true } b && b.EntityHandle.Raw == p.EntityHandle.Raw);
            var ws = p.PlayerPawn.Value?.WeaponServices;
            var wpn = ws?.ActiveWeapon.Value;
            var inventory = ws == null ? "" : string.Join(",", ws.MyWeapons.Select(h => h.Value)
                .Where(w => w is { IsValid: true }).Select(w => w!.AttributeManager.Item.ItemDefinitionIndex));
            cmd.ReplyToCommand($"[FM] {p.PlayerName} alive={p.PawnIsAlive} hp={p.PlayerPawn.Value?.Health} speed={p.PlayerPawn.Value?.AbsVelocity.Length2D():0} pos={o?.X:0},{o?.Y:0},{o?.Z:0} weapon={wpn?.DesignerName}:{wpn?.Clip1} col={p.PlayerPawn.Value?.Collision.CollisionGroup} def={wpn?.AttributeManager.Item.ItemDefinitionIndex} inv={inventory}" +
                               (r != null && _bc != null ? $" replay={r.Name} {(r.PausedAt >= 0 ? r.PausedAt : _bc.IsReplaying(p.Slot) ? Cursor(r) : -1)}/{r.Length}{(r.PausedAt >= 0 ? " paused" : "")}" : ""));
        }
    }

    [ConsoleCommand("fm_slots", "fm_slots - every player controller slot and what CounterStrikeSharp says of it (debug)")]
    public void CmdSlots(CCSPlayerController? caller, CommandInfo cmd)
    {
        cmd.ReplyToCommand($"[FM] MaxPlayers={Server.MaxPlayers} GetPlayers={Utilities.GetPlayers().Count} All={FakeDemoPlayers.All().Count}");
        for (var i = 1; i <= 64; i++)
        {
            var c = Utilities.GetPlayerFromIndex(i);
            if (c == null) continue;
            cmd.ReplyToCommand($"[FM] index {i} valid={c.IsValid} slot={c.Slot} '{c.PlayerName}' bot={c.IsBot} hltv={c.IsHLTV} connected={c.Connected} userid={c.UserId}");
        }
    }
}
