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
    HashSet<uint> _recGunHandles = new(), _nextGunHandles = new();

    void StartGunCapture(CCSPlayerPawn pawn)
    {
        _recGunGrants = new();
        _recGunHandles.Clear();
        _nextGunHandles.Clear();
        if (pawn.WeaponServices is { } ws)
            foreach (var h in ws.MyWeapons)
                if (h.Value is { IsValid: true } w) _recGunHandles.Add(w.EntityHandle.Raw);
    }

    // Sample ownership, not the held item. A rejected give or a switch among items already
    // owned is not a grant. Entity handles include the serial.
    void CaptureGunGrants()
    {
        if (_recGunGrants == null || _recPlayer is not { IsValid: true, PawnIsAlive: true } player ||
            player.PlayerPawn.Value?.WeaponServices is not { } ws)
            return;
        _nextGunHandles.Clear();
        foreach (var h in ws.MyWeapons)
        {
            if (h.Value is not { IsValid: true } w) continue;
            var raw = w.EntityHandle.Raw;
            if (!_nextGunHandles.Add(raw) || _recGunHandles.Contains(raw) || _modOf.ContainsKey(raw)) continue;
            if (GunName(w.AttributeManager.Item.ItemDefinitionIndex) is { } item)
                _recGunGrants.Add((Math.Max(0, Server.TickCount - _recStartTick), item));
        }
        (_recGunHandles, _nextGunHandles) = (_nextGunHandles, _recGunHandles);
    }

    void PlayGunGrants(Replay r)
    {
        if (r.Prepared?.GunGrants is not { } grants || r.NextGunGrant >= grants.Count) return;
        var tick = Cursor(r);
        // No purchase lead here: an early same-slot replacement would remove a rifle
        // while the recording is still using it. KeepWeapon follows the independent held ticks.
        while (r.NextGunGrant < grants.Count && grants[r.NextGunGrant].Tick <= tick)
        {
            var item = PlaybackWeapon(r, grants[r.NextGunGrant++].Item);
            PerfSpikes.Time("fm", $"bot receives {item}", () => Buy(r.Bot!, item));
        }
    }
}
