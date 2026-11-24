using AD3D_HabitatSolution.Runtime;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // The bathroom set: Toilet (Subnautica only: it sits like the Chair, which is the game's Swivel Chair under our
    // model), Wash Basin and Shower Cabin. Light functions only: no stat bonuses.
    public static class BathroomSet
    {
#if SN
        // Where the game's Swivel Chair puts the sitting player's seat, above the chair's own origin: the Chair, whose
        // cushion is at 0.5 m on our model, sits right with the chair's rig untouched (tested in game).
        public const float ChairSeatHeight = 0.5f;

        // The Toilet is a SeatPrefab (a copy of the game's Swivel Chair). Here the chair's unseen rig is moved so the
        // player sits at HT_Sit, always facing the front, and stands up at HT_Front.
        public static void ConfigureToilet(GameObject chair, Transform model)
        {
            var root = chair.transform;
            foreach (var rb in chair.GetComponentsInChildren<Rigidbody>(true))
                Object.DestroyImmediate(rb);

            var controller = chair.AddComponent<ToiletController>();
            controller.Model = model;

            Transform collider = null;
            foreach (Transform child in root)
                if (child.name == "Collider")
                    collider = child;

            var bench = chair.GetComponentInChildren<Bench>(true);
            var sit = PartTools.Find(model, controller.SitName);
            var front = PartTools.Find(model, controller.FrontName);
            Transform rig = null;
            var sitLocal = Vector3.zero;
            if (bench == null)
                Plugin.Logger.LogWarning("Toilet: the game's chair has no Bench: it cannot be sat on");
            else if (sit == null)
                Plugin.Logger.LogWarning($"Toilet: '{controller.SitName}' is not in the model: the player sits where the game's chair puts them");
            else
            {
                sitLocal = PartTools.LocalOf(root, sit);
                var shift = root.TransformVector(sitLocal - Vector3.up * ChairSeatHeight);

                // the rig: the animator the sitting cinematics drive (the bench turns it to face the side sat on)
                rig = bench.animator != null && bench.animator.transform != root ? bench.animator.transform : null;
                if (rig != null)
                    rig.position += shift;
                else
                    Plugin.Logger.LogWarning("Toilet: the chair's animator is on its root: the seat cannot be moved to HT_Sit");
                // what the bench and its cinematics place the player at, when it does not already move with the rig
                MoveIfApart(bench.playerTarget, rig, root, shift);
                if (bench.cinematicController != null)
                    MoveIfApart(bench.cinematicController.animatedTransform, rig, root, shift);
                if (bench.standUpCinematicController != null)
                    MoveIfApart(bench.standUpCinematicController.animatedTransform, rig, root, shift);

                // Always sit facing the front: the back side uses the front's turn and its free-space check. The
                // check looks forward from just above the seat (it starts inside the toilet's own collider or above
                // the bowl, and a ray that starts inside a collider does not hit it).
                bench.backAnimRotation = bench.frontAnimRotation;
                if (bench.frontObstacleCheck != null)
                {
                    bench.frontObstacleCheck.transform.position = root.TransformPoint(sitLocal + Vector3.up * 0.15f);
                    bench.frontObstacleCheck.transform.rotation = root.rotation;
                }
                bench.backObstacleCheck = bench.frontObstacleCheck;
            }

            // The built size: model and collider grow about the floor point, and the seat moves with the model.
            BuiltSize.Add(chair, BuiltSize.Toilet, model, collider);
            if (rig != null)
            {
                var seat = rig.parent != null ? rig.parent.InverseTransformVector(root.TransformVector(sitLocal)) : sitLocal;
                rig.localPosition += seat * (BuiltSize.Toilet - 1f);
            }

            // Where the player is put after getting up: in front of the toilet (HT_Front), facing away from it. The
            // game sets the player's own position there, and that position is the player's HEAD: the feet are
            // PlayerController.standheight (1.5 m) below it. A point on the floor puts the whole body under the floor
            // (the player then falls through the base), so the point is a standing player's height above the floor;
            // ToiletController sets the exact height from the game's value.
            if (bench != null && bench.standUpCinematicController != null && front != null)
            {
                var standPoint = new GameObject(ToiletController.StandPointName);
                standPoint.transform.SetParent(root, false);
                var at = PartTools.LocalOf(root, front);   // measured after the model took its size
                standPoint.transform.localPosition = new Vector3(at.x, ToiletController.StandHeight, at.z);
                standPoint.transform.localRotation = Quaternion.identity;
                bench.standUpCinematicController.endTransform = standPoint.transform;
                bench.standUpCinematicController.onlyUseEndTransformInVr = false;
            }
            else if (front == null)
                Plugin.Logger.LogWarning($"Toilet: '{controller.FrontName}' is not in the model: the player stands up where the game's chair puts them");
        }

        private static void MoveIfApart(Transform what, Transform rig, Transform root, Vector3 shift)
        {
            if (what == null || what == root || (rig != null && what.IsChildOf(rig)))
                return;
            what.position += shift;
        }
#endif

        // Wash Basin: the tap's click area drinks, the mirror door's opens a 3 x 3 cabinet whose first items stand on
        // the shelves.
        public static void ConfigureWashBasin(GameObject basin)
        {
            var controller = basin.AddComponent<WashBasinController>();

            // the storage root must be a direct child of the prefab root, or the stored items lose their parent on load
            var root = new GameObject("CabinetStorage");
            root.transform.SetParent(basin.transform, false);
            var rootId = root.AddComponent<ChildObjectIdentifier>();
            rootId.ClassId = "Habitat_WashBasinCabinetStorage";

            var cabinet = ClickBox.Make(basin, "MirrorCabinet", 0f, controller.MirrorDoorName);
            if (cabinet != null)
            {
                cabinet.AddComponent<ChildObjectIdentifier>().ClassId = "Habitat_WashBasinCabinet";
                var storage = cabinet.AddComponent<StorageContainer>();
                storage.prefabRoot = basin;
                storage.storageRoot = rootId;
                storage.width = 3;
                storage.height = 3;
                storage.hoverText = "Open Mirror Cabinet";
                storage.storageLabel = "Mirror Cabinet";
                storage.preventDeconstructionIfNotEmpty = true;
                controller.Cabinet = storage;
            }
            else
                Plugin.Logger.LogWarning($"Wash Basin: '{controller.MirrorDoorName}' is not in the model: no mirror cabinet");

            // The tap stands on the counter, behind its front edge and below a standing player's eyes: a box in front
            // (Make) would float at the counter's edge, and one on top (MakeOnTop) would sit on the counter's
            // collider. MakeOnFace lays the box across the line from the tap up toward a standing player, and moves
            // it out along that player's look ray if any of the basin's own colliders comes first.
            var tap = ClickBox.MakeOnFace(basin, "Tap", 0.02f, new Vector3(0f, 0.7071f, 0.7071f), 1.6f, 0.7f, controller.TapName);
            if (tap != null)
                tap.AddComponent<WashBasinTap>().Owner = controller;
            else
                Plugin.Logger.LogWarning($"Wash Basin: '{controller.TapName}' is not in the model: no drinking");

            BuiltSize.Add(basin, BuiltSize.WashBasin);
        }

        // Shower Cabin: everything is done by its controller (door, water, light, valve); nothing to click.
        public static void ConfigureShower(GameObject shower)
        {
            shower.AddComponent<ShowerController>();
            BuiltSize.Add(shower, BuiltSize.Shower);
        }
    }
}
