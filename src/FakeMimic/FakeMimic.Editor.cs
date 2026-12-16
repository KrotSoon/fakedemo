using CounterStrikeSharp.API.Core;
using FakeMimicApi;

namespace FakeMimic;

public partial class FakeMimic
{
    // Only the header is needed for the timeline. Never load replay histories on menu open.
    static int DurationTicks(string path, List<string> equipment, bool plainWeaponsOnly = false)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            var magic = r.ReadString();
            if (magic == "FMR2") r.BaseStream.Position += 12;
            else if (magic != "FMR1") return 0;
            r.ReadInt32();
            var count = r.ReadInt32();
            if (count is < 0 or > 1024) return 0;
            for (var i = 0; i < count; ++i)
            {
                var item = SplitItem(r.ReadString());
                if (!plainWeaponsOnly || item.Sub == null) equipment.Add(item.Base);
            }
            return Math.Max(0, r.ReadInt32());
        }
        catch (IOException) { return 0; }
    }

    object SceneRow(string name)
    {
        var e = EditsOf(name);
        var team = AssignedTeamIndex(name);
        var equipment = new List<string>();
        var duration = DurationTicks(PathOf(name), equipment);
        var replay = _replays.FirstOrDefault(r => r.Name == name && r.Running);
        int? cursor = replay?.Bot is { IsValid: true } && _bc != null ? replay.StartOffset + Math.Max(0, Cursor(replay)) : null;
        return new { name, team, offset = e.OffsetTicks, die = e.DieAtEnd,
            duration, equipment, cursor, model = ModelName(e.Model),
            portrait = Portrait(e.Model == "" ? DefaultPortrait : e.Model, team == 1 ? 3 : 2) };
    }

    void RefreshScene(CCSPlayerController p)
    {
        if (_companion != null && _inOverlay)
        {
            var dispatching = ReferenceEquals(_menu, _companion);
            Emit(_companion = BuildMainMenu(), true);
            if (dispatching) _menu = _companion;
        }
        else if (_menu?.Main == true) Reshow(p, "FakeMimic", MainMenu);
    }

    // ui_<revision>_<operation>_<zero-based row indices>_<value>. No file names from the webview.
    void DesktopClick(CCSPlayerController p, string id)
    {
        var a = id.Split('_');
        if (_menu is not { } m || a.Length != 5 || !int.TryParse(a[1], out var revision)
            || m.Revision != revision || !int.TryParse(a[4], out var value)) return;
        var op = a[2];
        if (op == "loop" && m.Main) { SetLoop(!_loop); RefreshScene(p); return; }
        if (op == "back") { CmdDesktopBack(p, m); return; }
        if (op == "folderDelete")
        {
            if (m.Desktop != null && int.TryParse(a[3], out int i) && i >= 0 && i < m.Desktop.Count
                && m.Desktop[i].FolderDelete is { } action) Run(p, action);
            return;
        }
        if (op == "row")
        {
            if (m.Desktop == null || !int.TryParse(a[3], out int i) || i < 0 || i >= m.Desktop.Count) return;
            var item = m.Desktop[i];
            if (item.Kind == ApiRowKind.Info) return;
            if (value is 0 or 1 && item.Movement is { } movement)
                AssignDefaultBot(p, movement, value == 0 ? "t" : "ct", fromList: true);
            else if (value == -1 && item.Count == 0) Run(p, item.Pick);
            else if (value >= 0 && value < item.Count && item.Choose != null) Run(p, pl => item.Choose(pl, value));
            return;
        }
        if (!m.Main || m.Names == null) return;
        if (op == "record" && _recName == null && _take == null)
        {
            var next = NextName();
            Run(p, pl => Say(pl, _replays.Count > 0 ? RecordOver(next) : StartRec(next)));
            return;
        }
        if (op == "folders") { Run(p, CategoriesMenu); return; }
        if (op == "new") { Run(p, NewFolder); return; }
        if (op == "undo") { UndoScene(p); return; }
        var names = new List<string>();
        foreach (var token in a[3].Split(','))
        {
            if (!int.TryParse(token, out var i) || i < 0 || i >= m.Names.Length) return;
            var n = m.Names[i];
            if (!File.Exists(PathOf(n))) { RefreshScene(p); return; }
            if (!names.Contains(n)) names.Add(n);
        }
        if (names.Count == 0) return;
        var name = names[0];
        switch (op)
        {
            case "details": Run(p, pl => RecordingMenu(pl, name)); return;
            case "model": Run(p, pl => ModelCatalog(pl, name)); return;
            case "skins": Run(p, pl => SkinsMenu(pl, name, modernBack: true)); return;
            case "botname" when names.Count == 1:
                var source = MapDir;
                Run(p, pl => AskText(pl, "Имя бота", (who, text) => {
                    if (source == MapDir) ChangeMovementBotName(who, name, text);
                    else { Say(who, "Folder changed"); MainMenu(who); }
                }, raw: true));
                return;
            case "botnameclear" when names.Count == 1:
                ChangeMovementBotName(p, name, "");
                return;
            case "rec": Run(p, pl => ReRecord(pl, name)); return;
            case "rename":
                Run(p, pl => AskText(pl, "New name", (who, text) => { Say(who, Rename(name, text)); MainMenu(who); }));
                return;
            case "duplicate":
                var copy = NextName();
                if (File.Exists(EditsPathOf(copy))) { Say(p, "settings already exist for " + copy); return; }
                File.Copy(PathOf(name), PathOf(copy));
                if (File.Exists(EditsPathOf(name))) File.Copy(EditsPathOf(name), EditsPathOf(copy));
                break;
            case "groupdelete":
                foreach (var n in names)
                {
                    try { Say(p, Delete(n)); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    { Say(p, $"Could not delete {n}: {ex.Message}"); }
                }
                break;
            case "delete":
                var folder = MapDir;
                Run(p, pl => Show(pl, new Menu(names.Count == 1 ? $"Delete {name}?" : $"Delete {names.Count} movements?", new() {
                    new(names.Count == 1 ? "Delete movement" : $"Delete {names.Count} movements", who => {
                        if (folder != MapDir) { Say(who, "Folder changed, nothing deleted"); MainMenu(who); return; }
                        foreach (var n in names)
                        {
                            try { Say(who, Delete(n)); }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                            { Say(who, $"Could not delete {n}: {ex.Message}"); }
                        }
                        MainMenu(who);
                    }, Accent: true)
                }, Back: MainMenu)));
                return;
            case "team" when value is 0 or 1:
                foreach (var n in names) AssignDefaultBot(p, n, value == 0 ? "t" : "ct", fromList: true);
                return;
            case "remove":
                var bots = _replays.Where(r => names.Contains(r.Name) && r.Bot is { IsValid: true }).Select(r => r.Bot!).ToList();
                _replays.RemoveAll(r => names.Contains(r.Name));
                Kick(bots);
                break;
            case "copy": _appearance = Load(name).ForBot(); Say(p, "Copied appearance: " + name); return;
            // Group payload: relative ticks biased by 38400, then team, death and paste flags.
            case "group" when value is >= 0 and < 1843224:
            case "paste" when _appearance != null:
            case "offset" when value is >= -38400 and <= 38400:
            case "shift" when value is >= -38400 and <= 38400:
            case "die":
            case "here":
            case "reset":
                var before = names.ToDictionary(n => n, EditsOf);
                var team = value / 6 % 4;
                var death = value / 2 % 3;
                if (op == "group" && value % 2 == 1 && _appearance == null)
                { Say(p, "Copy appearance first"); return; }
                foreach (var n in names)
                {
                    if (op == "here") { Say(p, PutPathHere(n)); continue; }
                    if (op == "reset") { Say(p, ResetPath(n)); continue; }
                    if (op == "paste") { Save(n, _appearance!); Refresh(n, _ => true, gloves: true); continue; }
                    var e = EditsOf(n);
                    if (op == "group")
                    {
                        e.OffsetTicks = Math.Clamp(e.OffsetTicks + value / 24 - 38400, -38400, 38400);
                        if (death != 0) e.DieAtEnd = death == 2;
                        if (value % 2 == 1) e.Skins = _appearance!.Empty ? "" : _appearance.ToString();
                    }
                    else if (op == "die") e.DieAtEnd = value != 0;
                    else e.OffsetTicks = Math.Clamp((op == "shift" ? e.OffsetTicks : 0) + value, -38400, 38400);
                    e.Save(EditsPathOf(n));
                    Reload(n);
                    if (op == "group" && value % 2 == 1) Refresh(n, _ => true, gloves: true);
                }
                _undo = (MapDir, before, names.ToDictionary(n => n, n => File.GetLastWriteTimeUtc(EditsPathOf(n))));
                if (op == "group" && team is 1 or 2)
                    foreach (var n in names) AssignDefaultBot(p, n, team == 1 ? "t" : "ct", fromList: true);
                if (op == "group" && team == 3) goto case "remove";
                break;
            default: return;
        }
        RefreshScene(p);
    }

    SkinSet? _appearance;
    (string Folder, Dictionary<string, RecordingEdits> Before, Dictionary<string, DateTime> Stamp)? _undo;
    void UndoScene(CCSPlayerController p)
    {
        if (_undo is not { } u || u.Folder != MapDir || u.Stamp.Any(pair =>
            !File.Exists(PathOf(pair.Key)) || File.GetLastWriteTimeUtc(EditsPathOf(pair.Key)) != pair.Value))
        { Say(p, "No unchanged edit to undo"); return; }
        _undo = null;
        foreach (var (name, e) in u.Before)
        {
            var skinsChanged = EditsOf(name).Skins != e.Skins;
            e.Save(EditsPathOf(name));
            Reload(name);
            if (skinsChanged) Refresh(name, _ => true, gloves: true);
        }
        RefreshScene(p);
    }

    void CmdDesktopBack(CCSPlayerController p, Menu m) =>
        Run(p, m.Back ?? m.Items.LastOrDefault(item => item.Text == "← Back")?.Pick ?? MainMenu);

    void ModelCatalog(CCSPlayerController p, string name)
    {
        var team = AssignedTeamIndex(name);
        var current = EditsOf(name).Model;
        var used = _replays.Where(r => r.Bot is { IsValid: true })
            .GroupBy(r => (Team: (int)r.Bot!.TeamNum, Model: r.Edits.Model))
            .ToDictionary(g => g.Key, g => g.Count());
        var rows = new List<MenuItem>();
        foreach (var side in new[] { "t", "ct" })
        {
            int number = side == "t" ? 2 : 3;
            var models = _models.Where(x => FactionFits(FactionOf(x), side)).Prepend("").ToList();
            rows.Add(new(side.ToUpperInvariant(), _ => { }) {
                Kind = ApiRowKind.Cards, Selected = team == number - 2 ? models.IndexOf(current) : -1,
                Cards = models.Select(x => new ApiCard(x == "" ? DefaultPortrait : x, number, ModelName(x),
                    $"{(x == "" ? "Map" : FactionName(FactionOf(x)))} · {used.GetValueOrDefault((number, x))} ботов")).ToList(),
                Choose = (pl, i) => { MainMenu(pl); AssignWithModel(pl, name, side, models[i], fromList: true); }
            });
        }
        Show(p, new Menu("Model · " + name, new() { new("Choose bot model ›", pl => PlayOnBotMenu(pl, name)) },
            Back: MainMenu) { View = team == 1 ? "modelsCT" : "modelsT", Desktop = rows });
    }
}
