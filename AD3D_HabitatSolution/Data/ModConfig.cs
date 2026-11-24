using Nautilus.Json;
using Nautilus.Options.Attributes;

namespace AD3D_HabitatSolution.Data
{
    [Menu(PluginInfo.PLUGIN_NAME + " Settings")]
    public class ModConfig : ConfigFile
    {
        // For finding out why a base gets no power: the whole power network near a Water Desalinator, written to the
        // log (see Runtime/PowerReport.cs). Off unless someone needs it.
        [Toggle("Write power reports",
            Tooltip = "For troubleshooting: writes what feeds the base and how every power relay nearby is connected into the log, shortly after loading and when a Water Desalinator starts or stops for lack of power (at most six times a session).")]
        public bool PowerReports { get; set; } = false;
    }
}
