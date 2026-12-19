using CounterStrikeSharp.API.Core;
using FakeMimicApi;
using BotControllerApi;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FakeMimic;

public partial class FakeMimic
{
    // Only the header is needed for the timeline. Never load replay histories on menu open.
    static int DurationTicks(string path, List<string> equipment, bool plainWeaponsOnly = false, int primary = 0, int pistol = 0)
    {
        var start = equipment.Count;
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            var magic = r.ReadString();
            var tickSize = Unsafe.SizeOf<ReplayTick>();
            var fileTickSize = tickSize;
            if (magic == "FMR2")
            {
                fileTickSize = r.ReadInt32();
                r.BaseStream.Position += 8;
            }
            else if (magic != "FMR1") return 0;
            r.ReadInt32();
            var count = r.ReadInt32();
            if (count is < 0 or > 1024) return 0;
            bool ambiguous = false;
            for (var i = 0; i < count; ++i)
            {
                var name = r.ReadString();
                ambiguous |= Recording.IsLegacySharedClass(name);
                if (!plainWeaponsOnly || SplitItem(name).Sub == null) equipment.Add(name);
            }
            var duration = r.ReadInt32();
            if (fileTickSize <= 0 || duration < 0 || duration > (r.BaseStream.Length - r.BaseStream.Position) / fileTickSize)
                throw new InvalidDataException("Incomplete recording ticks");
            // Read only the first fixed-size tick when the equipment contains a shared class.
            (string Shared, string Exact)? variant = null;
            if (duration > 0 && fileTickSize == tickSize && ambiguous &&
                r.BaseStream.Length - r.BaseStream.Position >= tickSize)
            {
                Span<byte> first = stackalloc byte[tickSize];
                r.BaseStream.ReadExactly(first);
                variant = Recording.LegacyStartingVariant(MemoryMarshal.Read<ReplayTick>(first).WeaponDefIndex);
                if (variant is { } v && equipment.IndexOf(v.Exact, start) >= 0) variant = null;
            }
            for (int i = start; i < equipment.Count; ++i)
            {
                var name = variant is { } v && equipment[i] == v.Shared ? v.Exact : equipment[i];
                equipment[i] = SplitItem(PlaybackWeapon(name, primary, pistol)).Base;
            }
            return duration;
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex) || ex is FormatException)
        {
            equipment.RemoveRange(start, equipment.Count - start);
            return 0;
        }
    }

    object SceneRow(string name)
    {
        RecordingEdits e;
        try { e = EditsOf(name); }
        catch (Exception ex) when (StorageFiles.IsFailure(ex) || ex is FormatException)
        {
            // Preview only: never replace unreadable edits with defaults on disk.
            return new { name, identity = (string?)null, team = AssignedTeamIndex(name), offset = 0,
                die = false, duration = 0, equipment = Array.Empty<string>(), cursor = (int?)null,
                model = "Invalid .fme", portrait = "" };
        }
        var team = AssignedTeamIndex(name);
        var equipment = new List<string>();
        var path = PathOf(name);
        var duration = DurationTicks(path, equipment, primary: ValidSlotReplacement(e.PrimaryReplacement, false),
            pistol: ValidSlotReplacement(e.PistolReplacement, true));
        string? identity;
        try { identity = File.GetLastWriteTimeUtc(path).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception ex) when (StorageFiles.IsFailure(ex)) { identity = null; }
        var replay = _replays.FirstOrDefault(r => r.Name == name && r.Running);
        int? cursor = replay?.Bot is { IsValid: true } && _bc != null ? replay.StartOffset + Math.Max(0, Cursor(replay)) : null;
        return new { name, identity, team, offset = e.OffsetTicks, die = e.DieAtEnd,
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
        if (op == "contextAccept")
        {
            if (m.Dialog is not { Input: null } dialog) return;
            var rows = m.Desktop ?? m.Items;
            if (dialog.Row >= 0 && dialog.Row < rows.Count && rows[dialog.Row].Kind != ApiRowKind.Info)
                Run(p, rows[dialog.Row].Pick);
            return;
        }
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
        if (op is "undo" or "redo") { RestoreSceneEdit(p, redo: op == "redo"); return; }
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
            case "skins": Run(p, pl => SkinsMenu(pl, name)); return;
            case "botname" when names.Count == 1:
                var source = MapDir;
                Run(p, pl => AskText(pl, "Имя бота", (who, text) => {
                    if (source == MapDir) ChangeMovementBotName(who, name, text);
                    else { Say(who, "Folder changed"); MainMenu(who); }
                }, raw: true, dialog: new($"Имя бота в «{name}»", "Сохранить", "Имя мувмента не изменится.",
                    Value: string.IsNullOrEmpty(EditsOf(name).BotName) ? name : EditsOf(name).BotName, Input: "text")));
                return;
            case "botnameclear" when names.Count == 1:
                ChangeMovementBotName(p, name, "");
                return;
            case "rec": Run(p, pl => ReRecord(pl, name)); return;
            case "rename":
                Run(p, pl => AskText(pl, "New name", (who, text) => { Say(who, Rename(name, text)); MainMenu(who); },
                    dialog: new("Переименовать мувмент", "Сохранить", Value: name, Input: "name")));
                return;
            case "duplicate":
                var copy = NextName();
                if (File.Exists(EditsPathOf(copy))) { Say(p, "settings already exist for " + copy); return; }
                try
                {
                    using var tx = new StorageFiles();
                    void StageCopy(string source, string destination) => tx.StageWrite(destination, target =>
                    { using var input = File.OpenRead(source); input.CopyTo(target); }, replace: false);
                    StageCopy(PathOf(name), PathOf(copy));
                    if (File.Exists(EditsPathOf(name))) StageCopy(EditsPathOf(name), EditsPathOf(copy));
                    tx.Commit();
                }
                catch (Exception ex) when (StorageFiles.IsFailure(ex))
                { Say(p, "Could not duplicate movement: " + ex.Message); return; }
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
                Action<CCSPlayerController> cancelDelete = _menu is { } deletionSource ? who => Show(who, deletionSource) : MainMenu;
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
                }, Back: cancelDelete)
                { Dialog = new(names.Count == 1 ? $"Удалить «{name}»?" : $"Удалить мувменты ({names.Count})?",
                    "Удалить", $"Папка: {_category}.", Danger: true, Enter: names.Count == 1) }));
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
                var team = value / 6 % 4;
                var death = value / 2 % 3;
                var skins = op == "paste" || (op == "group" && value % 2 == 1);
                if (skins && _appearance == null) { Say(p, "Copy appearance first"); return; }
                var before = new Dictionary<string, byte[]?>();
                var after = new Dictionary<string, byte[]?>();
                var recordings = new Dictionary<string, (long, DateTime, DateTime)>();
                try
                {
                    using var tx = new StorageFiles();
                    foreach (var n in names)
                    {
                        var path = EditsPathOf(n);
                        before[n] = ReadSceneSidecar(path);
                        recordings[n] = SceneRecordingStamp(n);
                        var e = EditsOf(n);
                        if (op == "here")
                        {
                            var pawn = LocalHuman()?.PlayerPawn.Value;
                            if (pawn?.AbsOrigin == null) { Say(p, "You must be alive"); return; }
                            var rec = Recording.Load(PathOf(n));
                            if (rec.Ticks.Length == 0) { Say(p, $"'{n}' is empty; none of the paths were changed"); return; }
                            var start = rec.Ticks[0].Pre;
                            (e.Dx, e.Dy, e.Dz, e.Yaw) = (pawn.AbsOrigin.X - start.OriginX, pawn.AbsOrigin.Y - start.OriginY,
                                pawn.AbsOrigin.Z - start.OriginZ, pawn.EyeAngles.Y - start.Yaw);
                        }
                        else if (op == "reset") (e.Dx, e.Dy, e.Dz, e.Yaw) = (0, 0, 0, 0);
                        else if (op == "group")
                        {
                            e.OffsetTicks = Math.Clamp(e.OffsetTicks + value / 24 - 38400, -38400, 38400);
                            if (death != 0) e.DieAtEnd = death == 2;
                        }
                        else if (op == "die") e.DieAtEnd = value != 0;
                        else if (op != "paste") e.OffsetTicks = Math.Clamp((op == "shift" ? e.OffsetTicks : 0) + value, -38400, 38400);
                        if (skins) e.Skins = _appearance!.Empty ? "" : _appearance.ToString();
                        var bytes = System.Text.Encoding.UTF8.GetBytes(e.Serialize());
                        after[n] = bytes;
                        if (!SameSceneBytes(before[n], bytes))
                            tx.StageWrite(path, stream => stream.Write(bytes));
                    }
                    tx.Commit();
                }
                catch (Exception ex) when (StorageFiles.IsFailure(ex) || ex is FormatException)
                { Say(p, "Group edit not saved: " + ex.Message); return; }
                var history = SceneHistoryOf();
                history.Redo.Clear();
                if (names.Any(n => !SameSceneBytes(before[n], after[n])))
                    PushSceneEdit(history.Undo, new SceneEdit(before, after, recordings));
                foreach (var n in names)
                {
                    Reload(n);
                    if (skins) Refresh(n, _ => true, gloves: true);
                }
                if (op == "group" && team is 1 or 2)
                    foreach (var n in names) AssignDefaultBot(p, n, team == 1 ? "t" : "ct", fromList: true);
                if (op == "group" && team == 3) goto case "remove";
                break;
            default: return;
        }
        RefreshScene(p);
    }

    SkinSet? _appearance;
    sealed record SceneEdit(Dictionary<string, byte[]?> Before, Dictionary<string, byte[]?> After,
        Dictionary<string, (long, DateTime, DateTime)> Recordings);
    sealed class SceneHistory
    {
        public readonly List<SceneEdit> Undo = new();
        public readonly List<SceneEdit> Redo = new();
    }
    // Cleared on map start. Independent folders must never share undo entries.
    Dictionary<string, SceneHistory>? _undo;
    SceneHistory SceneHistoryOf()
    {
        var histories = _undo ??= new(StringComparer.OrdinalIgnoreCase);
        var folder = MapDir;
        if (histories.TryGetValue(folder, out var history)) return history;
        if (histories.Count >= 16) histories.Remove(histories.Keys.First());
        return histories[folder] = new();
    }

    static void PushSceneEdit(List<SceneEdit> stack, SceneEdit edit)
    {
        if (stack.Count >= 32) stack.RemoveAt(0);
        stack.Add(edit);
    }

    static byte[]? ReadSceneSidecar(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
    static bool SameSceneBytes(byte[]? a, byte[]? b) =>
        a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b);

    (long, DateTime, DateTime) SceneRecordingStamp(string name)
    {
        var file = new FileInfo(PathOf(name));
        return (file.Length, file.CreationTimeUtc, file.LastWriteTimeUtc);
    }

    void RestoreSceneEdit(CCSPlayerController p, bool redo)
    {
        var history = SceneHistoryOf();
        var from = redo ? history.Redo : history.Undo;
        var to = redo ? history.Undo : history.Redo;
        var verb = redo ? "redo" : "undo";
        if (from.Count == 0) { Say(p, "No edit to " + verb); return; }
        var entry = from[^1];
        var expected = redo ? entry.Before : entry.After;
        var target = redo ? entry.After : entry.Before;
        try
        {
            foreach (var (name, bytes) in expected)
            {
                if (!File.Exists(PathOf(name)) || SceneRecordingStamp(name) != entry.Recordings[name] ||
                    !SameSceneBytes(ReadSceneSidecar(EditsPathOf(name)), bytes))
                {
                    history.Undo.Clear();
                    history.Redo.Clear();
                    Say(p, "Movement changed outside timeline history; cannot " + verb);
                    return;
                }
            }

            using var tx = new StorageFiles();
            foreach (var (name, bytes) in target)
            {
                if (SameSceneBytes(bytes, expected[name])) continue;
                var path = EditsPathOf(name);
                if (bytes != null) tx.StageWrite(path, stream => stream.Write(bytes));
                else if (expected[name] != null) tx.StageRemove(path);
            }
            tx.Commit();
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex))
        { Say(p, "Could not " + verb + ": " + ex.Message); return; }

        from.RemoveAt(from.Count - 1);
        PushSceneEdit(to, entry);
        foreach (var name in target.Keys)
        {
            Reload(name);
            Refresh(name, _ => true, gloves: true);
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
