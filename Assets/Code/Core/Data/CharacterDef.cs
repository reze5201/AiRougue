using System.Collections.Generic;

namespace AiRougue.Core.Data
{
    public class CharacterDef
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public string VisualId { get; set; }

        public string AttackBehaviorId { get; set; }

        public List<string> BaseAttackTags { get; set; }

        public List<string> CharacterTags { get; set; }

        public BaseStatsDef BaseStats { get; set; }
    }
}
