#if SN
using AD3D_VehicleSolution.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // The picture between the four module slots of the "UPGRADE MODULES" screen. The PDA's inventory tab has one
    // uGUI_Equipment holding the slots of every kind of equipment (decompiled uGUI_Equipment: Awake collects every
    // uGUI_EquipmentSlot and switches it off; Init(equipment) switches on the slots that equipment has; Uninit switches
    // them off again). Nothing in the code sets a picture, so the Seamoth's is an Image in the PDA prefab that shows
    // with the SeamothModule slots: it is looked for once per PDA (in and around those slots, by its sprite's name
    // and size), remembered, and given the Dugong's sprite through Image.overrideSprite while the equipment shown is a
    // Dugong's (Equipment.owner is the vehicle's root). Any other equipment, and closing the screen, take the
    // override off again; the Image's own sprite is never touched. While ours is on, the Image keeps its aspect
    // (preserveAspect), so a picture of another shape is fitted, not stretched, and is then enlarged about the rect's
    // centre by UpgradePictureScale (localScale, with anchoredPosition making up for an off-centre pivot); all of
    // that is put back exactly too.
    public static class UpgradeScreenPicture
    {
        private static uGUI_Equipment _searchedIn;   // the screen the search ran on; a new PDA (new game scene) searches again
        private static Image _picture;               // what it found there (null: nothing)
        private static Image _swapped;               // the Image wearing our sprite, null when none
        private static Sprite _previousOverride;
        private static bool _previousPreserveAspect;
        private static Vector3 _previousScale;
        private static Vector2 _previousPosition;
        private static bool _previousRaycast;
        private static readonly HashSet<string> Said = new HashSet<string>();

        private static void Once(string key, string line, bool warning = false)
        {
            if (!Said.Add(key))
                return;
            if (warning)
                Plugin.Logger.LogWarning("Dugong: " + line);
            else
                Plugin.Logger.LogInfo("Dugong: " + line);
            BelugaDiagnostics.Append(line);
        }

        // uGUI_Equipment.Init postfix
        public static void OnInit(uGUI_Equipment screen, Equipment equipment)
        {
            var owner = equipment != null ? equipment.owner : null;
            if (owner == null || owner.GetComponent<BelugaController>() == null)
            {
                Restore();
                return;
            }
            var picture = Find(screen);
            if (picture == null)
                return;
            UiArtReport.UpgradePicture(picture, screen.transform);
            var sprite = BelugaUiArt.UpgradesPicture;
            if (sprite == null)
                return;   // no Upgrades_Dugong.png: said once at load
            if (_swapped != null && _swapped != picture)
                Restore();
            var rt = picture.rectTransform;
            if (_swapped == null)
            {
                _previousOverride = picture.overrideSprite;
                _previousPreserveAspect = picture.preserveAspect;
                _previousScale = rt.localScale;
                _previousPosition = rt.anchoredPosition;
                // the enlarged picture would also be a bigger click area over the neighbouring slots: it is decoration,
                // so it takes no clicks while ours is on
                _previousRaycast = picture.raycastTarget;
                picture.raycastTarget = false;
                // our picture is never stretched: fitted inside the Seamoth picture's rect when the shapes differ, then
                // enlarged about the rect's centre (the scale is about the pivot, so the position makes up the difference)
                var k = Mathf.Max(0.01f, S.UpgradePictureScale);
                rt.localScale = _previousScale * k;
                var fromCentre = (new Vector2(0.5f, 0.5f) - rt.pivot) * rt.rect.size;
                rt.anchoredPosition = _previousPosition + Vector2.Scale(fromCentre, (Vector2)_previousScale) * (1f - k);
            }
            picture.overrideSprite = sprite;
            picture.preserveAspect = true;
            _swapped = picture;
            var rect = rt.rect;
            Once("upgradeswap", $"upgrade screen: the Dugong's picture ({sprite.rect.width:0}x{sprite.rect.height:0}) is shown in place of '{(picture.sprite != null ? picture.sprite.name : "?")}' "
                + $"(rect {rect.width:0}x{rect.height:0}, fitted keeping its aspect, then x{S.UpgradePictureScale} about its centre, raycastTarget off (was {_previousRaycast}); pivot {rt.pivot}, {rt.childCount} child(ren) scaled with it) while a Dugong's modules are open");
        }

        // uGUI_Equipment.Uninit postfix, and any other equipment shown
        public static void Restore()
        {
            if (_swapped != null)   // false too for a destroyed PDA: nothing to give back then
            {
                _swapped.overrideSprite = _previousOverride;
                _swapped.preserveAspect = _previousPreserveAspect;
                _swapped.rectTransform.localScale = _previousScale;
                _swapped.rectTransform.anchoredPosition = _previousPosition;
                _swapped.raycastTarget = _previousRaycast;
            }
            _swapped = null;
            _previousOverride = null;
        }

        private static Image Find(uGUI_Equipment screen)
        {
            if (screen == null)
                return null;
            if (_searchedIn == screen)
                return _picture;
            _searchedIn = screen;
            _picture = null;

            var slots = screen.GetComponentsInChildren<uGUI_EquipmentSlot>(true);
            var seamothSlots = slots.Where(s => s.slot != null && s.slot.StartsWith(S.UpgradeSlotPrefix, StringComparison.Ordinal)).ToList();
            if (seamothSlots.Count == 0)
            {
                Once("noslots", $"upgrade screen: no {S.UpgradeSlotPrefix} slots on the PDA's equipment screen: the Seamoth's picture stays", true);
                return null;
            }
            // the slots' own parts are never the picture: the circle (background), the empty-slot hint, the item icon
            var slotParts = new HashSet<Image>(slots.Where(s => s.background != null).Select(s => s.background));
            bool PartOfSlot(Image i) =>
                slotParts.Contains(i) || slots.Any(s => (s.hint != null && i.transform.IsChildOf(s.hint.transform)) || (s.iconRect != null && i.transform.IsChildOf(s.iconRect)));
            bool Named(Image i) => i.sprite != null && (i.sprite.name.IndexOf("seamoth", StringComparison.OrdinalIgnoreCase) >= 0
                || i.gameObject.name.IndexOf("seamoth", StringComparison.OrdinalIgnoreCase) >= 0);
            float Area(Image i) => i.rectTransform.rect.width * i.rectTransform.rect.height;
            // a picture is clearly bigger than a slot's circle
            var slotArea = seamothSlots.Where(s => s.background != null).Select(s => Area(s.background)).DefaultIfEmpty(0f).Max();

            var inSlots = seamothSlots.SelectMany(s => s.GetComponentsInChildren<Image>(true)).Distinct()
                .Where(i => i.sprite != null && !PartOfSlot(i)).ToList();
            var area = screen.inventory != null ? screen.inventory.transform : screen.transform;
            // only on the equipment screen itself (anything else on the inventory tab is too wide a net)
            var named = screen.GetComponentsInChildren<Image>(true).Where(i => Named(i) && !slotParts.Contains(i)).ToList();

            // 1. in the Seamoth's slots and named after it; 2. named after it on the equipment screen; 3. the largest
            // in the slots, clearly bigger than a slot (by size only: can be a wrong Image, hence the log names the step)
            var step = "";
            _picture = inSlots.Where(Named).OrderByDescending(Area).FirstOrDefault();
            if (_picture != null)
                step = "step 1 (in the Seamoth slots, named Seamoth)";
            if (_picture == null && (_picture = named.OrderByDescending(Area).FirstOrDefault()) != null)
                step = "step 2 (named Seamoth on the equipment screen)";
            if (_picture == null && (_picture = inSlots.Where(i => Area(i) > 1.5f * slotArea).OrderByDescending(Area).FirstOrDefault()) != null)
                step = $"step 3 (by size only: the largest Image in the Seamoth slots, over 1.5x a slot's {slotArea:0} canvas units^2; check it is the vehicle picture)";

            var seen = inSlots.Concat(named).Distinct().Take(10)
                .Select(i => $"{Geometry.Path(i.transform, area)} '{i.sprite.name}' {i.rectTransform.rect.width:0}x{i.rectTransform.rect.height:0}");
            if (_picture == null)
            {
                // what else draws there (a RawImage or a custom Graphic would not be an Image)
                var others = seamothSlots.SelectMany(s => s.GetComponentsInChildren<Graphic>(true)).Distinct().Where(g => !(g is uGUI_EquipmentSlot)).Take(12)
                    .Select(g => $"{Geometry.Path(g.transform, area)} [{g.GetType().Name}]");
                Once("nopicture", $"upgrade screen: no picture found with the {S.UpgradeSlotPrefix} slots ({seamothSlots.Count} slots, nothing named Seamoth under '{screen.name}'): the Seamoth's picture stays. "
                    + $"Images looked at: {(seen.Any() ? string.Join("; ", seen) : "none")}; graphics in the slots: {string.Join("; ", others)}", true);
            }
            else
                Once("picture", $"upgrade screen: the Seamoth's picture is {Geometry.Path(_picture.transform, area)} ('{_picture.sprite.name}', {_picture.rectTransform.rect.width:0}x{_picture.rectTransform.rect.height:0}), matched by {step}; looked at: {string.Join("; ", seen)}", step.StartsWith("step 3", StringComparison.Ordinal));
            return _picture;
        }
    }
}
#endif
