using System;
using System.Collections.Generic;
using SpacetimeDB;
using SpacetimeDB.Types;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SystemClient
{
    /// <summary>
    /// Local mining input. E starts mining the nearest source within MiningRange (straight line
    /// to its live position, see SourceRegistry.LivePosition) that has a sample matching a held
    /// crystal (FrequencyInfo.SameMode); E again stops. The server re-checks everything and does
    /// the mining; this only asks. A short message shows when nothing is in range or the server
    /// rejects the start.
    /// </summary>
    public sealed class MiningController : MonoBehaviour
    {
        /// <summary>Same as the server's MINING_RANGE.</summary>
        public const float MiningRange = 20f;
        const float MessageSeconds = 3f;

        [SerializeField] Bootstrap bootstrap;
        [SerializeField] PlayerRegistry registry;
        [SerializeField] Text messageText;

        float messageUntil;

        void Awake()
        {
            bootstrap.ConnectionBuilt += OnConnectionBuilt;
            messageText.text = "";
        }

        void OnDestroy()
        {
            bootstrap.ConnectionBuilt -= OnConnectionBuilt;
        }

        void OnConnectionBuilt(DbConnection conn)
        {
            conn.Reducers.OnStartMining += (ctx, sourceId) =>
            {
                if (ctx.Event.CallerIdentity != bootstrap.LocalIdentity) return;
                if (ctx.Event.Status is Status.Failed(var reason))
                {
                    Show($"Can't mine: {reason}");
                    Debug.LogWarning($"start_mining({sourceId}) failed: {reason}");
                }
            };
        }

        void Update()
        {
            if (messageText.text.Length > 0 && Time.unscaledTime > messageUntil) messageText.text = "";

            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.eKey.wasPressedThisFrame) return;
            if (bootstrap.Connection == null || bootstrap.LocalIdentity is not Identity me) return;
            var capsule = registry.CapsuleOf(me);
            if (capsule == null) return;

            var conn = bootstrap.Connection;
            if (conn.Db.MiningSession.Miner.Find(me) != null)
            {
                conn.Reducers.StopMining();
                Show("Stopped mining.");
                return;
            }

            var crystals = new List<float>();
            foreach (var c in conn.Db.Crystal.Owner.Filter(me)) crystals.Add(c.Frequency);
            if (crystals.Count == 0) { Show("Choose a crystal first."); return; }

            long now = (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / 10;
            Source best = null;
            float bestDistance = float.MaxValue;
            foreach (var s in conn.Db.Source.Iter())
            {
                if (!Matches(s, crystals)) continue;
                float d = Vector3.Distance(capsule.position, SourceRegistry.LivePosition(s, now));
                if (d <= MiningRange && d < bestDistance) { best = s; bestDistance = d; }
            }
            if (best == null)
            {
                Show($"No {string.Join("/", crystals.ConvertAll(FrequencyInfo.Name))} source within {MiningRange:0}.");
                return;
            }
            conn.Reducers.StartMining(best.SourceId);
        }

        static bool Matches(Source s, List<float> crystals)
        {
            foreach (var w in s.Composition)
            {
                if (w.Count == 0) continue;
                foreach (var c in crystals)
                    if (FrequencyInfo.SameMode(w.Frequency, c)) return true;
            }
            return false;
        }

        void Show(string message)
        {
            messageText.text = message;
            messageUntil = Time.unscaledTime + MessageSeconds;
        }
    }
}
