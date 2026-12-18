using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace FakeMimic;

public partial class FakeMimic
{
    // One delta per changed stock weapon. Capturing only explicit menu writes avoids
    // turning automatic StatTrak increments into edits, and preserves unrelated bot skins.
    readonly List<(int Tick, string Change)> _recSkinChanges = new();
    string _recInitialSkins = "";
    Dictionary<ushort, GunLook> _recordedGunLooks = new();

    readonly record struct GunLook(int Paint, float Wear, int Stat)
    {
        public string Serialize(ushort def) => FormattableString.Invariant(
            $"{def}={Paint}@{Wear:R}@{Stat}");
    }

    static Dictionary<ushort, GunLook> GunLooks(SkinSet set) => set.Guns
        .Where(x => x.Value > 0 && GunName(x.Key) is not null)
        .ToDictionary(x => x.Key, x => new GunLook(x.Value, set.WearOf(x.Key), set.StatOf(x.Key)));

    void StartGunSkinCapture()
    {
        _recInitialSkins = _you.ForBot().ToString();
        _recSkinChanges.Clear();
        _recordedGunLooks = GunLooks(_you);
    }

    // Save is called after mutations to the live set, so compare to the immutable
    // previous menu snapshot rather than to _you (which can be the very same object).
    void CaptureGunSkinChanges(SkinSet updated)
    {
        if (_recName == null || _recPlayer is not { IsValid: true }) return;
        var next = GunLooks(updated);
        var tick = Math.Max(0, Server.TickCount - _recStartTick);
        foreach (var def in _recordedGunLooks.Keys.Concat(next.Keys).Distinct())
        {
            var before = _recordedGunLooks.GetValueOrDefault(def);
            var after = next.GetValueOrDefault(def);
            if (before == after) continue;
            // Do not write a counter-only delta for unrelated weapons whose counters
            // advanced naturally during this recording. CountKill keeps the snapshot in sync.
            _recSkinChanges.Add((tick, after.Paint == 0 ? $"{def}=" : after.Serialize(def)));
        }
        _recordedGunLooks = next;
    }

    internal static bool TryReadGunSkinChange(string change, out ushort def, out (int Paint, float Wear, int Stat) look)
    {
        def = 0;
        look = default;
        if (change.Length > 96) return false;
        var split = change.IndexOf('=');
        if (split <= 0 || !ushort.TryParse(change.AsSpan(0, split), out def) || GunName(def) is null)
            return false;
        if (split == change.Length - 1) return true;
        var fields = change[(split + 1)..].Split('@');
        if (fields.Length != 3 || !int.TryParse(fields[0], out int paint) || paint <= 0 ||
            !float.TryParse(fields[1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float wear) ||
            !float.IsFinite(wear) || wear is < 0 or > 1 || !int.TryParse(fields[2], out int stat) || stat < -1)
            return false;
        look = (paint, wear, stat);
        return true;
    }

    void PlayGunSkinChanges(Replay replay)
    {
        if (replay.Prepared is not { } recording || replay.NextSkinChange >= recording.SkinChanges.Count ||
            replay.Bot is not { IsValid: true } bot) return;
        var tick = Cursor(replay);
        Dictionary<ushort, (int Paint, float Wear, int Stat)>? changes = null;
        while (replay.NextSkinChange < recording.SkinChanges.Count &&
            recording.SkinChanges[replay.NextSkinChange].Tick <= tick)
        {
            if (TryReadGunSkinChange(recording.SkinChanges[replay.NextSkinChange++].Change, out var def, out var look))
                (changes ??= new())[def] = look;
        }
        if (changes is null) return;
        var key = bot.EntityHandle.Raw;
        if (!_botSkins.TryGetValue(key, out var set))
            _botSkins[key] = set = new();
        foreach (var (def, look) in changes)
        {
            if (look.Paint == 0)
            {
                set.Guns.Remove(def);
                set.GunWear.Remove(def);
                set.GunStat.Remove(def);
                continue;
            }
            set.Guns[def] = look.Paint;
            set.GunWear[def] = look.Wear;
            if (look.Stat >= 0) set.GunStat[def] = look.Stat;
            else set.GunStat.Remove(def);
        }
        if (bot.PlayerPawn.Value?.WeaponServices is not { } ws) return;
        // A live client's held model can cache the old material even when the server's
        // econ fields have changed. Recreate only the matching stock weapon, as the
        // live skin menu does. Take a snapshot before replacing items in the inventory.
        var held = ws.MyWeapons.Select(h => h.Value).Where(w => w is { IsValid: true }).ToArray();
        foreach (var weapon in held)
        {
            if (weapon is not { IsValid: true } || _modOf.ContainsKey(weapon.EntityHandle.Raw) ||
                !changes.TryGetValue(weapon.AttributeManager.Item.ItemDefinitionIndex, out var look)) continue;
            if (weapon.FallbackPaintKit == look.Paint && (look.Paint == 0 ||
                (weapon.FallbackWear == look.Wear && weapon.FallbackStatTrak == look.Stat))) continue;
            RefreshReplayGun(bot, ws, weapon, look);
        }
    }

    void RefreshReplayGun(CCSPlayerController bot, CPlayer_WeaponServices ws, CBasePlayerWeapon original,
        (int Paint, float Wear, int Stat) look)
    {
        if (bot.PlayerPawn.Value is not { IsValid: true } pawn ||
            original.OwnerEntity.Value?.Handle != pawn.Handle) return;
        var name = StockWeaponName(original);
        var active = ws.ActiveWeapon.Value?.Handle == original.Handle;
        var clip = original.Clip1;
        var reserve = original.ReserveAmmo[0];
        var primary = original.NextPrimaryAttackTick;
        var secondary = original.NextSecondaryAttackTick;
        var pawnHandle = pawn.Handle;
        var pawnSerial = pawn.EntityHandle.Raw;
        original.Remove(); // cosmetic refresh: never generate a world drop
        var handle = GiveItem(bot, name);
        if (handle == 0) return;
        var fresh = new CBasePlayerWeapon(handle);
        if (!fresh.IsValid) return;
        var raw = fresh.EntityHandle.Raw;
        if (look.Paint > 0) DressOwnedReplayGrant(bot, fresh, new(look.Paint, look.Wear, look.Stat));
        void RestoreAmmo()
        {
            fresh.Clip1 = clip;
            fresh.ReserveAmmo[0] = reserve;
            Utilities.SetStateChanged(fresh, "CBasePlayerWeapon", "m_iClip1");
            Utilities.SetStateChanged(fresh, "CBasePlayerWeapon", "m_pReserveAmmo");
        }
        RestoreAmmo();

        void RestoreAttackTicks()
        {
            fresh.NextPrimaryAttackTick = Math.Max(Server.TickCount, primary);
            fresh.NextSecondaryAttackTick = Math.Max(Server.TickCount, secondary);
            Utilities.SetStateChanged(fresh, "CBasePlayerWeapon", "m_nNextPrimaryAttackTick");
            Utilities.SetStateChanged(fresh, "CBasePlayerWeapon", "m_nNextSecondaryAttackTick");
        }

        var owned = fresh.OwnerEntity.Value?.Handle == pawnHandle;
        if (active && owned)
        {
            if (ws.ActiveWeapon.Value?.Handle != handle) SelectItem(ws, fresh);
            RestoreAttackTicks();
        }
        else if (!active) RestoreAttackTicks();

        // A grant can finish spawning with a full magazine after the immediate write.
        // Only undo a refill on the same owned entity; never replace a spent round.
        var index = (int)fresh.Index;
        void CheckSpawn(bool first)
        {
            if (!bot.IsValid || !bot.PawnIsAlive || bot.PlayerPawn.Value is not { IsValid: true } now ||
                now.EntityHandle.Raw != pawnSerial || now.WeaponServices is not { } live ||
                Utilities.GetEntityFromIndex<CBasePlayerWeapon>(index) is not { IsValid: true } current ||
                current.EntityHandle.Raw != raw || current.Handle != handle) return;
            if (first) Server.NextFrame(() => CheckSpawn(false));
            if (current.OwnerEntity.Value?.Handle != pawnHandle) return;
            if (current.Clip1 > clip && current.ReserveAmmo[0] >= reserve) RestoreAmmo();
            if (first && active && !owned && live.ActiveWeapon.Value?.Handle == handle) RestoreAttackTicks();
        }
        Server.NextFrame(() => CheckSpawn(true));
    }
}
