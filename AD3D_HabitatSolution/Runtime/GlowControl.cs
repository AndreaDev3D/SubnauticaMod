using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Scales the glow of one placed item's own material copies: 0 = dark (no power), 1 = as authored.
    // Decal materials (screens, hob rings, oven glow) can be driven apart from the rest (light strips, indicator dots).
    public class GlowControl
    {
        private struct Entry
        {
            public Material Material;
            public float Day;
            public float Night;
            public bool Decal;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private float _body = 1f;
        private float _decals = 1f;

        public GlowControl(GameObject model)
        {
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.materials)   // this item's own copies
                {
                    if (material == null || !material.HasProperty(ShaderPropertyID._GlowStrength))
                        continue;
                    _entries.Add(new Entry
                    {
                        Material = material,
                        Day = material.GetFloat(ShaderPropertyID._GlowStrength),
                        Night = material.HasProperty(ShaderPropertyID._GlowStrengthNight)
                            ? material.GetFloat(ShaderPropertyID._GlowStrengthNight) : 0f,
                        Decal = material.name.ToLowerInvariant().Contains("decal"),
                    });
                }
            }
        }

        public void Set(float factor) => Set(factor, factor);

        public void Set(float body, float decals)
        {
            if (Mathf.Approximately(body, _body) && Mathf.Approximately(decals, _decals))
                return;
            _body = body;
            _decals = decals;
            foreach (var entry in _entries)
            {
                if (entry.Material == null)
                    continue;
                var factor = entry.Decal ? decals : body;
                entry.Material.SetFloat(ShaderPropertyID._GlowStrength, entry.Day * factor);
                if (entry.Material.HasProperty(ShaderPropertyID._GlowStrengthNight))
                    entry.Material.SetFloat(ShaderPropertyID._GlowStrengthNight, entry.Night * factor);
            }
        }
    }
}
