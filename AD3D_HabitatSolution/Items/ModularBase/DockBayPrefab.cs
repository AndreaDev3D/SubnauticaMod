#if SN
using Nautilus.Utility;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The Dock Bay prefab (stage 5), made in code, in the bay frame (Dims, "the Dock Bay"):
    //
    //   Habitat_ModuleDockBay   PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable, ConstructableBounds,
    //                           SkyApplier, DockBayController. NO SubRoot here or above: Constructable.SetupRenderers
    //                           would put every renderer of the bay (a parked vehicle's too) on the Viewmodel layer.
    //     Model                 Constructable.model: the corner posts (MB_Post, MB_StoreyCollar, MB_PostUpper in each
    //                           cell's outer corners, two storeys), feet, beams, roof, per slot the pad, the carriage, the
    //                           arm (scaled to its length) and the clamp head (the parked vehicle's hand target)
    //     Colliders             posts, beams, roof, pads (Default)
    //     Dock                  ChildObjectIdentifier, LiveMixin, BehaviourLOD, PowerRelay, SubRoot (isBase false):
    //                           what a docked vehicle finds in its parents (Vehicle.GetDockType: a SubRoot;
    //                           UpdateEnergyRecharge: a PowerRelay, fed from the habitat's generators)
    //       DockPower           DockPowerSource, the relay's one inbound source (the habitat's generators)
    //       Slot0, Slot1        ChildObjectIdentifier each, at the slot centres: a docked vehicle is parented here, so it
    //                           is saved with the bay and loads back under its slot (its direct parent has no SubRoot, so
    //                           Vehicle.OnProtoDeserializeAsync does not call ReAttach, which would look for a
    //                           VehicleDockingBay and undock it)
    public static class DockBayPrefab
    {
        public const string DockClassId = "Habitat_DockBaySub";
        public static string SlotClassId(int i) => "Habitat_DockBaySlot" + i;

        public static GameObject Build(string classId, TechType techType)
        {
            var root = ModularBaseSystem.NewPrefabRoot(classId);   // inactive; destroyed if the build throws
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);

            var model = Child(root.transform, "Model");
            // the corner posts: each cell's two outer corners (cell 0 at -X: corners 2 and 3; cell 1 at +X: 0 and 1). The
            // dock kit's own posts (navy all round, no room quarter) when it has both, with MB_Post's transforms; else
            // MB_Post / MB_PostUpper as before. The bay's own MB_DockCollar when the kit has it (dock fix pass: it stays
            // on its side of the cell line), else MB_StoreyCollar.
            bool dockPosts = ModuleParts.DockPosts;
            bool upper = ModuleParts.HasArt(ModuleParts.PostUpper);
            string collarPart = ModuleParts.HasArt(ModuleParts.DockCollar) ? ModuleParts.DockCollar : ModuleParts.StoreyCollar;
            bool collar = ModuleParts.HasArt(collarPart);
            string lowPost = dockPosts ? ModuleParts.DockPost : ModuleParts.Post;
            string highPost = dockPosts ? ModuleParts.DockPostUpper : upper ? ModuleParts.PostUpper : ModuleParts.Post;
            for (int i = 0; i < 2; i++)
            {
                foreach (int k in i == 0 ? new[] { 2, 3 } : new[] { 0, 1 })
                {
                    var low = Child(model, $"PostLow_{i}_{k}");
                    low.localPosition = new Vector3(D.SlotX[i], 0f, 0f);
                    ModuleParts.Create(lowPost, low, k, out _);
                    if (collar)
                        ModuleParts.Create(collarPart, low, k, out _);
                    var high = Child(model, $"PostHigh_{i}_{k}");
                    high.localPosition = new Vector3(D.SlotX[i], D.Storey, 0f);
                    ModuleParts.Create(highPost, high, k, out _);
                }
            }
            Feet(model);
            ModuleParts.Create(ModuleParts.DockBeams, model, -1, out _);
            ModuleParts.Create(ModuleParts.DockRoof, model, -1, out _);

            var arms = new Transform[2];
            var clamps = new Transform[2];
            var shoulders = new Transform[2];
            var clampColliders = new Collider[2];
            var clampUses = new DockClampUse[2];
            // dock fix pass (prepared): the shoulder sleeve the arm hangs from, and a clamp with jaws, kit only; decided
            // here and kept on the controller, so it follows what this prefab draws (a plain-built bay has neither)
            bool shoulder = ModuleParts.HasArt(ModuleParts.DockShoulder);
            float armTop = shoulder ? D.ShoulderArmTop : D.BayCarriageBottom;
            float clampUp = shoulder ? D.ClampRetractedShoulder : D.ClampRetracted;
            float clampMax = shoulder ? D.ClampRetractedShoulder : D.BayCarriageBottom - 0.05f;   // the highest a parked clamp goes
            bool clawArt = false;
            for (int i = 0; i < 2; i++)
            {
                var slotArt = Child(model, $"SlotArt{i}");
                slotArt.localPosition = new Vector3(D.SlotX[i], 0f, 0f);
                ModuleParts.Create(ModuleParts.DockPad, slotArt, -1, out _);
                // the slot's number on the pad (DockBayController.PadNumber: "1" on the left seen from the open front,
                // slot 1 at +X; MB_DockPadNumber0 is the "1"): a decal quad in the slot frame, kit only
                string number = ModuleParts.DockPadNumber(DockBayController.PadNumber(i) - 1);
                if (ModuleParts.HasArt(number))
                    ModuleParts.Create(number, slotArt, -1, out _);
                ModuleParts.Create(ModuleParts.DockCarriage, slotArt, -1, out _);
                // the shoulder: pivot at its top centre on the carriage's underside, over the arm (moved with it by the
                // controller); an empty holder without the part, so the array is always full
                var sleeve = Child(slotArt, "Shoulder");
                sleeve.localPosition = new Vector3(0f, D.BayCarriageBottom, 0f);
                if (shoulder)
                    ModuleParts.Create(ModuleParts.DockShoulder, sleeve, -1, out _);
                shoulders[i] = sleeve;
                // the arm: pivot on the carriage's underside (or the shoulder's mouth), its art 1 m long downwards,
                // scaled by the controller
                var arm = Child(slotArt, "Arm");
                arm.localPosition = new Vector3(0f, armTop, 0f);
                ModuleParts.Create(ModuleParts.DockArm, arm, -1, out _);
                arm.localScale = new Vector3(1f, armTop - clampUp, 1f);
                arms[i] = arm;
                // the clamp head: pivot at its top centre; its collider is the parked vehicle's hand target (on only
                // while a vehicle is docked in the slot)
                var clamp = Child(slotArt, "Clamp");
                clamp.localPosition = new Vector3(0f, clampUp, 0f);
                ModuleParts.Create(ModuleParts.DockClamp, clamp, -1, out bool clampArt);
                clawArt |= clampArt;
                var box = clamp.gameObject.AddComponent<BoxCollider>();
                // the claw's own box when the kit's clamp has jaws (fix pass: 1.57 x 0.75 x 1.006), else the plate's
                if (clampArt && ModuleParts.DockClampDrop >= D.ClawMinDrop && ModuleParts.DockClampBounds(out var claw))
                {
                    box.center = claw.center;
                    box.size = claw.size;
                }
                else
                {
                    box.center = new Vector3(0f, -D.ClampHeadThick / 2f, 0f);
                    box.size = new Vector3(1.40f, D.ClampHeadThick, 1.80f);
                }
                box.enabled = false;
                clampUses[i] = clamp.gameObject.AddComponent<DockClampUse>();
                clampUses[i].Slot = i;
                clamps[i] = clamp;
                clampColliders[i] = box;
            }

            // the colliders the player, the creatures and the builder meet
            var colliders = Child(root.transform, "Colliders");
            float ph = (D.Half - D.BayPostX + D.Half) / 2f;   // the post's half size (0.385)
            float px = D.BayHalfLength - ph, pz = D.BayHalfDepth - ph;
            // the posts to their tops: BayHeight, or the fix pass's domes on MB_DockPostUpper (7.345: one stands on the
            // roof, the domes stop him instead of letting him walk through them)
            float y0 = D.FeetBottom, y1 = ModuleParts.DockPostTop;
            foreach (float sx in new[] { -1f, 1f })
                foreach (float sz in new[] { -1f, 1f })
                    Box(colliders, "Post", new Vector3(sx * px, (y0 + y1) / 2f, sz * pz), new Vector3(2f * ph, y1 - y0, 2f * ph));
            // the roof slab: the full footprint with the kit's roof too (its slab stops at +-4.72 x +-2.248 inside the
            // posts; the reviewer: a 0.3 m ledge of air past the slab's edge is less odd than a gap to drop into over
            // the beams), its top the slab's (ModuleParts.DockRoofTop: 7.02 plain and v1, 7.08 with the fix pass)
            float roofTop = ModuleParts.DockRoofTop;
            Box(colliders, "Roof", new Vector3(0f, (D.BayRoofBottom + roofTop) / 2f, 0f),
                new Vector3(2f * D.BayHalfLength + 0.04f, roofTop - D.BayRoofBottom, 2f * D.BayHalfDepth + 0.04f));
            float bd = 0.40f, bc = (D.BayBeamBottom + D.BayRoofBottom) / 2f, bs = D.BayRoofBottom - D.BayBeamBottom;
            Box(colliders, "BeamFront", new Vector3(0f, bc, D.BayHalfDepth - bd / 2f), new Vector3(2f * D.BayPostX, bs, bd));
            Box(colliders, "BeamBack", new Vector3(0f, bc, -D.BayHalfDepth + bd / 2f), new Vector3(2f * D.BayPostX, bs, bd));
            Box(colliders, "BeamEndL", new Vector3(-D.BayHalfLength + bd / 2f, bc, 0f), new Vector3(bd, bs, 2f * D.BayPostZ));
            Box(colliders, "BeamEndR", new Vector3(D.BayHalfLength - bd / 2f, bc, 0f), new Vector3(bd, bs, 2f * D.BayPostZ));
            for (int i = 0; i < 2; i++)
                Box(colliders, $"Pad{i}", new Vector3(D.SlotX[i], D.BayPadTop - D.BayPadThick / 2f, 0f), new Vector3(2f * D.BayPadHalf, D.BayPadThick, 2f * D.BayPadHalf));
            foreach (var t in colliders.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = LayerID.Default;

            // the sub a docked vehicle hangs in (see the header), and its two slots
            var dock = Child(root.transform, "Dock");
            dock.gameObject.AddComponent<ChildObjectIdentifier>().ClassId = DockClassId;
            var live = dock.gameObject.AddComponent<LiveMixin>();
            live.data = ModulePrefab.LiveData();
            live.health = live.data.maxHealth;
            live.invincible = true;
            var lod = dock.gameObject.AddComponent<BehaviourLOD>();
            var relay = dock.gameObject.AddComponent<PowerRelay>();
            relay.dontConnectToRelays = true;    // fed only by the habitat (DockPowerSource), never linked to a generator
            relay.internalPowerSource = null;
            relay.maxOutboundDistance = 0;
            relay.powerSystemPreviewPrefab = ModulePrefab.PowerPreviewTemplate();
            var sub = dock.gameObject.AddComponent<SubRoot>();
            sub.isBase = false;
            sub.isCyclops = false;
            sub.modulesRoot = dock;
            sub.LOD = lod;
            sub.powerRelay = relay;
            sub.subDamageSoundsPrefab = ModulePrefab.SubDamageSoundsTemplate();
            sub.dimFloodlightsOnEnter = new VFXVolumetricLight[0];
            sub.lightControl = null;
            // on its own child, as the module's pool: PowerRelay.UnregisterRelay takes GetComponent<IPowerInterface>()
            // of the relay's object, which must be the relay
            var power = Child(dock, "DockPower").gameObject.AddComponent<DockPowerSource>();
            var slots = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                var slot = Child(dock, $"Slot{i}");
                slot.localPosition = new Vector3(D.SlotX[i], 0f, 0f);
                slot.gameObject.AddComponent<ChildObjectIdentifier>().ClassId = SlotClassId(i);
                slots[i] = slot;
            }

            var constructable = PrefabUtils.AddConstructable(root, techType, ConstructableFlags.Ground | ConstructableFlags.Outside, model.gameObject);
            constructable.forceUpright = true;
            constructable.allowedUnderwater = true;
            constructable.placeMinDistance = 3f;
            constructable.placeMaxDistance = 25f;
            constructable.placeDefaultDistance = 10f;

            // the space the builder keeps clear: under the roof, a little inside the footprint, from 0.4 m up
            var bounds = root.AddComponent<ConstructableBounds>();
            bounds.bounds = new OrientedBounds(new Vector3(0f, (0.4f + D.BayBeamBottom - 0.05f) / 2f, 0f), Quaternion.identity,
                new Vector3(D.BayHalfLength - 0.05f, (D.BayBeamBottom - 0.05f - 0.4f) / 2f, D.BayHalfDepth - 0.05f));

            var sky = root.AddComponent<SkyApplier>();
            sky.renderers = model.GetComponentsInChildren<Renderer>(true);
            sky.anchorSky = Skies.Auto;

            var controller = root.AddComponent<DockBayController>();
            controller.Constructable = constructable;
            controller.Model = model;
            controller.Sub = sub;
            controller.Relay = relay;
            controller.Live = live;
            controller.Power = power;
            controller.Slots = slots;
            controller.Arms = arms;
            controller.Clamps = clamps;
            controller.Shoulders = shoulders;
            controller.ClampColliders = clampColliders;
            controller.ArmTop = armTop;
            controller.ClampUp = clampUp;
            controller.ClampMax = clampMax;
            // the claw's drop under the clamp's pivot, 0 for a clamp without jaws (v1, plain): the park rule follows it
            float drop = clawArt ? ModuleParts.DockClampDrop : 0f;
            controller.ClawDrop = drop >= D.ClawMinDrop ? drop : 0f;
            power.Bay = controller;
            foreach (var use in clampUses)
                use.Bay = controller;

            ModularBaseSystem.Log($"{classId} prefab built ({(ModuleParts.KitInUse ? "kit posts where the kit has them, the rest plain boxes" : "plain boxes")}; " +
                $"Dock Membrane dome {ModuleParts.DockMembraneDepth:0.000} m deep, a parked vehicle's back at most at z {DockBayController.BackLimit:0.000}; " +
                $"collars {collarPart}; arm from y {armTop:0.00}{(shoulder ? " (MB_DockShoulder)" : "")}, clamp up at {clampUp:0.00}; " +
                $"{(controller.ClawDrop > 0f ? $"claw, its tips {controller.ClawDrop:0.000} under the clamp: parked on the hull under them" : "clamp without jaws: parked on the vehicle's top")}; {ModuleParts.KitState})");
            return root;
        }

        // a foot under each corner post, from the ground under the feet (FeetBottom) to the post (0): the kit's
        // MB_DockFeet (bay frame, its four bulb feet on the post axes (+-4.6475, +-2.1475)) when it has it, else plain
        // boxes (MB_Feet has a foot under all four corners of a cell, the bay's posts stand only at its outer corners)
        private static void Feet(Transform model)
        {
            if (ModuleParts.HasArt(ModuleParts.DockFeet))
            {
                ModuleParts.Create(ModuleParts.DockFeet, model, -1, out _);
                return;
            }
            var holder = Child(model, "DockFeet");
            var mesh = new KitMesh();
            float c = D.Half - 0.35f;
            foreach (int i in new[] { 0, 1 })
                foreach (float sz in new[] { -1f, 1f })
                {
                    float x = D.SlotX[i] + (i == 0 ? -c : c);
                    mesh.Box(ModuleParts.Navy(), new Vector3(x, D.FeetBottom / 2f, sz * c), new Vector3(0.60f, -D.FeetBottom, 0.60f));
                }
            mesh.Build(holder, "DockFeet");
        }

        private static void Box(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var collider = go.AddComponent<BoxCollider>();
            collider.center = center;
            collider.size = size;
        }

        private static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }
    }
}
#endif
