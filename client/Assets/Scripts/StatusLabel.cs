using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// Status: connection state, local name, online player count, environment (from
    /// server_config; a missing row means Production), current world.
    /// </summary>
    public sealed class StatusLabel : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] CurrentWorld currentWorld;
        [SerializeField] Text label;

        string lastText;

        void Update()
        {
            var row = registry.LocalRow;
            string name = row == null ? "(not joined)" : row.Name ?? "(no name)";
            string text = $"{bootstrap.State} | {name} | online: {registry.OnlineCount}";
            if (bootstrap.SubscriptionApplied)
            {
                var config = bootstrap.Connection.Db.ServerConfig.Id.Find(0);
                text += $" | {(config == null ? "Production" : config.Environment.ToString())}";
            }
            if (currentWorld.WorldId.HasValue)
                text += $"\nWorld: {currentWorld.Label}";
            if (!string.IsNullOrEmpty(bootstrap.LastError)) text += $"\n{bootstrap.LastError}";
            if (text != lastText) { label.text = text; lastText = text; }
        }
    }
}
