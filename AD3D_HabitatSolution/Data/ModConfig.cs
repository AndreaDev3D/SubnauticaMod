using Nautilus.Json;
using Nautilus.Options.Attributes;

namespace AD3D_HabitatSolution.Data
{
    [Menu(PluginInfo.PLUGIN_NAME + " Settings")]
    public class ModConfig : ConfigFile
    {
        // Temporary, for choosing a new piece's final size in game. Once a size is chosen it is built into the model
        // and its option goes.
        [Slider("Chair size % (test)", 80, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Chair so its final size can be chosen. Chairs already placed follow it at once.")]
        public int ChairScalePercent { get; set; } = 100;

        [Slider("Water Desalinator size % (test)", 80, 160, DefaultValue = 100, Step = 5,
            Tooltip = "Temporary: scales the Water Desalinator so its final size can be chosen. Ones already placed follow it at once.")]
        public int DesalinatorScalePercent { get; set; } = 100;
    }
}
