using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// Shown once the subscription is applied and the local identity has no player row.
    /// A name field and a Join button that calls join(name); shows the server's error on failure.
    /// </summary>
    public sealed class JoinPanel : MonoBehaviour
    {
        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] GameObject panelRoot;
        [SerializeField] InputField nameField;
        [SerializeField] Button joinButton;
        [SerializeField] Text errorText;

        bool pending;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            joinButton.onClick.AddListener(SubmitJoin);
            nameField.onSubmit.AddListener(_ => SubmitJoin());
            errorText.text = "";
            panelRoot.SetActive(false);
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Reducers.OnJoin += (ctx, name) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                pending = false;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    errorText.text = reason;
                    Debug.LogWarning($"join(\"{name}\") failed: {reason}");
                }
                else if (ctx.Event.Status is Status.Committed)
                {
                    errorText.text = "";
                    Debug.Log($"join(\"{name}\") committed.");
                }
            };
        }

        bool closedPendingLock;

        bool HasCrystal(Identity me)
        {
            foreach (var _ in bootstrap.Connection.Db.Crystal.Owner.Filter(me)) return true;
            return false;
        }

        void Update()
        {
            bool show = bootstrap.SubscriptionApplied
                        && bootstrap.LocalIdentity.HasValue
                        && registry.LocalRow == null;
            if (panelRoot.activeSelf != show) panelRoot.SetActive(show);
            // Joined (the panel closed): lock and hide the cursor once the controller exists.
            if (show) closedPendingLock = true;
            else if (closedPendingLock && registry.LocalController != null)
            {
                closedPendingLock = false;
                // Only if no crystal is needed: otherwise the crystal panel opens next and keeps
                // the cursor free (it locks when it closes).
                if (bootstrap.LocalIdentity is Identity me && HasCrystal(me)) registry.LocalController.RequestLock();
            }
            if (show) joinButton.interactable = !pending;
        }

        void SubmitJoin()
        {
            if (pending || bootstrap.Connection == null) return;
            string name = nameField.text.Trim();
            if (name.Length == 0) { errorText.text = "Enter a name."; return; }
            pending = true;
            errorText.text = "Joining...";
            bootstrap.Connection.Reducers.Join(name);
        }
    }
}
