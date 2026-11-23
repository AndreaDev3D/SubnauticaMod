using Nautilus.Json;
using Nautilus.Options.Attributes;

namespace AD3D_HabitatSolution.Data
{
    [Menu(PluginInfo.PLUGIN_NAME + " Settings")]
    public class ModConfig : ConfigFile
    {
        // Temporary, for choosing a new piece's final size in game. Once a size is chosen it is built into the model
        // and its option goes.
        [Slider("Plant Grower size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Plant Grower so its final size can be chosen. Ones already placed follow it at once.")]
        public int PlantGrowerScalePercent { get; set; } = 100;

        [Slider("Medical Station size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Medical Station so its final size can be chosen. Ones already placed follow it at once.")]
        public int MedicalStationScalePercent { get; set; } = 100;

        [Slider("Vending Machine size % (test)", 50, 140, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Vending Machine so its final size can be chosen. Ones already placed follow it at once.")]
        public int VendingMachineScalePercent { get; set; } = 100;

        [Slider("Breeder Tank size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Breeder Tank so its final size can be chosen. Ones already placed follow it at once.")]
        public int BreederTankScalePercent { get; set; } = 100;

        [Slider("Jukebox size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Jukebox so its final size can be chosen. Ones already placed follow it at once.")]
        public int JukeboxScalePercent { get; set; } = 100;

        [Slider("Speaker size % (test)", 70, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Speaker so its final size can be chosen. Ones already placed follow it at once.")]
        public int SpeakerScalePercent { get; set; } = 100;
    }
}
