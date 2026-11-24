using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // A piece's final size against its model as delivered, chosen by the author in game (2026-11-24): everything
    // under the root is scaled once, on the prefab, about the centre of its footprint on the floor. The component
    // stays on the piece so its controller can ask how much bigger than delivered it is.
    public class BuiltSize : MonoBehaviour
    {
        // chosen in game with the size test options
        public const float Laboratory = 1.30f;
        public const float Toilet = 1.20f;
        public const float WashBasin = 1.20f;
        public const float Shower = 1.10f;
        // Jukebox and Speaker: kept at the modelled size

        public float Factor = 1f;   // public, so it is copied with the prefab

        // how much bigger than delivered this piece's model is
        public static float Of(Component piece)
        {
            var size = piece != null ? piece.GetComponent<BuiltSize>() : null;
            return size != null ? Mathf.Max(0.01f, size.Factor) : 1f;
        }

        // On the prefab, once everything else has been set up: everything under the root takes the size.
        public static BuiltSize Add(GameObject piece, float factor)
        {
            var parts = new System.Collections.Generic.List<Transform>();
            foreach (Transform child in piece.transform)
                parts.Add(child);
            return Add(piece, factor, parts.ToArray());
        }

        // The same for chosen children only
        public static BuiltSize Add(GameObject piece, float factor, params Transform[] targets)
        {
            var size = piece.AddComponent<BuiltSize>();
            size.Factor = factor;
            foreach (var target in targets)
            {
                if (target == null)
                    continue;
                target.localScale *= factor;
                target.localPosition *= factor;
            }
            return size;
        }
    }
}
