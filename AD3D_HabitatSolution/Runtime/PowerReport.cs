#if SN
using HarmonyLib;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Temporary diagnostics (mod option "Write power reports (test)"): writes what a base's power relay is fed by, and what every power relay nearby is
    // connected to, to the log. Used to find out why a base lost its generators.
    public static class PowerReport
    {
        private static readonly AccessTools.FieldRef<PowerRelay, List<IPowerInterface>> Inbound =
            AccessTools.FieldRefAccess<PowerRelay, List<IPowerInterface>>("inboundPowerSources");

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
                var text = new StringBuilder();
                text.AppendLine($"POWER REPORT ({why}), game time {DayNightCycle.main.timePassedAsFloat:0}");
                if (baseRelay != null)
                {
                    text.AppendLine($"  this base: {Describe(baseRelay, from)}");
                    var sources = Inbound(baseRelay);
                    text.AppendLine($"  fed by {(sources == null ? 0 : sources.Count)} source(s):");
                    if (sources != null)
                        foreach (var source in sources)
                            text.AppendLine($"    - {DescribeSource(source, from)}");
                }

                var relays = AccessTools.Field(typeof(PowerRelay), "relayList")?.GetValue(null) as List<PowerRelay>;
                text.AppendLine($"  relays within 200 m ({(relays == null ? 0 : relays.Count)} in the world):");
                if (relays != null)
                {
                    foreach (var relay in relays)
                    {
                        if (relay == null || (relay.transform.position - from).magnitude > 200f)
                            continue;
                        var outbound = relay.GetOutboundRelay();
                        text.AppendLine($"    - {Describe(relay, from)} -> {(outbound == null ? "nothing" : Name(outbound) + " at " + (outbound.transform.position - from).magnitude.ToString("0") + " m")}");
                    }
                }
                Plugin.Logger.LogInfo(text.ToString());
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"Power report failed: {ex.Message}");
            }
        }

        private static string Name(Component component)
        {
            return component == null ? "(gone)" : component.gameObject.name.Replace("(Clone)", "");
        }

        private static string Describe(PowerRelay relay, Vector3 from)
        {
            return $"{Name(relay)} [{relay.GetType().Name}] at {(relay.transform.position - from).magnitude:0} m, power {relay.GetPower():0.#}/{relay.GetMaxPower():0}, "
                + $"powered {relay.IsPowered()}, under construction {relay.IsUnderConstruction()}, "
                + $"own source {(relay.internalPowerSource != null)}, takes connections {!relay.dontConnectToRelays}, active {relay.gameObject.activeInHierarchy && relay.enabled}";
        }

        private static string DescribeSource(IPowerInterface source, Vector3 from)
        {
            var component = source as Component;
            if (component == null)
                return "(unknown source)";
            return $"{Name(component)} [{component.GetType().Name}] at {(component.transform.position - from).magnitude:0} m, power {source.GetPower():0.#}/{source.GetMaxPower():0}";
        }
    }
}
#endif
