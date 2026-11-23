using Nautilus.Json;
using Nautilus.Options.Attributes;

namespace AD3D_VehicleSolution.Data
{
    [Menu(PluginInfo.PLUGIN_NAME + " Settings")]
    public class ModConfig : ConfigFile
    {
        [Toggle("Write Dugong diagnostics",
            Tooltip = "On the first Dugong spawned, writes its whole hierarchy, what was switched off and where the pilot ended up to Dugong_diagnostics.txt next to the mod's DLL.")]
        public bool WriteDiagnostics { get; set; } = false;
    }
}
