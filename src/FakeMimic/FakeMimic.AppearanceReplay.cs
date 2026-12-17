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
        // Keep the entity (clip, reserve, active slot, and grant/drop ordering).
        // If a weapon isn't owned yet, the grant path and spawn listener use the set above.
        if (bot.PlayerPawn.Value?.WeaponServices is not { } ws) return;
        foreach (var handle in ws.MyWeapons)
        {
            if (handle.Value is not { IsValid: true } weapon ||
                _modOf.ContainsKey(weapon.EntityHandle.Raw)) continue;
            var item = weapon.AttributeManager.Item;
            if (!changes.TryGetValue(item.ItemDefinitionIndex, out var look)) continue;
            item.EntityQuality = 0;
            PaintWeapon(weapon, look.Paint, look.Paint == 0 ? NewWear : look.Wear,
                bot.SteamID, look.Paint == 0 ? -1 : look.Stat);
            if (look.Paint == 0)
            {
                item.NetworkedDynamicAttributes.Attributes.RemoveAll();
                item.AttributeList.Attributes.RemoveAll();
            }
            Utilities.SetStateChanged(weapon, "CEconEntity", "m_AttributeManager");
            Utilities.SetStateChanged(weapon, "CEconEntity", "m_nFallbackPaintKit");
            Utilities.SetStateChanged(weapon, "CEconEntity", "m_flFallbackWear");
            Utilities.SetStateChanged(weapon, "CEconEntity", "m_nFallbackStatTrak");
        }
    }
}
