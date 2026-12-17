using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using FakeMimicApi;

namespace FakeMimic;

public partial class FakeMimic
{
    static readonly Lazy<HashSet<string>> TrackedGuns = new(() =>
        Guns.Values.Select(n => "weapon_" + n).ToHashSet(StringComparer.Ordinal));
    internal static bool IsTrackedGun(string item) => TrackedGuns.Value.Contains(item);

    List<(int Tick, string Item)>? _recGunGrants;
    List<(int Tick, string Item)>? _recGunDrops;
    readonly Dictionary<int, Recording.GrantFinish> _recGrantFinishes = new();
    readonly HashSet<uint> _suppressedAppearanceGrants = new();
    readonly Dictionary<uint, (CBasePlayerWeapon Weapon, int Until)> _possibleGrants = new();
    Dictionary<uint, (CBasePlayerWeapon Weapon, string Item)> _recGunHandles = new(), _nextGunHandles = new();
    bool _copyGrantFinishes;

    void SuppressAppearanceRegive(uint raw)
    {
        if (_recGunGrants != null) _suppressedAppearanceGrants.Add(raw);
    }

    void ClearGunCapture()
    {
        _recGunGrants = _recGunDrops = null;
        _recGunHandles.Clear();
        _nextGunHandles.Clear();
        _recGrantFinishes.Clear();
        _suppressedAppearanceGrants.Clear();
        _possibleGrants.Clear();
    }

    void StartGunCapture(CCSPlayerPawn pawn)
    {
        ClearGunCapture();
        _recGunGrants = new();
        _recGunDrops = new();
        _copyGrantFinishes = _copySkins && _overwrite != _recName;
        if (pawn.WeaponServices is { } ws)
            foreach (var h in ws.MyWeapons)
                if (h.Value is { IsValid: true } w && !_modOf.ContainsKey(w.EntityHandle.Raw)
                    && GunName(w.AttributeManager.Item.ItemDefinitionIndex) is { } item)
                    _recGunHandles[w.EntityHandle.Raw] = (w, item);
    }

    void WatchPossibleGrant(CEntityInstance entity)
    {
        if (_recGunGrants == null || !IsTrackedGun(entity.DesignerName)) return;
        var weapon = entity.As<CBasePlayerWeapon>();
        if (weapon.IsValid)
            _possibleGrants[weapon.EntityHandle.Raw] = (weapon, Server.TickCount + 24);
    }

    // Only an actual ownership transfer counts. A recreated skin entity isn't a new purchase.
    void CaptureGunGrants()
    {
        if (_recGunGrants == null || _recGunDrops == null ||
            _recPlayer is not { IsValid: true, PawnIsAlive: true } player ||
            player.PlayerPawn.Value is not { IsValid: true } pawn || pawn.WeaponServices is not { } ws) return;
        var tick = Math.Max(0, Server.TickCount - _recStartTick);
        _nextGunHandles.Clear();
        void Owned(CBasePlayerWeapon? w)
        {
            if (w is not { IsValid: true }) return;
            var raw = w.EntityHandle.Raw;
            if (_modOf.ContainsKey(raw)) return;
            var def = w.AttributeManager.Item.ItemDefinitionIndex;
            if (GunName(def) is not { } item || !_nextGunHandles.TryAdd(raw, (w, item))
                || _recGunHandles.ContainsKey(raw) || _suppressedAppearanceGrants.Remove(raw)) return;
            // Console give may acquire the weapon after the ordinary spawn paint hook has run.
            DressOwnedReplayGrant(player, w, null);
            if (_copyGrantFinishes)
            {
                if (_you.Guns.TryGetValue(def, out var kit) && kit > 0)
                    _recGrantFinishes[_recGunGrants.Count] = new(kit, _you.WearOf(def), _you.StatOf(def));
                else if (w.FallbackPaintKit > 0 && float.IsFinite(w.FallbackWear))
                    _recGrantFinishes[_recGunGrants.Count] = new(w.FallbackPaintKit, w.FallbackWear, w.FallbackStatTrak);
            }
            _recGunGrants.Add((tick, item));
        }
        foreach (var h in ws.MyWeapons) Owned(h.Value);
        if (ws.ActiveWeapon.Value is { IsValid: true } active && active.OwnerEntity.Value?.Handle == pawn.Handle)
            Owned(active);
        // Give and drop in the same frame can leave a new owned entity out of MyWeapons
        // briefly. Only consider our actor's acquired items, never ownerless spawn copies.
        if (_possibleGrants.Count != 0)
            foreach (var (raw, pending) in _possibleGrants.ToArray())
            {
                var w = pending.Weapon;
                if (w is not { IsValid: true } || w.EntityHandle.Raw != raw || pending.Until < Server.TickCount ||
                    _nextGunHandles.ContainsKey(raw))
                { _possibleGrants.Remove(raw); continue; }
                if (w.OwnerEntity.Value?.Handle != pawn.Handle) continue;
                Owned(w);
                // Keep following until the normal inventory sees it (or it is dropped).
            }
        foreach (var (raw, old) in _recGunHandles)
        {
            if (_nextGunHandles.ContainsKey(raw) || !old.Weapon.IsValid ||
                old.Weapon.EntityHandle.Raw != raw || old.Weapon.OwnerEntity.Value is { IsValid: true }) continue;
            _recGunDrops.Add((tick, old.Item));
        }
        (_recGunHandles, _nextGunHandles) = (_nextGunHandles, _recGunHandles);
    }

    void PlayGunDrops(Replay r)
    {
        if (r.Prepared?.GunDrops is not { } drops || r.NextGunDrop >= drops.Count ||
            r.Bot?.PlayerPawn.Value is not { IsValid: true } pawn || pawn.WeaponServices is not { } ws) return;
        var tick = Cursor(r);
        while (r.NextGunDrop < drops.Count && drops[r.NextGunDrop].Tick <= tick)
        {
            var (at, item) = drops[r.NextGunDrop++];
            var wanted = PlaybackWeapon(r, item);
            var held = ws.MyWeapons.Select(h => h.Value).FirstOrDefault(w => w is { IsValid: true } &&
                GunName(w.AttributeManager.Item.ItemDefinitionIndex) == wanted && !_modOf.ContainsKey(w.EntityHandle.Raw));
            if (held == null) continue;
            if (at < 0) { held.Remove(); continue; }  // a cut must not spawn earlier floor props
            if (pawn.ItemServices?.As<CCSPlayer_ItemServices>() is { } service)
                service.DropActivePlayerWeapon(held);
        }
    }

    void PlayGunGrants(Replay r)
    {
        if (r.Prepared?.GunGrants is not { } grants || r.NextGunGrant >= grants.Count) return;
        var tick = Cursor(r);
        // No purchase lead here: an early same-slot replacement would remove a rifle
        // while the recording is still using it. KeepWeapon follows the independent held ticks.
        while (r.NextGunGrant < grants.Count && grants[r.NextGunGrant].Tick <= tick)
        {
            var grant = r.NextGunGrant++;
            var origin = grants[grant].Item;
            var item = PlaybackWeapon(r, origin);
            Recording.GrantFinish? finish = item == origin && r.Prepared.GrantFinishes.TryGetValue(grant, out var skin) ? skin : null;
            PerfSpikes.Time("fm", $"bot receives {item}", () => Buy(r.Bot!, item, finish));
        }
    }
}
