#if SN
using AD3D_VehicleSolution.Items;
using System;
using UnityEngine;
using UnityEngine.UI;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // What the game's own pictures are, so the Dugong's can be drawn to match: the Seamoth's beacon sprite (on the
    // first Dugong spawned in a session) and the upgrade screen's Seamoth picture (the first time a Dugong's modules
    // are opened). One log line each per session, also appended to the diagnostics file; only while the "Write Dugong
    // diagnostics" option is on.
    public static class UiArtReport
    {
        private static bool _beacon, _upgrade;

        private static void Write(string line)
        {
            Plugin.Logger.LogInfo("Dugong: " + line);
            BelugaDiagnostics.Append(line);
        }

        // both read pictures back from the GPU and walk their pixels on the main thread: only with diagnostics on
        private static bool Wanted => Plugin.ModConfig != null && Plugin.ModConfig.WriteDiagnostics;

        private static string C(Color c) => $"({c.r:0.##}, {c.g:0.##}, {c.b:0.##}, {c.a:0.##})";

        private static string SpriteInfo(Sprite s) =>
            s == null ? "(none)"
                : $"'{s.name}' {s.rect.width:0}x{s.rect.height:0} px (texture '{(s.texture != null ? s.texture.name : "?")}' {(s.texture != null ? $"{s.texture.width}x{s.texture.height}" : "?")}{(s.packed ? ", packed in an atlas" : "")}), pivot {s.pivot.x:0}/{s.pivot.y:0} px, {s.pixelsPerUnit:0.#} px per unit, border {s.border}";

        // BelugaController.Start, after the diagnostics file is written
        public static void Beacon()
        {
            if (_beacon || !Wanted || !SpriteManager.hasInitialized)
                return;
            _beacon = true;
            try
            {
                var seamoth = SpriteManager.Get(SpriteManager.Group.Pings, PingManager.sCachedPingTypeStrings.Get(PingType.Seamoth));
                var hud = UnityEngine.Object.FindObjectOfType<uGUI_Pings>();   // once per session
                var hudInfo = "HUD beacon layer not found";
                if (hud != null && hud.prefabPing != null && hud.prefabPing.icon != null)
                {
                    var icon = hud.prefabPing.icon;
                    var material = icon.material;
                    hudInfo = $"HUD: icon rect {icon.rectTransform.rect.width:0}x{icon.rectTransform.rect.height:0} canvas units (the sprite is stretched to it), drawn x0.35 at the screen edge, x0.5 on screen, x1 when looked at; "
                        + $"material '{(material != null ? material.name : "?")}' shader '{(material != null && material.shader != null ? material.shader.name : "?")}' whose _Color is the beacon colour with alpha {hud.alphaMin}..{hud.alphaMax} by distance";
                }
                var colours = string.Join(" ", Array.ConvertAll(PingManager.colorOptions, c => C(c)));
                Write($"beacon art: the Seamoth's ping sprite {SpriteInfo(seamoth)}; its pixels: {TextureProbe.Read(seamoth).Sprite()}. {hudInfo}. "
                    + $"PDA beacon list: fitted into {uGUI_PingEntry.iconSize}x{uGUI_PingEntry.iconSize} keeping its aspect, tinted with the beacon colour; colours {colours}");
                if (BelugaUiArt.HasPingType)
                {
                    var ours = SpriteManager.Get(SpriteManager.Group.Pings, PingManager.sCachedPingTypeStrings.Get(BelugaUiArt.PingType));
                    Write($"beacon art: the Dugong's ping sprite {SpriteInfo(ours)}; its pixels: {TextureProbe.Read(ours).Sprite()}");
                }
                else
                    Write($"beacon art: no Assets/{S.PingIconFile}, the Dugong uses the Seamoth's beacon");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Dugong: reading the Seamoth's beacon sprite failed ({e.GetType().Name}: {e.Message})");
            }
        }

        // UpgradeScreenPicture, the first time a Dugong's modules are opened (before our sprite goes on)
        public static void UpgradePicture(Image picture, Transform screen)
        {
            if (_upgrade || !Wanted || picture == null)
                return;
            _upgrade = true;
            try
            {
                var rt = picture.rectTransform;
                var size = rt.rect.size;
                var canvas = picture.canvas;
                var pixels = "?";
                if (canvas != null)
                {
                    var corners = new Vector3[4];
                    rt.GetWorldCorners(corners);
                    var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                    var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                    var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                    pixels = $"about {Mathf.Abs(b.x - a.x):0}x{Mathf.Abs(b.y - a.y):0} screen px at {Screen.width}x{Screen.height} (canvas '{canvas.rootCanvas.name}' {canvas.rootCanvas.renderMode}, scale factor {canvas.rootCanvas.scaleFactor:0.##}; measured as the PDA opens)";
                }
                var material = picture.material;
                var own = material != null && material != picture.defaultMaterial;
                Write($"upgrade screen art: the Seamoth's picture {Geometry.Path(picture.transform, screen)}: sprite {SpriteInfo(picture.sprite)}; its pixels: {TextureProbe.Read(picture.sprite).Sprite()}; "
                    + $"Image type {picture.type}, preserveAspect {picture.preserveAspect}; rect {size.x:0}x{size.y:0} canvas units, {pixels}; colour {C(picture.color)}; "
                    + $"material '{(material != null ? material.name : "?")}' shader '{(material != null && material.shader != null ? material.shader.name : "?")}'{(own ? " (its own)" : " (the UI default)")}");
                var ours = BelugaUiArt.UpgradesPicture;
                Write(ours != null
                    ? $"upgrade screen art: the Dugong's picture {SpriteInfo(ours)}; its pixels: {TextureProbe.Read(ours).Sprite()}"
                    : $"upgrade screen art: no Assets/{S.UpgradesPictureFile}, the Seamoth's picture stays");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Dugong: reading the upgrade screen's picture failed ({e.GetType().Name}: {e.Message})");
            }
        }
    }
}
#endif
