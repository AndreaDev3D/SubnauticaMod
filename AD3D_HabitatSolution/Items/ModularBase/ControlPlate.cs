#if SN
using UnityEngine;

namespace AD3D_HabitatSolution.ModularBase
{
    // The module's status plate (one inside on a corner post, two outside). It is one of the few colliders under the
    // module, so it is what the Habitat Builder aims at to take the module down (BuilderTool deconstructs the
    // Constructable above what it aims at). With the hand: hover shows the habitat's state, a click writes the report.
    public class ControlPlate : MonoBehaviour, IHandTarget
    {
        public ModuleController Module;

        public void OnHandHover(GUIHand hand)
        {
            if (Module == null)
                return;
            var reticle = HandReticle.main;
            if (reticle == null)
                return;
            string title;
            if (!Module.IsFinished)
                title = $"Habitat Module {Module.Id} (not finished)";
            else if (Module.Habitat == null)
                title = $"Habitat Module {Module.Id}";
            else
                title = $"Habitat Module {Module.Id}, {Module.Habitat.Name}: {Module.Habitat.Modules.Count} module(s), {Module.Habitat.FinishedDoors()} Bubble Door(s)";
            reticle.SetText(HandReticle.TextType.Hand, title, false, GameInput.Button.LeftHand);
            reticle.SetText(HandReticle.TextType.HandSubscript, Module.PowerLine() + ". Click: write a report to the log", false);
            reticle.SetIcon(HandReticle.IconType.Info, 1f);
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Module == null)
                return;
            HabitatDiagnostics.Report($"control plate '{name}' of module {Module.Id} clicked");
            ErrorMessage.AddMessage("Habitat report written to the log ([ModularBase])");
        }
    }
}
#endif
