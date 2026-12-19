// FakeDirector - take log for FakeMimic (separate add-on plugin).
// Every take FakeMimic records (bots + tv_record) is written to Documents/FakeDemo/takes/<map>/<folder>/takes.json:
// demo name, when, how long, which recordings, bots and models played, a verdict and a note.
// FakeMimic's main menu gets "Demos ›": the takes of a folder (filter by verdict), and a card per take with the
// bots' portraits, Watch, the verdict, a preview on the map (glowing bots at their starts + their routes,
// only for the player, never in a demo), a jump to a bot's start, a note, Show in folder and Delete.
// Talks to FakeMimic only through FakeMimicApi ("fakemimic:api").
using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Utils;
using FakeMimicApi;
using Microsoft.Extensions.Logging;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace FakeDirector;

public class TakeRecord
{
    public string Demo { get; set; } = "";
    public DateTime Started { get; set; }
    public double Seconds { get; set; }
    public List<TakeBot> Bots { get; set; } = new();
    public int Stars { get; set; }               // 0 = not rated, 1..5
    public string Note { get; set; } = "";
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
    // the first take log of 0.6.1 builds had a verdict instead of stars: read, turned into stars, not written
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Best { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public string? Verdict { get; set; }
}

public class FakeDirector : BasePlugin
{
    public override string ModuleName => "FakeDirector";
    public override string ModuleVersion => GetType().Assembly.GetName().Version?.ToString(3) ?? "?";
    public override string ModuleAuthor => "fakedemo";
    public override string ModuleDescription => "Take log for FakeMimic";

    static readonly PluginCapability<IFakeMimicApi> FakeMimic = new(IFakeMimicApi.Capability);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    IFakeMimicApi? _fm;

    public override void Load(bool hotReload)
    {
        // every 2 s: a hot reload of this plugin, or of FakeMimic alone, hooks into the new FakeMimic again
        AddTimer(2f, Hook, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        RegisterListener<Listeners.OnMapStart>(_ => { _ghosts.Clear(); _preview = _previewFolder = null; _previewBots = new(); _folder = null; });
        // the preview is only for the player: GOTV and bots never get it
        RegisterListener<Listeners.CheckTransmit>(infos =>
        {
            if (_ghosts.Count == 0) return;
            foreach (var (info, player) in infos)
            {
                if (player is { IsValid: true, IsBot: false, IsHLTV: false }) continue;
                foreach (var e in _ghosts) info.TransmitEntities.Remove(e);
            }
        });
    }

    public override void OnAllPluginsLoaded(bool hotReload) => Hook();

    // once per FakeMimic instance; a hot reload of this plugin alone does not call OnAllPluginsLoaded, so Load hooks too
    Func<ApiMenuItem>? _menuRow;

    void Hook()
    {
        var fm = FakeMimic.Get();
        if (ReferenceEquals(fm, _fm)) return;
        Unhook();
        if (fm == null) return;
        if (fm.Version != IFakeMimicApi.CurrentVersion)
        {
            Logger.LogWarning("FakeMimic API {Have}, FakeDirector was built for {Want}: install matching versions", fm.Version, IFakeMimicApi.CurrentVersion);
            return;
        }
        _fm = fm;
        fm.TakeStarted += OnTakeStarted;
        fm.BotsStarted += ClearPreview;
        fm.BotsStopped += ClearPreview;
        fm.MapCleared += OnMapCleared;
        fm.TakeStopped += OnTakeStopped;
        _menuRow = () => new ApiMenuItem("Demos ›", p => { _folder = null; TakesMenu(p); })
            { Bind = "fm_open demos", Value = DisplayTakes(LogPath(Server.MapName, fm.Folder), out var error).Count.ToString() + (error == null ? "" : " (!)") };
        fm.AddMainMenuItem(_menuRow);
    }

    void OnTakeStarted(TakeInfo _) => ClearPreview();

    void Unhook()
    {
        if (_fm is not { } fm) return;
        fm.TakeStarted -= OnTakeStarted;
        fm.BotsStarted -= ClearPreview;
        fm.BotsStopped -= ClearPreview;
        fm.MapCleared -= OnMapCleared;
        fm.TakeStopped -= OnTakeStopped;
        if (_menuRow != null) fm.RemoveMainMenuItem(_menuRow);
        _menuRow = null;
        _fm = null;
        ClearPreview();
    }

    public override void Unload(bool hotReload)
    {
        StopPreview();
        Unhook();
    }

    // ---------------- storage ----------------

    static string MapTakes => Path.Combine(FakeDemoPaths.Takes, Server.MapName);

    string LogPath(string map, string folder) => Path.Combine(FakeDemoPaths.Takes, map, folder, "takes.json");

    // the folder the Takes screens show: FakeMimic's current one until another is picked there
    string? _folder;
    string Folder => _folder ?? _fm?.Folder ?? "default";
    string CurrentLog => LogPath(Server.MapName, Folder);

    List<TakeRecord> Load(string path)
    {
        List<TakeRecord> takes;
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            takes = JsonSerializer.Deserialize<List<TakeRecord>>(input)
                ?? throw new InvalidDataException($"Invalid demo journal: {path}");
            if (takes.Any(t => t == null || !TakeStorage.SafeDemo(t.Demo) || t.Note == null ||
                t.Stars is < 0 or > 5 || t.Bots == null || t.Bots.Any(b => b == null)))
                throw new InvalidDataException($"Invalid demo journal record: {path}");
        }
        catch (FileNotFoundException) { return new(); }
        catch (JsonException ex) { throw new InvalidDataException($"Invalid demo journal: {path}", ex); }
        foreach (var t in takes.Where(t => t.Stars == 0 && (t.Best || !string.IsNullOrEmpty(t.Verdict))))
            t.Stars = t.Best ? 5 : t.Verdict switch { "good" => 4, "ok" => 3, "bad" => 1, _ => 0 };
        foreach (var t in takes) (t.Best, t.Verdict) = (false, null);
        return takes;
    }

    List<TakeRecord> DisplayTakes(string path, out string? error)
    {
        try
        {
            // Keep path failures inside the same error boundary as journal reads.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            error = null;
            return Load(path);
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex))
        { error = ex.Message; return new(); }
    }

    void ChangeLog(string path, Action<List<TakeRecord>, StorageFiles> change) => TakeStorage.Locked(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var takes = Load(path);
        using var tx = new StorageFiles();
        change(takes, tx);
        tx.StageWrite(path, stream => JsonSerializer.Serialize(stream, takes, Json));
        tx.Commit();
        return true;
    });

    static TakeRecord SelectedTake(List<TakeRecord> takes, string demo, DateTime? started = null)
    {
        var matches = takes.Where(t => string.Equals(t.Demo, demo, StringComparison.OrdinalIgnoreCase) &&
            (started == null || t.Started == started)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : throw new IOException($"Demo '{demo}' changed or is ambiguous; refresh the list.");
    }

    void EditTake(CCSPlayerController player, string path, TakeRecord selected, Action<TakeRecord> edit)
    {
        try { ChangeLog(path, (all, _) => edit(SelectedTake(all, selected.Demo, selected.Started))); }
        catch (Exception ex) when (StorageFiles.IsFailure(ex)) { _fm?.Say(player, ex.Message); }
    }

    readonly Queue<TakeInfo> _pendingTakes = new();

    void SaveTake(TakeInfo info)
    {
        var path = LogPath(info.Map, info.Folder);
        ChangeLog(path, (takes, _) =>
        {
            if (takes.Any(t => string.Equals(t.Demo, info.Demo, StringComparison.OrdinalIgnoreCase) && t.Started == info.Started))
                return; // same event retried, not another row
            takes.Add(new TakeRecord
            {
                Demo = info.Demo,
                Started = info.Started,
                Seconds = ((info.Stopped ?? DateTime.Now) - info.Started).TotalSeconds,
                Bots = info.Bots.ToList(),
            });
        });
    }

    void OnTakeStopped(TakeInfo info)
    {
        if (info.Cancelled) return;
        try { SaveTake(info); }
        catch (Exception original) when (StorageFiles.IsFailure(original))
        {
            _pendingTakes.Enqueue(info);
            var recovery = "Metadata pending in memory until game exit.";
            try
            {
                var path = PendingPath(info);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                StorageFiles.Write(path, stream => JsonSerializer.Serialize(stream, info, Json));
                recovery = $"Metadata saved in {path}.";
            }
            catch (Exception ex) when (StorageFiles.IsFailure(ex)) { Logger.LogWarning("Demo metadata recovery: {Message}", ex.Message); }
            throw new IOException($"{original.Message} {recovery} Retry with fd_savetakes.", original);
        }
    }

    static string PendingRoot => Path.Combine(FakeDemoPaths.Takes, "_pending");
    static string PendingPath(TakeInfo info) => Path.Combine(PendingRoot,
        $"{info.Started.Ticks}-{info.Demo}.json");

    [CounterStrikeSharp.API.Core.Attributes.Registration.ConsoleCommand("fd_savetakes", "fd_savetakes - retry failed demo journal entries")]
    public void CmdSaveTakes(CCSPlayerController? caller, CounterStrikeSharp.API.Modules.Commands.CommandInfo cmd)
    {
        var messages = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var count = _pendingTakes.Count;
        for (int i = 0; i < count; i++)
        {
            var info = _pendingTakes.Dequeue();
            try { RetryTake(info, PendingPath(info)); }
            catch (Exception ex) when (StorageFiles.IsFailure(ex)) { _pendingTakes.Enqueue(info); messages.Add(ex.Message); }
        }
        if (Directory.Exists(PendingRoot))
            foreach (var file in Directory.EnumerateFiles(PendingRoot, "*.json"))
                try
                {
                    if (seen.Contains(file)) continue;
                    var info = JsonSerializer.Deserialize<TakeInfo>(File.ReadAllText(file));
                    if (info == null || info.Cancelled || info.Bots == null || !TakeStorage.SafeDemo(info.Demo) ||
                        !StorageFiles.SafeName(info.Map) || !StorageFiles.SafeName(info.Folder))
                        throw new InvalidDataException($"Invalid pending demo metadata: {file}");
                    RetryTake(info, file);
                }
                catch (Exception ex) when (StorageFiles.IsFailure(ex) || ex is JsonException) { messages.Add(ex.Message); }
        cmd.ReplyToCommand("[FakeDirector] " + (messages.Count == 0 ? $"journal retries saved: {seen.Count}" : string.Join("; ", messages)));

        void RetryTake(TakeInfo info, string file)
        {
            SaveTake(info);
            seen.Add(file);
            File.Delete(file);
        }
    }

    string? DemoFile(string demo) => TakeStorage.FindDemo(Server.GameDirectory, demo);

    // folders of this map that have takes, the shown one first
    List<string> Folders()
    {
        var list = new List<string> { Folder };
        if (Directory.Exists(MapTakes))
            list.AddRange(Directory.GetDirectories(MapTakes).Select(Path.GetFileName).OfType<string>()
                .Where(f => DisplayTakes(LogPath(Server.MapName, f), out var error).Count > 0 || error != null).Order());
        if (_fm != null) list.Add(_fm.Folder);
        return list.Distinct().ToList();
    }

    static ApiTone Tone(TakeRecord t) => t.Stars switch
    {
        5 => ApiTone.Gold, 4 => ApiTone.Good, 3 => ApiTone.Ok, 1 or 2 => ApiTone.Bad, _ => ApiTone.None,
    };

    static string StarText(int stars) => stars > 0 ? new string('★', stars) + " " : "";

    string Short(string demo) => demo.StartsWith(Folder + "_") ? demo[(Folder.Length + 1)..] : demo;

    // ---------------- list ----------------
    static readonly string[] Sorts = { "Newest", "Most ★" };
    int _sort;
    const int PerPage = 5;
    const int ShownFolders = 3;

    int _returnPage;
    void TakesMenu(CCSPlayerController p, int page = 0)
    {
        if (_fm == null) return;
        var folders = Folders();
        var many = folders.Count > ShownFolders;
        var shown = folders.Take(ShownFolders).ToList();
        var takes = DisplayTakes(CurrentLog, out var error);
        takes.Reverse();   // newest first
        if (_sort == 1) takes = takes.OrderByDescending(t => t.Stars).ToList();   // stable: newest first among equal
        var pages = Math.Max(1, (takes.Count + PerPage - 1) / PerPage);
        page = Math.Clamp(page, 0, pages - 1);

        var items = new List<ApiMenuItem>
        {
            new("Folder", _ => { })
            {
                Kind = ApiRowKind.Choice, Options = shown.Append(many ? "All ›" : "").Where(o => o != "").ToList(), Selected = 0,
                Choose = (pl, i) => { if (i < shown.Count) { _folder = shown[i]; TakesMenu(pl); } else FoldersMenu(pl); },
            },
            new("Sort", _ => { })
            {
                Kind = ApiRowKind.Choice, Options = Sorts, Selected = _sort,
                Choose = (pl, i) => { _sort = i; TakesMenu(pl); },
            },
        };
        _returnPage = page;
        ApiMenuItem Entry(TakeRecord t) =>
            new ApiMenuItem($"{StarText(t.Stars)}{Short(t.Demo)} · {t.Started:HH:mm}", pl => { _bot = -1; TakeMenu(pl, t.Demo); })
            {
                Value = $"{t.Seconds:0.0} s", Tone = Tone(t), Faded = DemoFile(t.Demo) == null,
            };
        items.AddRange(takes.Skip(page * PerPage).Take(PerPage).Select(Entry));
        if (takes.Count == 0)
            items.Add(new(error ?? "No demos here yet: Record demo on the main screen", _ => { }) { Kind = ApiRowKind.Info });
        if (pages > 1) items.Add(new($"More ({page + 1}/{pages})", pl => TakesMenu(pl, (page + 1) % pages)));
        if (!_fm.DesktopAvailable) { _fm.ShowMenu(p, "Demos", items, pl => _fm.OpenModulesMenu(pl)); return; }
        var desktop = items.Take(error == null ? 2 : 3).ToList();
        var path = CurrentLog;
        foreach (var t in takes)
        {
            desktop.Add(Entry(t));
            desktop.Add(new("Rating", _ => { }) {
                Kind = ApiRowKind.Stars, Options = Enumerable.Repeat("★", 5).ToList(), Selected = t.Stars - 1,
                Choose = (pl, i) => {
                    EditTake(pl, path, t, take => take.Stars = take.Stars == i + 1 ? 0 : i + 1);
                    TakesMenu(pl, page);
                }
            });
            desktop.Add(new("Preview", pl => { if (_preview == t.Demo) StopPreview(); else Preview(pl, t); TakesMenu(pl, page); }) { On = _preview == t.Demo });
            desktop.Add(new("Watch", pl => { if (DemoFile(t.Demo) != null) WatchMenu(pl, t.Demo, who => TakesMenu(who, page)); else TakesMenu(pl, page); }));
            desktop.Add(new("Folder", pl => {
                if (DemoFile(t.Demo) is { } file) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
                TakesMenu(pl, page);
            }));
            desktop.Add(new("Delete demo…", pl => ConfirmDelete(pl, t.Demo, who => TakesMenu(who, page)), Accent: true));
        }
        _fm.ShowDesktop(p, "Demos", items, pl => _fm.OpenModulesMenu(pl), "demos", desktop);
    }

    void FoldersMenu(CCSPlayerController p, int page = 0)
    {
        if (_fm == null) return;
        var folders = Folders().Order().ToList();
        const int perPage = 7;
        var pages = Math.Max(1, (folders.Count + perPage - 1) / perPage);
        page = Math.Clamp(page, 0, pages - 1);
        var items = folders.Skip(page * perPage).Take(perPage).Select(f => new ApiMenuItem(f, pl => { _folder = f; TakesMenu(pl); })
        {
            Value = DisplayTakes(LogPath(Server.MapName, f), out var error).Count.ToString() + (error == null ? "" : " (!)"), On = f == Folder,
        }).ToList();
        if (pages > 1) items.Add(new($"More ({page + 1}/{pages})", pl => FoldersMenu(pl, (page + 1) % pages)));
        _fm.ShowDesktop(p, $"Demos on {Server.MapName}", items, pl => TakesMenu(pl), "list",
            folders.Select(f => new ApiMenuItem(f, pl => { _folder = f; TakesMenu(pl); }) { On = f == Folder }).ToList());
    }

    // ---------------- one take ----------------
    int _bot = -1;   // the bot picked on the card

    void TakeMenu(CCSPlayerController p, string demo)
    {
        if (_fm == null) return;
        var path = CurrentLog;
        var takes = DisplayTakes(path, out _);
        var t = takes.FirstOrDefault(x => x.Demo == demo);
        if (t == null) { TakesMenu(p); return; }
        var file = DemoFile(demo);
        if (_bot >= t.Bots.Count) _bot = -1;
        void Change(CCSPlayerController pl, Action<TakeRecord> change) { EditTake(pl, path, t, change); TakeMenu(pl, demo); }
        var bytes = file != null ? new FileInfo(file).Length : 0;
        var size = file == null ? "demo file is gone" : bytes < 1048576 ? $"{bytes / 1024} KB" : $"{bytes / 1048576.0:0.#} MB";
        var picked = _bot >= 0 ? t.Bots[_bot] : null;

        var items = new List<ApiMenuItem>
        {
            new("Bots", _ => { })
            {
                Kind = ApiRowKind.Cards, Selected = _bot,
                Cards = t.Bots.Select(b => new ApiCard(b.Model, b.Team, b.BotName, b.Recording)).ToList(),
                Choose = (pl, i) => { _bot = _bot == i ? -1 : i; TakeMenu(pl, demo); },
            },
            new($"{t.Started:dd.MM HH:mm} · {t.Seconds:0.0} s · {size}", _ => { }) { Kind = ApiRowKind.Info },
            new("▶ Watch", pl => { if (file != null) WatchMenu(pl, demo); else { _fm.Say(pl, $"'{demo}.dem' is not in the game folder any more"); TakeMenu(pl, demo); } })
            {
                Kind = ApiRowKind.Primary, Faded = file == null,
            },
            new("Rating", _ => { })
            {
                Kind = ApiRowKind.Stars, Options = Enumerable.Repeat("★", 5).ToList(), Selected = t.Stars - 1,
                // the last lit star again: not rated
                Choose = (pl, i) => Change(pl, fresh => fresh.Stars = fresh.Stars == i + 1 ? 0 : i + 1),
            },
            new("Preview: bots play it", pl => { if (_preview == demo) StopPreview(); else Preview(pl, t); TakeMenu(pl, demo); })
            {
                Kind = ApiRowKind.Toggle, On = _preview == demo, Divider = true,
            },
            new("Go to the bot's start", pl =>
            {
                if (picked != null) GoToStart(pl, picked);
                else _fm.Say(pl, "pick a bot in the row above first");
                TakeMenu(pl, demo);
            }) { Faded = picked == null, Value = picked?.BotName ?? "pick a bot" },
            new(t.Note.Length > 0 ? $"Note: {t.Note}" : "Add a note", pl => _fm.AskContext(pl, "note for this demo",
                new($"Заметка к «{demo}»", "Сохранить", "До 60 символов.", t.Note, "note"), (pl2, text) =>
            {
                Change(pl2, fresh => fresh.Note = text.Length > 60 ? text[..60] : text);
            })) { Value = "chat" },
            new("Files ›", pl => FilesMenu(pl, demo)),
        };
        _fm.ShowDesktop(p, demo, items, pl => TakesMenu(pl, _returnPage), "take", items);
    }

    void WatchMenu(CCSPlayerController p, string demo, Action<CCSPlayerController>? back = null)
    {
        if (_fm == null) return;
        var rows = new List<ApiMenuItem>
        {
            new("Leaves the map, the bots are reset", _ => { }) { Kind = ApiRowKind.Info },
            new("▶ Watch now", pl => { ClearPreview(); Watch(pl, demo); }) { Kind = ApiRowKind.Primary },
        };
        Action<CCSPlayerController> goBack = back ?? (pl => TakeMenu(pl, demo));
        if (_fm.DesktopAvailable) _fm.ShowContext(p, $"Watch {demo}?", rows, goBack,
            new($"Смотреть «{demo}»?", "Смотреть", "Текущая карта закроется. Назначения ботов сбросятся.", Row: 1));
        else _fm.ShowMenu(p, $"Watch {demo}?", rows, goBack);
    }

    // playdemo has to come from the game's own console: from the server's command buffer (also after a
    // disconnect) the server shut down and the game dropped the request, ExecuteClientCommand is refused
    // ("missing required FCVAR flag"). The launcher starts the game with netcon (-netconport / -netconpassword),
    // so the command goes in there, from a worker thread (netcon is served by the game's main loop).
    void Watch(CCSPlayerController p, string demo)
    {
        var args = Environment.GetCommandLineArgs();
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (!int.TryParse(Arg("-netconport"), out var port) || port <= 0)
        {
            _fm?.Say(p, $"start CS2 from the FakeDemo launcher to watch from here, or type in the console: playdemo {demo}");
            return;
        }
        var pass = Arg("-netconpassword");
        Task.Run(() =>
        {
            try
            {
                // the menu closes after this row ran: sent at once, the game left the map before it got
                // the closing and the menu stayed over the demo
                Thread.Sleep(300);
                using var c = new System.Net.Sockets.TcpClient("127.0.0.1", port);
                var s = c.GetStream();
                // fd_watch.cfg: through HLAE it runs V3 first (fps_max cannot change inside a demo)
                var text = System.Text.Encoding.UTF8.GetBytes((pass != null ? $"PASS {pass}\n" : "") + $"exec fd_watch\nplaydemo {demo}\n");
                s.Write(text, 0, text.Length);
                Thread.Sleep(500);
            }
            catch (Exception e) { Logger.LogWarning("playdemo over netcon failed: {Message}", e.Message); }
        });
    }

    [CounterStrikeSharp.API.Core.Attributes.Registration.ConsoleCommand("fd_watchlast", "fd_watchlast - watch the newest demo of the current folder")]
    public void CmdWatchLast(CCSPlayerController? caller, CounterStrikeSharp.API.Modules.Commands.CommandInfo cmd)
    {
        var p = caller ?? FakeDemoPlayers.All().FirstOrDefault(x => x is { IsValid: true, IsBot: false, IsHLTV: false });
        if (p == null) return;
        var last = DisplayTakes(CurrentLog, out var error).Where(t => DemoFile(t.Demo) != null).MaxBy(t => t.Started);
        if (error != null) { _fm?.Say(p, error); return; }
        if (last == null) { _fm?.Say(p, $"no demos in {Folder} yet"); return; }
        ClearPreview();
        p.PrintToCenter($"Watch {last.Demo}");
        Watch(p, last.Demo);
    }

    void FilesMenu(CCSPlayerController p, string demo)
    {
        if (_fm == null) return;
        var file = DemoFile(demo);
        _fm.ShowMenu(p, demo, new List<ApiMenuItem>
        {
            new(file != null ? Path.GetFileName(file) : "demo file is gone", _ => { }) { Kind = ApiRowKind.Info },
            new("Show in folder", pl =>
            {
                if (file != null) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
                else _fm.Say(pl, "the demo file is gone");
                FilesMenu(pl, demo);
            }) { Faded = file == null },
            new("Rename", pl => _fm.AskContext(pl, "new name of the demo",
                new("Переименовать демку", "Сохранить", "Имя файла .dem тоже изменится.", demo, "demo"), (pl2, text) =>
            {
                _fm.Say(pl2, Rename(demo, text, out var now));
                FilesMenu(pl2, now);
            })) { Value = "chat" },
            new("Delete this demo", pl => ConfirmDelete(pl, demo), Accent: true) { Divider = true },
        }, pl => TakeMenu(pl, demo));
    }

    // the .dem file and its entry; names as FakeMimic's: latin letters, digits, _ and -
    string Rename(string demo, string text, out string now)
    {
        now = demo;
        var name = new string(text.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray());
        if (!TakeStorage.SafeDemo(name)) return "a name of latin letters, digits, _ or -";
        var path = CurrentLog;
        try
        {
            ChangeLog(path, (takes, tx) =>
            {
                if (takes.Any(t => string.Equals(t.Demo, name, StringComparison.OrdinalIgnoreCase)) || DemoFile(name) != null)
                    throw new IOException($"'{name}' already exists");
                var t = SelectedTake(takes, demo);
                if (DemoFile(demo) is { } file) tx.StageMove(file, Path.Combine(Path.GetDirectoryName(file)!, name + ".dem"));
                t.Demo = name;
            });
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex))
        { return "Could not rename demo: " + ex.Message; }
        if (_preview == demo) _preview = name;
        now = name;
        return $"renamed to {name}";
    }

    void ConfirmDelete(CCSPlayerController p, string demo, Action<CCSPlayerController>? back = null)
    {
        if (_fm == null) return;
        var path = CurrentLog;
        var rows = new List<ApiMenuItem>
        {
            new($"Yes, delete {demo}.dem", pl =>
            {
                if (CurrentLog != path) { _fm.Say(pl, "Folder changed, nothing deleted"); TakesMenu(pl); return; }
                string? file = null;
                try
                {
                    ChangeLog(path, (takes, tx) =>
                    {
                        takes.Remove(SelectedTake(takes, demo));
                        file = DemoFile(demo);
                        if (file != null) tx.StageRemove(file);
                    });
                }
                catch (Exception ex) when (StorageFiles.IsFailure(ex))
                { _fm.Say(pl, "Could not delete demo: " + ex.Message); TakesMenu(pl); return; }
                if (_preview == demo) StopPreview();
                _fm!.Say(pl, file != null ? $"deleted {demo}.dem" : $"removed '{demo}' from the list (demo file was already gone)");
                TakesMenu(pl);
            }, Accent: true),
        };
        Action<CCSPlayerController> goBack = back ?? (pl => FilesMenu(pl, demo));
        if (_fm.DesktopAvailable) _fm.ShowContext(p, $"Delete {demo}.dem?", rows, goBack,
            new($"Удалить «{demo}.dem»?", "Удалить", "Удалятся файл и запись в журнале.", Danger: true));
        else _fm.ShowMenu(p, $"Delete {demo}.dem?", rows, goBack);
    }

    // ---------------- preview on the map ----------------
    // The take's bots play it again, in a loop, with all their animations (FakeMimic replaces the bots when
    // other movements are assigned now), and the routes are drawn as beams only the player sees, a gold post
    // at each start. Through walls: Wallhack (J). (Props walking the frames slid in one pose: dropped.)
    readonly List<CBaseEntity> _ghosts = new();
    string? _preview;
    const int MaxSegments = 60;
    static readonly Color RouteT = Color.FromArgb(255, 255, 150, 40), RouteCT = Color.FromArgb(255, 90, 160, 255);
    static readonly Color StartPost = Color.FromArgb(255, 228, 174, 57);

    string? _previewFolder;

    void Preview(CCSPlayerController p, TakeRecord t)
    {
        if (_fm is not { } fm) return;
        if (_preview != null) StopPreview();
        var folder = Folder;
        if (t.Bots.Count == 0 || t.Bots.Any(b => fm.Route(folder, b.Recording) is not { Path.Count: > 0 }))
        { fm.Say(p, "preview unavailable: one or more recordings are missing"); return; }
        var demo = t.Demo;
        var result = fm.PlaySetup(folder, t.Bots, () =>
        {
            if (_preview == demo && p.IsValid) fm.Say(p, $"preview of {demo}: the bots play it in a loop, J to see them through walls");
        });
        fm.Say(p, result);
        if (!result.StartsWith("go: ", StringComparison.Ordinal) && !result.StartsWith("setting up ", StringComparison.Ordinal)) return;
        _previewFolder = folder;
        _previewBots = t.Bots;
        _preview = demo;
        DrawRoutes();
    }

    List<TakeBot> _previewBots = new();

    void DrawRoutes()
    {
        foreach (var e in _ghosts.Where(e => e.IsValid)) e.Remove();
        _ghosts.Clear();
        foreach (var b in _previewBots)
        {
            if (_previewFolder == null || _fm?.Route(_previewFolder, b.Recording) is not { Path.Count: > 0 } route) continue;
            var color = b.Team == 3 ? RouteCT : RouteT;
            var step = Math.Max(1, (route.Path.Count + MaxSegments - 1) / MaxSegments);
            var prev = route.Path[0];
            for (var i = step; i < route.Path.Count + step - 1; i += step)
            {
                var next = route.Path[Math.Min(i, route.Path.Count - 1)];
                Beam(prev, next, color);
                prev = next;
            }
            Beam(route.Path[0], route.Path[0] with { Z = route.Path[0].Z + 72 }, StartPost);
        }
    }

    // every loop pass resets the map, and the game drops the routes then
    void OnMapCleared()
    {
        if (_preview != null) DrawRoutes();
    }

    void StopPreview()
    {
        if (_preview != null) _fm?.StopBots();
        ClearPreview();
    }

    void Beam(System.Numerics.Vector3 a, System.Numerics.Vector3 b, Color color)
    {
        var beam = Utilities.CreateEntityByName<CBeam>("beam");
        if (beam == null) return;
        beam.Render = color;
        beam.Width = 2.5f;
        beam.Teleport(new Vector(a.X, a.Y, a.Z + 4), new QAngle(0, 0, 0), new Vector(0, 0, 0));
        beam.EndPos.X = b.X;
        beam.EndPos.Y = b.Y;
        beam.EndPos.Z = b.Z + 4;
        beam.DispatchSpawn();
        _ghosts.Add(beam);
    }

    void ClearPreview()
    {
        foreach (var e in _ghosts.Where(e => e.IsValid)) e.Remove();
        _ghosts.Clear();
        _previewBots = new();
        _preview = null;
        _previewFolder = null;
    }

    void GoToStart(CCSPlayerController p, TakeBot b)
    {
        var route = _fm?.Route(Folder, b.Recording);
        if (route == null || route.Path.Count == 0) { _fm?.Say(p, $"'{b.Recording}' is gone"); return; }
        if (p.PlayerPawn.Value is not { IsValid: true } pawn || !p.PawnIsAlive) { _fm?.Say(p, "you must be alive"); return; }
        var at = route.Path[0];
        pawn.Teleport(new Vector(at.X, at.Y, at.Z), new QAngle(0, route.Yaw, 0), new Vector(0, 0, 0));
        _fm?.Say(p, $"at the start of '{b.Recording}' ({b.BotName})");
    }
}
