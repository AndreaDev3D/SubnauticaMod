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
    }
}
