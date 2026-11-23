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

        // Temporary, for choosing a new piece's final size in game. Once a size is chosen it is built into the model
        // and its option goes. (Plant Grower, Medical Station, Vending Machine and Breeder Tank: kept at the modelled
        // size, chosen by the author on 2026-11-23.)

        [Slider("Jukebox size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Jukebox so its final size can be chosen. Ones already placed follow it at once.")]
        public int JukeboxScalePercent { get; set; } = 100;

        [Slider("Speaker size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Speaker so its final size can be chosen. Ones already placed follow it at once.")]
        public int SpeakerScalePercent { get; set; } = 100;

        [Slider("Laboratory size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Laboratory so its final size can be chosen. Ones already placed follow it at once.")]
        public int LaboratoryScalePercent { get; set; } = 100;

#if SN
        [Slider("Toilet size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Toilet so its final size can be chosen; where you sit follows. Ones already placed follow it at once.")]
        public int ToiletScalePercent { get; set; } = 100;
#endif

        [Slider("Wash Basin size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Wash Basin so its final size can be chosen. Ones already placed follow it at once.")]
        public int WashBasinScalePercent { get; set; } = 100;

        [Slider("Shower Cabin size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Shower Cabin so its final size can be chosen. Ones already placed follow it at once.")]
        public int ShowerScalePercent { get; set; } = 100;
    }
}
