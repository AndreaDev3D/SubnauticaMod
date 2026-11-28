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

        // PILOT (door membrane look): what the Bubble Doors' and Dock Membranes' membrane is drawn with, applied live
        // to every finished doorway (Items/ModularBase/MembraneLook.cs). The look only: the doorways work the same.
        [Choice("Door membrane look", "Current", "Water surface", "Energy membrane",
            Tooltip = "Pilot: how the membrane of the Bubble Doors and Dock Membranes looks. Current: the tinted film. Water surface: the moonpool's water. Energy membrane: a glowing force field. Applies at once.")]
        public MembraneLookChoice DoorMembraneLook { get; set; } = MembraneLookChoice.EnergyMembrane;   // the user's choice in game, 2026-11-28

        [Choice("Energy membrane source (test)", "Cyclops shield", "Precursor force field",
            Tooltip = "Temporary test option: which of the game's materials the Energy membrane is made from. Applies at once.")]
        public MembraneEnergySource DoorMembraneEnergySource { get; set; } = MembraneEnergySource.PrecursorField;

        [Choice("Energy membrane distortion (test)", "Off", "Shockwave refraction", "Ghost trail refraction",
            Tooltip = "Temporary test option: a second layer on the Energy membrane that bends what is behind it, from one of the game's refraction effects. Applies at once.")]
        public MembraneDistortion DoorMembraneDistortion { get; set; } = MembraneDistortion.Off;

        [Slider("Door membrane pattern tiling (test)", 0.25f, 20f, DefaultValue = 2.5f, Step = 0.25f, Format = "{0:0.00}",
            Tooltip = "Temporary test option: how many times the borrowed materials' patterns repeat across the doorway (1 = as the game's material has it). Applies at once.")]
        public float DoorMembraneTiling { get; set; } = 2.5f;
#endif
    }

#if SN
    public enum MembraneLookChoice { Current, WaterSurface, EnergyMembrane }

    public enum MembraneEnergySource { CyclopsShield, PrecursorField }

    public enum MembraneDistortion { Off, Shockwave, GhostTrail }
#endif
}
