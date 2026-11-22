using AD3D_HabitatSolution.Runtime;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Breeder Tank work: a tank storage shown by the game's own aquarium component, the catch drawer's
    // storage, and the controller that moves the fish and breeds them.
    public static class BreederTank
    {
        public const int TankWidth = 4;
        public const int TankHeight = 2;

        public static void Configure(GameObject machine)
        {
            var controller = machine.AddComponent<BreederTankController>();

            // Roots sit directly under the prefab root, or what they hold loses its parent when a save loads.
            var tankRoot = Root(machine, "TankStorage", "Habitat_BreederTankTankStorage");
            var catchRoot = Root(machine, "CatchStorage", "Habitat_BreederTankCatchStorage");

            // The tank's glass opens the tank: put fish in, take them out.
            var tank = ClickBox.Make(machine, "TankGlass", 0f, controller.GlassName);
            if (tank == null)
            {
                Plugin.Logger.LogWarning($"Breeder Tank: glass '{controller.GlassName}' not found: no tank");
                return;
            }
            tank.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_BreederTankTank";
            var tankStorage = tank.AddComponent<StorageContainer>();
            tankStorage.prefabRoot = machine;
            tankStorage.storageRoot = tankRoot;
            tankStorage.width = TankWidth;
            tankStorage.height = TankHeight;
            tankStorage.hoverText = "Open Breeder Tank";
            tankStorage.storageLabel = "Breeder Tank";
            tankStorage.preventDeconstructionIfNotEmpty = true;
            controller.Tank = tankStorage;

            // One track per fish the tank can hold. The game's aquarium hangs a small copy of each stored fish on a
            // free track and only lets aquarium fish in; the controller swims the tracks round.
            var fishRoot = new GameObject("FishRoot");
            fishRoot.transform.SetParent(machine.transform, false);
            var tracks = new GameObject[TankWidth * TankHeight];
            var moved = new Transform[tracks.Length];
            for (var i = 0; i < tracks.Length; i++)
            {
                tracks[i] = new GameObject($"FishTrack{i + 1}");
                tracks[i].transform.SetParent(fishRoot.transform, false);
                moved[i] = tracks[i].transform;
            }
            var aquarium = machine.AddComponent<Aquarium>();
            aquarium.storageContainer = tankStorage;
            aquarium.fishRoot = fishRoot;
            aquarium.trackObjects = tracks;
            controller.Tracks = moved;

            var drawer = ClickBox.Make(machine, "CatchDrawer", 0f, controller.DrawerName);
            if (drawer != null)
            {
                drawer.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_BreederTankCatch";
                var catchStorage = drawer.AddComponent<StorageContainer>();
                catchStorage.prefabRoot = machine;
                catchStorage.storageRoot = catchRoot;
                catchStorage.width = 6;
                catchStorage.height = 4;
                catchStorage.hoverText = "Open Catch Drawer";
                catchStorage.storageLabel = "Catch Drawer";
                catchStorage.preventDeconstructionIfNotEmpty = true;
                controller.Catch = catchStorage;
            }
            else
                Plugin.Logger.LogWarning($"Breeder Tank: drawer '{controller.DrawerName}' not found: nowhere for the young fish to go");
        }

        private static ChildObjectIdentifier Root(GameObject machine, string name, string classId)
        {
            var root = new GameObject(name);
            root.transform.SetParent(machine.transform, false);
            var id = root.AddComponent<ChildObjectIdentifier>();
            id.ClassId = classId;
            return id;
        }
    }
}
