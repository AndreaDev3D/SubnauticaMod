using Nautilus.Json;
using System.Collections.Generic;

namespace AD3D_HabitatSolution.Data
{
    public class ModData : SaveDataCache
    {
        // Fridges that were keeping food cold: prefab id -> the game time they last did. A fridge far from the player
        // is unloaded and can't keep its food cold itself, so it makes up for the gap when it comes back.
        public Dictionary<string, float> FridgeCold { get; set; } = new Dictionary<string, float>();

        // Water desalinators: prefab id -> the water in the tank
        public Dictionary<string, float> DesalinatorWater { get; set; } = new Dictionary<string, float>();

        // Plant growers: prefab id -> per pocket, the seed it was planted with ("" when empty), with a "*" after it
        // once that plant has been seen growing there
        public Dictionary<string, List<string>> GrowerSeeds { get; set; } = new Dictionary<string, List<string>>();

        // Medical stations: prefab id -> how far the next first aid kit is (0..1)
        public Dictionary<string, float> MedicalProgress { get; set; } = new Dictionary<string, float>();

        // Breeder tanks: prefab id -> how far the next young fish is (0..1)
        public Dictionary<string, float> BreederProgress { get; set; } = new Dictionary<string, float>();

        // Jukeboxes: prefab id -> the track, the volume step and whether it was playing
        public Dictionary<string, JukeboxSave> Jukeboxes { get; set; } = new Dictionary<string, JukeboxSave>();
    }

    public class JukeboxSave
    {
        public string Track { get; set; }      // the file name in the Music folder ("Song.mp3")
        public int VolumeStep { get; set; }    // into JukeboxController.VolumeSteps
        public bool Playing { get; set; }      // it starts this track again from its start when the save loads
    }
}
