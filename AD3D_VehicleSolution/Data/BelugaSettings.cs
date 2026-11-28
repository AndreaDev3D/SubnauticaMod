using UnityEngine;

namespace AD3D_VehicleSolution.Data
{
    // Every tuning value and name of the Dugong, in one place. The prefab and the controller read these; nothing else
    // hardcodes them. Change a value, rebuild, test.
    public static class BelugaSettings
    {
        // ------------------------------------------------------------------ identity
        public const string ClassId = "Vehicle_Dugong";            // class id and TechType name
        // The bundle's prefab and icon keep the working name the model was made under (the vehicle was renamed
        // to Dugong on 2026-11-23, before any release); so do this code's file and class names.
        public const string AssetName = "Vehicle_Beluga";
        public const string DisplayName = "Dugong";
        public const string Description =
            "A sturdy one-person utility submersible with a cargo bay. Slower than the Seamoth, dives deeper, carries more.";
        public const string HullName = "DUGONG";                    // the default vehicle name (the Seamoth's is "SEAMOTH")
        public const string HandLabel = "Enter Dugong";             // Vehicle.handLabel (also registered as a language key)
        public const float FullyEnteredTimeout = 4f;                 // seconds aboard before the playerFullyEntered safety net
        public const string BundleName = "vehiclesolution.asset";   // bundle "vehiclesolution", variant "asset"
        public const string DiagnosticsFile = "Dugong_diagnostics.txt";   // written next to the plugin DLL

        // ------------------------------------------------------------------ build
        public const string ConstructorTab = "Vehicles";            // the Mobile Vehicle Bay's tab (CraftTree.ConstructorScheme)
        public const float BuildSeconds = 10f;                       // the Seamoth's is 10; an unknown vehicle would get 3

        // ------------------------------------------------------------------ stats (relative to the cloned Seamoth)
        public const float BaseCrushDepth = 300f;                    // CrushDamage.kBaseCrushDepth (Seamoth 200); modules add on top
        public const float ForwardForceFactor = 0.85f;               // Vehicle.forwardForce
        public const float SidewardForceFactor = 1f;                 // Vehicle.sidewardForce
        public const float VerticalForceFactor = 1f;                 // Vehicle.verticalForce
        public const float BackwardForceFactor = 1f;                 // Vehicle.backwardForce
        public const float HealthFactor = 1.5f;                      // LiveMixinData.maxHealth (the data is copied first)

        // ------------------------------------------------------------------ cargo bay
        public const int StorageWidth = 4;
        public const int StorageHeight = 6;
        public const string StorageLabel = "CARGO BAY";
        public const string StorageHoverText = "Open cargo bay";
        public const float StorageClickBoxSize = 0.7f;               // the click box centred on VB_Storage (metres)
        public const float StorageLidOpenAngle = 90f;

        // ------------------------------------------------------------------ hatch
        public const float HatchOpenAngle = 100f;
        public const float HatchOpenDistance = 4f;                   // player outside and this close: the hatch opens
        public const float HatchSpeed = 4f;                          // exponential rate, 1/s

        // ------------------------------------------------------------------ thrusters and propellers
        public const float ThrusterMaxTilt = 35f;                    // degrees either way (the model allows 45)
        public const float ThrusterTiltRate = 3f;                    // exponential rate, 1/s
        public const float ThrusterTiltSign = 1f;                    // -1 if the nacelles tilt the wrong way in game
        public const float PropIdleSpeed = 90f;                      // degrees/s with a pilot aboard and no input
        public const float PropMaxSpeed = 1440f;                     // degrees/s at full thrust
        public const float PropSpinRate = 2f;                        // exponential spin-up/down rate, 1/s
        public const bool PropsCounterRotate = true;                 // the right propeller turns the other way

        // ------------------------------------------------------------------ joysticks and hands
        public const float StickMaxTilt = 15f;                       // degrees at full steering
        public const float StickTiltSign = 1f;                       // -1 if the sticks lean the wrong way
        public const float StickSpeed = 8f;                          // exponential rate, 1/s
        public const bool MoveSticksToSeamothGrip = true;            // put VB_StickL/R where the Seamoth's sticks are, relative to the pilot
        public const float MaxStickMove = 0.35f;                     // ...but never further than this; beyond it the hands go to the stick instead
        // The hand hold is where the pilot's WRIST goes; the palm lies about 7 cm ahead of it. So the hold sits that far
        // behind the stick's grip (toward the pilot) and a little above it, or the hand ends up in front of the stick
        // (seen in game on 2026-11-23: wrist on the grip, fingers past it).
        public const float HandBehindGrip = 0.07f;
        public const float HandAboveGrip = 0.015f;
        public const float GripHeightFraction = 0.7f;                // where on the stick a hand holds when it goes to the stick (0 base, 1 top)
        // With VB_HandL/R (children of the sticks) the hand plug goes to the marker instead of the computed grip.
        // The arm IK (FinalIK FullBodyBipedIK, ArmsController.Reconfigure / UpdateHandIKWeights) takes the plug's
        // position AND rotation at full weight: the hand bone is turned to the plug's axes. false keeps the Seamoth's own
        // plug rotation (a proven grip pose, fixed in vehicle space, then tilting with the stick); true uses the marker's
        // rotation x HandRotationOffset, for when the marker's axes are made to match the Seamoth plug's (logged).
        public const bool HandUseMarkerRotation = false;
        public static readonly Vector3 HandRotationOffset = Vector3.zero;   // degrees, local to the marker
        // A nudge for each hand plug, vehicle space metres (x right, y up, z forward), on top of the marker or the grip.
        // The plug is the arm IK's target for the hand BONE (the wrist), so this is where the bone lands relative to
        // VB_HandL/R (the grip centre): the modeller's values from the game's old pose (2026-11-28), the bone 6 cm behind,
        // 1.8 cm above and 1.5 cm outboard of the grip. Fixed in vehicle space at rest, then tilting with the stick.
        public static readonly Vector3 HandOffsetL = new Vector3(-0.025f, 0.022f, -0.082f);   // model pass 2 (2026-11-28): the fist closes on the grip axis
        public static readonly Vector3 HandOffsetR = new Vector3(0.025f, 0.022f, -0.082f);
        // The options' sliders "Dugong hands forward/back" / "Dugong hands up/down" (both hands, live, on top of the
        // offsets above; the elbow rises about 2.5 mm per mm the hand moves back): range +-HandSliderRange metres
        public const float HandSliderRange = 0.08f, HandSliderStep = 0.005f;
        public const float HandSliderSettle = 1f;                    // seconds a slider must rest before its value is logged

        // ------------------------------------------------------------------ upgrade bay (VB_UpgradesLid, VB_UpgradeModule1..4)
        // Handed to the Seamoth's own VehicleUpgradeConsoleInput: the lid as its flap (the game swings it as for a
        // Seamoth: open while the PDA is open from the console and while docked in a moonpool), the module objects as its
        // slot models (the game shows each while its slot holds something).
        public const float UpgradesLidOpenAngle = 128f;              // degrees (was 100; the lid is collision-checked at 128); the sign is found from the model (opens up and out)
        public static readonly Vector3 UpgradesLidAxis = Vector3.forward;   // vehicle space: the hinge runs fore and aft (Blender Y)
        public const string UpgradeSlotIdPrefix = "SeamothModule";   // VB_UpgradeModuleN shows SeamothModuleN

        // ------------------------------------------------------------------ thruster glow (VB_ThrusterGlowL/R)
        // MarmosetUBER's emission strength (Nautilus' ApplyUBERShader sets _GlowStrength and _GlowStrengthNight to the
        // glow argument, 1 here, on materials with Unity's _EMISSION), scaled per renderer through a MaterialPropertyBlock
        // merged with the sky's (mset.Sky.ApplyFast also Get/Sets the renderer's block)
        public const bool DriveThrusterGlow = true;
        public const float ThrusterGlowOff = 0f;                     // x the material's strength: no power
        public const float ThrusterGlowIdle = 0.35f;                 // powered, no thrust
        public const float ThrusterGlowFull = 1.5f;                  // full thrust
        public const float ThrusterGlowRate = 4f;                    // exponential rate, 1/s

        // ------------------------------------------------------------------ pilot's eye
        public const float DefaultEyeAboveSeat = 0.75f;              // only without VB_Eye: the eye guessed this far over VB_Seat
        // Where the game's seated camera sits relative to Vehicle.playerPosition (vehicle space; measured in game on
        // 2026-11-28: 6.3 cm up, 3 cm forward, playerFullyEntered true). The seat starts at VB_Eye minus this; the
        // in-game eye check trims what is left.
        public static readonly Vector3 EyeAboveSeatPoint = new Vector3(0f, 0.063f, 0.030f);
        public const float EyeTolerance = 0.02f;                     // metres: a smaller error is left alone
        public const float MaxEyeCorrection = 0.8f;                  // metres: a larger one is not applied (something else is wrong)
        public const float EyeSettleSeconds = 0.6f;                  // seated and still this long before measuring
        public const float EyeMaxLookAngle = 25f;                    // measure only while the pilot looks roughly ahead
        public const int EyeMaxPasses = 3;                           // measurements per boarding

        // ------------------------------------------------------------------ docking
        public const bool AlignDockPoint = true;                     // shift the model so VB_Dock sits where the Seamoth's top is
        public const float MaxDockShift = 1f;                        // metres; a larger shift is not applied

        // ------------------------------------------------------------------ what of the Seamoth stays visible
        public const bool KeepScreenEffect = true;                   // SeaMoth.screenEffectModel (speed streaks round the camera)
        public const bool MoveBubblesToProps = true;                 // SeaMoth.bubbles to behind each propeller (one stream per thruster)
        public const float BubblesBehindProp = 0.45f;                // metres behind each propeller, toward the stern
        public const bool HideWorldCanvases = true;                  // the hull name plate (SubName.hullName) and the like

        // ------------------------------------------------------------------ live dashboard (BelugaDashboard)
        // A world-space canvas laid over the cockpit screen's face (VB_Screen / VB_ScreenRight / VB_ScreenUp).
        public const float DashboardGap = 0.002f;                    // metres in front of the face (it has 4 mm free)
        public const float DashboardUnitsWide = 560f;                // the layout's canvas units across the face...
        public const float DashboardUnitsHigh = 280f;                // ...and up it (a 2:1 face; another shape stretches the layout to fit)
        public const float DashboardRange = 6f;                      // metres: player this close (or piloting) -> the display runs
        public const float DashboardUpdateInterval = 0.25f;          // seconds between refreshes (at most 4 a second)
        public const int DashboardSortingOrder = 10;                 // drawn after the canopy glass and other default-order transparents
        public const float LowPowerFraction = 0.2f;                  // under it: LOW POWER, PWR bar amber
        public const float HullDamageFraction = 0.35f;               // under it: HULL DAMAGE, HULL bar red
        public const float DepthWarnFraction = 0.9f;                 // depth over crush depth from here on: DEPTH!
        public const float DepthBarAmber = 0.8f;                     // DEPTH bar amber from here, red from DepthBarRed
        public const float DepthBarRed = 0.95f;

        // ------------------------------------------------------------------ beacon and upgrade screen (BelugaUiArt)
        // Both pictures are PNG files in the plugin's Assets folder, read at load (no asset bundle). A missing file
        // keeps the Seamoth's picture (one log line).
        public const string PingTypeName = "AD3D_DugongPing";       // the Dugong's own PingType (also its sprite's name in the Pings atlas)
        public const string PingLabel = "Dugong";                    // the beacon list's "Dugong - <name>"
        public const string PingIconFile = "Ping_Dugong.png";        // white on transparent: the game tints it with the beacon colour
        public const string UpgradesPictureFile = "Upgrades_Dugong.png";   // the picture between the four module slots
        public const string UpgradeSlotPrefix = "SeamothModule";     // the Seamoth's upgrade slots (SeamothModule1..4)
        public const float UpgradePictureScale = 1.15f;              // our picture, fitted into the Seamoth's rect, is then enlarged this much about its centre

        // ------------------------------------------------------------------ hull shine (BelugaShine)
        // The opaque hull materials (not glass, not decals: names without "cutout"/"transparent"/"glass") take the
        // Seamoth hull's _Fresnel and _SpecColor, and _SpecInt / _Shininess from the options panel's sliders "Dugong hull
        // shine" / "Dugong hull gloss" (live, the user tunes them; since 2026-11-28). The Seamoth-derived _SpecInt and
        // _Shininess below are still worked out and logged, for the record only.
        public const float HullShineMin = 0.5f, HullShineDefault = 2.4f;   // the shine slider; its maximum is MaxSpecInt
        public const float HullGlossMin = 4f, HullGlossDefault = 7.6f;     // the gloss slider; its maximum is MaxShininess
        public const float HullSliderSettle = 1f;                    // seconds a slider must rest before its value is logged
        public const bool MatchSeamothShine = true;                  // false: Nautilus' defaults (_SpecInt 1, _Shininess 4, _Fresnel 0.24)
        public const float SpecIntensityMultiplier = 1f;             // x the Seamoth's _SpecInt (reflection strength)
        public const float ShininessMultiplier = 1f;                 // x the Seamoth's _Shininess (sharpness of the highlights)
        public const float FresnelMultiplier = 1f;                   // x the Seamoth's _Fresnel (extra reflection at grazing angles)
        // How much of the difference between the two specular maps is made up in the numbers: 0 = the Seamoth's numbers
        // as they are, 1 = _SpecInt scaled by (Seamoth map RGB / ours) and _Shininess by the gloss ratio of the alphas.
        // Both maps are measured as the shader samples them (read back linear), so their sRGB flags do not matter.
        public const float SpecMapCompensation = 1f;
        public const float MaxSpecMapCompensation = 3f;              // neither ratio goes beyond this (or under 1/this)
        public const float MaxSpecInt = 4f;                          // absolute ceiling on _SpecInt: also the shine slider's maximum
        public const float MaxShininess = 8f;                        // MarmosetUBER's useful range ends about here; the gloss slider's maximum
        // Copy the specular/gloss/fresnel keywords the Seamoth has and ours lacks. Off: they are only logged
        // ("keywords only the Seamoth hull has"), to whitelist from a first run's report.
        public const bool CopySeamothSpecKeywords = false;

        // ------------------------------------------------------------------ lightmap pilot (BelugaLightmap, LightmapProbe)
        // MarmosetUBER's own lightmap (not Unity's): with UWE_LIGHTMAP on, the shader samples _Lightmap at the mesh's
        // second UV set (TEXCOORD1 = Mesh.uv2) through _Lightmap_ST, and uses only its R and G:
        //   f = lerp(_ExposureLM, 1, texel * _LightmapStrength), R scaling the sky's diffuse light, G its reflections.
        // Read from the game's compiled shader (see the docs' "Lightmap pilot"); the probe checks it on vanilla pieces.
        public const string LightmapFile = "Lightmap_Dugong.png";   // in the plugin's Assets folder; missing = nothing changes
        public const string LightmapKeyword = "UWE_LIGHTMAP";
        public const string LightmapProperty = "_Lightmap";
        public const string LightmapStrengthProperty = "_LightmapStrength";
        public const string LightmapEnableProperty = "_EnableLightmap";   // the material inspector's toggle (set to 1 too)
        public const float LightmapStrength = 1.2f;                  // vanilla (lifepod) uses 1 to 1.5; f = lerp(_ExposureLM, 1, linear texel x this)
        public const int LightmapUvChannel = 1;                      // 0 = uv, 1 = uv2 (TEXCOORD1), 2 = uv3
        public const bool LightmapLinear = false;                    // sRGB, as vanilla's (RGBA_DXT1_SRGB); the game runs in Linear colour space
        public const TextureWrapMode LightmapWrap = TextureWrapMode.Repeat;   // as vanilla's
        public const bool LightmapMipmaps = true;
        public const int LightmapAnisoLevel = 1;                     // the texture's anisoLevel (1 = what Texture2D gets by default)
        public const int LightmapProbeCount = 6;                     // vanilla materials with UWE_LIGHTMAP the probe describes
        public const float LightmapProbeRetry = 30f;                 // seconds between tries while none is loaded around the player
        public const int LightmapProbeTries = 10;

        // ------------------------------------------------------------------ the model's contract
        public const string ColliderChild = "Collider";              // child 1 of the bundle prefab
        public const string Hull = "VB_Hull";
        public const string Canopy = "VB_Canopy";
        public const string Hatch = "VB_Hatch";
        public const string ThrusterL = "VB_ThrusterL";
        public const string ThrusterR = "VB_ThrusterR";
        public const string PropL = "VB_PropL";
        public const string PropR = "VB_PropR";
        public const string StickL = "VB_StickL";
        public const string StickR = "VB_StickR";
        public const string StorageLid = "VB_StorageLid";
        public const string Eye = "VB_Eye";
        public const string Seat = "VB_Seat";
        public const string Exit = "VB_Exit";
        public const string LightL = "VB_LightL";
        public const string LightR = "VB_LightR";
        public const string Upgrades = "VB_Upgrades";
        public const string PowerCell = "VB_PowerCell";
        public const string Storage = "VB_Storage";
        public const string Dock = "VB_Dock";

        // optional: where they are missing, the Seamoth's positions are kept
        public const string ModuleStorageL = "VB_ModuleStorageL";   // storage module flap and click box, left side (-X)
        public const string ModuleStorageR = "VB_ModuleStorageR";   // the same, right side
        public const string Torpedo = "VB_Torpedo";                 // torpedo launch point, low on the bow
        public const string Screen = "VB_Screen";                   // centre of the cockpit screen's face, on the face plane
        public const string ScreenRight = "VB_ScreenRight";         // middle of the face's right edge, as the pilot sees it
        public const string ScreenUp = "VB_ScreenUp";               // middle of the face's top edge

        public static readonly string[] AllParts =
        {
            Hull, Canopy, Hatch, ThrusterL, ThrusterR, PropL, PropR, StickL, StickR, StorageLid,
            Eye, Seat, Exit, LightL, LightR, Upgrades, PowerCell, Storage, Dock,
        };

        // the screen markers are optional too: without all three (and VB_Eye) there is no live dashboard
        // added 2026-11-28: the upgrade bay, the thruster glow, the hand markers (each optional: missing = as before)
        public const string UpgradesLid = "VB_UpgradesLid";         // the hinged door over the module bay (pivot on its hinge)
        public const string UpgradeModulePrefix = "VB_UpgradeModule";   // + 1..4: the module model shown in socket N while SeamothModuleN holds a module
        public const string ThrusterGlowL = "VB_ThrusterGlowL";     // the glowing faces of each thruster, children of VB_ThrusterL/R
        public const string ThrusterGlowR = "VB_ThrusterGlowR";
        public const string HandL = "VB_HandL";                     // centre of each grip where the palm closes, children of VB_StickL/R
        public const string HandR = "VB_HandR";

        public static readonly string[] OptionalParts =
        {
            ModuleStorageL, ModuleStorageR, Torpedo, Screen, ScreenRight, ScreenUp,
            UpgradesLid, UpgradeModulePrefix + "1", UpgradeModulePrefix + "2", UpgradeModulePrefix + "3", UpgradeModulePrefix + "4",
            ThrusterGlowL, ThrusterGlowR, HandL, HandR,
        };
    }
}
