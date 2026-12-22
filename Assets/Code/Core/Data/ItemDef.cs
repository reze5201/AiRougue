using System.Collections.Generic;

namespace AiRougue.Core.Data
{
    public class ItemDef
    {
        public string Id { get; set; }

        public string Kind { get; set; }

        public string Subkind { get; set; }

        public string Pool { get; set; }

        public string Name { get; set; }

        public Rarity Rarity { get; set; }

        public float Weight { get; set; }

        public float Decay { get; set; }

        public bool Exhaust { get; set; }

        public bool Repeatable { get; set; }

        public List<string> Tags { get; set; }

        public List<string> AppTags { get; set; }

        public string Selector { get; set; }

        public float IcdMult { get; set; }

        public float? BaseIcd { get; set; }

        public string IconId { get; set; }

        public string Description { get; set; }

        public Dictionary<string, object> Params { get; set; }
    }
}
