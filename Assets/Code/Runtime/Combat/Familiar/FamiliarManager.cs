using System.Collections.Generic;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Familiar
{
    /// <summary>
    /// 跟班与微型体管理器（严格执行方案.txt §13 独立池上限：主跟班上限 10、微型体上限 30，超上限替换最旧）。
    /// </summary>
    public class FamiliarManager : MonoBehaviour
    {
        public const int MaxMainFamiliars = 10;
        public const int MaxMicroFamiliars = 30;

        private readonly List<FamiliarController> mainFamiliars = new List<FamiliarController>(MaxMainFamiliars);
        private readonly List<FamiliarController> microFamiliars = new List<FamiliarController>(MaxMicroFamiliars);

        private CombatBridge bridge;
        private ProjectilePool projectilePool;
        private ICombatActor player;
        private AssetCatalog catalog;

        public int MainCount { get { return mainFamiliars.Count; } }
        public int MicroCount { get { return microFamiliars.Count; } }

        public void Initialize(CombatBridge combatBridge, ProjectilePool pool, ICombatActor ownerPlayer, AssetCatalog assetCatalog = null)
        {
            bridge = combatBridge;
            projectilePool = pool;
            player = ownerPlayer;
            catalog = assetCatalog;
        }

        public FamiliarController SpawnFamiliar(Vector3 position, bool isMicro, float durationSeconds)
        {
            if (bridge == null || player == null)
            {
                return null;
            }

            List<FamiliarController> bucket = isMicro ? microFamiliars : mainFamiliars;
            int cap = isMicro ? MaxMicroFamiliars : MaxMainFamiliars;

            PruneDead(bucket);
            while (bucket.Count >= cap)
            {
                FamiliarController oldest = bucket[0];
                bucket.RemoveAt(0);
                if (oldest != null)
                {
                    oldest.ForceDespawn();
                }
            }

            GameObject go = new GameObject((isMicro ? "MicroFamiliar_" : "MainFamiliar_") + bucket.Count);
            go.transform.SetParent(transform, true);
            go.transform.position = new Vector3(position.x, 0f, position.z);

            FamiliarController ctrl = go.AddComponent<FamiliarController>();
            float angle = (bucket.Count * 1.1f) % (Mathf.PI * 2f);
            ctrl.Initialize(bridge, projectilePool, player, isMicro, durationSeconds, angle, catalog);
            ctrl.OnDespawned += HandleDespawned;
            bucket.Add(ctrl);
            return ctrl;
        }

        public void ClearAll()
        {
            ClearList(mainFamiliars);
            ClearList(microFamiliars);
        }

        private void HandleDespawned(FamiliarController ctrl)
        {
            if (ctrl == null) return;
            ctrl.OnDespawned -= HandleDespawned;
            mainFamiliars.Remove(ctrl);
            microFamiliars.Remove(ctrl);
        }

        private static void ClearList(List<FamiliarController> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] != null)
                {
                    list[i].ForceDespawn();
                }
            }

            list.Clear();
        }

        private static void PruneDead(List<FamiliarController> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null || !list[i].IsAlive)
                {
                    list.RemoveAt(i);
                }
            }
        }
    }
}
