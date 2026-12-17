using System.Collections.Generic;
using Rewired;
using UnityEngine;

namespace Undertow.Helm
{
    /// <summary>Leave the original Map action with ExtraUiInput, including custom keyboard bindings.</summary>
    internal sealed class HelmMapKeys
    {
        private int actionId = -1;
        private readonly HashSet<KeyCode> keys = new HashSet<KeyCode>();

        internal void Read(Rewired.Player player)
        {
            Clear();
            actionId = ReInput.mapping.GetActionId("Map");
            if (player == null || actionId < 0) return;
            foreach (ControllerMap map in player.controllers.maps.GetAllMaps(ControllerType.Keyboard)) {
                if (!map.enabled) continue;
                foreach (ActionElementMap binding in map.AllMaps)
                    if (binding.enabled && IsMap(binding)) keys.Add(binding.keyCode);
            }
        }

        internal bool IsMap(ActionElementMap binding) { return actionId >= 0 && binding.actionId == actionId; }

        internal KeyCode Effective(HelmAction action, KeyCode configured)
        {
            // Configs from earlier releases contain plain M even when the user never changed the default.
            // Keep M if the player has moved the stock map elsewhere.
            return action == HelmAction.HouseMasts && configured == KeyCode.M && keys.Contains(KeyCode.M)
                ? KeyCode.Alpha1 : configured;
        }

        internal bool NativePress(KeyCode key)
        {
            return keys.Contains(key) && GameManager.playerInput != null && GameManager.playerInput.GetButton("Map");
        }

        internal void Clear() { actionId = -1; keys.Clear(); }
    }
}
