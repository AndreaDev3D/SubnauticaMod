#if SN
using System.Collections.Generic;
using UnityEngine;
using S = AD3D_VehicleSolution.Data.BelugaSettings;

namespace AD3D_VehicleSolution.Runtime
{
    // The glowing faces of a thruster (VB_ThrusterGlowL/R): their emission follows the throttle. MarmosetUBER's
    // emission strength is _GlowStrength by day and _GlowStrengthNight by night (Nautilus' ApplyUBERShader sets both to
    // the glow argument on materials that had Unity's _EMISSION, with MARMO_EMISSION on). They are scaled per renderer
    // through a MaterialPropertyBlock: read, changed, written back, the way mset.Sky.ApplyFast writes the sky's values
    // into the same block, so neither wipes the other. Renderers whose material has no MARMO_EMISSION are left alone.
    public class ThrusterGlow
    {
        private const string Glow = "_GlowStrength", GlowNight = "_GlowStrengthNight";

        private readonly Renderer[] _renderers;
        private readonly float[] _day, _night;
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private float _level = -1f;

        private ThrusterGlow(Renderer[] renderers, float[] day, float[] night)
        {
            _renderers = renderers;
            _day = day;
            _night = night;
        }

        // null (with why in note) when the part is missing or nothing under it glows
        public static ThrusterGlow Make(Transform model, string name, out string note)
        {
            var part = model != null ? Geometry.FindPart(model, name) : null;
            if (part == null)
            {
                note = $"no {name}: no thruster glow on that side";
                return null;
            }
            var renderers = new List<Renderer>();
            var day = new List<float>();
            var night = new List<float>();
            var skipped = new List<string>();
            foreach (var r in part.GetComponentsInChildren<Renderer>(true))
            {
                Material glowing = null;
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.IsKeywordEnabled("MARMO_EMISSION") && m.HasProperty(Glow))
                    {
                        glowing = m;
                        break;
                    }
                if (glowing == null)
                {
                    skipped.Add(r.name);
                    continue;
                }
                renderers.Add(r);
                day.Add(glowing.GetFloat(Glow));
                night.Add(glowing.HasProperty(GlowNight) ? glowing.GetFloat(GlowNight) : glowing.GetFloat(Glow));
            }
            if (renderers.Count == 0)
            {
                note = $"{name}: no renderer with an emissive material (MARMO_EMISSION){(skipped.Count > 0 ? $" among {string.Join(", ", skipped)}" : "")}: the glow stays as the material has it (is _EMISSION on in the bundle's material?)";
                return null;
            }
            note = $"{name}: {renderers.Count} glowing renderer(s), material _GlowStrength {day[0]:0.##} / night {night[0]:0.##}; driven x{S.ThrusterGlowOff} unpowered, x{S.ThrusterGlowIdle} idle, x{S.ThrusterGlowFull} full thrust"
                + (skipped.Count > 0 ? $"; not emissive, left alone: {string.Join(", ", skipped)}" : "");
            return new ThrusterGlow(renderers.ToArray(), day.ToArray(), night.ToArray());
        }

        // target: the factor on the material's strength
        public void Update(float target, float dt)
        {
            var next = _level < 0f ? target : Mathf.Lerp(_level, target, 1f - Mathf.Exp(-S.ThrusterGlowRate * dt));
            if (Mathf.Abs(target - next) < 0.01f)
                next = target;   // settle, so a steady throttle writes nothing
            if (_level >= 0f && Mathf.Abs(next - _level) < 0.0005f)
                return;
            _level = next;
            for (var i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null)
                    continue;
                r.GetPropertyBlock(_block);
                _block.SetFloat(Glow, _day[i] * _level);
                _block.SetFloat(GlowNight, _night[i] * _level);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
#endif
