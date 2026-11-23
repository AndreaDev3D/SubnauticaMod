using System.Collections.Generic;

namespace AD3D_HabitatSolution.Runtime
{
    // A crafting station of this mod that may take ingredients from storage besides the player's inventory (see
    // Patches/KitchenPantryPatches.cs, Subnautica only): the Kitchen and the Laboratory.
    public interface ICraftPantry
    {
        List<ItemsContainer> Pantry();
    }
}
