using AD3D_HabitatSolution.Runtime;
using UnityEngine;

namespace AD3D_HabitatSolution.Items.Furniture
{
    // What makes the Jukebox and the Speaker work. The Jukebox: its controller and a click area on each of its four
    // buttons (previous, play / pause, next, volume). The Speaker: its controller, and its body shows on hover what
    // it repeats. (The game has its own class called Jukebox in Below Zero; this one is separate.)
    public static class JukeboxStation
    {
        // where a player's eyes are when standing in front of the piece, for placing the click areas
        public const float EyeHeight = 1.6f;
        public const float StandOff = 1f;

        public static readonly string[] ButtonLabels = { "previous", "play / pause", "next", "volume" };

        public static void ConfigureJukebox(GameObject machine)
        {
            var controller = machine.AddComponent<JukeboxController>();
            controller.ButtonOutward = new Vector3[ButtonLabels.Length];

            // The buttons sit on a sloped deck: each click area lies on its button's face, across the button's own
            // outward direction measured from the model (ClickBox.MakeOnFace), and that is also the way it goes in
            // when pressed.
            for (var i = 0; i < ButtonLabels.Length; i++)
            {
                var name = $"{controller.ButtonPrefix}{i + 1}";
                var part = FindModelPart(machine, name);
                if (part == null)
                {
                    Plugin.Logger.LogWarning($"Jukebox: button '{name}' not found: no {ButtonLabels[i]} button");
                    continue;
                }
                var outward = ClickBox.FaceOutward(machine, part, out var how, EyeHeight, StandOff);
                controller.ButtonOutward[i] = outward;
                Plugin.Logger.LogInfo($"Jukebox: '{name}' faces {outward.x:0.00} {outward.y:0.00} {outward.z:0.00} ({how})");

                var box = ClickBox.MakeOnFace(machine, $"Button{i + 1}", 0.004f, outward, EyeHeight, StandOff, name);
                if (box == null)
                {
                    Plugin.Logger.LogWarning($"Jukebox: button '{name}' has no mesh: no {ButtonLabels[i]} button");
                    continue;
                }
                var target = box.AddComponent<JukeboxButton>();
                target.Owner = controller;
                target.Index = i;
            }
        }

        public static void ConfigureSpeaker(GameObject speaker)
        {
            var controller = speaker.AddComponent<SpeakerController>();

            // the hover goes on the piece's collider (child 1, "Collider"): a look at the speaker anywhere shows it
            Transform body = null;
            foreach (Transform child in speaker.transform)
                if (child.name == "Collider")
                    body = child;
            if (body != null && body.GetComponentInChildren<Collider>(true) != null)
                body.gameObject.AddComponent<SpeakerHover>().Owner = controller;
            else
                Plugin.Logger.LogInfo("Speaker: no 'Collider' child with a collider: no hover text");
        }

        // in the model only (the first child)
        private static Transform FindModelPart(GameObject piece, string partName)
        {
            if (piece.transform.childCount == 0)
                return null;
            foreach (var part in piece.transform.GetChild(0).GetComponentsInChildren<Transform>(true))
                if (part.name == partName)
                    return part;
            return null;
        }
    }
}
