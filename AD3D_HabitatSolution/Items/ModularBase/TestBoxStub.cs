#if SN
using HarmonyLib;
using Nautilus.Assets;
using Nautilus.Utility;
using System;
using UnityEngine;

namespace AD3D_HabitatSolution.ModularBase
{
    // The stage 1 test box (Habitat_TestBox) is gone, but old development saves still hold one. Without a prefab for
    // its class id the game makes a temporary "FAILED TO LOAD PREFAB" object, adds the saved SubRoot, LiveMixin and
    // PowerRelay to it (ProtobufSerializer.GetOrAddComponent) and activates it: SubRoot.Awake throws, its Update throws
    // every frame for 60 s, and a player saved inside may get it as his current sub. This stub is a prefab for that
    // class id that already carries those components, set up safely (as a module's), so the saved data lands in them;
    // a child removes the whole object on its first frame and makes sure the player is not left "in" it.
    // Not buildable (no recipe, no builder group). It can go once no development save has a test box.
    public static class TestBoxStub
    {
        public const string ClassId = "Habitat_TestBox";

        public static void Register()
        {
            var info = PrefabInfo.WithTechType(ClassId, "Old test box (removed)", "The stage 1 modular base test box. It removes itself.", unlockAtStart: false);
            var prefab = new CustomPrefab(info);
            prefab.SetGameObject(() => Build(info.TechType));
            prefab.Register();
        }

        private static GameObject Build(TechType techType)
        {
            var root = new GameObject(ClassId);
            root.SetActive(false);
            PrefabUtils.AddBasicComponents(root, ClassId, techType, LargeWorldEntity.CellLevel.Global);
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            PrefabUtils.AddConstructable(root, techType, ConstructableFlags.Ground | ConstructableFlags.Outside, model);
            var live = root.AddComponent<LiveMixin>();
            live.data = ModulePrefab.LiveData();
            live.health = live.data.maxHealth;
            live.invincible = true;
            var lod = root.AddComponent<BehaviourLOD>();
            var relay = root.AddComponent<PowerRelay>();
            relay.maxOutboundDistance = 0;
            relay.powerSystemPreviewPrefab = ModulePrefab.PowerPreviewTemplate();
            var sub = root.AddComponent<SubRoot>();
            sub.isBase = false;
            sub.isCyclops = false;
            sub.modulesRoot = root.transform;
            sub.LOD = lod;
            sub.powerRelay = relay;
            sub.subDamageSoundsPrefab = ModulePrefab.SubDamageSoundsTemplate();
            sub.dimFloodlightsOnEnter = new VFXVolumetricLight[0];
            // a child, so Constructable.SetState (it disables the ROOT's behaviours) cannot switch it off
            var remover = new GameObject("Remover");
            remover.transform.SetParent(root.transform, false);
            var r = remover.AddComponent<TestBoxRemover>();
            r.Sub = sub;
            r.Live = live;
            return root;
        }
    }

    public class TestBoxRemover : MonoBehaviour
    {
        public SubRoot Sub;
        public LiveMixin Live;

        private static readonly AccessTools.FieldRef<SubRoot, LiveMixin> SubLive = AccessTools.FieldRefAccess<SubRoot, LiveMixin>("live");

        private void Awake()
        {
            // SubRoot.OnPlayerEntered/Exited use the private "live", which SubRoot.Start sets; it may not have run yet
            try
            {
                if (Sub != null && SubLive(Sub) == null)
                    SubLive(Sub) = Live;
            }
            catch (Exception)
            {
            }
        }

        private void Start()
        {
            var root = transform.parent != null ? transform.parent.gameObject : gameObject;
            bool wasInside = LeaveIt();
            ModularBaseSystem.Log($"an old stage 1 test box was found in the save at {root.transform.position} and removed (its Titanium is not returned)" +
                (wasInside ? "; the player had it as his current sub: now outside" : ""));
            Destroy(root);
        }

        private void OnDestroy()
        {
            if (!ModularBaseSystem.TearingDown)
                LeaveIt();
        }

        private bool LeaveIt()
        {
            try
            {
                var player = Player.main;
                if (player != null && Sub != null && player.currentSub == Sub)
                {
                    player.SetCurrentSub(null, true);
                    return true;
                }
            }
            catch (Exception ex)
            {
                ModularBaseSystem.Warn("removing the old test box: " + ex.Message);
            }
            return false;
        }

        // SubRoot.OnPlayerEntered: BroadcastMessage("RestoreEngineState", ..., RequireReceiver)
        public void RestoreEngineState(bool state)
        {
        }
    }
}
#endif
