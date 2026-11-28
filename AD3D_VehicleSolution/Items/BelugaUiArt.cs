#if SN
using AD3D_VehicleSolution.Data;
using Nautilus.Handlers;
using System;
using System.IO;
using UnityEngine;

namespace AD3D_VehicleSolution.Items
{
    // The Dugong's own 2D art, read from PNG files in the plugin's Assets folder at load (no asset bundle, like the
    // Habitat Builder's tab icon):
    //  - Ping_Dugong.png: the icon of its own PingType, so the HUD beacon and the PDA's beacon list show the Dugong's
    //    glyph and "Dugong - <name>". Without the file no PingType is added and the Dugong keeps the Seamoth's.
    //  - Upgrades_Dugong.png: the picture between the four module slots (Runtime\UpgradeScreenPicture swaps it in).
    //
    // How the game uses a PingType (decompiled PingManager, uGUI_Pings, uGUI_PingEntry): the HUD and the list look up
    // SpriteManager.Get(Group.Pings, sCachedPingTypeStrings.Get(type)) and the list's label is
    // Language.Get(sCachedPingTypeTranslationStrings.Get(type)) + " - " + name. Nautilus' WithIcon puts the sprite in
    // the Pings group under the entry's name and adds both strings when they are missing. Nothing else in the game
    // keys on PingType.Seamoth (searched the whole decompiled Assembly-CSharp). PingInstance.pingType is not saved
    // (its proto members are the version, visible, colorIndex and the id), so a loaded Dugong takes the type from the
    // prefab and keeps the player's colour and visibility.
    public static class BelugaUiArt
    {
        public static bool HasPingType { get; private set; }
        public static PingType PingType { get; private set; } = PingType.Seamoth;
        public static Sprite UpgradesPicture { get; private set; }

        private static void Log(string line) => Plugin.Logger.LogInfo("Dugong: " + line);
        private static void Warn(string line) => Plugin.Logger.LogWarning("Dugong: " + line);

        // Plugin, after the Dugong is registered. Never throws: a failure keeps the Seamoth's pictures.
        public static void Load()
        {
            try
            {
                RegisterPingType();
            }
            catch (Exception e)
            {
                HasPingType = false;
                PingType = PingType.Seamoth;
                Warn($"the Dugong's beacon type could not be registered, it keeps the Seamoth's ({e.GetType().Name}: {e.Message})");
            }
            try
            {
                UpgradesPicture = LoadSprite(BelugaSettings.UpgradesPictureFile, "the upgrade screen keeps the Seamoth's picture", false);
                if (UpgradesPicture != null)
                    Log($"upgrade screen picture from Assets/{BelugaSettings.UpgradesPictureFile}, {UpgradesPicture.texture.width}x{UpgradesPicture.texture.height} px");
            }
            catch (Exception e)
            {
                UpgradesPicture = null;
                Warn($"Assets/{BelugaSettings.UpgradesPictureFile} could not be read, the upgrade screen keeps the Seamoth's picture ({e.GetType().Name}: {e.Message})");
            }
        }

        private static void RegisterPingType()
        {
            var sprite = LoadSprite(BelugaSettings.PingIconFile, "the beacon keeps the Seamoth's icon and \"Seamoth - <name>\"");
            if (sprite == null)
                return;
            var builder = EnumHandler.AddEntry<PingType>(BelugaSettings.PingTypeName);
            if (builder == null)
            {
                Warn($"the beacon type name '{BelugaSettings.PingTypeName}' is already taken: the Dugong keeps the Seamoth's beacon");
                return;
            }
            builder.WithIcon(sprite);
            var type = builder.Value;
            // the list's label key: the entry's name as Nautilus adds it (or "Ping" + name had the game's cache seen the
            // value first); whatever it is, that key gets the line
            var key = PingManager.sCachedPingTypeTranslationStrings.Get(type);
            if (string.IsNullOrEmpty(key))
            {
                Warn($"the beacon type {type} has no label key: the Dugong keeps the Seamoth's beacon");
                return;
            }
            LanguageHandler.SetLanguageLine(key, BelugaSettings.PingLabel);
            PingType = type;
            HasPingType = true;
            Log($"beacon type {type} ({(int)type}) registered: icon Assets/{BelugaSettings.PingIconFile} {sprite.texture.width}x{sprite.texture.height} px "
                + $"as sprite '{PingManager.sCachedPingTypeStrings.Get(type)}', list label '{key}' = \"{BelugaSettings.PingLabel}\"");
        }

        // A PNG from the plugin's Assets folder as a sprite (pivot in the middle, clamped, with mipmaps so it stays clean
        // when drawn smaller). Null, with one log line, when the file is not there. keepReadable false drops the CPU copy
        // of the pixels after the upload (the diagnostics read through the GPU); the beacon icon keeps its small copy, in
        // case anything hands it to code that reads pixels.
        private static Sprite LoadSprite(string fileName, string otherwise, bool keepReadable = true)
        {
            var file = Path.Combine(Plugin.PluginFolder, "Assets", fileName);
            if (!File.Exists(file))
            {
                Log($"Assets/{fileName} is not there yet: {otherwise}");
                return null;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(file)))
            {
                UnityEngine.Object.Destroy(texture);
                Warn($"Assets/{fileName} is not a readable image: {otherwise}");
                return null;
            }
            texture.name = Path.GetFileNameWithoutExtension(fileName);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            if (!keepReadable)
                texture.Apply(true, true);
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            return sprite;
        }
    }
}
#endif
