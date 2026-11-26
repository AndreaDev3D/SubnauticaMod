#if SN
using Nautilus.Assets;
using Nautilus.Assets.Gadgets;
using Nautilus.Handlers;
using Nautilus.Utility;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace AD3D_HabitatSolution.ModularBase
{
    // The modular base's own tab in the Habitat Builder: a sixth tab after Miscellaneous that holds only the modular-base
    // pieces (ModularBaseSystem.RegisterPiece puts every piece here through Assign; nothing else of ours moves).
    //
    // How the game builds the menu (decompiled uGUI_BuilderMenu): the tabs are its static list "groups" (five TechGroups),
    // each tab's pieces are CraftData.GetBuilderGroupTech(group), its icon is SpriteManager.Get(Group.Tab, "group" + name)
    // and its tooltip is the language line "Group" + name. Nautilus adds a custom TechGroup to CraftData and to the PDA's
    // blueprints (WithPdaInfo), but not to the builder menu: that is done here, by adding the group to that list and
    // growing the static array "groupsTechTypes" (sized from the list when the class loads) to match. No Harmony patch.
    // uGUI_Toolbar lays the tabs out from their count (6 x 143 px at a -16 px step = 778 px in the 1010 px panel).
    //
    // The group is a menu matter only: nothing built or saved refers to a TechGroup (KnownTech, the builder's
    // notifications and every saved piece use the TechType), so a save loads the same with or without the tab.
    // If the tab cannot be added, every piece goes to Exterior modules as before.
    public static class BuilderTab
    {
        private const string Name = "HabitatModularBase";
        // the tab's tooltip (the game shows the group's label) and the heading in the PDA's blueprints
        private const string TabLabel = "Modular habitat";
        private const string CategoryLabel = "Modular habitat";
        // the tab icon, drawn in Polyform by the texture artist: "Assets/Tab_ModularBase.png" beside the mod, like the
        // kitchen's Tab_*.png (256 x 256, shown at 64 x 64); until it exists, the Habitat Module's own icon
        private const string IconFile = "Tab_ModularBase.png";

        private static bool _ready;
        private static bool _added;   // the group is in the builder menu's list (AddToBuilderMenu)
        private static TechGroup _group;
        private static TechCategory _category;

        public static bool Active => _ready;

        // The tab's label in the player's language, for the hints that send the player to it.
        public static string Label => Language.main != null ? Language.main.Get(_ready ? "Group" + Name : "GroupExteriorModules") : (_ready ? TabLabel : "Exterior modules");

        // Before the first piece is registered (ModularBaseSystem.Register).
        public static void Setup()
        {
            try
            {
                var groupEntry = EnumHandler.AddEntry<TechGroup>(Name);
                var categoryEntry = EnumHandler.AddEntry<TechCategory>(Name);
                _group = groupEntry.Value;
                _category = categoryEntry.Value;
                if (!AddToBuilderMenu(_group))
                    return;
                // the language lines "Group<Name>" and "TechCategory<Name>" (English, every language's fallback, like
                // the pieces' names), CraftData's group and category, and the blueprints' section
                groupEntry.WithPdaInfo(TabLabel);
                categoryEntry.WithPdaInfo(CategoryLabel).RegisterToTechGroup(_group);
                _ready = true;
                // a missing icon never cancels the tab (review of 3167fef)
                try
                {
                    SetIcon("group" + Name);
                }
                catch (Exception ex)
                {
                    ModularBaseSystem.Warn($"the Habitat Builder tab's icon could not be set, the tab has none: {ex}");
                }
                IconWaiter.WatchMenu();
                ModularBaseSystem.Log($"Habitat Builder tab \"{TabLabel}\" added ({_group}, tab {MenuGroups().IndexOf(_group) + 1})");
            }
            catch (Exception ex)
            {
                _ready = false;
                RemoveFromBuilderMenu();
                ModularBaseSystem.Warn($"the Habitat Builder tab could not be added, the pieces stay in Exterior modules: {ex}");
            }
        }

        // The one place that puts a modular-base piece in the builder: its own tab, or Exterior modules exactly as before.
        // In the tab, "before" lists the piece ahead of that one (the platform ahead of the dock).
        public static void Assign(CustomPrefab prefab, TechType before = TechType.None)
        {
            if (!_ready)
            {
                prefab.SetPdaGroupCategory(TechGroup.ExteriorModules, TechCategory.ExteriorModule);
                return;
            }
            var scanning = before != TechType.None
                ? prefab.SetPdaGroupCategoryBefore(_group, _category, before)
                : prefab.SetPdaGroupCategory(_group, _category);
            scanning.SetBuildable();   // automatic for a group in the builder's list; said here so it never depends on that
        }

        private static List<TechGroup> MenuGroups() =>
            (List<TechGroup>)typeof(uGUI_BuilderMenu).GetField("groups", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);

        private static FieldInfo GroupsTechTypesField() =>
            typeof(uGUI_BuilderMenu).GetField("groupsTechTypes", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static bool AddToBuilderMenu(TechGroup group)
        {
            var groups = MenuGroups();
            var field = GroupsTechTypesField();
            var initialized = typeof(uGUI_BuilderMenu).GetField("groupsTechTypesInitialized", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (groups == null || field == null || initialized == null)
            {
                ModularBaseSystem.Warn("the Habitat Builder tab could not be added (the builder menu has changed), the pieces stay in Exterior modules");
                return false;
            }
            if ((bool)initialized.GetValue(null))
            {
                // the menu has already read its tabs (never at plugin load); a new tab would have no list
                ModularBaseSystem.Warn("the Habitat Builder tab could not be added (the builder menu is already built), the pieces stay in Exterior modules");
                return false;
            }
            if (!groups.Contains(group))
            {
                groups.Add(group);
                _added = true;
            }
            var old = (List<TechType>[])field.GetValue(null);
            if (old == null || old.Length < groups.Count)
            {
                var grown = new List<TechType>[groups.Count];
                if (old != null)
                    Array.Copy(old, grown, old.Length);
                field.SetValue(null, grown);
                var check = (List<TechType>[])field.GetValue(null);
                if (check == null || check.Length < groups.Count)
                {
                    RemoveFromBuilderMenu();
                    ModularBaseSystem.Warn("the Habitat Builder tab could not be added (its list did not grow), the pieces stay in Exterior modules");
                    return false;
                }
            }
            return true;
        }

        // Once the game has made its builder menu (IconWaiter asks every frame until then; true = nothing more to do):
        // its tab lists must have filled the grown array. A mod that Harmony-patched the menu's methods before this
        // plugin loaded can have the old five-slot array compiled into them; the menu then throws as it is made, for
        // every piece. No patch here: the menu is only read. Logged once, loud, with the mods that patch the menu.
        private static FieldInfo _singleton;
        private static bool _menuChecked;

        public static bool CheckMenu()
        {
            if (!_ready || _menuChecked)
                return true;
            try
            {
                if (_singleton == null)
                    _singleton = typeof(uGUI_BuilderMenu).GetField("singleton", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (_singleton == null || _singleton.GetValue(null) == null)
                    return _singleton == null;   // not made yet (no field: nothing to check against)
                _menuChecked = true;
                var groups = MenuGroups();
                var lists = (List<TechType>[])GroupsTechTypesField().GetValue(null);
                var initialized = typeof(uGUI_BuilderMenu).GetField("groupsTechTypesInitialized", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                bool filled = groups != null && lists != null && lists.Length >= groups.Count && lists[groups.Count - 1] != null
                    && initialized != null && (bool)initialized.GetValue(null);
                if (filled)
                {
                    ModularBaseSystem.Log($"Habitat Builder menu made with {groups.Count} tabs, \"{TabLabel}\" lists {lists[groups.Count - 1].Count} piece(s)");
                    return true;
                }
                var owners = new List<string>();
                foreach (var method in HarmonyLib.Harmony.GetAllPatchedMethods())
                {
                    if (method.DeclaringType != typeof(uGUI_BuilderMenu))
                        continue;
                    var info = HarmonyLib.Harmony.GetPatchInfo(method);
                    if (info != null)
                        foreach (var owner in info.Owners)
                            if (!owners.Contains(owner))
                                owners.Add(owner);
                }
                Plugin.Logger.LogError("[ModularBase] ERROR: the Habitat Builder menu did not fill its tab lists: the \"" + TabLabel + "\" tab's list is " +
                    "empty, and the menu may fail for every piece. Another mod that patches the builder menu (uGUI_BuilderMenu) has probably kept " +
                    "its old five tabs. Harmony patches on uGUI_BuilderMenu: " + (owners.Count == 0 ? "none" : string.Join(", ", owners)) +
                    ". Look at those mods in BepInEx/plugins, and at any mod that adds or changes Habitat Builder tabs.");
            }
            catch (Exception ex)
            {
                _menuChecked = true;
                ModularBaseSystem.Warn($"checking the Habitat Builder menu failed: {ex.Message}");
            }
            return true;
        }

        // For the reports: what the builder menu would show in the tab right now, piece by piece. The menu draws a piece
        // only when the game counts it as known (KnownTech) or as locked-but-scannable; anything else is left out
        // without a word, so a piece "not there" in the menu is answered here.
        public static string MenuState()
        {
            try
            {
                if (!_ready)
                    return "builder tab: none (the pieces are in Exterior modules)";
                var groups = MenuGroups();
                var lists = (List<TechType>[])GroupsTechTypesField().GetValue(null);
                int index = groups != null ? groups.IndexOf(_group) : -1;
                if (index < 0 || lists == null || index >= lists.Length || lists[index] == null)
                    return "builder tab: its list is not made yet";
                var parts = new List<string>();
                int shown = 0;
                foreach (var type in lists[index])
                {
                    var state = KnownTech.GetTechUnlockState(type);
                    bool drawn = state == TechUnlockState.Available || state == TechUnlockState.Locked;
                    if (drawn)
                        shown++;
                    parts.Add($"{type} {(drawn ? "shown" : "NOT SHOWN")} ({state}{(SpriteManager.Get(type) == null ? ", no icon" : "")})");
                }
                return $"builder tab \"{TabLabel}\" (tab {index + 1} of {groups.Count}): {shown} of {lists[index].Count} piece(s) shown: {string.Join(", ", parts)}";
            }
            catch (Exception ex)
            {
                return $"builder tab: could not be read ({ex.Message})";
            }
        }

        // Takes back only what AddToBuilderMenu added (a grown array with one empty slot at the end is harmless: the
        // menu reads as many entries as it has tabs).
        private static void RemoveFromBuilderMenu()
        {
            if (!_added)
                return;
            try
            {
                MenuGroups()?.Remove(_group);
                _added = false;
            }
            catch (Exception)
            {
            }
        }

        // The tab's icon: the artist's PNG when it is there; else, once the game's sprite atlases have loaded, the
        // Habitat Module's own builder icon, so the tab is never blank.
        private static void SetIcon(string spriteName)
        {
            var file = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "Assets", IconFile);
            if (File.Exists(file))
            {
                var sprite = ImageUtils.LoadSpriteFromFile(file);
                if (sprite != null)
                {
                    SpriteHandler.RegisterSprite(SpriteManager.Group.Tab, spriteName, sprite);
                    ModularBaseSystem.Log($"Habitat Builder tab icon from Assets/{IconFile}");
                    return;
                }
                ModularBaseSystem.Warn($"Assets/{IconFile} could not be read, the tab shows the Habitat Module's icon");
            }
            IconWaiter.Later("the Habitat Builder tab's stand-in icon (the Habitat Module's)", () =>
                SpriteHandler.RegisterSprite(SpriteManager.Group.Tab, spriteName, SpriteManager.Get(ModularBaseSystem.ModuleType)));
        }
    }
}
#endif
