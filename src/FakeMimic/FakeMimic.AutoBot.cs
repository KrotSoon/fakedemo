// A bot right after recording (krot: "после записи мувмента сразу бот добавляется", with presets of the standard
// bots: standard, random, in order from the factions without repeats). A new movement is assigned at once to a bot
// of the team it was recorded for, with the model the preset picks; a model already chosen for it stays.
// The preset is a row of Movements, kept in Documents\FakeDemo\autobot.txt.
using BotControllerApi;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using FakeMimicApi;

namespace FakeMimic;

public partial class FakeMimic
{
    static readonly string[] AutoBotNames = { "Off", "Standard", "Random", "In order" };
    int _autoBot;
    string _autoFactionT = "", _autoFactionCt = "";
    bool _stopMovementOnDeath = true;
    int _recordingBotTeam; // 0: recorded side; 2: T; 3: CT

    static string AutoBotPath => Path.Combine(FakeDemoPaths.Root, "autobot.txt");

    void LoadAutoBot()
    {
        try
        {
            var lines = File.ReadAllLines(AutoBotPath);
            if (lines.Length > 0 && int.TryParse(lines[0], out int preset)) _autoBot = Math.Clamp(preset, 0, AutoBotNames.Length - 1);
            if (lines.Length > 1) _autoFactionT = lines[1].Trim();
            if (lines.Length > 2) _autoFactionCt = lines[2].Trim();
            if (lines.Length > 3) _stopMovementOnDeath = lines[3].Trim() != "0";
            if (lines.Length > 4 && int.TryParse(lines[4], out int team) && team is 2 or 3) _recordingBotTeam = team;
        }
        catch (Exception) { /* no file: preserve defaults */ }
    }

    void SetAutoBot(int preset)
    {
        _autoBot = preset;
        SaveRecordingOptions();
    }

    void SaveRecordingOptions()
    {
        try
        {
            Directory.CreateDirectory(FakeDemoPaths.Root);
            File.WriteAllLines(AutoBotPath, new[] { _autoBot.ToString(), _autoFactionT, _autoFactionCt, _stopMovementOnDeath ? "1" : "0", _recordingBotTeam.ToString() });
        }
        catch (Exception) { /* the choice holds for this session */ }
    }

    void RecordingOptions(CCSPlayerController p)
    {
        var items = new List<MenuItem>
        {
            AutoBotRow() with { Choose = (pl, i) => { SetAutoBot(i); RecordingOptions(pl); } },
            CopySkinsRow(RecordingOptions),
            new("Сторона бота для следующих записей", _ => { })
            {
                Kind = ApiRowKind.Choice, Options = new[] { "Как записано", "T", "CT" },
                Selected = _recordingBotTeam == 0 ? 0 : _recordingBotTeam - 1,
                Choose = (pl, i) => {
                    _recordingBotTeam = i == 0 ? 0 : i + 1;
                    SaveRecordingOptions(); RecordingOptions(pl);
                },
            },
            new("Останавливать мувмент при смерти", pl => {
                _stopMovementOnDeath = !_stopMovementOnDeath; SaveRecordingOptions(); RecordingOptions(pl);
            }) { Kind = ApiRowKind.Toggle, On = _stopMovementOnDeath },
        };
        if (_autoBot is 2 or 3)
        {
            foreach (var team in new[] { "t", "ct" })
            {
                var modelGroups = _models
                    .Select(model => (model, faction: FactionOf(model)))
                    .Where(x => FactionFits(x.faction, team))
                    .ToLookup(x => x.faction, x => x.model);
                var factions = modelGroups.Select(g => g.Key).ToList();
                var side = team == "ct" ? 3 : 2;
                var factionOptions = factions.Select(f => modelGroups[f])
                    .Prepend(modelGroups.SelectMany(g => g))
                    .Select(models => models.Distinct()
                        .Select(model => new { name = ModelName(model), portrait = Portrait(model, side) })
                        .ToArray())
                    .ToArray();
                var current = team == "t" ? _autoFactionT : _autoFactionCt;
                var all = _autoBot == 2 ? "Все фракции" : "Авто по сцене";
                items.Add(new("Фракция " + team.ToUpperInvariant(), _ => { })
                {
                    Kind = ApiRowKind.Choice,
                    Options = factions.Select(FactionName).Prepend(all).ToList(),
                    Look = new { factionOptions },
                    Selected = factions.IndexOf(current) + 1,
                    Choose = (pl, i) => {
                        var faction = i == 0 ? "" : factions[i - 1];
                        if (team == "t") _autoFactionT = faction; else _autoFactionCt = faction;
                        SaveRecordingOptions(); RecordingOptions(pl);
                    }
                });
            }
        }
        Show(p, new Menu("Запись и автоботы", items, Back: MainMenu) { View = "list", Desktop = items });
    }

    MenuItem AutoBotRow() => new("Bot after recording", _ => { })
    {
        Kind = ApiRowKind.Choice, Options = AutoBotNames, Selected = _autoBot, Divider = true,
        Choose = (pl, i) => { SetAutoBot(i); RecordingsMenu(pl); },
    };

    // after a new movement is saved (not a re-recording: it keeps its bot)
    void AutoBot(string name, int team)
    {
        if (_autoBot == 0) return;
        if (_recordingBotTeam is 2 or 3) team = _recordingBotTeam;
        if (team is not (2 or 3)) return;
        var t = team == 3 ? "ct" : "t";
        Assign(name, t, s => { if (LocalHuman() is { } p) Say(p, s); }, e =>
        {
            if (!string.IsNullOrEmpty(e.Model) || PresetModel(t) is not { Length: > 0 } model) return;
            e.Model = model;
        }, equipOnAssign: true);
    }

    // Assignment happens before Go(). Use the recorded starting inventory, not the map's default
    // loadout. Defer until there is a live pawn; Go() takes over if playback was requested meanwhile.
    void PrepareAutoBotLoadout(Replay r)
    {
        var generation = _loopGen;
        var requestedSpawn = false;
        bool Current() => generation == _loopGen && _replays.Contains(r) && !r.Running;
        void SetUp(int tries)
        {
            if (!Current() || r.Bot is not { IsValid: true } bot) return;
            if (!bot.PawnIsAlive || bot.PlayerPawn.Value is not { IsValid: true } pawn)
            {
                // A bot can join after the round has started without a live pawn (notably on
                // the other team). Go respawns it in playback; do it once here for the new bot.
                if (!requestedSpawn && bot.TeamNum is 2 or 3)
                {
                    requestedSpawn = true;
                    bot.Respawn();
                    _bc?.Lock(bot.Slot, LockKind.All);
                }
                if (tries > 1) AddTimer(BotJoinStep, () => SetUp(tries - 1));
                return;
            }
            ApplyModel(bot, r.Edits);
            ApplySkins(bot, r.Edits);
            AddTimer(WeaponsDelay - ModelDelay, () =>
            {
                if (!Current() || !bot.IsValid || !bot.PawnIsAlive ||
                    bot.PlayerPawn.Value is not { IsValid: true } current || current.Handle != pawn.Handle) return;
                r.PrimaryWeapon = ValidSlotReplacement(r.Edits.PrimaryReplacement, pistol: false);
                r.PistolWeapon = ValidSlotReplacement(r.Edits.PistolReplacement, pistol: true);
                EquipRecordedLoadout(r, bot);
                if (r.Rec.Ticks.Length == 0 || r.Rec.Ticks[0].WeaponDefIndex <= 0) return;
                AddTimer(2 * TickSeconds, () =>
                {
                    if (!Current() || !bot.IsValid || !bot.PawnIsAlive ||
                        bot.PlayerPawn.Value is not { IsValid: true } active || active.Handle != pawn.Handle ||
                        active.WeaponServices is not { } ws) return;
                    var def = r.Rec.Ticks[0].WeaponDefIndex;
                    var plain = GunName(def);
                    var expected = (int)def;
                    if (plain != null && !r.Rec.Weapons.Any(item => SplitItem(item) is var parts &&
                        parts.Base == plain && parts.Sub != null))
                    {
                        var replacement = Pistols.Contains(plain) ? r.PistolWeapon : Primary(plain) ? r.PrimaryWeapon : 0;
                        if (replacement > 0) expected = replacement;
                    }
                    var knife = (def is 42 or 59) || _knives.Any(item => item.Def == def);
                    var weapon = ws.MyWeapons.Select(h => h.Value).FirstOrDefault(w => w is { IsValid: true } &&
                        (w.AttributeManager.Item.ItemDefinitionIndex == expected || (knife && IsKnife(w.DesignerName))));
                    if (weapon != null && ws.ActiveWeapon.Value?.Handle != weapon.Handle) SelectItem(ws, weapon);
                });
            });
        }
        AddTimer(ModelDelay, () => SetUp(BotJoinTries));
    }

    // "" = the team's own model
    string PresetModel(string team)
    {
        if (_autoBot == 1) return "";
        var models = _models.Where(m => FactionFits(FactionOf(m), team)).ToList();
        if (models.Count == 0) return "";
        var all = models.ToHashSet(StringComparer.Ordinal);
        var faction = team == "t" ? _autoFactionT : _autoFactionCt;
        var teamNum = team == "t" ? 2 : 3;
        var assignments = _replays.Where(r => r.Bot is { IsValid: true } b && b.TeamNum == teamNum)
            .Select(r => r.Edits.Model).ToList();
        if (_autoBot == 3 && faction == "" && assignments.Count > 0 && assignments.All(all.Contains))
        {
            var usedFactions = assignments.Select(FactionOf).Distinct().Take(2).ToArray();
            if (usedFactions.Length == 1) faction = usedFactions[0];
        }
        if (faction.Length > 0)
        {
            var scoped = models.Where(m => FactionOf(m) == faction).ToList();
            if (scoped.Count > 0) models = scoped;
        }
        if (_autoBot == 2) return models[Random.Shared.Next(models.Count)];
        // Preserve catalog order, skipping models already used by active bots of the same team.
        var worn = assignments.ToHashSet(StringComparer.Ordinal);
        return models.FirstOrDefault(m => !worn.Contains(m)) ?? models[0];
    }
}
