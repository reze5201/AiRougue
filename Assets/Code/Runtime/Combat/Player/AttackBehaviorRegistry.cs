using System;
using System.Collections.Generic;

namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 字符串 ID → IAttackBehavior 注册表，支持按配置扩展新职业普攻。
    /// </summary>
    public class AttackBehaviorRegistry
    {
        private readonly Dictionary<string, IAttackBehavior> behaviors =
            new Dictionary<string, IAttackBehavior>(StringComparer.Ordinal);

        public bool Register(IAttackBehavior behavior)
        {
            if (behavior == null)
            {
                return false;
            }

            string id = NormalizeId(behavior.BehaviorId);
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            behaviors[id] = behavior;
            return true;
        }

        public bool TryGet(string behaviorId, out IAttackBehavior behavior)
        {
            string id = NormalizeId(behaviorId);
            if (string.IsNullOrEmpty(id))
            {
                behavior = null;
                return false;
            }

            return behaviors.TryGetValue(id, out behavior);
        }

        public static AttackBehaviorRegistry CreateDefault()
        {
            AttackBehaviorRegistry registry = new AttackBehaviorRegistry();
            registry.Register(new MeleeSlashBehavior());
            registry.Register(new ArcherShotBehavior());
            registry.Register(new MageOrbBehavior());
            FormAttackBehaviors.RegisterAllForms(registry);
            return registry;
        }

        private static string NormalizeId(string id)
        {
            return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        }
    }
}
