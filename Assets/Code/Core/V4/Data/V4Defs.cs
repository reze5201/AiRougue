using System.Collections.Generic;

namespace AiRougue.Core.V4.Data
{
    public sealed class V4CarrierDef
    {
        public string Id;
        public string Name;
        public V4CarrierType CarrierType;
        public string VisualId;
        public V4Rarity Rarity;
        public V4ExecMode ExecMode;
        public int BaseCapacity;
        public int TriggerSlots;
        public int EffectSlots;
        public int MultiplierSlots;
        public int CostSlots;
        public int LawSlots;
        public float BaseAttackDamage;
        public float BaseAttackSpeed;
        public float BaseAttackRange;
        public string Description;
    }

    public sealed class V4AffixDef
    {
        public string Id;
        public string Name;
        public V4SlotCategory Category;
        public V4Rarity Rarity;
        public int ComplexityCost;
        public string Description;

        // Trigger fields
        public V4TriggerEventKind EventKind;
        public float Threshold;
        public float BaseIcd;
        public float TriggerEffectScale = 1.0f;
        public V4TargetFilter TargetFilter;
        public float RangeMeters;

        // Effect fields
        public string EffectId;
        public float BaseValue;
        public float SecondaryValue;
        public V4Element ElementTag;
        public List<string> Tags = new List<string>();
        public bool ChainEligible;

        // Multiplier fields
        public V4MultiplierType MultType;
        public float CurveAlpha;
        public float CurveBeta;
        public float CapValue;
        public string AppliesTo;

        // Cost fields
        public V4CostType CostType;
        public float CostValue;
        public float CostDuration;
        public int BudgetWeight;
        public V4CostEnforcement Enforcement;
        public bool CanLethal;

        public bool HasTag(string tag)
        {
            if (Tags == null || string.IsNullOrEmpty(tag))
            {
                return false;
            }

            for (int i = 0; i < Tags.Count; i++)
            {
                if (string.Equals(Tags[i], tag, System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public sealed class V4BoundPhraseDef
    {
        public string Id;
        public string Name;
        public V4Rarity Rarity;
        public int BagSlots;
        public string SourceRegionId;
        public List<string> AffixIds = new List<string>();
        public string Description;
    }

    public sealed class V4LawDef
    {
        public string Id;
        public string Name;
        public V4Rarity Rarity;
        public int ComplexityCost;
        public string PatchTarget;
        public string FromPattern;
        public string ToValue;
        public V4LawScope Scope;
        public int Priority;
        public string HardCapId;
        public float EffectScaleFactor = 1.0f;
        public string Description;
    }

    public sealed class V4RegionDef
    {
        public string Id;
        public string Name;
        public V4Element BiomeElement;
        public float CenterX;
        public float CenterZ;
        public float Radius;
        public bool MvpEnabled;
        public List<string> Neighbors = new List<string>();
        public List<string> PreferredPhraseIds = new List<string>();
        public List<string> PreferredAffixIds = new List<string>();
        public int ShopCleanserStock;
        public string Description;
    }
}
