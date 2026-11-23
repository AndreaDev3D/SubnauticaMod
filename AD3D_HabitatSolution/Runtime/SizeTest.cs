using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // Temporary: scales a piece's model and colliders by a "size % (test)" option, about the centre of its footprint
    // on the floor, so the author can choose the final size in game. It goes once the size is built into the model.
    public class SizeTest : MonoBehaviour
    {
        public string Option;          // which option: "Jukebox", "Speaker", "Laboratory", "Toilet", "WashBasin", "Shower"
        public Transform[] Targets;    // what is scaled; public, so the references are copied with the prefab
        public string MoveOnlyPrefix;  // optional: targets whose name starts with this move with the piece but keep their own scale
        public Vector3[] BaseScales;
        public Vector3[] BasePositions;
        public Transform Lift;         // optional: something that must rise with the piece (where the player sits)
        public float LiftPerScale;     // metres it rises per 100% of extra size
        public Vector3 LiftShift;      // or, in any direction: how far it moves per 100% of extra size, in its parent's space
        public Vector3 LiftBase;

        private float _applied = -1f;

        // called once on the prefab, before any scaling
        public void Capture(params Transform[] targets)
        {
            Targets = targets;
            BaseScales = new Vector3[targets.Length];
            BasePositions = new Vector3[targets.Length];
            for (var i = 0; i < targets.Length; i++)
            {
                BaseScales[i] = targets[i].localScale;
                BasePositions[i] = targets[i].localPosition;
            }
            if (Lift != null)
                LiftBase = Lift.localPosition;
        }

        private float Factor()
        {
            if (Plugin.ModConfig == null)
                return 1f;
            var percent = Option == "Jukebox" ? Plugin.ModConfig.JukeboxScalePercent
                : Option == "Speaker" ? Plugin.ModConfig.SpeakerScalePercent
                : Option == "Laboratory" ? Plugin.ModConfig.LaboratoryScalePercent
#if SN
                : Option == "Toilet" ? Plugin.ModConfig.ToiletScalePercent
#endif
                : Option == "WashBasin" ? Plugin.ModConfig.WashBasinScalePercent
                : Option == "Shower" ? Plugin.ModConfig.ShowerScalePercent
                : 100;
            return Mathf.Clamp(percent, 50, 200) / 100f;
        }

        public void Apply()
        {
            if (Targets == null || BaseScales == null)
                return;
            var factor = Factor();
            if (Mathf.Approximately(factor, _applied))
                return;
            for (var i = 0; i < Targets.Length; i++)
            {
                if (Targets[i] == null)
                    continue;
                if (string.IsNullOrEmpty(MoveOnlyPrefix) || !Targets[i].name.StartsWith(MoveOnlyPrefix))
                    Targets[i].localScale = BaseScales[i] * factor;
                Targets[i].localPosition = BasePositions[i] * factor;
            }
            if (Lift != null)
                Lift.localPosition = LiftBase + (Vector3.up * LiftPerScale + LiftShift) * (factor - 1f);
            _applied = factor;
        }

        private void Update() => Apply();

        // On the prefab, once everything else has been set up: everything under the root follows the option.
        public static void Add(GameObject machine, string option, string moveOnlyPrefix = null)
        {
            var size = machine.AddComponent<SizeTest>();
            size.Option = option;
            size.MoveOnlyPrefix = moveOnlyPrefix;
            var parts = new System.Collections.Generic.List<Transform>();
            foreach (Transform child in machine.transform)
                parts.Add(child);
            size.Capture(parts.ToArray());
            size.Apply();
        }
    }
}
