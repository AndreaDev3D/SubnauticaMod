#if SN
using HarmonyLib;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Temporary diagnostics (mod option "Write power reports (test)"): writes the whole power network near a point to
    // the log: every relay with its place, reach and link, what feeds each base, and, for every relay that holds
    // power but is linked to nothing, the nearest relays it could link to and why the game refuses each one.
    public static class PowerReport
    {
        private static readonly AccessTools.FieldRef<PowerRelay, List<IPowerInterface>> Inbound =
            AccessTools.FieldRefAccess<PowerRelay, List<IPowerInterface>>("inboundPowerSources");
        private static readonly MethodInfo IsValid = AccessTools.Method(typeof(PowerRelay), "IsValidRelayForConnection");

        private static float _next;
        private static int _left = 6;

        // at most six reports per session, no more often than every 20 seconds
        public static void Write(PowerRelay baseRelay, Vector3 from, string why)
        {
            if (Plugin.ModConfig == null || !Plugin.ModConfig.PowerReports || _left <= 0 || Time.unscaledTime < _next)
                return;
            _left--;
            _next = Time.unscaledTime + 20f;
            try
            {
                var relays = AccessTools.Field(typeof(PowerRelay), "relayList")?.GetValue(null) as List<PowerRelay>;
                var near = new List<PowerRelay>();
                if (relays != null)
                    foreach (var relay in relays)
                        if (relay != null && (relay.transform.position - from).magnitude <= 250f)
                            near.Add(relay);
                var number = new Dictionary<PowerRelay, int>();
                for (var i = 0; i < near.Count; i++)
                    number[near[i]] = i + 1;

                var text = new StringBuilder();
                text.AppendLine($"POWER REPORT 2 ({why}), game time {DayNightCycle.main.timePassedAsFloat:0}, written from {V(from)}");
                text.AppendLine($"  the base asked about: {(baseRelay != null && number.TryGetValue(baseRelay, out var n0) ? "#" + n0 : "none")}");
                text.AppendLine($"  relays within 250 m: {near.Count} ({(relays == null ? 0 : relays.Count)} in the world)");
                foreach (var relay in near)
                {
                    var outbound = relay.GetOutboundRelay();
                    text.AppendLine($"  #{number[relay]} {Name(relay)} [{relay.GetType().Name}] at {V(relay.transform.position)}, power {relay.GetPower():0.#}/{relay.GetMaxPower():0}, "
                        + $"reach {relay.maxOutboundDistance} m, own source {relay.internalPowerSource != null}, takes links {!relay.dontConnectToRelays}, "
                        + $"can link {relay.CanMakeConnection()}, building {relay.IsUnderConstruction()}, active {relay.gameObject.activeInHierarchy && relay.enabled}"
                        + $" -> {(outbound == null ? "NOTHING" : Ref(outbound, number))}");
                    var sources = Inbound(relay);
                    if (sources != null && sources.Count > 0 && (relay is BasePowerRelay || relay.internalPowerSource == null))
                    {
                        var list = new List<string>();
                        foreach (var source in sources)
                            list.Add(Source(source, number));
                        text.AppendLine($"       fed by {sources.Count}: {string.Join("; ", list.ToArray())}");
                    }
                    if (relay.internalPowerSource != null)
                    {
                        var connected = relay.internalPowerSource.connectedRelay;
                        text.AppendLine($"       its own source feeds directly: {(connected == null ? "nothing" : Ref(connected, number))}");
                    }
                }

                // every relay that could link on (it holds or carries power) but is linked to nothing: why
                text.AppendLine("  relays that can link but are linked to NOTHING, and their nearest candidates:");
                foreach (var relay in near)
                {
                    if (relay.GetOutboundRelay() != null || !relay.CanMakeConnection())
                        continue;
                    var point = relay.GetConnectPoint();
                    var candidates = new List<KeyValuePair<float, PowerRelay>>();
                    foreach (var other in near)
                    {
                        if (other == relay)
                            continue;
                        var distance = (other.GetConnectPoint(point) - point).magnitude;
                        candidates.Add(new KeyValuePair<float, PowerRelay>(distance, other));
                    }
                    candidates.Sort((a, b) => a.Key.CompareTo(b.Key));
                    text.AppendLine($"    #{number[relay]} {Name(relay)} (reach {relay.maxOutboundDistance} m):");
                    for (var i = 0; i < candidates.Count && i < 8; i++)
                    {
                        var other = candidates[i].Value;
                        var inReach = candidates[i].Key <= relay.maxOutboundDistance;
                        text.AppendLine($"        {candidates[i].Key,6:0.0} m  {Ref(other, number)}: {(inReach ? "in reach" : "OUT OF REACH")}, {Verdict(relay, other)}");
                    }
                }
                Plugin.Logger.LogInfo(text.ToString());
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"Power report failed: {ex}");
            }
        }

        // the game's own answer (with every mod's patches), and the first of the game's rules that says no
        private static string Verdict(PowerRelay from, PowerRelay to)
        {
            var game = "?";
            try
            {
                if (IsValid != null)
                    game = (bool)IsValid.Invoke(from, new object[] { to, false }) ? "the game ALLOWS it" : "the game REFUSES it";
            }
            catch (System.Exception)
            {
                game = "(could not ask the game)";
            }
            string rule;
            if (!to.gameObject.activeInHierarchy) rule = "the target is inactive";
            else if (!to.enabled) rule = "the target is switched off";
            else if (to.dontConnectToRelays) rule = "the target takes no links";
            else if (to.internalPowerSource != null) rule = "the target is a generator (generators take no links)";
            else if (to.IsUnderConstruction()) rule = "the target is not finished";
            else if (to.GetOutboundConnectsTo(from)) rule = "the target's own chain already leads to this relay (a loop)";
            else if (from.GetInboundHasSource(to.GetEndpoint()))
                rule = $"something that feeds this relay already feeds the target's end ({Name(to.GetEndpoint())}) directly";
            else rule = "none of the game's own rules object";
            return $"{game}; rule: {rule}";
        }

        private static string V(Vector3 v) => $"({v.x:0.0}, {v.y:0.0}, {v.z:0.0})";

        private static string Name(Component component)
        {
            return component == null ? "(gone)" : component.gameObject.name.Replace("(Clone)", "");
        }

        private static string Ref(PowerRelay relay, Dictionary<PowerRelay, int> number)
        {
            if (relay == null)
                return "(gone)";
            return number.TryGetValue(relay, out var n) ? $"#{n} {Name(relay)}" : $"{Name(relay)} (further than 250 m)";
        }

        private static string Source(IPowerInterface source, Dictionary<PowerRelay, int> number)
        {
            var component = source as Component;
            if (component == null)
                return "(unknown)";
            var relay = component as PowerRelay;
            if (relay != null)
                return $"{Ref(relay, number)} as a relay {source.GetPower():0.#}/{source.GetMaxPower():0}";
            var own = component.GetComponent<PowerRelay>();
            return $"{(own != null ? Ref(own, number) : Name(component))} as a direct source {source.GetPower():0.#}/{source.GetMaxPower():0}";
        }
    }
}
#endif
