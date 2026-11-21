using Nautilus.Json;
using Nautilus.Options.Attributes;

namespace AD3D_StorageSolution.Data
{
    public enum MonitorSort
    {
        Name,
        Amount,
        Off,
    }

    [Menu(PluginInfo.PLUGIN_NAME + " Settings")]
    public class ModConfig : ConfigFile
    {
        // The labels follow the enum's order: Nautilus maps them by index
        [Choice("Storage Monitor sorting", "Name (A-Z)", "Amount (most first)", "Off",
            Tooltip = "The order of the items on the Storage Monitor. Off lists them as the storages are found.")]
        public MonitorSort MonitorSorting { get; set; } = MonitorSort.Name;
    }
}
