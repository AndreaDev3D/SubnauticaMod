#if SN
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using S = AD3D_HabitatSolution.Experiments.TestBoxSettings;

namespace AD3D_HabitatSolution.Experiments
{
    // The diagnostics dump, always on: written when a box is built, 1.5 s after the player enters or leaves it, and
    // 10 s after a save with a box loads. One block in LogOutput.log starting "[ModularBase] ===== TEST BOX REPORT".
    public static class TestBoxDiagnostics
    {
        private static readonly AccessTools.FieldRef<PowerRelay, List<IPowerInterface>> Inbound =
            AccessTools.FieldRefAccess<PowerRelay, List<IPowerInterface>>("inboundPowerSources");
        private static readonly System.Reflection.MethodInfo IsValid = AccessTools.Method(typeof(PowerRelay), "IsValidRelayForConnection");

        public static void Report(TestBoxController box, string why)
        {
            if (box == null)
                return;
            var text = new StringBuilder();
            try
            {
                text.AppendLine($"===== TEST BOX REPORT ({why}) box {box.Id} =====");
                Section(text, "box", () => BoxPart(text, box));
                Section(text, "player", () => PlayerPart(text, box));
                Section(text, "sky and water", () => SkyPart(text, box));
                Section(text, "power", () => PowerPart(text, box));
                Section(text, "inside", () => InsidePart(text, box));
                Section(text, "hierarchy", () => Hierarchy(text, box.transform, 1, 3));
                text.Append("===== end of test box report =====");
            }
            catch (Exception ex)
            {
                text.AppendLine($"  REPORT FAILED: {ex}");
            }
            ModularBaseExperiment.Log(text.ToString());
        }

        private static void Section(StringBuilder text, string name, Action write)
        {
            try
            {
                write();
            }
            catch (Exception ex)
            {
                text.AppendLine($"  [{name}] failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void BoxPart(StringBuilder text, TestBoxController box)
        {
            var t = box.transform;
            var sub = box.Sub;
            text.AppendLine($"  box at {t.position}, rotation {t.eulerAngles}, parent '{(t.parent != null ? t.parent.name : "none")}', " +
                $"finished {(box.Constructable != null && box.Constructable.constructed)}, constructable inside-flag {(box.Constructable != null && box.Constructable.IsInside())}");
            var lwe = box.GetComponent<LargeWorldEntity>();
            text.AppendLine($"  LargeWorldEntity {(lwe != null ? lwe.cellLevel.ToString() : "MISSING")}, window pane: {box.PaneSource}");
            if (sub != null)
                text.AppendLine($"  SubRoot: enabled {sub.enabled}, isBase {sub.isBase}, isCyclops {sub.isCyclops}, playerInside {sub.playerInside}, " +
                    $"modulesRoot '{(sub.GetModulesRoot() != null ? sub.GetModulesRoot().name : "none")}', powerRelay {(sub.powerRelay == box.Relay ? "this box's" : sub.powerRelay == null ? "NONE" : "another")}, " +
                    $"LOD {(sub.LOD != null ? "set" : "NONE")}, lightControl {(sub.lightControl != null ? "set" : "none")}");
            if (box.Live != null)
                text.AppendLine($"  LiveMixin: health {box.Live.health:0}/{box.Live.maxHealth:0}, invincible {box.Live.invincible}");
        }

        private static void PlayerPart(StringBuilder text, TestBoxController box)
        {
            var p = Player.main;
            if (p == null)
            {
                text.AppendLine("  player: none");
                return;
            }
            var pos = p.transform.position;
            text.AppendLine($"  player at {pos} (box space {box.LocalOf(pos)}), within the walls {box.IsInsideVolume(pos, 0f)}");
            text.AppendLine($"  current sub {TestBoxController.Name(p.currentSub)} (this box: {p.currentSub == box.Sub}), last sub {TestBoxController.Name(p.GetLastSub())}, " +
                $"mode {p.GetMode()}, motor {p.motorMode}");
            text.AppendLine($"  IsUnderwater {p.IsUnderwater()}, IsUnderwaterForSwimming {p.IsUnderwaterForSwimming()}, IsInsideWalkable {p.IsInsideWalkable()}, " +
                $"IsInSub {p.IsInSub()}, IsInSubmarine {p.IsInSubmarine()}, IsInBase {p.IsInBase()}, precursorOutOfWater {p.precursorOutOfWater}");
            text.AppendLine($"  CanBreathe {p.CanBreathe()} (in a sub: the sub's relay is not Offline), oxygen {p.GetOxygenAvailable():0.0}, depth {p.GetDepth():0.0} m, " +
                $"escape pod flag {p.escapePod.value}, current escape pod {TestBoxController.Name(p.currentEscapePod)}, water park {TestBoxController.Name(p.currentWaterPark)}");
        }

        private static void SkyPart(StringBuilder text, TestBoxController box)
        {
            text.AppendLine($"  box sky: {box.SkyState}; SubRoot.interiorSky '{(box.Sub.interiorSky != null ? box.Sub.interiorSky.name : "none")}'");
            if (box.InsideSky != null)
                text.AppendLine($"  inside faces' SkyApplier: environment '{SkyName(box.InsideSky.InspectorEnvironmentSky)}', applied '{SkyName(box.InsideSky.InspectorApplySky)}'");
            var outside = box.GetComponent<SkyApplier>();
            if (outside != null)
                text.AppendLine($"  outside faces' SkyApplier: environment '{SkyName(outside.InspectorEnvironmentSky)}', applied '{SkyName(outside.InspectorApplySky)}'");
            var player = Player.main;
            if (player != null)
            {
                foreach (var applier in player.GetComponentsInChildren<SkyApplier>(true))
                {
                    text.AppendLine($"  player SkyApplier '{applier.name}': anchor {applier.anchorSky}, environment '{SkyName(applier.InspectorEnvironmentSky)}', applied '{SkyName(applier.InspectorApplySky)}'");
                    break;
                }
            }
            var clip = box.Clip;
            text.AppendLine($"  water clip: {box.ClipState}" + (clip == null ? "" :
                $"; object active {clip.gameObject.activeInHierarchy} (an 'immovable' clip switches itself off away from the surface; this one is not), " +
                $"layer {LayerMask.LayerToName(clip.gameObject.layer)}, renderer {(clip.GetComponent<MeshRenderer>() != null ? "made" : "not yet")}, " +
                $"scale {clip.transform.lossyScale}"));
            text.AppendLine($"  clip material: {TestBoxController.ClipMaterialSource}");
            var lights = box.Lights;
            text.AppendLine($"  interior lights: {(lights == null ? "none" : lights.activeSelf ? "ON" : "off")}");
        }

        private static void PowerPart(StringBuilder text, TestBoxController box)
        {
            var relay = box.Relay;
            if (relay == null)
            {
                text.AppendLine("  relay: NONE");
                return;
            }
            bool listed = PowerRelay.relayList.Contains(relay);
            text.AppendLine($"  relay: enabled {relay.enabled}, in the game's relay list {listed}, {box.PowerLine()}, takes links {!relay.dontConnectToRelays}, " +
                $"own source {(relay.internalPowerSource != null)}, reach {relay.maxOutboundDistance} m, links to {TestBoxController.Name(relay.GetOutboundRelay())}");
            var sources = Inbound(relay);
            if (sources == null || sources.Count == 0)
            {
                text.AppendLine("  fed by: nothing");
            }
            else
            {
                foreach (var source in sources)
                {
                    var component = source as Component;
                    text.AppendLine($"  fed by: {(component != null ? $"'{component.gameObject.name}' at {component.transform.position} ({(component.transform.position - box.transform.position).magnitude:0} m)" : source?.GetType().Name ?? "null")}, " +
                        $"power {source?.GetPower():0}/{source?.GetMaxPower():0}");
                }
            }

            // every relay within 40 m: where it links, and whether the game would let it link to this box
            var here = box.transform.position;
            int listedCount = 0;
            foreach (var other in PowerRelay.relayList)
            {
                if (other == null || other == relay)
                    continue;
                float distance = (other.transform.position - here).magnitude;
                if (distance > 40f)
                    continue;
                if (++listedCount > 12)
                {
                    text.AppendLine("  (more relays nearby, not listed)");
                    break;
                }
                string verdict;
                try
                {
                    bool valid = IsValid != null && (bool)IsValid.Invoke(other, new object[] { relay, false });
                    verdict = valid ? "the game WOULD let it link to the box" : "the game would NOT let it link to the box";
                }
                catch (Exception ex)
                {
                    verdict = "verdict failed: " + ex.GetType().Name;
                }
                text.AppendLine($"  nearby relay '{other.name}' [{other.GetType().Name}] {distance:0} m, reach {other.maxOutboundDistance} m, power {other.GetPower():0}/{other.GetMaxPower():0}, " +
                    $"links to {(other.GetOutboundRelay() == relay ? "THIS BOX" : TestBoxController.Name(other.GetOutboundRelay()))}; {verdict}");
            }
            if (listedCount == 0)
                text.AppendLine("  no other relay within 40 m (build a solar panel within its 15 m reach of the box)");
        }

        private static void InsidePart(StringBuilder text, TestBoxController box)
        {
            var pieces = box.Pieces();
            text.AppendLine($"  things parented to the box (built or placed inside): {pieces.Count}");
            foreach (var piece in pieces)
            {
                var relay = TestBoxController.SafeFindRelay(piece);
                text.AppendLine($"   - {Describe(piece)}; PowerSource.FindRelay -> {(relay == null ? "NONE" : relay == box.Relay ? "this box's relay" : "'" + relay.name + "'")}, " +
                    $"box space {box.LocalOf(piece.position)}");
            }
        }

        public static string Describe(Transform piece)
        {
            var tag = piece.GetComponent<TechTag>();
            var constructable = piece.GetComponent<Constructable>();
            var identifier = piece.GetComponent<UniqueIdentifier>();
            var applier = piece.GetComponentInChildren<SkyApplier>(true);
            return $"'{piece.name}' {(tag != null ? tag.type.ToString() : "")} id {(identifier != null ? identifier.Id : "none")}, " +
                (constructable != null ? $"finished {constructable.constructed}, inside-flag {constructable.IsInside()}, " : "not a constructable, ") +
                $"sky '{(applier != null ? SkyName(applier.InspectorApplySky) : "no SkyApplier")}', layer {LayerMask.LayerToName(piece.gameObject.layer)}";
        }

        private static void Hierarchy(StringBuilder text, Transform t, int depth, int maxDepth)
        {
            var names = new List<string>();
            foreach (var component in t.GetComponents<Component>())
            {
                if (component == null || component is Transform)
                    continue;
                var behaviour = component as Behaviour;
                names.Add(component.GetType().Name + (behaviour != null && !behaviour.enabled ? "(off)" : ""));
            }
            text.AppendLine($"  {new string(' ', depth * 2)}{t.name}{(t.gameObject.activeSelf ? "" : " [inactive]")} layer {LayerMask.LayerToName(t.gameObject.layer)}: {string.Join(", ", names.ToArray())}");
            if (depth >= maxDepth)
            {
                if (t.childCount > 0)
                    text.AppendLine($"  {new string(' ', (depth + 1) * 2)}({t.childCount} children not listed)");
                return;
            }
            foreach (Transform child in t)
                Hierarchy(text, child, depth + 1, maxDepth);
        }

        private static string SkyName(UnityEngine.Object sky) => sky != null ? sky.name : "none";
    }
}
#endif
