using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>One line of status: connection state, local name, online player count.</summary>
    public sealed class StatusLabel : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] Text label;

        string lastText;

        void Update()
        {
            var row = registry.LocalRow;
            string name = row == null ? "(not joined)" : row.Name ?? "(no name)";
            string text = $"{bootstrap.State} | {name} | online: {registry.OnlineCount}";
            if (!string.IsNullOrEmpty(bootstrap.LastError)) text += $"\n{bootstrap.LastError}";
            if (text != lastText) { label.text = text; lastText = text; }
        }
    }
}
