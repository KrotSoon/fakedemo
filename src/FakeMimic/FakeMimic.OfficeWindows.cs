using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace FakeMimic;

public partial class FakeMimic
{
    // Office's panes are dynamic props removed on break, not func_shatterglass.
    // Restore only the known static map panes; arbitrary props may have map I/O or parents.
    const string OfficeWindowModel = "models/props_office/windows/office_window_";
    sealed class OfficePane(string model, Vector origin, QAngle angles, int health, int solid, uint flags, CDynamicProp entity)
    {
        public readonly string Model = model;
        public readonly Vector Origin = origin;
        public readonly QAngle Angles = angles;
        public readonly int Health = health, Solid = solid;
        public readonly uint Flags = flags;
        public CDynamicProp Entity = entity;
    }

    readonly List<OfficePane> _officePanes = new();

    void CaptureOfficeWindows()
    {
        _officePanes.Clear();
        if (Server.MapName != "cs_office") return;
        foreach (var prop in Utilities.FindAllEntitiesByDesignerName<CDynamicProp>("prop_dynamic"))
        {
            if (prop is not { IsValid: true, Health: > 0 } ||
                prop.CBodyComponent?.SceneNode?.GetSkeletonInstance()?.ModelState.ModelName is not { } model ||
                !model.StartsWith(OfficeWindowModel, StringComparison.Ordinal) ||
                prop.AbsOrigin is not { } origin || prop.AbsRotation is not { } angles) continue;
            _officePanes.Add(new(model, new Vector(origin.X, origin.Y, origin.Z),
                new QAngle(angles.X, angles.Y, angles.Z), prop.Health, (int)prop.Collision.SolidType, prop.Spawnflags, prop));
        }
    }

    [GameEventHandler]
    public HookResult OfficeWindowsAfterRoundStart(EventRoundStart ev, GameEventInfo info)
    {
        // Only a real server round start resets the map's entities. ClearMap sends its decal event to clients only.
        if (Server.MapName == "cs_office") Server.NextFrame(CaptureOfficeWindows);
        return HookResult.Continue;
    }

    void RestoreOfficeWindows()
    {
        if (Server.MapName != "cs_office" || _officePanes.Count == 0) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        int restored = 0;
        foreach (var pane in _officePanes)
        {
            if (pane.Entity.IsValid) continue;
            if (Utilities.CreateEntityByName<CDynamicProp>("prop_dynamic") is not { IsValid: true } prop) continue;
            var keys = new CEntityKeyValues();
            keys.SetString("model", pane.Model);
            keys.SetString("origin", FormattableString.Invariant($"{pane.Origin.X} {pane.Origin.Y} {pane.Origin.Z}"));
            keys.SetString("angles", FormattableString.Invariant($"{pane.Angles.X} {pane.Angles.Y} {pane.Angles.Z}"));
            keys.SetString("solid", FormattableString.Invariant($"{pane.Solid}"));
            keys.SetString("health", FormattableString.Invariant($"{pane.Health}"));
            keys.SetString("spawnflags", FormattableString.Invariant($"{pane.Flags}"));
            prop.DispatchSpawn(keys);
            if (!prop.IsValid) continue;
            pane.Entity = prop;
            restored++;
        }
        if (restored > 0) Server.PrintToConsole($"[FM] Office windows restored: {restored} in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2} ms");
    }

    [ConsoleCommand("fm_office_windows", "Office map pane state for local tests")]
    public void OfficeWindowsInfo(CCSPlayerController? caller, CommandInfo cmd)
    {
        if (Server.MapName != "cs_office") return;
        var valid = _officePanes.Count(p => p.Entity.IsValid);
        cmd.ReplyToCommand($"[FM] Office panes: {valid}/{_officePanes.Count}");
        if (!Environment.GetCommandLineArgs().Contains("-fakedemo-office-fixture") ||
            !Environment.GetCommandLineArgs().Contains("-insecure") || cmd.ArgByIndex(1) != "break-fixture") return;
        var fixture = _officePanes.FirstOrDefault(p => p.Entity.IsValid &&
            Math.Abs(p.Origin.X + 1489.5f) < 0.1f && Math.Abs(p.Origin.Y + 663.5f) < 0.1f && Math.Abs(p.Origin.Z + 180f) < 0.1f);
        fixture?.Entity.AcceptInput("Break");
    }
}
