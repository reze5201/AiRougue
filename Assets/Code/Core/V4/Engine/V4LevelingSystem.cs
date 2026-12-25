using System;

namespace AiRougue.Core.V4.Engine
{
    /// <summary>
    /// V4 局内经验与角色等级模块（驱动成长型独立乘区 M_growth(Lv)）。
    /// </summary>
    public sealed class V4LevelingSystem
    {
        public int Level { get; private set; }
        public int CurrentXp { get; private set; }
        public int XpToNextLevel { get { return ComputeRequiredXp(Level); } }

        public event Action<int> OnLevelUp;

        public V4LevelingSystem(int startLevel = 1)
        {
            Level = Math.Max(1, startLevel);
            CurrentXp = 0;
        }

        public int AddXp(int amount)
        {
            if (amount <= 0)
            {
                return 0;
            }

            CurrentXp += amount;
            int levelsGained = 0;
            while (CurrentXp >= XpToNextLevel)
            {
                CurrentXp -= XpToNextLevel;
                Level++;
                levelsGained++;
                if (OnLevelUp != null)
                {
                    OnLevelUp(Level);
                }
            }

            return levelsGained;
        }

        public void SetLevelForTest(int level)
        {
            Level = Math.Max(1, level);
            CurrentXp = 0;
        }

        public static int ComputeRequiredXp(int currentLevel)
        {
            int lv = Math.Max(1, currentLevel);
            return 40 + (lv - 1) * 28 + (lv - 1) * (lv - 1) * 6;
        }
    }
}
