#if SN
using Nautilus.Utility;
using System;
using UnityEngine;
using D = AD3D_HabitatSolution.ModularBase.Dims;

namespace AD3D_HabitatSolution.ModularBase
{
    // The Base Platform prefab (stage 6), made in code, in the platform frame (Dims, "the Base Platform": origin at the
    // middle of the cell at the deck top, +Z side 0, corner 0 at +X +Z):
    //
    //   Habitat_Platform    PrefabIdentifier, TechTag, LargeWorldEntity(Global), Constructable, ConstructableBounds,
    //                       SkyApplier, PlatformController. No SubRoot: outdoors, no "inside", no power.
    //     Model             Constructable.model: the deck (PF_Deck); per side the rim (PF_Rim) of an outer side or the
    //                       joint strip (PF_Joint) of a shared one, and the rim's two ends (PF_RimEndL at corner s, PF_RimEndR
    //                       at corner s - 1) where the next side is shared; per corner the outer corner (PF_CornerOuter),
    //                       the inner one (PF_CornerInner: both sides shared, no piece on the diagonal) or the flat fill
    //                       (PF_CornerFlat); per corner a leg (PF_LegTop, PF_LegShaft stretched to the ground, PF_LegFoot),
    //                       hidden until the controller has measured the ground; the builder's aim target (a Useable
    //                       trigger round the deck)
    // The prefab's defaults are a lone piece (four rims, four outer corners, no legs): what the ghost and the build copy
    // show. No static collider here: the deck, the legs and the pads the player, creatures and vehicles meet are in the
    // piece's PlatformShell, apart from the Constructable, so the game's own outdoor pieces can be built on the deck
    // (Builder.CheckAsSubModule refuses most of them on anything under a Constructable).
    public static class PlatformPrefab
    {
        public const string LegName = "Leg", ShaftName = "Shaft", FootName = "Foot";

        public static GameObject Build(string classId, TechType techType)
        {
            var root = ModularBaseSystem.NewPrefabRoot(classId);   // inactive; destroyed if the build throws
            PrefabUtils.AddBasicComponents(root, classId, techType, LargeWorldEntity.CellLevel.Global);
            var model = Child(root.transform, "Model");
            var controller = root.AddComponent<PlatformController>();
            controller.Model = model;

            controller.Deck = Part(ModuleParts.PlatformDeck, model, -1, PlainDeck);
            // upper-storey decks: the thin cap a piece over a room draws instead (hidden until then)
            controller.Cap = Part(ModuleParts.PlatformCap, model, -1, PlainCap);
            controller.Cap.SetActive(false);
            // the corner drums: kit only (no plain stand-in), one per corner, placed on the leg axis by the controller
            controller.Drums = new GameObject[4];
            if (ModuleParts.HasArt(ModuleParts.PlatformDrum))
                for (int k = 0; k < 4; k++)
                {
                    controller.Drums[k] = ModuleParts.Create(ModuleParts.PlatformDrum, model, -1, out _);
                    controller.Drums[k].name = ModuleParts.PlatformDrum + "_" + k;
                    controller.Drums[k].transform.localPosition = PlatformController.LoneLegSpot(k);
                    controller.Drums[k].SetActive(false);
                }
            controller.Rims = new GameObject[4];
            controller.Joints = new GameObject[4];
            controller.RimEndL = new GameObject[4];
            controller.RimEndR = new GameObject[4];
            controller.CornerOuter = new GameObject[4];
            controller.CornerInner = new GameObject[4];
            controller.CornerFlat = new GameObject[4];
            controller.Legs = new Transform[4];
            controller.Shafts = new Transform[4];
            controller.Feet = new Transform[4];
            for (int s = 0; s < 4; s++)
            {
                controller.Rims[s] = Part(ModuleParts.PlatformRim, model, s, PlainRim);
                controller.Joints[s] = Part(ModuleParts.PlatformJoint, model, s, PlainJoint);
                controller.RimEndL[s] = Part(ModuleParts.PlatformRimEndL, model, s, m => PlainRimEnd(m, 1f));
                controller.RimEndR[s] = Part(ModuleParts.PlatformRimEndR, model, s, m => PlainRimEnd(m, -1f));
                controller.Joints[s].SetActive(false);
                controller.RimEndL[s].SetActive(false);
                controller.RimEndR[s].SetActive(false);
            }
            for (int k = 0; k < 4; k++)
            {
                controller.CornerOuter[k] = Part(ModuleParts.PlatformCornerOuter, model, k, PlainCornerOuter);
                controller.CornerInner[k] = Part(ModuleParts.PlatformCornerInner, model, k, PlainCornerFlat);
                controller.CornerFlat[k] = Part(ModuleParts.PlatformCornerFlat, model, k, PlainCornerFlat);
                controller.CornerInner[k].SetActive(false);
                controller.CornerFlat[k].SetActive(false);
            }
            for (int k = 0; k < 4; k++)
            {
                // the leg's pivot: under the deck (its underside) at the leg's spot, moved by the controller
                var leg = Child(model, LegName + k);
                leg.localPosition = PlatformController.LoneLegSpot(k) + new Vector3(0f, -D.DeckThick, 0f);
                Part(ModuleParts.PlatformLegTop, leg, -1, PlainLegTop);
                var shaft = Child(leg, ShaftName);
                shaft.localPosition = new Vector3(0f, -D.LegTopHeight, 0f);
                Part(ModuleParts.PlatformLegShaft, shaft, -1, PlainLegShaft);
                var foot = Child(leg, FootName);
                foot.localPosition = new Vector3(0f, -1f, 0f);
                Part(ModuleParts.PlatformLegFoot, foot, -1, PlainLegFoot);
                leg.gameObject.SetActive(false);
                controller.Legs[k] = leg;
                controller.Shafts[k] = shaft;
                controller.Feet[k] = foot;
            }
            // the machinery box under one piece of a group: kit only, hidden until PlatformSystem.PlaceUtility shows it
            if (ModuleParts.HasArt(ModuleParts.PlatformUtility))
            {
                controller.Utility = ModuleParts.Create(ModuleParts.PlatformUtility, model, -1, out _);
                controller.Utility.SetActive(false);
            }

            // what the builder aims at to take it down: round the deck and its rims, 2 cm over the deck top (so it is hit
            // before the deck's own collider from above); a Useable trigger, which the builder's own raycasts ignore
            var aim = new GameObject("AimTarget");
            aim.transform.SetParent(model, false);
            aim.layer = LayerID.Useable;
            var box = aim.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, (D.RimBottom + 0.02f) / 2f, 0f);
            box.size = new Vector3(D.Cell, 0.02f - D.RimBottom, D.Cell);

            var constructable = PrefabUtils.AddConstructable(root, techType, ConstructableFlags.Ground | ConstructableFlags.Outside, model.gameObject);
            constructable.forceUpright = true;
            constructable.allowedUnderwater = true;
            constructable.placeMinDistance = 2f;
            constructable.placeMaxDistance = 30f;
            constructable.placeDefaultDistance = 10f;
            controller.Constructable = constructable;

            // the space the builder keeps clear: the deck, a little inside its faces (the terrain is let through by the
            // snap: a deck may cut into a slope)
            var bounds = root.AddComponent<ConstructableBounds>();
            bounds.bounds = new OrientedBounds(new Vector3(0f, -D.DeckThick / 2f, 0f), Quaternion.identity,
                new Vector3(D.Half - 0.03f, D.DeckThick / 2f - 0.02f, D.Half - 0.03f));

            var sky = root.AddComponent<SkyApplier>();
            sky.renderers = model.GetComponentsInChildren<Renderer>(true);
            sky.anchorSky = Skies.Auto;
            controller.Sky = sky;

            ModularBaseSystem.Log($"{classId} prefab built ({(ModuleParts.HasArt(ModuleParts.PlatformDeck) ? "kit parts where the kit has them, the rest plain boxes" : "plain boxes")}; {ModuleParts.KitState})");
            return root;
        }

        // the kit's part under a holder turned by "turn" quarter turns, else the plain boxes of the same size
        internal static GameObject Part(string part, Transform parent, int turn, Action<KitMesh> plain)
        {
            if (ModuleParts.HasArt(part))
                return ModuleParts.Create(part, parent, turn, out _);
            var holder = new GameObject(turn >= 0 ? $"{part}_{turn}" : part);
            holder.transform.SetParent(parent, false);
            holder.transform.localRotation = turn >= 0 ? D.SideRotation(turn) : Quaternion.identity;
            var mesh = new KitMesh();
            plain(mesh);
            mesh.Build(holder.transform, part);
            return holder;
        }

        // ---------------------------------------------------------------- the plain boxes (the table's sizes)

        private static float RimY => (D.RimBottom + D.RimProud) / 2f;
        private static float RimH => D.RimProud - D.RimBottom;
        private static float BandY => (D.BandLow + D.BandHigh) / 2f;
        private static float BandH => D.BandHigh - D.BandLow;

        // a walk surface over a navy body, 1 cm inside the cell faces (the rims and the joint strips cover the edges)
        private static void PlainDeck(KitMesh m)
        {
            float size = D.Cell - 0.02f;
            m.Box(ModuleParts.Walkway(), new Vector3(0f, -0.025f, 0f), new Vector3(size, 0.05f, size));
            m.Box(ModuleParts.Navy(), new Vector3(0f, -(D.DeckThick + 0.05f) / 2f, 0f), new Vector3(size, D.DeckThick - 0.05f, size));
        }

        // the cap over a room: a thin walk surface over the whole cell
        private static void PlainCap(KitMesh m)
        {
            m.Box(ModuleParts.Walkway(), new Vector3(0f, (D.CapBottom + D.CapTop) / 2f, 0f), new Vector3(D.Cell, D.CapTop - D.CapBottom, D.Cell));
        }

        // side 0's rolled edge between its two corner squares, with the orange band on its outer face
        private static void PlainRim(KitMesh m)
        {
            float length = D.Cell - 2f * D.RimWidth;
            m.Box(ModuleParts.Navy(), new Vector3(0f, RimY, D.Half - D.RimWidth / 2f), new Vector3(length, RimH, D.RimWidth));
            m.Box(ModuleParts.Orange(), new Vector3(0f, BandY, D.Half + D.BandProud / 2f), new Vector3(length, BandH, D.BandProud));
        }

        // side 0's rim continued over a corner square: x +1 at its +X end (corner 0), -1 at its -X end (corner 3)
        private static void PlainRimEnd(KitMesh m, float x)
        {
            float cx = x * (D.Half - D.RimWidth / 2f);
            m.Box(ModuleParts.Navy(), new Vector3(cx, RimY, D.Half - D.RimWidth / 2f), new Vector3(D.RimWidth, RimH, D.RimWidth));
            m.Box(ModuleParts.Orange(), new Vector3(cx, BandY, D.Half + D.BandProud / 2f), new Vector3(D.RimWidth, BandH, D.BandProud));
        }

        // side 0's half of a joint strip (the neighbour draws the other half)
        private static void PlainJoint(KitMesh m)
        {
            m.Box(ModuleParts.Navy(), new Vector3(0f, 0.002f, D.Half - D.JointWidth / 2f), new Vector3(D.Cell - 2f * D.RimWidth, 0.004f, D.JointWidth));
        }

        // corner 0's square of an outer corner: the rim's block with the band round both outer faces
        private static void PlainCornerOuter(KitMesh m)
        {
            float c = D.Half - D.RimWidth / 2f, o = D.Half + D.BandProud / 2f;
            m.Box(ModuleParts.Navy(), new Vector3(c, RimY, c), new Vector3(D.RimWidth, RimH, D.RimWidth));
            m.Box(ModuleParts.Orange(), new Vector3(c, BandY, o), new Vector3(D.RimWidth, BandH, D.BandProud));
            m.Box(ModuleParts.Orange(), new Vector3(o, BandY, c), new Vector3(D.BandProud, BandH, D.RimWidth));
            m.Box(ModuleParts.Orange(), new Vector3(o, BandY, o), new Vector3(D.BandProud, BandH, D.BandProud));
        }

        // corner 0's square where both sides are shared: the two joint strips meeting (the inner corner's plain stand-in
        // too: the neighbours' rims close the concave corner between them)
        private static void PlainCornerFlat(KitMesh m)
        {
            float c = D.Half - D.RimWidth / 2f, j = D.Half - D.JointWidth / 2f;
            m.Box(ModuleParts.Navy(), new Vector3(c, 0.002f, j), new Vector3(D.RimWidth, 0.004f, D.JointWidth));
            m.Box(ModuleParts.Navy(), new Vector3(j, 0.002f, c), new Vector3(D.JointWidth, 0.004f, D.RimWidth));
        }

        // the leg's three parts about their own pivots: the top collar hangs from the deck's underside (pivot at its top
        // centre), the shaft is 1 m long downwards from its top centre (scaled in y to its length), the foot pad stands
        // on its bottom centre
        internal static void PlainLegTop(KitMesh m)
        {
            m.Box(ModuleParts.Navy(), new Vector3(0f, -D.LegTopHeight / 2f, 0f), new Vector3(2f * D.LegTopHalf, D.LegTopHeight, 2f * D.LegTopHalf));
            m.Box(ModuleParts.Orange(), new Vector3(0f, -0.08f, 0f), new Vector3(2f * D.LegTopHalf + 0.02f, 0.05f, 2f * D.LegTopHalf + 0.02f));
        }

        internal static void PlainLegShaft(KitMesh m)
        {
            m.Box(ModuleParts.White(), new Vector3(0f, -0.5f, 0f), new Vector3(2f * D.LegShaftHalf, 1f, 2f * D.LegShaftHalf));
        }

        internal static void PlainLegFoot(KitMesh m)
        {
            m.Box(ModuleParts.Navy(), new Vector3(0f, D.LegFootHeight / 2f, 0f), new Vector3(2f * D.LegFootHalf, D.LegFootHeight, 2f * D.LegFootHalf));
        }

        internal static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }
    }
}
#endif
