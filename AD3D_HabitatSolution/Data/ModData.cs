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
    }
}
