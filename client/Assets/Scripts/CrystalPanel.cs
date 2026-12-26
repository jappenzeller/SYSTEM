using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// Shown when the local player exists (join panel hidden) and holds no crystal. Six buttons,
    /// one per base color, call choose_starting_crystal with the exact base value; the server's
    /// error shows on failure. The cursor stays free while the panel shows.
    /// </summary>
    public sealed class CrystalPanel : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] GameObject panelRoot;
        [Tooltip("Six buttons in base-color order: Red, Yellow, Green, Cyan, Blue, Magenta.")]
        [SerializeField] Button[] colorButtons = new Button[6];
        [SerializeField] Text errorText;

        static readonly float[] BaseFrequencies =
        {
            FrequencyInfo.Red, FrequencyInfo.Yellow, FrequencyInfo.Green,
            FrequencyInfo.Cyan, FrequencyInfo.Blue, FrequencyInfo.Magenta,
        };

        bool pending;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            for (int i = 0; i < colorButtons.Length; i++)
            {
                float f = BaseFrequencies[i];
                colorButtons[i].onClick.AddListener(() => Choose(f));
            }
            errorText.text = "";
            panelRoot.SetActive(false);
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Reducers.OnChooseStartingCrystal += (ctx, frequency) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                pending = false;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    errorText.text = reason;
                    Debug.LogWarning($"choose_starting_crystal({FrequencyInfo.Name(frequency)}) failed: {reason}");
                }
                else if (ctx.Event.Status is Status.Committed)
                {
                    errorText.text = "";
                    Debug.Log($"choose_starting_crystal({FrequencyInfo.Name(frequency)}) committed.");
                }
            };
        }

        LocalPlayerController lastController;
        bool lastShow;

        void Update()
        {
            bool show = bootstrap.SubscriptionApplied
                        && bootstrap.LocalIdentity is Identity me
                        && registry.LocalRow != null
                        && !HasCrystal(me);
            if (panelRoot.activeSelf != show) panelRoot.SetActive(show);
            // Only on a change, so other panels (the charge menu) can also hold the cursor.
            var controller = registry.LocalController;
            if (controller != null && (controller != lastController || show != lastShow))
            {
                controller.CursorLockAllowed = !show;
                lastController = controller;
                lastShow = show;
            }
            if (show)
                foreach (var b in colorButtons) b.interactable = !pending;
        }

        bool HasCrystal(Identity me)
        {
            foreach (var _ in bootstrap.Connection.Db.Crystal.Owner.Filter(me)) return true;
            return false;
        }

        void Choose(float frequency)
        {
            if (pending || bootstrap.Connection == null) return;
            pending = true;
            errorText.text = $"Choosing {FrequencyInfo.Name(frequency)}...";
            bootstrap.Connection.Reducers.ChooseStartingCrystal(frequency);
        }
    }
}
