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
#if SN
        // TEMPORARY (stage 4 light test): how bright the Habitat Module rooms are, applied live to every module
        // (Items/ModularBase/HabitatLighting.cs); to be removed once the author has picked the values
        [Slider("Habitat room light % (test)", 10, 150, DefaultValue = 50, Step = 5,
            Tooltip = "Temporary test option: the Habitat Module rooms' ceiling lights and ambient light, in % of the stage 3 brightness. Applies at once.")]
        public int HabitatRoomLight { get; set; } = 50;

        [Slider("Habitat light strips glow % (test)", 0, 150, DefaultValue = 40, Step = 5,
            Tooltip = "Temporary test option: the glow of the Habitat Module kit's light strips, in % of the stage 3 glow. Applies at once.")]
        public int HabitatStripGlow { get; set; } = 40;
#endif
    }
}
