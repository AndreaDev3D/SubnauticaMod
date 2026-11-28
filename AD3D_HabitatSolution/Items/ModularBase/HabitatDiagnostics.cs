#if SN
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AD3D_HabitatSolution.ModularBase
{
    // The "[ModularBase] REPORT" dump: the player, every habitat (members, joins, doors, the pooled power), every module
    // (sides, panels, own generators, sky, water clip, the pieces in it) and every panel. Written when a module is
    // finished or the habitats change, 1.5 s after the player goes in or out, 10 s after a load, and on a control plate
    // click. Everything is worked out, so the report shows what the code believes, next to what the game reports.
    public static class HabitatDiagnostics
    {
        private static readonly List<(float time, string reason)> _pending = new List<(float, string)>();

        public static void Schedule(string reason, float delay)
        {
            float time = Time.time + delay;
            // one report covers everything asked for within the same second
            for (int i = 0; i < _pending.Count; i++)
                if (Mathf.Abs(_pending[i].time - time) < 1f)
                {
                    if (!_pending[i].reason.Contains(reason))
                        _pending[i] = (_pending[i].time, _pending[i].reason + "; " + reason);
                    return;
                }
            _pending.Add((time, reason));
        }

        public static void Tick()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (Time.time < _pending[i].time)
                    continue;
                var reason = _pending[i].reason;
                _pending.RemoveAt(i);
                Report(reason);
            }
        }

        public static void Report(string reason)
        {
            var sb = new StringBuilder();
            try
            {
                sb.AppendLine($"REPORT ({reason}) at {DateTime.Now:HH:mm:ss}, game time {Time.time:0.0}");
                var player = Player.main;
                if (player != null)
                {
                    var sub = player.currentSub;
                    var ours = sub != null ? sub.GetComponent<ModuleController>() : null;
                    sb.AppendLine($"  player at {player.transform.position}: currentSub '{(sub != null ? sub.name : "null")}'" +
                        (ours != null ? $" = module {ours.Id}" : sub != null ? " (not ours)" : "") +
                        $", IsInSub {player.IsInSub()}, motor {player.motorMode}, underwater {player.IsUnderwater()}, can breathe {player.CanBreathe()}, " +
                        $"oxygen {player.GetOxygenAvailable():0}/{player.GetOxygenCapacity():0}, mode {player.GetMode()}, vehicle {(player.currentMountedVehicle != null ? player.currentMountedVehicle.name : "none")}, " +
                        $"loading {WaitScreen.IsWaiting}");
                    var inside = ModuleController.All.Where(m => m != null && m.IsFinished && m.Contains(player.transform.position, 0f)).Select(m => m.Id).ToList();
                    sb.AppendLine($"  by position the player is in module(s): {(inside.Count > 0 ? string.Join(", ", inside) : "none")}; " +
                        $"player habitat {(HabitatSystem.PlayerHabitat != null ? HabitatSystem.PlayerHabitat.Name : "none")}");
                }
                sb.AppendLine($"  kit: {ModuleParts.KitState}; clip material: {ModuleController.ClipMaterialSource}; last snap: {BuilderSnap.LastResult}");
                sb.AppendLine($"  {BuilderTab.MenuState()}");
                sb.AppendLine($"  {MembraneLook.StatusLine()}");

                sb.AppendLine($"  {HabitatSystem.Habitats.Count} habitat(s), {ModuleController.All.Count} module(s), {PanelController.All.Count} panel(s), {FittingController.All.Count} fitting(s)");
                foreach (var habitat in HabitatSystem.Habitats)
                {
                    sb.AppendLine($"  {habitat.Name}: modules {habitat.Members}; {habitat.Joins} join(s), {habitat.Stacks} stacked; doors {Ids(habitat.Doors)}; windows {Ids(habitat.Windows)}; " +
                        $"{habitat.Fittings.Count} fitting(s)");
                    float total = 0f, totalMax = 0f;
                    var sources = new List<string>();
                    foreach (var m in habitat.Modules)
                        foreach (var source in HabitatPowerPool.OwnSources(m.Relay))
                        {
                            total += source.GetPower();
                            totalMax += source.GetMaxPower();
                            sources.Add($"{SourceName(source)} on {m.Id} {source.GetPower():0}/{source.GetMaxPower():0}");
                        }
                    sb.AppendLine($"    pooled power {total:0}/{totalMax:0} from {sources.Count} generator link(s): {(sources.Count > 0 ? string.Join("; ", sources) : "none")}");
                }

                foreach (var m in ModuleController.All)
                {
                    if (m == null)
                        continue;
                    sb.AppendLine($"  module {m.Id} at {m.transform.position} yaw {m.transform.eulerAngles.y:0}: {(m.IsFinished ? "finished" : "UNFINISHED")}, " +
                        $"{(m.Habitat != null ? m.Habitat.Name : "no habitat")}, parent '{(m.transform.parent != null ? m.transform.parent.name : "none")}'");
                    var sides = new List<string>();
                    for (int s = 0; s < 4; s++)
                        sides.Add($"{s}:{m.Sides[s]}" + (m.Neighbour[s] != null ? $"->{m.Neighbour[s].Id}" : "") + (m.Panels[s] != null ? $"[{m.Panels[s].Name} {m.Panels[s].Id}{(m.Panels[s].IsFinished ? "" : " unfinished")}]" : "") +
                            (m.ArchOn[s] != null ? $"[arch {m.ArchOn[s].Id}{(m.ArchOn[s].IsFinished ? "" : " unfinished")}]" : ""));
                    sb.AppendLine($"    sides {string.Join("  ", sides)}; shell {(m.Shell != null ? $"{m.Shell.Pieces} collider(s)" : "none")}");
                    sb.AppendLine($"    {m.LayoutLine()}; floor fitting {(m.FloorFitting != null ? $"{m.FloorFitting.Name} {m.FloorFitting.Id}" : "none")}; " +
                        $"standing on it from other modules: {(m.SharedFittings.Count > 0 ? string.Join(", ", m.SharedFittings.Select(f => $"{f.Name} {f.Id}")) : "none")}; " +
                        $"way to a door {(m.IsFinished ? HabitatSystem.ReachesDoor(m).ToString() : "-")}");
                    var own = HabitatPowerPool.OwnSources(m.Relay);
                    float poolPower = m.Pool != null ? m.Pool.GetPower() : 0f, poolMax = m.Pool != null ? m.Pool.GetMaxPower() : 0f;
                    sb.AppendLine($"    {m.PowerLine()}; own generators: {(own.Count > 0 ? string.Join(", ", own.Select(o => $"{SourceName(o)} {o.GetPower():0}/{o.GetMaxPower():0}")) : "none")}; " +
                        $"pool (other modules) {poolPower:0}/{poolMax:0}; lights {(m.Lights != null && m.Lights.activeSelf ? "on" : "off")}");
                    sb.AppendLine($"    sky {m.SkyState} (showing {(m.InteriorSkyShown ? "interior" : "biome")}); clip {m.ClipState}; feet {m.FeetState}");
                    foreach (var piece in m.Pieces())
                    {
                        var relay = ModuleController.SafeFindRelay(piece);
                        sb.AppendLine($"    piece {Describe(piece)}; relay {(relay == null ? "NONE" : relay == m.Relay ? "this module" : "'" + relay.name + "'")}" +
                            $"; stands in {(m.Contains(piece.position, 0.05f) ? "this module" : "ANOTHER cell")}");
                    }
                }

                foreach (var p in PanelController.All)
                {
                    if (p == null)
                        continue;
                    sb.AppendLine($"  {p.Name} {p.Id} at {p.transform.position}: module {(p.Module != null ? p.Module.Id : "NONE")} side {p.Side}, {(p.IsFinished ? "finished" : "UNFINISHED")}, " +
                        $"parent '{(p.transform.parent != null ? p.transform.parent.name : "none")}'" +
                        (p.IsDoorway ? $", membrane blocker {(p.Blocker != null ? "made at " + p.Blocker.transform.position : "none")}, player motor collider ignores applied {p.IgnoredPlayerColliders} time(s)" : ""));
                }

                // stage 5: the Dock Bays
                foreach (var bay in DockBayController.All)
                    if (bay != null)
                        sb.AppendLine("  " + bay.Describe());

                foreach (var f in FittingController.All)
                {
                    if (f == null)
                        continue;
                    sb.AppendLine($"  {f.Name} {f.Id} at {f.transform.position}: {f.Slot}, {(f.IsFinished ? "finished" : "UNFINISHED")}, parent '{(f.transform.parent != null ? f.transform.parent.name : "none")}'" +
                        (f.IsDivider ? $", tail {f.ShowTail}, node posts near {f.ShowNearPost} far {f.ShowFarPost}" : ""));
                }

                // stage 6: the Base Platforms (a line per group, then each piece)
                foreach (var line in PlatformSystem.ReportLines())
                    sb.AppendLine("  " + line);
            }
            catch (Exception ex)
            {
                sb.AppendLine($"  (the report stopped: {ex})");
            }
            ModularBaseSystem.Log(sb.ToString().TrimEnd());
        }

        public static string Describe(Transform piece)
        {
            if (piece == null)
                return "(gone)";
            var tag = piece.GetComponent<TechTag>();
            var constructable = piece.GetComponent<Constructable>();
            return $"'{piece.name.Replace("(Clone)", "")}' ({(tag != null ? tag.type.ToString() : "no TechTag")})" +
                (constructable != null ? $", constructed {constructable.constructed}, inside flag {constructable.IsInside()}" : ", not a constructable");
        }

        private static string Ids(List<PanelController> panels) => panels.Count == 0 ? "none" : string.Join(", ", panels.Select(p => $"{p.Id} (module {p.Module?.Id} side {p.Side})"));

        private static string SourceName(IPowerInterface source) => source is Component c && c != null ? c.gameObject.name.Replace("(Clone)", "") : source.GetType().Name;
    }
}
#endif
