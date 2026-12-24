using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// The short message line at the bottom of the screen, shared by the input controllers
    /// (mining, storage). Show replaces the current message; it clears after a few seconds.
    /// </summary>
    public sealed class HudMessage : MonoBehaviour
    {
        [SerializeField] Text messageText;
        [SerializeField] float seconds = 3f;

        float until;

        void Awake() => messageText.text = "";

        public void Show(string message)
        {
            messageText.text = message;
            until = Time.unscaledTime + seconds;
        }

        void Update()
        {
            if (messageText.text.Length > 0 && Time.unscaledTime > until) messageText.text = "";
        }
    }
}
