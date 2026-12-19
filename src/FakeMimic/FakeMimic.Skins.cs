// Skins: weapon paints, knives, gloves (and the agent for the player; bots have theirs in "Play on a bot"),
// inside the fake session only (-insecure). The player's choice is Documents\FakeDemo\skins_you.txt, a bot's is
// in the recording's .fme (skins=...), like its model.
// How CS2 takes them (the method of cs2-WeaponPaints, written anew here): the item gets an own item id, the paint
// goes into the Fallback* fields and into the item's two attribute lists ("set item texture prefab/seed/wear",
// added by the game's CAttributeList::SetOrAddAttributeValueByName, found by signature). A knife changes its kind
// with the ChangeSubclass input, gloves are the pawn's EconGloves. The client draws a weapon as it was when it
// appeared, so all of it happens the moment a weapon is created; a change re-gives the weapon.
// skins.txt (next to the plugin, made by the launcher out of the game's items_game.txt) lists what can be chosen.
using System.Globalization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using FakeMimicApi;
using Microsoft.Extensions.Logging;

namespace FakeMimic;

public partial class FakeMimic
{
    // CAttributeList::SetOrAddAttributeValueByName(list, name, value), server.dll, Windows. Breaks with CS2
    // updates now and then: skins_signature.txt next to the plugin overrides it
    const string SetAttributeSignature = "48 89 4C 24 ? 53 41 55 41 56";

    static MemoryFunctionVoid<nint, string, float>? _setAttribute;
    bool _setAttributeFailed;

    // the game takes items with ids above this as ours (real inventory ids are lower)
    ulong _nextItemId = 65578;

    bool SetAttribute(nint list, string name, float value)
    {
        if (_setAttributeFailed) return false;
        try
        {
            if (_setAttribute == null)
            {
                var own = Path.Combine(ModuleDirectory, "skins_signature.txt");
                var sig = File.Exists(own) ? File.ReadAllText(own).Trim() : SetAttributeSignature;
                _setAttribute = new MemoryFunctionVoid<nint, string, float>(sig);
            }
            _setAttribute.Invoke(list, name, value);
            return true;
        }
        catch (Exception e)
        {
            _setAttributeFailed = true;   // once: a wrong signature after a CS2 update must not repeat on every weapon
            Logger.LogError("skins unavailable (signature of SetOrAddAttributeValueByName): {Error}", e.Message);
            return false;
        }
    }

    void NewItemId(CEconItemView item)
    {
        var id = _nextItemId++;
        item.ItemID = id;
        item.ItemIDLow = (uint)(id & 0xFFFFFFFF);
        item.ItemIDHigh = (uint)(id >> 32);
    }

    // paint, seed and wear into both attribute lists of the item (the networked one is what the clients draw)
    void PaintItem(CEconItemView item, int paint, int seed, float wear)
    {
        item.NetworkedDynamicAttributes.Attributes.RemoveAll();
        item.AttributeList.Attributes.RemoveAll();
        foreach (var list in new[] { item.NetworkedDynamicAttributes.Handle, item.AttributeList.Handle })
        {
            SetAttribute(list, "set item texture prefab", paint);
            SetAttribute(list, "set item texture seed", seed);
            SetAttribute(list, "set item texture wear", wear);
        }
    }

    // stat: the StatTrak counter, -1 = no StatTrak
    void PaintWeapon(CBasePlayerWeapon weapon, int paint, float wear, ulong owner, int stat = -1)
    {
        var item = weapon.AttributeManager.Item;
        NewItemId(item);
        item.AccountID = (uint)owner;
        weapon.FallbackPaintKit = paint;
        weapon.FallbackSeed = 0;
        weapon.FallbackWear = wear;
        weapon.FallbackStatTrak = stat;
        PaintItem(item, paint, 0, wear);
        if (stat >= 0)
        {
            // a knife keeps its star quality (3), a gun becomes StatTrak (9); the counter is an int read as float bits
            if (!IsKnife(weapon.DesignerName)) item.EntityQuality = 9;
            foreach (var list in new[] { item.NetworkedDynamicAttributes.Handle, item.AttributeList.Handle })
            {
                SetAttribute(list, "kill eater", BitConverter.Int32BitsToSingle(stat));
                SetAttribute(list, "kill eater score type", 0);
            }
        }
        // painted weapons of the old kind use the other mesh of the model
        weapon.AcceptInput("SetBodygroup", value: $"body,{(_legacyPaints.Contains(paint) ? 1 : 0)}");
    }

    void MakeKnife(CBasePlayerWeapon weapon, ushort defIndex)
    {
        var item = weapon.AttributeManager.Item;
        if (item.ItemDefinitionIndex != defIndex) weapon.AcceptInput("ChangeSubclass", value: defIndex.ToString());
        item.ItemDefinitionIndex = defIndex;
        item.EntityQuality = 3;   // the star of a knife
    }

    // Track only items created by FakeDemo; don't clear an engine/inventory item on a default selection.
    readonly Dictionary<uint, ulong> _gloveOverrides = new();

    static void PublishGloveAppearance(CCSPlayerPawn pawn, bool custom)
    {
        pawn.AcceptInput("SetBodygroup", value: custom ? "first_or_third_person,1" : "first_or_third_person,0");
        unchecked { pawn.EconGlovesChanged++; }
        Utilities.SetStateChanged(pawn, "CCSPlayerPawn", "m_nEconGlovesChanged");
    }

    void RefreshGloveView(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        // The local viewmodel caches the old hand mesh until a different slot is equipped.
        // Never inject a weapon switch into a recorded movement, take or bot playback.
        if (player.IsBot || _recName != null || _take != null ||
            pawn.WeaponServices is not { } ws || ws.ActiveWeapon.Value is not { IsValid: true } active)
            return;
        var oldSlot = WeaponSlot(active.DesignerName);
        if (oldSlot is < 1 or > 3) return;
        var next = ws.MyWeapons.Select(h => h.Value).FirstOrDefault(w => w is { IsValid: true } &&
            WeaponSlot(w.DesignerName) is >= 1 and <= 3 && WeaponSlot(w.DesignerName) != oldSlot);
        if (next == null) return;
        var original = active.Handle;
        var alternate = next.Handle;
        player.ExecuteClientCommand("slot" + WeaponSlot(next.DesignerName));
        AddTimer(0.1f, () =>
        {
            if (!player.IsValid || !pawn.IsValid || player.PlayerPawn.Value?.Handle != pawn.Handle ||
                _recName != null || _take != null || pawn.WeaponServices is not { } current ||
                current.ActiveWeapon.Value?.Handle != alternate ||
                !current.MyWeapons.Any(h => h.Value is { IsValid: true } w && w.Handle == original))
                return;
            player.ExecuteClientCommand("slot" + oldSlot);
        }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE);
    }

    void PutGloves(CCSPlayerController p, SkinSet set, bool refreshView = false)
    {
        if (!p.PawnIsAlive || p.PlayerPawn.Value is not { IsValid: true } pawn) return;
        var item = pawn.EconGloves;
        var handle = pawn.EntityHandle.Raw;
        if (set.Gloves == 0)
        {
            if (!_gloveOverrides.TryGetValue(handle, out var own)) return;
            _gloveOverrides.Remove(handle);
            if (item.ItemID != own)
            {
                if (item.ItemDefinitionIndex == 0) PublishGloveAppearance(pawn, custom: false);
                return;
            }
            item.NetworkedDynamicAttributes.Attributes.RemoveAll();
            item.AttributeList.Attributes.RemoveAll();
            item.ItemDefinitionIndex = 0;
            item.ItemID = item.ItemIDLow = item.ItemIDHigh = 0;
            item.Initialized = false;
            PublishGloveAppearance(pawn, custom: false);
            if (refreshView) RefreshGloveView(p, pawn);
            return;
        }
        // Invalidate the previous mesh before publishing the replacement.
        pawn.AcceptInput("SetBodygroup", value: "first_or_third_person,0");
        item.ItemDefinitionIndex = set.Gloves;
        NewItemId(item);
        PaintItem(item, set.GlovesPaint, 0, set.GlovesWear);
        item.Initialized = true;
        var id = item.ItemID;
        _gloveOverrides[handle] = id;
        AddTimer(0.2f, () =>
        {
            if (!p.IsValid || !pawn.IsValid || p.PlayerPawn.Value?.Handle != pawn.Handle ||
                !_gloveOverrides.TryGetValue(handle, out var current) || current != id || pawn.EconGloves.ItemID != id)
                return;
            PublishGloveAppearance(pawn, custom: true);
            if (refreshView) RefreshGloveView(p, pawn);
        }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE);
    }

    // ---------------- the list (skins.txt) ----------------

    record SkinItem(ushort Def, string Weapon, string Name);
    record SkinPaint(int Kit, string Name, string Code, string Only, int PreviewMask = 0);   // Only: the one knife it was made for

    readonly List<SkinItem> _guns = new(), _knives = new(), _gloves = new();
    readonly Dictionary<ushort, List<SkinPaint>> _gunPaints = new(), _glovePaints = new();
    readonly List<SkinPaint> _knifePaints = new();
    readonly HashSet<int> _legacyPaints = new();
    readonly Dictionary<int, string> _paintNames = new();

    void LoadSkinsList()
    {
        var path = Path.Combine(ModuleDirectory, "skins.txt");
        if (!File.Exists(path)) return;
        foreach (var line in File.ReadAllLines(path))
        {
            var f = line.Split('\t');
            string F(int i) => i < f.Length ? f[i] : "";
            ushort U(int i) => ushort.TryParse(F(i), out var v) ? v : (ushort)0;
            int I(int i) => int.TryParse(F(i), out var v) ? v : 0;
            switch (f[0])
            {
                case "WN": _guns.Add(new(U(1), F(2), F(3))); break;
                case "W":
                    (_gunPaints.TryGetValue(U(1), out var l) ? l : _gunPaints[U(1)] = new()).Add(new(I(3), F(5), F(6), ""));
                    if (F(4) == "1") _legacyPaints.Add(I(3));
                    _paintNames[I(3)] = F(5);
                    break;
                case "K": _knives.Add(new(U(1), F(2), F(3))); break;
                case "KP":
                    _knifePaints.Add(new(I(1), F(3), F(4), F(5), I(6)));
                    if (F(2) == "1") _legacyPaints.Add(I(1));
                    _paintNames[I(1)] = F(3);
                    break;
                case "G": _gloves.Add(new(U(1), GloveResource(U(1)), F(2))); break;
                case "GP":
                    (_glovePaints.TryGetValue(U(2), out var g) ? g : _glovePaints[U(2)] = new()).Add(new(I(1), F(3), F(4), ""));
                    _paintNames[I(1)] = F(3);
                    break;
            }
        }
        foreach (var l in _gunPaints.Values.Concat(_glovePaints.Values).Append(_knifePaints)) l.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        Logger.LogInformation("skins: {Guns} weapons, {Knives} knives, {Gloves} gloves", _guns.Count, _knives.Count, _gloves.Count);
    }

    // "Doppler" of phase 2 and "Doppler" of the Black Pearl: the paint's own name tells them apart
    static List<(SkinPaint P, string Shown)> Shown(IEnumerable<SkinPaint> paints)
    {
        var list = paints.ToList();
        var twice = list.GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return list.Select(p => (p, twice.Contains(p.Name) ? $"{p.Name} ({Variant(p.Code)})" : p.Name)).ToList();
    }

    static string KnifePreview(string weapon, SkinPaint paint, float wear)
    {
        // The game provides three preview bands, not the exact cosmetic pattern or seed.
        var band = wear < .15f ? 1 : wear < .38f ? 2 : 4;
        if ((paint.PreviewMask & band) == 0) return "";
        return $"{weapon}_{paint.Code}_{(band == 1 ? "light" : band == 2 ? "medium" : "heavy")}";
    }

    static string Variant(string code)
    {
        foreach (var (k, v) in new[] { ("ruby", "Ruby"), ("sapphire", "Sapphire"), ("blackpearl", "Black Pearl"), ("emerald", "Emerald"),
                     ("phase1", "Phase 1"), ("phase2", "Phase 2"), ("phase3", "Phase 3"), ("phase4", "Phase 4"), ("_90", "90") })
            if (code.Contains(k)) return v;
        return code;
    }

    // ---------------- what each one wears ----------------

    class SkinSet
    {
        public Dictionary<ushort, int> Guns = new();   // item definition index -> paint
        public ushort Knife;                           // 0 = the team's own knife
        public int KnifePaint;
        public ushort Gloves;                          // 0 = the agent's own gloves
        public int GlovesPaint;
        public Dictionary<ushort, float> GunWear = new();   // each its own wear (Factory New when missing)
        public float KnifeWear = NewWear, GlovesWear = NewWear;
        public Dictionary<ushort, int> GunStat = new();     // StatTrak counter of a gun (missing = no StatTrak)
        public int KnifeStat = -1;
        public string AgentT = "", AgentCT = "";       // the player's agent ("" = the map's own)

        public bool Empty => Guns.Count == 0 && Knife == 0 && Gloves == 0 && AgentT == "" && AgentCT == "";

        public float WearOf(ushort gun) => GunWear.TryGetValue(gun, out var w) ? w : NewWear;
        public int StatOf(ushort gun) => GunStat.TryGetValue(gun, out var c) ? c : -1;

        // what a bot of a new recording wears: all of it but the agent (a bot's model is chosen in Play on a bot)
        public SkinSet ForBot()
        {
            var b = Parse(ToString());
            (b.AgentT, b.AgentCT) = ("", "");
            return b;
        }

        static string W(float w) => w.ToString(CultureInfo.InvariantCulture);

        // "knife=507:38:0.4[:stat];gloves=5030:10018:0.01;7=282@0.25[@stat];9=344@0.01;agent_t=...;agent_ct=..."
        public override string ToString()
        {
            var parts = new List<string>();
            if (Knife != 0) parts.Add($"knife={Knife}:{KnifePaint}:{W(KnifeWear)}" + (KnifeStat >= 0 ? $":{KnifeStat}" : ""));
            if (Gloves != 0) parts.Add($"gloves={Gloves}:{GlovesPaint}:{W(GlovesWear)}");
            if (AgentT != "") parts.Add($"agent_t={AgentT}");
            if (AgentCT != "") parts.Add($"agent_ct={AgentCT}");
            parts.AddRange(Guns.Select(g => $"{g.Key}={g.Value}@{W(WearOf(g.Key))}" + (StatOf(g.Key) >= 0 ? $"@{StatOf(g.Key)}" : "")));
            return string.Join(";", parts);
        }

        public static SkinSet Parse(string text)
        {
            var s = new SkinSet();
            float? all = null;   // "wear=" of the first version: one wear for everything
            float F(string t) => float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                && x is >= 0 and <= 1 ? x : NewWear;
            foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2) continue;
                var v = kv[1].Split(':');
                ushort U(int i) => i < v.Length && ushort.TryParse(v[i], out var x) ? x : (ushort)0;
                int I(int i) => i < v.Length && int.TryParse(v[i], out var x) ? x : 0;
                switch (kv[0])
                {
                    case "knife":
                        (s.Knife, s.KnifePaint, s.KnifeWear) = (U(0), I(1), v.Length > 2 ? F(v[2]) : all ?? NewWear);
                        s.KnifeStat = v.Length > 3 ? I(3) : -1;
                        break;
                    case "gloves": (s.Gloves, s.GlovesPaint, s.GlovesWear) = (U(0), I(1), v.Length > 2 ? F(v[2]) : all ?? NewWear); break;
                    case "wear": all = F(kv[1]); break;
                    case "agent_t": s.AgentT = kv[1]; break;
                    case "agent_ct": s.AgentCT = kv[1]; break;
                    default:
                        var kw = kv[1].Split('@');
                        if (!ushort.TryParse(kv[0], out var def) || !int.TryParse(kw[0], out var kit)) break;
                        s.Guns[def] = kit;
                        if (kw.Length > 1) s.GunWear[def] = F(kw[1]); else if (all is { } a) s.GunWear[def] = a;
                        if (kw.Length > 2 && int.TryParse(kw[2], out var st)) s.GunStat[def] = st;
                        break;
                }
            }
            return s;
        }
    }

    SkinSet _you = new();
    readonly Dictionary<uint, SkinSet> _botSkins = new();   // full engine handle, including serial

    static string YouPath => Path.Combine(FakeDemoPaths.Root, "skins_you.txt");

    // a new recording takes your skins for its bot (Skins › Bots get my skins); off: the bot plays in the
    // standard ones. Kept in skins_bots.txt ("0" = off)
    static string CopyPath => Path.Combine(FakeDemoPaths.Root, "skins_bots.txt");
    bool _copySkins = true;
    const string CopySkinsLabel = "Копировать мои скины новым ботам";

    MenuItem CopySkinsRow(Action<CCSPlayerController> show) => new(CopySkinsLabel, p =>
    {
        var enabled = !_copySkins;
        try
        {
            StorageFiles.Write(CopyPath, stream => stream.Write(enabled ? "1"u8 : "0"u8));
            _copySkins = enabled;
            Say(p, enabled ? "Новые мувменты получат твои скины" : "Новые мувменты будут без копии твоих скинов");
        }
        catch (Exception ex) when (StorageFiles.IsFailure(ex))
        {
            Logger.LogWarning(ex, "Could not save copy-skins preference");
            Say(p, "Не удалось сохранить настройку копирования скинов");
        }
        show(p);
    }) { Kind = ApiRowKind.Toggle, On = _copySkins, Value = "Только новые мувменты" };

    // StopRec: the bot of the saved recording wears what you wore while recording it
    string RememberSkins(string rec)
    {
        var bot = SkinSet.Parse(_recInitialSkins);
        var e = EditsOf(rec);
        e.Skins = _copySkins && !bot.Empty ? bot.ToString() : "";
        e.Save(EditsPathOf(rec));
        return e.Skins == "" ? "" : ", with your skins";
    }

    SkinSet? SetOf(CCSPlayerController p) => !p.IsBot ? _you : _botSkins.TryGetValue(p.EntityHandle.Raw, out var s) ? s : null;

    static bool IsKnife(string designer) => designer.Contains("knife") || designer.Contains("bayonet");

    void InitSkins()
    {
        LoadSkinsList();
        try { if (File.Exists(YouPath)) _you = SkinSet.Parse(File.ReadAllText(YouPath).Trim()); } catch { }
        try { _copySkins = !File.Exists(CopyPath) || File.ReadAllText(CopyPath).Trim() != "0"; } catch { }
        RegisterEventHandler<EventPlayerDeath>((ev, _) => { CountKill(ev.Attacker, ev.Userid); return HookResult.Continue; });
        RegisterListener<Listeners.OnEntitySpawned>(entity =>
        {
            WatchPossibleGrant(entity);
            if ((_you.Empty && _botSkins.Count == 0) || entity.DesignerName?.StartsWith("weapon_") != true) return;
            // the owner is set right after the spawn. Looked up again by index then, not through the pointer:
            // while a map loads many weapons are gone by the next update, and reading a freed one crashed the game
            var index = entity.Index;
            var designer = entity.DesignerName;
            var handle = entity.EntityHandle.Raw;
            Server.NextWorldUpdate(() =>
            {
                var weapon = Utilities.GetEntityFromIndex<CBasePlayerWeapon>((int)index);
                if (weapon is not { IsValid: true } || weapon.DesignerName != designer || weapon.EntityHandle.Raw != handle) return;
                if (weapon.OwnerEntity.Value?.As<CCSPlayerPawn>() is not { IsValid: true } pawn) return;
                if (pawn.Controller.Value?.As<CCSPlayerController>() is { IsValid: true } p) DressWeapon(p, weapon);
            });
        });
        RegisterEventHandler<EventPlayerSpawn>((ev, _) =>
        {
            // bots get theirs from Go(), with the recording's model
            if (ev.Userid is { IsValid: true, IsBot: false } p) AddTimer(ModelDelay, () => { if (p.IsValid) { PutAgent(p); PutGloves(p, _you); } });
            return HookResult.Continue;
        });
    }

    void DressWeapon(CCSPlayerController p, CBasePlayerWeapon weapon)
    {
        // a mod's weapon from Mod weapons keeps the mod's look (a knife skin would undo the defibrillator)
        if (_modGiven.Remove(weapon.EntityHandle.Raw) || SetOf(p) is not { } set) return;
        if (IsKnife(weapon.DesignerName))
        {
            if (set.Knife == 0) return;
            MakeKnife(weapon, set.Knife);
            if (set.KnifePaint != 0) PaintWeapon(weapon, set.KnifePaint, set.KnifeWear, p.SteamID, set.KnifeStat);
            else NewItemId(weapon.AttributeManager.Item);
        }
        else if (set.Guns.TryGetValue(weapon.AttributeManager.Item.ItemDefinitionIndex, out var paint))
        {
            // a plain item: with the quality it came with the HUD called the gun "StatTrak™"
            weapon.AttributeManager.Item.EntityQuality = 0;
            var def = weapon.AttributeManager.Item.ItemDefinitionIndex;
            PaintWeapon(weapon, paint, set.WearOf(def), p.SteamID, set.StatOf(def));
        }
    }

    // A replay grant can spend its spawn update ownerless. Use the same item's first confirmed
    // ownership, before it becomes visible. Never attach a bot's skin to an unclaimed world item.
    void DressOwnedReplayGrant(CCSPlayerController bot, CBasePlayerWeapon weapon, Recording.GrantFinish? captured)
    {
        var item = weapon.AttributeManager.Item;
        var def = item.ItemDefinitionIndex;
        if (captured == null)
        {
            if (SetOf(bot) is not { } set || !set.Guns.TryGetValue(def, out var paint)) return;
            captured = new(paint, set.WearOf(def), set.StatOf(def));
        }
        var finish = captured.Value;
        if (weapon.FallbackPaintKit == finish.Paint && weapon.FallbackWear == finish.Wear &&
            weapon.FallbackStatTrak == finish.Stat && item.NetworkedDynamicAttributes.Attributes.Count > 0) return;

        item.EntityQuality = 0;
        PaintWeapon(weapon, finish.Paint, finish.Wear, bot.SteamID, finish.Stat);
        // The entity may already have been sent to the client while it waited for ownership.
        Utilities.SetStateChanged(weapon, "CEconEntity", "m_AttributeManager");
        Utilities.SetStateChanged(weapon, "CEconEntity", "m_nFallbackPaintKit");
        Utilities.SetStateChanged(weapon, "CEconEntity", "m_flFallbackWear");
        Utilities.SetStateChanged(weapon, "CEconEntity", "m_nFallbackStatTrak");
    }

    // StatTrak counts: a kill with the gun or knife in hand that has one adds 1 on the weapon at once (the
    // attribute is networked, the counter on the model follows). Yours is saved; a bot's starts each run from
    // its recording's number, so every take shows the same
    void CountKill(CCSPlayerController? attacker, CCSPlayerController? victim)
    {
        if (attacker is not { IsValid: true } || attacker == victim || SetOf(attacker) is not { } set) return;
        var weapon = attacker.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value;
        if (weapon is not { IsValid: true }) return;
        int count;
        if (IsKnife(weapon.DesignerName))
        {
            if (set.Knife == 0 || set.KnifeStat < 0) return;
            count = ++set.KnifeStat;
        }
        else
        {
            var def = weapon.AttributeManager.Item.ItemDefinitionIndex;
            if (!set.Guns.ContainsKey(def) || set.StatOf(def) < 0) return;
            count = set.GunStat[def] = set.StatOf(def) + 1;
            if (attacker == _recPlayer && _recordedGunLooks.TryGetValue(def, out var before))
                _recordedGunLooks[def] = before with { Stat = count };
        }
        weapon.FallbackStatTrak = count;
        var item = weapon.AttributeManager.Item;
        foreach (var list in new[] { item.NetworkedDynamicAttributes.Handle, item.AttributeList.Handle })
            SetAttribute(list, "kill eater", BitConverter.Int32BitsToSingle(count));
        if (!attacker.IsBot) Save(null, set);
    }

    // a bot of a recording: its set before it gets its weapons (Go: ModelDelay, then WeaponsDelay)
    void ApplySkins(CCSPlayerController bot, RecordingEdits e)
    {
        if (!bot.IsValid) return;
        if (string.IsNullOrEmpty(e.Skins)) { _botSkins.Remove(bot.EntityHandle.Raw); PutGloves(bot, new SkinSet()); return; }
        var set = _botSkins[bot.EntityHandle.Raw] = SkinSet.Parse(e.Skins);
        PutGloves(bot, set);
    }

    void PutAgent(CCSPlayerController p)
    {
        var model = p.TeamNum == 3 ? _you.AgentCT : _you.AgentT;
        if (model != "" && p.PlayerPawn.Value is { IsValid: true } pawn) pawn.SetModel(model);
    }

    // the weapon again, so it is created with the paint (and stays in hand when it was)
    void Regive(CCSPlayerController p, CBasePlayerWeapon weapon)
    {
        var ws = p.PlayerPawn.Value?.WeaponServices;
        var active = ws?.ActiveWeapon.Value?.Handle == weapon.Handle;
        var name = IsKnife(weapon.DesignerName) ? (p.TeamNum == 3 ? "weapon_knife" : "weapon_knife_t") : StockWeaponName(weapon);
        var clip = weapon.Clip1;
        weapon.Remove();
        var given = p.GiveNamedItem(name);
        if (p == _recPlayer && !IsKnife(name) && given != 0 && new CBasePlayerWeapon(given) is { IsValid: true } fresh)
            SuppressAppearanceRegive(fresh.EntityHandle.Raw);
        Server.NextFrame(() =>
        {
            if (!p.IsValid) return;
            var w = given != 0 ? new CBasePlayerWeapon(given) : null;
            if (w is { IsValid: true } && !IsKnife(name)) w.Clip1 = clip;
            if (active) p.ExecuteClientCommand(IsKnife(name) ? "slot3" : Pistols.Contains(name) ? "slot2" : "slot1");
        });
    }

    // a change shows at once on whoever wears this set now: you, or the bot that plays the recording
    void Refresh(string? rec, Func<CBasePlayerWeapon, bool> which, bool gloves = false)
    {
        var who = rec == null
            ? new[] { LocalHuman() }
            : _replays.Where(r => r.Name == rec).Select(r => r.Bot).ToArray();
        foreach (var p in who)
        {
            if (p is not { IsValid: true, PawnIsAlive: true }) continue;
            if (rec != null) ApplySkins(p, EditsOf(rec));
            else if (gloves) PutGloves(p, _you, refreshView: true);
            var weapons = p.PlayerPawn.Value?.WeaponServices?.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true } && which(w!)).ToList();
            foreach (var w in weapons ?? new()) Regive(p, w!);
        }
    }

    SkinSet Load(string? rec) => rec == null ? _you : SkinSet.Parse(EditsOf(rec).Skins);

    void Save(string? rec, SkinSet set)
    {
        if (rec == null)
        {
            _you = set;
            Directory.CreateDirectory(FakeDemoPaths.Root);
            File.WriteAllText(YouPath, set.ToString());
            CaptureGunSkinChanges(set);
            return;
        }
        var e = EditsOf(rec);
        e.Skins = set.Empty ? "" : set.ToString();
        e.Save(EditsPathOf(rec));
        Reload(rec);
    }

    // ---------------- menus ----------------
    // Skins (yours from the main menu, a bot's from its movement): weapons, knife, gloves, wear, your agent

    // plain words on the buttons (FN / MW ... read as nothing to someone new), the game's own name of the chosen one beside the title
    static readonly (string Name, string Full, float Wear)[] Wears =
    {
        ("New", "Factory New", 0.01f), ("Light", "Minimal Wear", 0.1f), ("Used", "Field-Tested", 0.25f),
        ("Worn", "Well-Worn", 0.4f), ("Scarred", "Battle-Scarred", 0.7f),
    };
    const float NewWear = 0.01f;

    // Imported finishes can have any wear within a grade, not just the menu preset.
    static int WearIndex(float wear) => wear switch
    {
        < 0.07f => 0,
        < 0.15f => 1,
        < 0.38f => 2,
        < 0.45f => 3,
        _ => 4,
    };

    // StatTrak: Off / On, and the number on the counter (asked when it is switched on or the value is clicked)
    MenuItem StatRow(int stat, Action<CCSPlayerController, int> set) => new("StatTrak™", _ => { })
    {
        Kind = ApiRowKind.Choice, Options = new[] { "Off", "On" }, Selected = stat >= 0 ? 1 : 0,
        Value = stat >= 0 ? $"{stat} kills" : "",
        Choose = (pl, i) =>
        {
            if (i == 0) { set(pl, -1); return; }
            AskText(pl, "kills on the counter (0-999999)", (pl2, t) =>
                set(pl2, int.TryParse(t, out var n) ? Math.Clamp(n, 0, 999999) : 0),
                dialog: new("Счётчик StatTrak™", "Сохранить", "Целое число от 0 до 999 999.",
                    Value: Math.Max(0, stat).ToString(System.Globalization.CultureInfo.InvariantCulture), Input: "number"));
        },
    };

    // on the screen of one weapon / knife / gloves, once it has a skin
    static MenuItem WearRow(float wear, Action<CCSPlayerController, float> pick) => new("Skin wear", _ => { })
    {
        Kind = ApiRowKind.Choice, Options = Wears.Select(w => w.Name).ToList(), Selected = WearIndex(wear),
        Value = Wears[WearIndex(wear)].Full, Divider = true,
        Choose = (pl, i) => pick(pl, Wears[i].Wear),
    };

    string Whose(string? rec) => rec == null ? "your" : $"'{rec}'";

    static int WeaponSlot(string name) =>
        IsKnife(name) ? 3 : Pistols.Contains(name) ? 2 : Primary(name) ? 1 :
        name == "weapon_taser" ? 4 : name.Length == 0 ? 6 : 5;

    void ReplaceSkinWeapon(CCSPlayerController p, string? rec, CCSPlayerController? owner, SkinItem old, SkinItem next)
    {
        var slot = WeaponSlot(old.Weapon);
        if (slot != WeaponSlot(next.Weapon) || slot is not (1 or 2 or 3)) return;
        if (slot == 3)
        {
            var set = Load(rec);
            if (set.Knife != next.Def) (set.Knife, set.KnifePaint, set.KnifeStat) = (next.Def, 0, -1);
            Save(rec, set);
            if (rec == null || !_replays.Any(r => r.Name == rec && r.Running))
                Refresh(rec, w => IsKnife(w.DesignerName) && SplitItem(ItemOf(w)).Sub == null);
        }
        else
        {
            if (ValidSlotReplacement(next.Def, slot == 2) == 0) return;
            var held = owner?.PlayerPawn.Value?.WeaponServices?.MyWeapons.Select(h => h.Value)
                .FirstOrDefault(w => w is { IsValid: true } && w.AttributeManager.Item.ItemDefinitionIndex == old.Def &&
                    SplitItem(ItemOf(w)).Sub == null);
            if (rec == null && held is not { IsValid: true }) return;
            if (rec != null)
            {
                var e = EditsOf(rec);
                if (slot == 1) e.PrimaryReplacement = next.Def;
                else e.PistolReplacement = next.Def;
                e.Save(EditsPathOf(rec));
                Reload(rec);
                RefreshScene(p);
            }
            if (held is { IsValid: true } && owner is { IsValid: true } &&
                (rec == null || !_replays.Any(r => r.Name == rec && r.Running)))
            {
                var clip = held.Clip1;
                var ammo = held.ReserveAmmo[0];
                var active = owner.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value?.Handle == held.Handle;
                var pawn = owner.PlayerPawn.Value?.Handle;
                var menu = _menu;
                bool SamePawn() => owner.IsValid && owner.PawnIsAlive && owner.PlayerPawn.Value?.Handle == pawn;
                held.Remove();
                Server.NextFrame(() =>
                {
                    if (!SamePawn()) return;
                    var given = GiveItem(owner, next.Weapon);
                    if (given == 0) given = GiveItem(owner, old.Weapon);
                    var weapon = given != 0 ? new CBasePlayerWeapon(given) : null;
                    if (weapon is { IsValid: true })
                    {
                        var limit = weapon.As<CCSWeaponBase>().VData?.MaxClip1 ?? clip;
                        weapon.Clip1 = limit > 0 ? Math.Min(clip, limit) : clip;
                        weapon.ReserveAmmo[0] = ammo;
                        Utilities.SetStateChanged(weapon, "CBasePlayerWeapon", "m_iClip1");
                        Utilities.SetStateChanged(weapon, "CBasePlayerWeapon", "m_pReserveAmmo");
                    }
                    // GiveNamedItem may return before the weapon appears in MyWeapons. Render the
                    // actual inventory, not the snapshot taken before the replacement was issued.
                    void Complete(int frames)
                    {
                        if (!SamePawn()) return;
                        var ws = owner.PlayerPawn.Value?.WeaponServices;
                        var attached = weapon is { IsValid: true } && ws != null &&
                            ws.MyWeapons.Any(h => h.Value is { IsValid: true } w && w.Handle == weapon.Handle);
                        if (!attached && frames > 0) { Server.NextFrame(() => Complete(frames - 1)); return; }
                        if (attached && active)
                        {
                            if (owner.IsBot) SelectItem(ws!, weapon!);
                            else owner.ExecuteClientCommand("slot" + slot);
                        }
                        if (!p.IsValid || _menu != menu) return; // don't reopen a window the user left
                        var actual = attached ? _guns.Find(x => x.Def == weapon!.AttributeManager.Item.ItemDefinitionIndex) : null;
                        if (actual?.Def != next.Def) Say(p, $"Could not equip {next.Name}");
                        SkinsMenu(p, rec, actual ?? old);
                    }
                    Server.NextFrame(() => Complete(6));
                });
                return;
            }
        }
        SkinsMenu(p, rec, next);
    }

    void SkinsMenu(CCSPlayerController p, string? rec, SkinItem? selected = null, string section = "overview")
    {
        if (_guns.Count == 0) { Say(p, "no skins list (skins.txt): start the game from the FakeDemo launcher"); return; }
        if (_setAttributeFailed) Say(p, "skins do not work in this CS2 version yet (signature), see the log");
        var set = Load(rec);
        var items = new List<MenuItem>();
        var owner = rec == null ? p : _replays.FirstOrDefault(r => r.Name == rec)?.Bot;
        var carried = GunsCarried(owner);
        if (rec != null && File.Exists(PathOf(rec)))
        {
            var edits = EditsOf(rec);
            var replay = _replays.FirstOrDefault(r => r.Name == rec);
            var equipped = new List<string>();
            if (replay != null) equipped.AddRange(replay.Rec.Weapons.Select(SplitItem).Where(w => w.Sub == null).Select(w => w.Base));
            else DurationTicks(PathOf(rec), equipped, plainWeaponsOnly: true);
            var recorded = equipped.ToHashSet(StringComparer.Ordinal);
            foreach (var slot in new[] { 1, 2 })
            {
                var actual = carried.FirstOrDefault(w => WeaponSlot(w.Weapon) == slot);
                var baseGun = actual ?? _guns.FirstOrDefault(w => WeaponSlot(w.Weapon) == slot && recorded.Contains(w.Weapon));
                if (baseGun == null) continue;
                var intended = _guns.FirstOrDefault(w => w.Def == ValidSlotReplacement(slot == 1 ?
                    edits.PrimaryReplacement : edits.PistolReplacement, slot == 2));
                intended ??= baseGun;
                if (intended == null || intended == actual) continue;
                carried.RemoveAll(w => WeaponSlot(w.Weapon) == slot);
                carried.Add(intended);
            }
        }
        carried.Sort((a,b) => WeaponSlot(a.Weapon).CompareTo(WeaponSlot(b.Weapon)));
        foreach (var gun in carried.Take(2))
            items.Add(new($"{gun.Name} ›", pl => GunPaintsMenu(pl, rec, gun, 0, player => SkinsMenu(player, rec)))
                { Value = GunValue(set, gun) });
        if (rec == null && items.Count == 0)
            items.Add(new("No guns on you", pl => Say(pl, "pick up or buy a gun and open Skins again; or All weapons")) { Faded = true });
        items.Add(new("All weapons ›", pl => GunsMenu(pl, rec, 0))
        {
            Value = set.Guns.Count > 0 ? $"{set.Guns.Count} set" : "", Divider = items.Count > 0,
        });
        items.Add(new("Knife ›", pl => KnifeMenu(pl, rec)) { Value = set.Knife == 0 ? "default" : KnifeName(set) });
        items.Add(new("Gloves ›", pl => GloveMenu(pl, rec)) { Value = set.Gloves == 0 ? "default" : GlovesName(set) });
        var playerOnly = new List<MenuItem>(2);
        if (rec == null)
        {
            playerOnly.Add(new("Agent ›", AgentMenu) { Value = TeamKey(p) is { Length: > 0 } tk && AgentOf(tk) is { Length: > 0 } am ? ModelName(am) : "default" });
            playerOnly.Add(CopySkinsRow(pl => SkinsMenu(pl, null, selected)));
            items.AddRange(playerOnly);
        }
        items.Add(new("Reset all", pl =>
        {
            Save(rec, new SkinSet());
            Refresh(rec, _ => true, gloves: true);
            Say(pl, $"{Whose(rec)} skins reset (gloves and agent: on the next spawn)");
            SkinsMenu(pl, rec);
        }, Accent: true));
        var m = new Menu(rec == null ? "Your skins" : $"Skins of '{rec}'", items, Back: Overlay || rec == null ? BackFromModule : pl => RecordingMenu(pl, rec));
        if (Overlay)
        {
            var side = rec == null ? p.TeamNum : AssignedTeamIndex(rec) == 1 ? 3 : 2;
            var defaultKnife = new SkinItem(side == 2 ? (ushort)59 : (ushort)42, side == 2 ? "weapon_knife_t" : "weapon_knife", "Стандартный нож");
            var defaultGloves = new SkinItem(0, "", "Перчатки агента");
            var catalog = carried.Concat(_guns).Concat(_knives).Concat(_gloves)
                .Append(defaultKnife).Append(defaultGloves).DistinctBy(x => x.Def).ToList();
            var item = selected != null && catalog.Contains(selected) ? selected : catalog[0];
            var knife = WeaponSlot(item.Weapon) == 3;
            var glove = item.Def == 0 || _gloves.Contains(item);
            var kit = knife ? (set.Knife == item.Def ? set.KnifePaint : -1)
                : glove ? (set.Gloves == item.Def ? set.GlovesPaint : -1) : set.Guns.GetValueOrDefault(item.Def);
            var names = Names().ToList();
            void Again(CCSPlayerController pl) => SkinsMenu(pl, rec, item, section);
            var model = rec == null ? AgentOf(TeamKey(p)) : EditsOf(rec).Model;
            var outfit = new List<(int Slot, string Item, object Row)>();
            var heldDefs = new HashSet<ushort>();
            void AddOutfit(SkinItem x, int paintId, IEnumerable<SkinPaint>? paints)
            {
                var paint = paints?.FirstOrDefault(k => k.Kit == paintId && (k.Only == "" || k.Only == x.Weapon));
                var group = x.Def == 0 || _gloves.Contains(x) ? 6 : WeaponSlot(x.Weapon);
                var index = group is 1 or 2 or 3 or 6 ? catalog.FindIndex(y => y.Def == x.Def) : -1;
                outfit.Add((group, x.Weapon, new { index, group, name = x.Name, skin = paint?.Name ?? "Standard",
                    icon = group == 6 ? GlovePreview(x) : x.Weapon,
                    image = paint == null || x.Weapon.Length == 0 ? (group == 6 ? GlovePreview(x) : x.Weapon) : $"{x.Weapon}_{paint.Code}_light" }));
            }
            foreach (var gun in carried) AddOutfit(gun, set.Guns.GetValueOrDefault(gun.Def), _gunPaints.GetValueOrDefault(gun.Def));
            var effectiveKnife = _knives.Find(k => k.Def == set.Knife);
            var effectiveGloves = _gloves.Find(g => g.Def == set.Gloves);
            SkinItem? liveKnife = null;
            var liveKnifePaint = 0;
            var liveKnifeWear = NewWear;
            var replayRunning = rec != null && _replays.Any(r => r.Name == rec && r.Running);
            if (owner?.PlayerPawn.Value is { IsValid: true } pawn)
            {
                if (pawn.WeaponServices is { } ws) foreach (var handle in ws.MyWeapons)
                {
                    if (handle.Value is not { IsValid: true } w) continue;
                    var def = w.AttributeManager.Item.ItemDefinitionIndex;
                    if (!heldDefs.Add(def)) continue;
                    if (IsKnife(w.DesignerName) && SplitItem(ItemOf(w)).Sub == null)
                    {
                        var heldKnife = _knives.Find(x => x.Def == def) ?? (def switch
                        {
                            42 => new SkinItem(42, "weapon_knife", "Стандартный нож"),
                            59 => new SkinItem(59, "weapon_knife_t", "Стандартный нож"),
                            _ => null,
                        });
                        effectiveKnife ??= heldKnife ?? defaultKnife;
                        if (replayRunning && heldKnife != null &&
                            (liveKnife == null || ws.ActiveWeapon.Value?.Handle == w.Handle))
                        {
                            liveKnife = heldKnife;
                            liveKnifePaint = w.FallbackPaintKit;
                            liveKnifeWear = w.FallbackWear;
                        }
                    }
                    else if (!carried.Any(x => x.Def == def) && NonPaintedOutfit.TryGetValue(w.DesignerName, out var label))
                        AddOutfit(new SkinItem(def, w.DesignerName, label), -1, null);
                }
            }
            effectiveKnife ??= defaultKnife;
            effectiveGloves ??= defaultGloves;
            // Changing the next replay's knife must not relabel the entity in the active replay.
            var pendingKnife = liveKnife != null && liveKnife.Def != effectiveKnife.Def ? effectiveKnife.Name : null;
            if (pendingKnife != null && liveKnife != null && catalog.All(x => x.Def != liveKnife.Def))
                catalog.Add(liveKnife);
            var shownKnife = pendingKnife != null ? liveKnife! : effectiveKnife;
            var shownKit = liveKnife != null ? liveKnifePaint :
                set.Knife == effectiveKnife.Def ? set.KnifePaint : -1;
            var shownWear = liveKnife != null ? liveKnifeWear : set.KnifeWear;
            var knifePaints = _knifePaints.Where(k => k.Only == "" || k.Only == shownKnife.Weapon);
            var shownFinish = Shown(knifePaints).FirstOrDefault(k => k.P.Kit == shownKit);
            var knifeIndex = catalog.FindIndex(y => y.Def == shownKnife.Def);
            var knifeLabel = shownKit <= 0 ? "Standard" :
                shownFinish.P == null ? _paintNames.GetValueOrDefault(shownKit, $"Скин #{shownKit}") : shownFinish.Shown;
            var preview = shownKit <= 0 ? shownKnife.Weapon :
                shownFinish.P == null ? "" : KnifePreview(shownKnife.Weapon, shownFinish.P, shownWear);
            outfit.Add((3, shownKnife.Weapon, new { index = knifeIndex, group = 3, name = shownKnife.Name,
                skin = knifeLabel, icon = shownKnife.Weapon, image = preview }));
            AddOutfit(effectiveGloves, set.Gloves == effectiveGloves.Def ? set.GlovesPaint : -1, _glovePaints.GetValueOrDefault(effectiveGloves.Def));
            var listed = outfit.OrderBy(o => o.Slot).ThenBy(o => o.Item, StringComparer.Ordinal).Select(o => o.Row).ToList();
            var folders = Categories().ToList();
            var desktop = new List<MenuItem> {
                new("Character", _ => { }) { Kind = ApiRowKind.Choice, Options = names.Prepend("Player").ToList(),
                    Look = new { model = ModelName(model), portrait = Portrait(string.IsNullOrEmpty(model) ? DefaultPortrait : model, side),
                        outfit = listed, pendingKnife, section, knife, bot = rec, item = item.Name, itemIcon = glove ? GlovePreview(item) : item.Weapon },
                    Selected = rec == null ? 0 : names.IndexOf(rec) + 1,
                    Choose = (pl, i) => SkinsMenu(pl, i == 0 ? null : names[i - 1], item) },
                new("Item", _ => { }) { Kind = ApiRowKind.Choice,
                    Pictures = catalog.Select(x => x.Weapon).ToArray(),
                    Options = catalog.Select(x => (carried.Contains(x) ? "● " : _knives.Contains(x) ? "Knife · " : _gloves.Contains(x) ? "Gloves · " : "") + x.Name).ToList(),
                    Selected = catalog.IndexOf(item), Choose = (pl, i) => SkinsMenu(pl, rec, catalog[i], "paint") },
                new("Skin folder", _ => { }) { Kind = ApiRowKind.Choice,
                    Options = folders, Selected = folders.IndexOf(_category),
                    Choose = (pl, i) => { if (folders[i] != _category) SetFolder(folders[i], pl); SkinsMenu(pl, null); } },
            };
            if (section == "overview")
            {
                desktop.Add(new("Choose equipment", _ => { }) {
                    Kind = ApiRowKind.Choice, Options = catalog.Select(x => x.Name).ToArray(),
                    Choose = (pl, i) => SkinsMenu(pl, rec, catalog[i], "replace"),
                });
            }
            else desktop.Add(new("Equipment overview", pl => SkinsMenu(pl, rec, item)));

            var slot = glove ? 6 : WeaponSlot(item.Weapon);
            if (section == "replace" && slot is 1 or 2 or 3 or 6)
            {
                var current = slot == 6 ? effectiveGloves : slot == 3 ? effectiveKnife
                    : carried.FirstOrDefault(w => WeaponSlot(w.Weapon) == slot);
                if (current != null)
                {
                    var options = (slot == 6 ? _gloves.Prepend(defaultGloves) : slot == 3 ? _knives.Prepend(defaultKnife)
                        : _guns.Where(w => WeaponSlot(w.Weapon) == slot && ValidSlotReplacement(w.Def, slot == 2) != 0))
                        .DistinctBy(w => w.Def).ToList();
                    desktop.Add(new("Replace weapon", _ => { }) {
                        Kind = ApiRowKind.Choice, Options = options.Select(w => w.Name).ToArray(),
                        Pictures = options.Select(w => slot == 6 ? GlovePreview(w) : w.Weapon).ToArray(),
                        Look = new { slot },
                        Selected = options.FindIndex(w => w.Def == current.Def),
                        Choose = (pl, i) => {
                            var next = options[i];
                            if (next.Def == current.Def) { SkinsMenu(pl, rec, current); return; }
                            if (slot == 6)
                            {
                                var s = Load(rec);
                                (s.Gloves, s.GlovesPaint) = (next.Def, 0);
                                Save(rec, s);
                                Refresh(rec, _ => false, gloves: true);
                                SkinsMenu(pl, rec, next);
                            }
                            else if (slot == 3 && next == defaultKnife)
                            {
                                var s = Load(rec);
                                (s.Knife, s.KnifePaint, s.KnifeStat) = (0, 0, -1);
                                Save(rec, s);
                                if (rec == null || !_replays.Any(r => r.Name == rec && r.Running))
                                    Refresh(rec, w => IsKnife(w.DesignerName) && SplitItem(ItemOf(w)).Sub == null);
                                SkinsMenu(pl, rec, next);
                            }
                            else ReplaceSkinWeapon(pl, rec, owner, current, next);
                        },
                    });
                }
            }
            void Apply(CCSPlayerController pl, Action<SkinSet> change)
            {
                var s = Load(rec);
                change(s);
                Save(rec, s);
                Refresh(rec, w => !glove && (knife ? IsKnife(w.DesignerName) : w.AttributeManager.Item.ItemDefinitionIndex == item.Def), gloves: glove);
                Again(pl);
            }
            if (section == "paint" && kit > 0)
            {
                desktop.Add(WearRow(knife ? set.KnifeWear : glove ? set.GlovesWear : set.WearOf(item.Def), (pl, w) =>
                    Apply(pl, s => { if (knife) s.KnifeWear = w; else if (glove) s.GlovesWear = w; else s.GunWear[item.Def] = w; })));
                if (!glove) desktop.Add(StatRow(knife ? set.KnifeStat : set.StatOf(item.Def), (pl, c) =>
                    Apply(pl, s => { if (knife) s.KnifeStat = c; else if (c < 0) s.GunStat.Remove(item.Def); else s.GunStat[item.Def] = c; })));
            }
            if (rec == null) desktop.AddRange(playerOnly);
            else desktop.Add(new("Agent ›", pl => ModelCatalog(pl, rec)));
            desktop.Add(new("Copy look", pl => { _appearance = Load(rec).ForBot(); Say(pl, "Appearance copied"); Again(pl); }));
            if (_appearance != null) desktop.Add(new("Paste look", pl => {
                var s = _appearance.ForBot();
                if (rec == null) (s.AgentT, s.AgentCT) = (_you.AgentT, _you.AgentCT);
                Save(rec, s); Refresh(rec, _ => true, gloves: true); Again(pl);
            }));
            desktop.Add(items.Last());
            if (section == "paint") desktop.Add(new("Standard", pl => {
                // The right half changes only the finish; default model is chosen on the left.
                if (knife && kit > 0) Apply(pl, s => (s.Knife, s.KnifePaint, s.KnifeStat) = (item.Def, 0, -1));
                else if (glove && kit > 0) Apply(pl, s => (s.Gloves, s.GlovesPaint) = (item.Def, 0));
                else if (!knife && !glove && kit > 0) { SetGun(pl, rec, item, 0); Again(pl); }
            }) { On = kit <= 0 });
            void Paint(CCSPlayerController pl, int id)
            {
                if (knife) Apply(pl, s => (s.Knife, s.KnifePaint) = (item.Def, id));
                else if (glove) Apply(pl, s => (s.Gloves, s.GlovesPaint) = (item.Def, id));
                else { SetGun(pl, rec, item, id); Again(pl); }
            }
            var paints = knife ? _knifePaints.Where(k => k.Only == "" || k.Only == item.Weapon)
                : (glove ? _glovePaints : _gunPaints).GetValueOrDefault(item.Def) ?? new List<SkinPaint>();
            if (section == "paint" && item != defaultKnife) desktop.AddRange(Shown(paints).Select(x => new MenuItem(x.Shown, pl => Paint(pl, x.P.Kit)) {
                On = kit == x.P.Kit, Picture = knife ? KnifePreview(item.Weapon, x.P, set.KnifeWear) :
                    item.Weapon.Length == 0 ? "" : item.Weapon + "_" + x.P.Code + "_light" }));
            m = m with { Desktop = desktop, View = "skins", Module = "fm_open skins" };
        }
        Show(p, m);
    }

    // Same weapon entity keys used by the launcher's GlovePaintOf table.
    static string GloveResource(ushort def) => def switch
    {
        4725 => "studded_brokenfang_gloves", 5027 => "studded_bloodhound_gloves",
        5030 => "sporty_gloves", 5031 => "slick_gloves", 5032 => "leather_handwraps",
        5033 => "motorcycle_gloves", 5034 => "specialist_gloves", 5035 => "studded_hydra_gloves",
        _ => "",
    };

    string GlovePreview(SkinItem glove)
    {
        if (glove.Weapon.Length == 0) return "";
        // CS2 supplies glove thumbnails for finishes, not blank glove models.
        var paint = _glovePaints.GetValueOrDefault(glove.Def)?.FirstOrDefault();
        return paint == null ? "" : $"{glove.Weapon}_{paint.Code}_light";
    }

    string KnifeName(SkinSet s) =>
        (_knives.FirstOrDefault(k => k.Def == s.Knife)?.Name ?? s.Knife.ToString()) + (s.KnifePaint != 0 && _paintNames.TryGetValue(s.KnifePaint, out var n) ? $" | {n}" : "");

    string GlovesName(SkinSet s) =>
        (_gloves.FirstOrDefault(g => g.Def == s.Gloves)?.Name ?? s.Gloves.ToString()) + (_paintNames.TryGetValue(s.GlovesPaint, out var n) ? $" | {n}" : "");

    // Two carried weapons fit on the screen. Put the active one first, then use slot order.
    static readonly Dictionary<string, string> NonPaintedOutfit = new()
    {
        ["weapon_taser"] = "Zeus",
        ["weapon_flashbang"] = "Световая",
        ["weapon_hegrenade"] = "Осколочная",
        ["weapon_smokegrenade"] = "Дымовая",
        ["weapon_molotov"] = "Молотов",
        ["weapon_incgrenade"] = "Зажигательная",
        ["weapon_decoy"] = "Ложная",
    };

    List<SkinItem> GunsCarried(CCSPlayerController? p)
    {
        if (p is not { IsValid: true }) return new();
        var ws = p.PlayerPawn.Value?.WeaponServices;
        if (ws == null) return new();
        var active = ws.ActiveWeapon.Value?.AttributeManager.Item.ItemDefinitionIndex;
        return ws.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true })
            .Where(w => SplitItem(ItemOf(w!)).Sub == null)
            .Select(w => _guns.FirstOrDefault(g => g.Def == w!.AttributeManager.Item.ItemDefinitionIndex))
            .OfType<SkinItem>().DistinctBy(g => g.Def)
            .OrderBy(g => g.Def == active ? -1 : g.Weapon == "weapon_taser" ? 2 : Pistols.Contains(g.Weapon) ? 1 : 0)
            .ToList();
    }

    // "Redline · Worn"
    string GunValue(SkinSet set, SkinItem g) =>
        set.Guns.TryGetValue(g.Def, out var kit) && _paintNames.TryGetValue(kit, out var n) ? $"{n} · {Wears[WearIndex(set.WearOf(g.Def))].Name}" : "default";

    void GunsMenu(CCSPlayerController p, string? rec, int page)
    {
        var set = Load(rec);
        var entries = _guns.Select(g => new MenuItem($"{g.Name} ›",
            pl => GunPaintsMenu(pl, rec, g, 0, player => GunsMenu(player, rec, page)))
        {
            Value = set.Guns.ContainsKey(g.Def) ? GunValue(set, g) : "",
        }).ToList();
        ShowPaged(p, $"Weapons: {Whose(rec)}", entries, page, (pl, pg) => GunsMenu(pl, rec, pg), pl => SkinsMenu(pl, rec));
    }

    void SetGun(CCSPlayerController p, string? rec, SkinItem gun, int kit)
    {
        var set = Load(rec);
        if (kit == 0) { set.Guns.Remove(gun.Def); set.GunWear.Remove(gun.Def); set.GunStat.Remove(gun.Def); } else set.Guns[gun.Def] = kit;
        Save(rec, set);
        Refresh(rec, w => w.AttributeManager.Item.ItemDefinitionIndex == gun.Def);
        Say(p, $"{gun.Name}: {(kit == 0 ? "default" : _paintNames.GetValueOrDefault(kit, kit.ToString()))}");
    }

    void GunMenu(CCSPlayerController p, string? rec, SkinItem gun, Action<CCSPlayerController> back)
    {
        var set = Load(rec);
        var cur = set.Guns.GetValueOrDefault(gun.Def);
        if (cur == 0) { back(p); return; }
        void Again(CCSPlayerController pl) => GunMenu(pl, rec, gun, back);
        Show(p, new Menu($"{gun.Name} settings: {Whose(rec)}", new List<MenuItem>
        {
            WearRow(set.WearOf(gun.Def), (pl, w) =>
            {
                var s = Load(rec); s.GunWear[gun.Def] = w; Save(rec, s);
                Refresh(rec, x => x.AttributeManager.Item.ItemDefinitionIndex == gun.Def);
                Again(pl);
            }),
            StatRow(set.StatOf(gun.Def), (pl, c) =>
            {
                var s = Load(rec);
                if (c < 0) s.GunStat.Remove(gun.Def); else s.GunStat[gun.Def] = c;
                Save(rec, s);
                Refresh(rec, x => x.AttributeManager.Item.ItemDefinitionIndex == gun.Def);
                Again(pl);
            }),
            new("No skin", pl => { SetGun(pl, rec, gun, 0); Again(pl); }, Accent: true),
        }, Back: back));
    }

    // the skins of one gun: search in them, then the skins. text: only the skins with it
    void GunPaintsMenu(CCSPlayerController p, string? rec, SkinItem gun, int page,
        Action<CCSPlayerController> back, string text = "")
    {
        var set = Load(rec);
        var cur = set.Guns.GetValueOrDefault(gun.Def);
        void Again(CCSPlayerController pl, int pg) => GunPaintsMenu(pl, rec, gun, pg, back, text);
        var entries = new List<MenuItem>();
        var paints = Shown(_gunPaints.GetValueOrDefault(gun.Def) ?? new())
            .Where(x => text == "" || x.Shown.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        entries.Add(text == ""
            ? new("Search…", pl => AskText(pl, $"{gun.Name} skin (part of the name)", (pl2, t) => GunPaintsMenu(pl2, rec, gun, 0, back, t), raw: true))
            : new($"Search: '{text}' ({paints.Count}) ✕", pl => GunPaintsMenu(pl, rec, gun, 0, back)));
        if (cur != 0)
            entries.Add(new("Settings ›", pl => GunMenu(pl, rec, gun, player => Again(player, page))) { Value = GunValue(set, gun) });
        entries.AddRange(paints.Select(x => new MenuItem(x.Shown, pl => { SetGun(pl, rec, gun, x.P.Kit); back(pl); }) { On = cur == x.P.Kit }));
        ShowPaged(p, $"{gun.Name}: {Whose(rec)}", entries, page, Again, back);
    }

    void KnifeMenu(CCSPlayerController p, string? rec)
    {
        var set = Load(rec);
        if (_knives.FirstOrDefault(k => k.Def == set.Knife) is not { } knife) { KnivesMenu(p, rec, 0); return; }
        void Again(CCSPlayerController pl) => KnifeMenu(pl, rec);
        var items = new List<MenuItem>
        {
            new("Knife ›", pl => KnivesMenu(pl, rec, 0)) { Value = knife.Name },
            new("Skin ›", pl => KnifePaintsMenu(pl, rec, knife, 0)) { Value = set.KnifePaint == 0 ? "Vanilla" : _paintNames.GetValueOrDefault(set.KnifePaint, "") },
        };
        if (set.KnifePaint != 0)
        {
            items.Add(WearRow(set.KnifeWear, (pl, w) =>
            {
                var s = Load(rec); s.KnifeWear = w; Save(rec, s);
                Refresh(rec, x => IsKnife(x.DesignerName));
                Again(pl);
            }));
            items.Add(StatRow(set.KnifeStat, (pl, c) =>
            {
                var s = Load(rec); s.KnifeStat = c; Save(rec, s);
                Refresh(rec, x => IsKnife(x.DesignerName));
                Again(pl);
            }));
        }
        items.Add(new("Standard knife", pl =>
        {
            var s = Load(rec); (s.Knife, s.KnifePaint) = (0, 0); Save(rec, s);
            Refresh(rec, w => IsKnife(w.DesignerName));
            Say(pl, "knife: standard");
            SkinsMenu(pl, rec);
        }, Accent: true));
        Show(p, new Menu($"Knife: {Whose(rec)}", items, Back: pl => SkinsMenu(pl, rec)));
    }

    void KnivesMenu(CCSPlayerController p, string? rec, int page)
    {
        var set = Load(rec);
        var entries = _knives.Select(k => new MenuItem($"{k.Name} ›", pl => KnifePaintsMenu(pl, rec, k, 0)) { On = set.Knife == k.Def }).ToList();
        ShowPaged(p, $"Knife: {Whose(rec)}", entries, page, (pl, pg) => KnivesMenu(pl, rec, pg),
            set.Knife != 0 ? pl => KnifeMenu(pl, rec) : pl => SkinsMenu(pl, rec));
    }

    // the finishes of one knife; a pick sets this knife with it
    void KnifePaintsMenu(CCSPlayerController p, string? rec, SkinItem knife, int page)
    {
        var set = Load(rec);
        void Pick(CCSPlayerController pl, int kit)
        {
            var s = Load(rec); (s.Knife, s.KnifePaint) = (knife.Def, kit); Save(rec, s);
            Refresh(rec, w => IsKnife(w.DesignerName));
            Say(pl, $"knife: {KnifeName(s)}");
            KnifeMenu(pl, rec);
        }
        var mine = set.Knife == knife.Def;
        var entries = new List<MenuItem> { new("Vanilla", pl => Pick(pl, 0)) { On = mine && set.KnifePaint == 0 } };
        // the classic finishes, then the ones made for this knife
        entries.AddRange(Shown(_knifePaints.Where(k => k.Only == "" || k.Only == knife.Weapon))
            .OrderBy(x => x.P.Only == "" ? 0 : 1).ThenBy(x => x.Shown)
            .Select(x => new MenuItem(x.Shown, pl => Pick(pl, x.P.Kit)) { On = mine && set.KnifePaint == x.P.Kit }));
        ShowPaged(p, knife.Name, entries, page, (pl, pg) => KnifePaintsMenu(pl, rec, knife, pg), mine ? pl => KnifeMenu(pl, rec) : pl => KnivesMenu(pl, rec, 0));
    }

    void GloveMenu(CCSPlayerController p, string? rec)
    {
        var set = Load(rec);
        if (_gloves.FirstOrDefault(g => g.Def == set.Gloves) is not { } glove) { GlovesMenu(p, rec); return; }
        Show(p, new Menu($"Gloves: {Whose(rec)}", new List<MenuItem>
        {
            new("Gloves ›", pl => GlovesMenu(pl, rec)) { Value = glove.Name },
            new("Skin ›", pl => GlovePaintsMenu(pl, rec, glove, 0)) { Value = _paintNames.GetValueOrDefault(set.GlovesPaint, "") },
            WearRow(set.GlovesWear, (pl, w) =>
            {
                var s = Load(rec); s.GlovesWear = w; Save(rec, s);
                Refresh(rec, _ => false, gloves: true);
                GloveMenu(pl, rec);
            }),
            new("Standard gloves", pl =>
            {
                var s = Load(rec); (s.Gloves, s.GlovesPaint) = (0, 0); Save(rec, s);
                Say(pl, "gloves: the agent's own from the next spawn");
                SkinsMenu(pl, rec);
            }, Accent: true),
        }, Back: pl => SkinsMenu(pl, rec)));
    }

    void GlovesMenu(CCSPlayerController p, string? rec, int page = 0)
    {
        var set = Load(rec);
        var entries = _gloves.Select(g => new MenuItem($"{g.Name} ›", pl => GlovePaintsMenu(pl, rec, g, 0)) { On = set.Gloves == g.Def }).ToList();
        ShowPaged(p, $"Gloves: {Whose(rec)}", entries, page, (pl, pg) => GlovesMenu(pl, rec, pg),
            set.Gloves != 0 ? pl => GloveMenu(pl, rec) : pl => SkinsMenu(pl, rec));
    }

    void GlovePaintsMenu(CCSPlayerController p, string? rec, SkinItem glove, int page)
    {
        var set = Load(rec);
        var mine = set.Gloves == glove.Def;
        var entries = Shown(_glovePaints.GetValueOrDefault(glove.Def) ?? new()).Select(x => new MenuItem(x.Shown, pl =>
        {
            var s = Load(rec); (s.Gloves, s.GlovesPaint) = (glove.Def, x.P.Kit); Save(rec, s);
            Refresh(rec, _ => false, gloves: true);
            Say(pl, $"gloves: {GlovesName(s)}");
            GloveMenu(pl, rec);
        }) { On = mine && set.GlovesPaint == x.P.Kit }).ToList();
        ShowPaged(p, glove.Name, entries, page, (pl, pg) => GlovePaintsMenu(pl, rec, glove, pg), mine ? pl => GloveMenu(pl, rec) : pl => GlovesMenu(pl, rec));
    }

    // your agent: one for each team (the bots' models are in Movements › a movement › Play on a bot).
    // Agent › opens the team you play now: its agent marked among its faction's variants, or the factions
    static string TeamKey(CCSPlayerController p) => p.TeamNum == 2 ? "t" : p.TeamNum == 3 ? "ct" : "";

    string AgentOf(string team) => team == "t" ? _you.AgentT : _you.AgentCT;

    void AgentMenu(CCSPlayerController p)
    {
        var team = TeamKey(p);
        if (team == "") AgentTeamMenu(p);
        else if (AgentOf(team) is { Length: > 0 } m) AgentVariantsMenu(p, team, FactionOf(m));
        else AgentFactionsMenu(p, team);
    }

    void AgentTeamMenu(CCSPlayerController p)
    {
        Show(p, new Menu("Your agent", new List<MenuItem>
        {
            new("Terrorist ›", pl => AgentFactionsMenu(pl, "t")) { Value = _you.AgentT == "" ? "default" : ModelName(_you.AgentT) },
            new("Counter-Terrorist ›", pl => AgentFactionsMenu(pl, "ct")) { Value = _you.AgentCT == "" ? "default" : ModelName(_you.AgentCT) },
        }, Back: pl => SkinsMenu(pl, null)));
    }

    void SetAgent(CCSPlayerController p, string team, string model)
    {
        var s = Load(null);
        if (team == "t") s.AgentT = model; else s.AgentCT = model;
        Save(null, s);
        if (model == "") Say(p, "agent: the map's own from the next spawn");
        else { PutAgent(p); Say(p, $"agent ({team.ToUpper()}): {ModelName(model)}"); }
        if (model == "") AgentFactionsMenu(p, team); else AgentVariantsMenu(p, team, FactionOf(model));
    }

    void AgentFactionsMenu(CCSPlayerController p, string team)
    {
        var teamNum = team == "t" ? 2 : 3;
        var cur = AgentOf(team);
        var cards = new List<(ApiCard, Action<CCSPlayerController>)> { (new ApiCard(DefaultPortrait, teamNum, "Default", "map's own"), pl => SetAgent(pl, team, "")) };
        foreach (var f in _models.Select(FactionOf).Distinct().Where(f => FactionFits(f, team)))
        {
            var variants = _models.Where(m => FactionOf(m) == f).ToList();
            cards.Add((new ApiCard(variants[0], teamNum, FactionName(f), $"{variants.Count} variants"), pl => AgentVariantsMenu(pl, team, f)));
        }
        Show(p, new Menu($"Your {(team == "t" ? "T" : "CT")} agent", CardRows(cards,
            c => cur == "" ? c.Model == DefaultPortrait : c.Model != DefaultPortrait && FactionOf(c.Model) == FactionOf(cur)), Back: AgentTeamMenu));
    }

    void AgentVariantsMenu(CCSPlayerController p, string team, string faction)
    {
        var teamNum = team == "t" ? 2 : 3;
        var cur = AgentOf(team);
        var cards = _models.Where(m => FactionOf(m) == faction)
            .Select(m => (new ApiCard(m, teamNum, ModelName(m), ""), (Action<CCSPlayerController>)(pl => SetAgent(pl, team, m)))).ToList();
        Show(p, new Menu(FactionName(faction), CardRows(cards, c => c.Model == cur), Back: pl => AgentFactionsMenu(pl, team)));
    }

    [ConsoleCommand("fm_skins", "fm_skins - your skins menu")]
    public void CmdSkins(CCSPlayerController? caller, CommandInfo cmd)
    {
        if ((caller ?? LocalHuman()) is { } p) SkinsMenu(p, null);
    }
}
