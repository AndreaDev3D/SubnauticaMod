#if SN
using Nautilus.Handlers;
using UnityEngine;
using UnityEngine.Rendering;

namespace AD3D_VehicleSolution.Runtime
{
    // Console command "showhead": shows the player's head, which the game draws as a shadow only (Player.SetHeadVisible),
    // for screenshots of the pilot with "freecam". Typed again, it hides it. While on, a small component on the player
    // puts it back if the game hides it (the Cyclops' external cameras and the scanner room's camera call
    // SetHeadVisible(false) when you leave them); off, the component is gone and nothing runs. A new game or a reload
    // starts with the head hidden, as the game has it.
    public class ShowHeadCommand : MonoBehaviour
    {
        public static void Register() =>
            ConsoleCommandsHandler.RegisterConsoleCommand<System.Action>("showhead", Toggle);

        private static void Toggle()
        {
            var player = Player.main;
            if (player == null || player.head == null)
            {
                ErrorMessage.AddMessage("showhead: no player yet (load a game first)");
                return;
            }
            var holder = player.GetComponent<ShowHeadCommand>();
            var on = holder == null;
            if (on)
                player.gameObject.AddComponent<ShowHeadCommand>();
            else
            {
                // Destroy only takes effect at the end of the frame: switched off first, or its LateUpdate would show
                // the head once more this frame (review of b2b37af)
                holder.enabled = false;
                Destroy(holder);
            }
            player.SetHeadVisible(on);
            ErrorMessage.AddMessage(on ? "showhead: head visible (type showhead again to hide it)" : "showhead: head hidden (the game's normal view)");
            Plugin.Logger.LogInfo($"Dugong: showhead {(on ? "on" : "off")}");
        }

        private Player _player;

        private void Awake() => _player = GetComponent<Player>();

        private void LateUpdate()
        {
            if (_player != null && _player.head != null && _player.head.shadowCastingMode != ShadowCastingMode.On)
                _player.SetHeadVisible(true);
        }
    }
}
#endif
