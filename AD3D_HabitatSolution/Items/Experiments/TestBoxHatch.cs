#if SN
using UnityEngine;

namespace AD3D_HabitatSolution.Experiments
{
    // The hatch's click target (GUIHand finds the IHandTarget on the collider's object or a parent). Not the game's
    // UseableDiveHatch: that one would also be live on the builder's model copy while the box is being built.
    public class TestBoxHatch : MonoBehaviour, IHandTarget
    {
        public TestBoxController Box;

        private TestBoxController GetBox()
        {
            if (Box == null)
                Box = GetComponentInParent<TestBoxController>();
            return Box;
        }

        public void OnHandHover(GUIHand hand)
        {
            var box = GetBox();
            var reticle = HandReticle.main;
            if (box == null || reticle == null)
                return;
            if (box.Constructable != null && !box.Constructable.constructed)
            {
                reticle.SetText(HandReticle.TextType.Hand, "Test box hatch (not finished)", false);
                return;
            }
            bool inside = Player.main != null && Player.main.currentSub == box.Sub;
            reticle.SetText(HandReticle.TextType.Hand, inside ? "Leave test box" : "Enter test box", false, GameInput.Button.LeftHand);
            reticle.SetText(HandReticle.TextType.HandSubscript, box.PowerLine(), false);
            reticle.SetIcon(HandReticle.IconType.Hand);
        }

        public void OnHandClick(GUIHand hand)
        {
            var box = GetBox();
            if (box != null)
                box.UseHatch(hand != null && hand.player != null ? hand.player : Player.main);
        }
    }
}
#endif
