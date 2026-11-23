#if SN
using AD3D_VehicleSolution.Data;
using HarmonyLib;
using Nautilus.Utility;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // The cockpit screen, live: a world-space uGUI canvas laid 2 mm in front of the screen's face (found from the
    // VB_Screen / VB_ScreenRight / VB_ScreenUp empties, never from import axes), with its own opaque ground over the
    // printed decal. Name and status on top, depth and speed on the left, PWR / HULL / DEPTH bars on the right; "NO POWER"
    // alone when the vehicle has no energy.
    //
    // Built at run time on each Dugong (BelugaController.Start adds this component; the canvas is made the first time
    // it is needed), never on the prefab. It runs only while the player pilots this Dugong or is within DashboardRange;
    // otherwise the canvas object is inactive. Refreshed at most every DashboardUpdateInterval.
    //
    // Fail safe: a missing marker, no font, or an exception while building or refreshing logs one line, removes what was
    // built and leaves the printed screen showing. The "Live dashboard" option switches it off (the canvas is hidden).
    public class BelugaDashboard : MonoBehaviour
    {
        private static readonly Color Ground = new Color32(0x1E, 0x35, 0x50, 0xFF);
        private static readonly Color GroundDark = new Color32(0x08, 0x0E, 0x16, 0xFF);
        private static readonly Color Cyan = new Color32(0x7D, 0xF3, 0xFF, 0xFF);
        private static readonly Color CyanDim = new Color32(0x7D, 0xF3, 0xFF, 0xB0);
        private static readonly Color Track = new Color32(0x7D, 0xF3, 0xFF, 0x30);
        private static readonly Color Amber = new Color32(0xFF, 0xB0, 0x20, 0xFF);
        private static readonly Color Red = new Color32(0xFF, 0x48, 0x38, 0xFF);
        private static readonly Color NoPowerText = new Color32(0xFF, 0x48, 0x38, 0x90);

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

        // Vehicle.energyInterface is private; its sources tell whether a power cell is in. Null after a game update.
        private static readonly AccessTools.FieldRef<Vehicle, EnergyInterface> EnergyRef = MakeEnergyRef();

        private static AccessTools.FieldRef<Vehicle, EnergyInterface> MakeEnergyRef()
        {
            try
            {
                return AccessTools.FieldRefAccess<Vehicle, EnergyInterface>("energyInterface");
            }
            catch (Exception)
            {
                return null;
            }
        }

        public BelugaController beluga;

        private SeaMoth _seamoth;
        private Transform _screen, _right, _up, _eye;
        private bool _failed, _built;
        private float _next;

        private GameObject _display, _content;
        private Image _ground;
        private Image[] _frame;
        private TextMeshProUGUI _name, _status, _depth, _speed, _noPower;
        private readonly Bar[] _bars = new Bar[3];

        private class Bar
        {
            public TextMeshProUGUI Value, Label;
            public RectTransform Fill;
            public Image FillImage;
            public float Height;
        }

        public static void Attach(BelugaController controller)
        {
            var dashboard = controller.gameObject.AddComponent<BelugaDashboard>();
            dashboard.beluga = controller;
        }

        private void Start()
        {
            _seamoth = beluga != null ? beluga.seamoth : null;
            var model = beluga != null ? beluga.model : null;
            if (_seamoth == null || model == null)
            {
                Stop("nodashvehicle", "live dashboard: no SeaMoth or model on this Dugong; the printed screen stays");
                return;
            }
            _screen = Geometry.FindPart(model, S.Screen);
            _right = Geometry.FindPart(model, S.ScreenRight);
            _up = Geometry.FindPart(model, S.ScreenUp);
            _eye = beluga.eye;
            var missing = new List<string>();
            if (_screen == null) missing.Add(S.Screen);
            if (_right == null) missing.Add(S.ScreenRight);
            if (_up == null) missing.Add(S.ScreenUp);
            if (_eye == null) missing.Add(S.Eye);
            if (missing.Count > 0)
                Stop("nodashmarkers", $"live dashboard: missing {string.Join(", ", missing)}; the printed screen stays");
        }

        private void Stop(string key, string line)
        {
            Once(key, line, true);
            _failed = true;
            if (_display != null)
                Destroy(_display);
            _display = null;
            enabled = false;
        }

        private void Fail(string what, Exception e)
        {
            Stop("dashfail " + what, $"live dashboard: {what} failed, removed; the printed screen stays. {e.GetType().Name}: {e.Message}");
            Plugin.Logger.LogDebug(e.ToString());
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            if (_failed)
                return;
            try
            {
                if (!Wanted())
                {
                    if (_display != null && _display.activeSelf)
                        _display.SetActive(false);
                    return;
                }
                if (_display == null && !Build())
                    return;
                if (!_display.activeSelf)
                {
                    _display.SetActive(true);
                    _next = 0f;
                }
                if (Time.time < _next)
                    return;
                _next = Time.time + S.DashboardUpdateInterval;
                Refresh();
            }
            catch (Exception e)
            {
                Fail(_built ? "refreshing" : "building", e);
            }
        }

        // the option is on, the vehicle is built, and the player pilots it or is near the screen
        private bool Wanted()
        {
            if (Plugin.ModConfig != null && !Plugin.ModConfig.LiveDashboard)
                return false;
            var player = Player.main;
            if (player == null || _seamoth == null)
                return false;
            if (_seamoth.vfxConstructing != null && !_seamoth.vfxConstructing.IsConstructed())
                return false;
            if (_seamoth.GetPilotingMode())
                return true;
            return (player.transform.position - _screen.position).sqrMagnitude < S.DashboardRange * S.DashboardRange;
        }

        private void Refresh()
        {
            var powered = _seamoth.IsPowered();
            _content.SetActive(powered);
            _noPower.gameObject.SetActive(!powered);
            _ground.color = powered ? Ground : GroundDark;
            foreach (var f in _frame)
                f.color = powered ? Cyan : Track;
            if (!powered)
                return;

            _seamoth.GetHUDValues(out var health, out var power);   // LiveMixin health fraction; charge / capacity
            _seamoth.GetDepth(out var depth, out var crushDepth);    // what the game's depth HUD shows
            var depthShare = crushDepth > 0 ? depth / (float)crushDepth : 0f;
            var hasCell = HasCell();
            var body = _seamoth.useRigidbody;
            var speed = body != null ? body.velocity.magnitude : 0f;

            var name = _seamoth.GetName();
            SetText(_name, string.IsNullOrEmpty(name) ? S.HullName : name);

            // the worst state wins
            if (depthShare >= S.DepthWarnFraction)
                SetText(_status, "DEPTH!", Red);
            else if (health < S.HullDamageFraction)
                SetText(_status, "HULL DAMAGE", Red);
            else if (hasCell && power < S.LowPowerFraction)
                SetText(_status, "LOW POWER", Amber);
            else
                SetText(_status, "OK", Cyan);

            SetText(_depth, $"{depth} / {crushDepth} m");
            SetText(_speed, $"{speed:0.0} m/s");

            if (hasCell)
                SetBar(_bars[0], power, Percent(power), power < S.LowPowerFraction ? Amber : Cyan);
            else
                SetBar(_bars[0], 0f, "NO CELL", Amber);
            SetBar(_bars[1], health, Percent(health), health < S.HullDamageFraction ? Red : Cyan);
            SetBar(_bars[2], depthShare, Percent(depthShare), depthShare >= S.DepthBarRed ? Red : depthShare >= S.DepthBarAmber ? Amber : Cyan);
        }

        private static string Percent(float share) => $"{Mathf.CeilToInt(Mathf.Max(0f, share) * 100f)}%";

        // a power cell in any of the vehicle's energy sources (unknown -> true, so the percentage shows)
        private bool HasCell()
        {
            var energy = EnergyRef != null ? EnergyRef(_seamoth) : null;
            var sources = energy != null && energy.sources != null && energy.sources.Length > 0
                ? energy.sources
                : _seamoth.GetComponents<EnergyMixin>();
            if (sources == null || sources.Length == 0)
                return true;
            foreach (var source in sources)
                if (source != null && source.GetBattery() != null)
                    return true;
            return false;
        }

        private static void SetText(TextMeshProUGUI t, string text, Color? color = null)
        {
            if (t.text != text)
                t.text = text;
            if (color.HasValue && t.color != color.Value)
                t.color = color.Value;
        }

        private static void SetBar(Bar bar, float share, string text, Color color)
        {
            SetText(bar.Value, text, color);
            var h = Mathf.Clamp01(share) * bar.Height;
            if (!Mathf.Approximately(bar.Fill.sizeDelta.y, h))
                bar.Fill.sizeDelta = new Vector2(bar.Fill.sizeDelta.x, h);
            if (bar.FillImage.color != color)
                bar.FillImage.color = color;
        }

        // ------------------------------------------------------------------ building

        private bool Build()
        {
            // the face, from the three empties: right and up from the centre; the normal is the side facing VB_Eye
            var centre = _screen.position;
            var right = _right.position - centre;
            var up = _up.position - centre;
            var normal = Vector3.Cross(right, up);
            if (right.magnitude < 0.01f || up.magnitude < 0.01f || normal.magnitude < 1e-5f)
            {
                Stop("dashface", $"live dashboard: VB_ScreenRight / VB_ScreenUp give no usable face (half width {right.magnitude:0.000} m, half height {up.magnitude:0.000} m); the printed screen stays");
                return false;
            }
            normal.Normalize();
            if (Vector3.Dot(normal, _eye.position - centre) < 0f)
                normal = -normal;
            var upOnFace = Vector3.ProjectOnPlane(up, normal);
            var view = -normal;                                     // the pilot looks along this
            var pilotRight = Vector3.Cross(upOnFace, view).normalized;
            if (Vector3.Dot(pilotRight, right) < 0f)
                Once("dashmirror", "live dashboard: VB_ScreenRight is on the pilot's left of VB_Screen; the text is laid out for the pilot's view anyway (check the markers)", true);
            var skew = Vector3.Angle(right, upOnFace);
            if (Mathf.Abs(skew - 90f) > 10f)
                Once("dashskew", $"live dashboard: the screen's right and up edges are {skew:0} degrees apart, not 90 (check VB_ScreenRight / VB_ScreenUp)", true);
            var width = 2f * Vector3.Dot(right, pilotRight);
            if (width < 0.02f)
                width = 2f * right.magnitude;
            var height = 2f * upOnFace.magnitude;

            var font = FindFont(out var fontFrom);
            if (font == null)
            {
                Stop("dashfont", "live dashboard: no TextMeshPro font found (hull name plate, Nautilus FontUtils); the printed screen stays");
                return false;
            }
            var template = TemplateCanvas();
            var layer = template != null ? template.gameObject.layer : gameObject.layer;

            // the canvas, under the vehicle root, posed in world space
            var go = new GameObject("DugongDashboard", typeof(RectTransform));
            _display = go;
            go.SetActive(false);
            go.layer = layer;
            go.transform.SetParent(transform, false);
            var rt = (RectTransform)go.transform;
            rt.position = centre + normal * S.DashboardGap;
            rt.rotation = Quaternion.LookRotation(view, upOnFace);
            rt.sizeDelta = new Vector2(S.DashboardUnitsWide, S.DashboardUnitsHigh);
            rt.pivot = new Vector2(0.5f, 0.5f);
            var lossy = transform.lossyScale;
            rt.localScale = new Vector3(width / S.DashboardUnitsWide / lossy.x, height / S.DashboardUnitsHigh / lossy.y, 1f / lossy.z);

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            if (template != null)
                canvas.sortingLayerID = template.sortingLayerID;
            canvas.sortingOrder = (template != null ? template.sortingOrder : 0) + S.DashboardSortingOrder;

            BuildContent(rt, font, layer);
            _built = true;

            Once("dashbuilt", $"live dashboard built: face {width:0.000} x {height:0.000} m at {Geometry.V(transform.InverseTransformPoint(centre))} (vehicle space), facing {Geometry.V(transform.InverseTransformDirection(normal))}, font '{font.name}' from {fontFrom}, layer '{LayerMask.LayerToName(layer)}' ({layer}) and sorting layer '{SortingLayer.IDToName(canvas.sortingLayerID)}' order {canvas.sortingOrder} (template: {(template != null ? Geometry.Path(template.transform, transform) : "none")})");
            return true;
        }

        // The game's own in-world text: the Seamoth's hull name plate (SubName.hullName, a TextMeshProUGUI on a
        // world-space canvas, switched off on the Dugong but still there). Then Nautilus' copies of the game's fonts.
        private TMP_FontAsset FindFont(out string from)
        {
            var hullName = _seamoth.subName != null ? _seamoth.subName.hullName : null;
            if (hullName != null && hullName.font != null)
            {
                from = "the hull name plate";
                return hullName.font;
            }
            if (FontUtils.Aller_W_Bd != null)
            {
                from = "Nautilus FontUtils.Aller_W_Bd";
                return FontUtils.Aller_W_Bd;
            }
            if (FontUtils.Aller_Rg != null)
            {
                from = "Nautilus FontUtils.Aller_Rg";
                return FontUtils.Aller_Rg;
            }
            from = "nowhere";
            return null;
        }

        // the hull name plate's canvas: the layer and sorting the game uses for text on this vehicle in the world
        private Canvas TemplateCanvas()
        {
            var hullName = _seamoth.subName != null ? _seamoth.subName.hullName : null;
            if (hullName == null)
                return null;
            var canvases = hullName.GetComponentsInParent<Canvas>(true);
            foreach (var c in canvases)
                if (c.renderMode == RenderMode.WorldSpace)
                    return c;
            return canvases.Length > 0 ? canvases[0] : null;
        }

        // Layout in canvas units, 560 x 280, origin top left, y down
        private void BuildContent(RectTransform canvas, TMP_FontAsset font, int layer)
        {
            const float W = S.DashboardUnitsWide, H = S.DashboardUnitsHigh;

            _ground = MakeImage(canvas, "Ground", 0, 0, W, H, Ground, layer);
            _frame = new[]
            {
                MakeImage(canvas, "FrameTop", 0, 0, W, 3, Cyan, layer),
                MakeImage(canvas, "FrameBottom", 0, H - 3, W, 3, Cyan, layer),
                MakeImage(canvas, "FrameLeft", 0, 0, 3, H, Cyan, layer),
                MakeImage(canvas, "FrameRight", W - 3, 0, 3, H, Cyan, layer),
            };

            _content = MakeRect(canvas, "Content", 0, 0, W, H, layer).gameObject;
            var c = (RectTransform)_content.transform;

            _name = MakeText(c, "Name", 16, 10, 330, 40, font, 30, TextAlignmentOptions.MidlineLeft, Cyan, layer);
            _status = MakeText(c, "Status", 350, 10, 194, 40, font, 28, TextAlignmentOptions.MidlineRight, Cyan, layer, 18);
            MakeImage(c, "Divider", 12, 56, W - 24, 2, CyanDim, layer);

            MakeText(c, "DepthLabel", 16, 64, 290, 26, font, 22, TextAlignmentOptions.MidlineLeft, CyanDim, layer).text = "DEPTH";
            _depth = MakeText(c, "Depth", 16, 90, 290, 60, font, 50, TextAlignmentOptions.MidlineLeft, Cyan, layer, 28);
            MakeText(c, "SpeedLabel", 16, 156, 290, 26, font, 22, TextAlignmentOptions.MidlineLeft, CyanDim, layer).text = "SPEED";
            _speed = MakeText(c, "Speed", 16, 182, 290, 60, font, 50, TextAlignmentOptions.MidlineLeft, Cyan, layer, 28);

            MakeImage(c, "Separator", 312, 66, 2, 194, CyanDim, layer);

            string[] labels = { "PWR", "HULL", "DEPTH" };
            for (var i = 0; i < 3; i++)
            {
                var x = 324f + i * 74f;
                var bar = new Bar
                {
                    Value = MakeText(c, labels[i] + "Value", x - 2, 64, 74, 30, font, 26, TextAlignmentOptions.Midline, Cyan, layer, 14),
                    Label = MakeText(c, labels[i] + "Label", x - 2, 228, 74, 30, font, 22, TextAlignmentOptions.Midline, CyanDim, layer),
                };
                bar.Label.text = labels[i];
                var track = MakeImage(c, labels[i] + "Track", x + 17, 98, 36, 126, Track, layer);
                bar.FillImage = MakeImage((RectTransform)track.transform, "Fill", 0, 0, 36, 0, Cyan, layer);
                bar.Fill = (RectTransform)bar.FillImage.transform;
                // anchored to the track's bottom, growing up
                bar.Fill.anchorMin = new Vector2(0f, 0f);
                bar.Fill.anchorMax = new Vector2(1f, 0f);
                bar.Fill.pivot = new Vector2(0.5f, 0f);
                bar.Fill.anchoredPosition = new Vector2(0f, 3f);
                bar.Fill.sizeDelta = new Vector2(-6f, 0f);
                bar.Height = 126f - 6f;
                _bars[i] = bar;
            }

            _noPower = MakeText(canvas, "NoPower", 0, 0, W, H, font, 40, TextAlignmentOptions.Midline, NoPowerText, layer);
            _noPower.text = "NO POWER";
            _noPower.gameObject.SetActive(false);
        }

        private static RectTransform MakeRect(RectTransform parent, string name, float x, float y, float w, float h, int layer)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private static Image MakeImage(RectTransform parent, string name, float x, float y, float w, float h, Color color, int layer)
        {
            var image = MakeRect(parent, name, x, y, w, h, layer).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI MakeText(RectTransform parent, string name, float x, float y, float w, float h, TMP_FontAsset font,
            float size, TextAlignmentOptions alignment, Color color, int layer, float minSize = 0f)
        {
            var text = MakeRect(parent, name, x, y, w, h, layer).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            if (minSize > 0f)
            {
                text.enableAutoSizing = true;
                text.fontSizeMax = size;
                text.fontSizeMin = minSize;
            }
            text.alignment = alignment;
            text.color = color;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.richText = false;
            text.raycastTarget = false;
            text.text = "";
            return text;
        }
    }
}
#endif
