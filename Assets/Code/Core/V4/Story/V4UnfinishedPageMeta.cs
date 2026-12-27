using System;
using System.Collections.Generic;
using AiRougue.Core.Data;

namespace AiRougue.Core.V4.Story
{
    public sealed class V4AncientWordDef
    {
        public int Bit;
        public string RegionId;
        public string AltarName;
        public string Word;
        public string BrokenMemory;
        public string RestoredMemory;
    }

    public sealed class V4StoryScriptDef
    {
        public string Key;
        public string Badge;
        public string Title;
        public string Visual;
        public string[] Lines;
        public string ButtonText;
    }

    /// <summary>
    /// 《未竟之页》三稿跨周目元存档、六字归名与终页试炼·勇者洛恩纯 C# 状态机（零 Unity 依赖）。
    /// </summary>
    public sealed class V4UnfinishedPageMeta
    {
        public int ClearCount;
        public bool Truth2Seen;
        public int AncientWordMask; // 6 bits: 归名 / 等价 / 远行 / 决断 / 终稿 / 真名
        public bool SentenceAssembled;
        public bool TrueEndingAchieved;
        public int LornWins;
        public int LornLosses;

        public static readonly V4AncientWordDef[] AncientWords =
        {
            new V4AncientWordDef
            {
                Bit = 0, RegionId = "region_bone_wastes", AltarName = "土之祭坛·枯骨荒原", Word = "归名",
                BrokenMemory = "“我早已忘了所有人的名字。他们不过是会死的棋子。”",
                RestoredMemory = "“不……他记得每一个名字。他曾在同伴的骨灯上把那个名字重新刻亮。”"
            },
            new V4AncientWordDef
            {
                Bit = 1, RegionId = "region_mist_swamp", AltarName = "毒之祭坛·迷雾沼泽", Word = "等价",
                BrokenMemory = "“世上没有奇迹，我不欠任何人。”",
                RestoredMemory = "“他为救一个被蚀墨抹去明天的孩子，割下自己未来的一段岁月作价。”"
            },
            new V4AncientWordDef
            {
                Bit = 2, RegionId = "region_wind_highland", AltarName = "风之祭坛·风蚀高地", Word = "远行",
                BrokenMemory = "“我从来只想成为王，让所有人跪拜。”",
                RestoredMemory = "“他原本只想和同伴走遍六境，修好每座城快散架的旧书，一起在风里笑。”"
            },
            new V4AncientWordDef
            {
                Bit = 3, RegionId = "region_blight_woods", AltarName = "雷之祭坛·腐化林地", Word = "决断",
                BrokenMemory = "“为了胜利，我可以舍弃任何人。”",
                RestoredMemory = "“他在雷藤下改写因果，为保住更多人让一场必败的仗改道获胜。”"
            },
            new V4AncientWordDef
            {
                Bit = 4, RegionId = "region_scorch_volcano", AltarName = "火之祭坛·焦土火山", Word = "终稿",
                BrokenMemory = "“我恨这个不完美的世界，所以要把一切烧成空白。”",
                RestoredMemory = "“他在千窑山写了九十九份终稿。第一百次，他把自己写成世界的封底。”"
            },
            new V4AncientWordDef
            {
                Bit = 5, RegionId = "region_frost_tundra", AltarName = "冰之祭坛·极寒冰原", Word = "真名",
                BrokenMemory = "“缄默王没有名字，也不需要名字。”",
                RestoredMemory = "“他叫洛恩。‘别替我写完。把名字还给我，让世界自己翻页。’”"
            }
        };

        public int UnlockedWordCount
        {
            get
            {
                int c = 0;
                for (int i = 0; i < 6; i++) if ((AncientWordMask & (1 << i)) != 0) c++;
                return c;
            }
        }

        public bool IsLornTrialUnlocked
        {
            get { return Truth2Seen && AncientWordMask == 0x3F && SentenceAssembled; }
        }

        public string GetDraftLabel()
        {
            if (TrueEndingAchieved) return "新清晨";
            if (ClearCount <= 0) return "第一稿";
            if (ClearCount == 1) return "第二稿";
            return "第" + (ClearCount + 1) + "稿";
        }

        public V4AncientWordDef TryUnlockWordForRegion(string regionId)
        {
            if (!Truth2Seen || string.IsNullOrEmpty(regionId)) return null;
            for (int i = 0; i < AncientWords.Length; i++)
            {
                V4AncientWordDef w = AncientWords[i];
                if (string.Equals(w.RegionId, regionId, StringComparison.Ordinal))
                {
                    int bitMask = 1 << w.Bit;
                    if ((AncientWordMask & bitMask) != 0) return null;
                    AncientWordMask |= bitMask;
                    if (AncientWordMask == 0x3F) SentenceAssembled = true;
                    return w;
                }
            }
            return null;
        }

        public string RecordFinalDraftClear()
        {
            ClearCount++;
            if (ClearCount == 1) return "draft1";
            if (ClearCount == 2)
            {
                Truth2Seen = true;
                return "draft2";
            }
            return "draftRepeatHint";
        }

        public string RecordLornTrialFinished(bool playerWon)
        {
            ClearCount++;
            TrueEndingAchieved = true;
            if (playerWon) LornWins++;
            else LornLosses++;
            return playerWon ? "trueEndingWin" : "trueEndingLose";
        }

        public void UnlockLornDirectlyForTesting()
        {
            if (ClearCount < 2) ClearCount = 2;
            Truth2Seen = true;
            AncientWordMask = 0x3F;
            SentenceAssembled = true;
        }

        public string ToJson()
        {
            return "{"
                + "\"clearCount\":" + ClearCount
                + ",\"truth2Seen\":" + (Truth2Seen ? "true" : "false")
                + ",\"ancientWordMask\":" + AncientWordMask
                + ",\"sentenceAssembled\":" + (SentenceAssembled ? "true" : "false")
                + ",\"trueEndingAchieved\":" + (TrueEndingAchieved ? "true" : "false")
                + ",\"lornWins\":" + LornWins
                + ",\"lornLosses\":" + LornLosses
                + "}";
        }

        public static V4UnfinishedPageMeta FromJson(string json)
        {
            V4UnfinishedPageMeta meta = new V4UnfinishedPageMeta();
            if (string.IsNullOrWhiteSpace(json)) return meta;
            try
            {
                Dictionary<string, object> obj = SimpleJson.Parse(json) as Dictionary<string, object>;
                if (obj == null) return meta;
                meta.ClearCount = JsonReader.GetInt(obj, "clearCount", false, 0);
                meta.Truth2Seen = JsonReader.GetBool(obj, "truth2Seen", false, false);
                meta.AncientWordMask = JsonReader.GetInt(obj, "ancientWordMask", false, 0);
                meta.SentenceAssembled = JsonReader.GetBool(obj, "sentenceAssembled", false, false);
                meta.TrueEndingAchieved = JsonReader.GetBool(obj, "trueEndingAchieved", false, false);
                meta.LornWins = JsonReader.GetInt(obj, "lornWins", false, 0);
                meta.LornLosses = JsonReader.GetInt(obj, "lornLosses", false, 0);
            }
            catch
            {
                // fallback to default meta
            }
            return meta;
        }

        public static V4StoryScriptDef GetStoryScript(string key)
        {
            switch (key)
            {
                case "draft1":
                    return new V4StoryScriptDef
                    {
                        Key = "draft1", Badge = "第一稿 · 完 ／ 通关", Title = "表结局「合卷」",
                        Visual = "白瓷面具裂开细缝，一页巨大的白纸从六境边缘缓缓翻回——世界合卷重启。",
                        Lines = new[]
                        {
                            "缄默王：“我是这世界的封底。我死了，世界就会回到初校日，一切重新写一遍。”",
                            "缄默王：“你不是我漏写的人。你是世界不肯被写完的那一点余白。”",
                            "旁白：回页签上悄然多了一道折痕。第二稿已开启。"
                        },
                        ButtonText = "合卷重启 · 进入第二稿"
                    };
                case "draft2":
                    return new V4StoryScriptDef
                    {
                        Key = "draft2", Badge = "第二稿 · 完 ／ 通关", Title = "真相结局「旧批注」",
                        Visual = "余白提前闪过缄默王的起手式。封底旧批注浮现——终页展开六个（？？？）古字位！",
                        Lines = new[]
                        {
                            "缄默王：“不可能……终稿洗得掉六境，却洗不掉你。你是同一个没有被重启的人。”",
                            "缄默王：“我曾是初代补笔勇者。写坏九十九份终稿后，第一百次我把自己写成了世界的封底。”",
                            "缄默王：“去六座元素祭坛取回六枚古词，把被扭曲的记忆改回来。那里，有我的名字。”",
                            "金墨提示：【六字归名 (0/6)】已开启！每通过一座元素祭坛即可永久取回古词！"
                        },
                        ButtonText = "带着记忆 · 迈入第三稿"
                    };
                case "trueEndingWin":
                    return new V4StoryScriptDef
                    {
                        Key = "trueEndingWin", Badge = "真结局 · 通关 ／ 胜者朱印", Title = "下一页「从此以后——」",
                        Visual = "初笔归鞘，洛恩笑着擦去汗水，将落款处的句点拉成一道温柔的金白破折号。",
                        Lines = new[]
                        {
                            "洛恩：“我输了。真是痛快的一场！下一个时代，交给你了，补笔勇者余白。”",
                            "余白：“以前世界靠一个人合上自己才不散页——现在，它学会自己翻页了。”",
                            "阿句：“嗝——今天还没写完呢！”",
                            "终幕题词：世界没有变成一部完美的书。它只是终于有了下一页。"
                        },
                        ButtonText = "收起胜者朱印 · 迎接清晨"
                    };
                case "trueEndingLose":
                    return new V4StoryScriptDef
                    {
                        Key = "trueEndingLose", Badge = "真结局 · 通关 ／ 收笔印", Title = "下一页「从此以后——」",
                        Visual = "初笔停在半寸之外，洛恩收笔轻笑，六道彩丝化作晨光染回六境大地。",
                        Lines = new[]
                        {
                            "洛恩：“这一场是我赢了。可你走到这里还没把笔放下——完全合格！”",
                            "余白：“下一次我一定赢回来……现在，你总算不用再当世界的封底了。”",
                            "阿句：“嗝——今天还没写完呢！”",
                            "终幕题词：世界没有变成一部完美的书。它只是终于有了下一页。"
                        },
                        ButtonText = "收起收笔印 · 迎接清晨"
                    };
                default:
                    return new V4StoryScriptDef
                    {
                        Key = "draftRepeatHint", Badge = "合卷重启 · 通关", Title = "尚有古词未归",
                        Visual = "六座元素祭坛中仍有未点亮的古字浮雕，已取回的古词与真忆已永久保留。",
                        Lines = new[]
                        {
                            "缄默王：“你又一次走到了最后一页……可我的名字，还没全找回来。”",
                            "提示：打开校勘记 [J] 查看剩余祭坛位置。"
                        },
                        ButtonText = "再翻一页 · 继续寻名"
                    };
            }
        }
    }

    public enum V4LornPhaseState
    {
        Idle = 0,
        Telegraph = 1,
        Mirror = 2,
        Recover = 3
    }

    /// <summary>
    /// 终页试炼·初代补笔勇者洛恩纯 C# 公平状态机（破坏 9s / 收笔硬直 / 自适应上限 / 镜返）。
    /// </summary>
    public sealed class V4LornTrialState
    {
        public V4LornPhaseState State = V4LornPhaseState.Idle;
        public float StateTimer = 1.6f;
        public float BreakUntil = -10f;
        public float BreakCooldown = 14f;
        public float MirrorCooldown = 11f;
        public float AdaptiveSingleHitCap = 140f;
        public float ReflectCap = 32f;
        public float PlayerSingleHitCap = 52f;
        public string TelegraphMove = "终页试炼";
        public string TelegraphQuote = "“来吧余白！我会把每一步都先告诉你。”";

        public bool IsBreakActive(float now) { return now < BreakUntil; }
        public bool IsAdaptiveActive(float now) { return State != V4LornPhaseState.Recover && !IsBreakActive(now); }

        public float FilterIncomingDamageToLorn(float rawDamage, float now, out float reflectDamage)
        {
            reflectDamage = 0f;
            if (State == V4LornPhaseState.Mirror)
            {
                reflectDamage = Math.Min(rawDamage, Math.Min(ReflectCap, PlayerSingleHitCap));
                return 0f;
            }
            if (IsAdaptiveActive(now) && rawDamage > AdaptiveSingleHitCap)
            {
                float overflow = rawDamage - AdaptiveSingleHitCap;
                reflectDamage = Math.Min(overflow, Math.Min(ReflectCap, PlayerSingleHitCap));
                return AdaptiveSingleHitCap;
            }
            return rawDamage;
        }

        public void Tick(float dt, float now, out bool triggerBreakShockwave, out bool triggerFeatherVolley)
        {
            triggerBreakShockwave = false;
            triggerFeatherVolley = false;
            BreakCooldown -= dt;
            MirrorCooldown -= dt;
            StateTimer -= dt;

            if (StateTimer > 0f) return;

            if (State == V4LornPhaseState.Idle)
            {
                if (BreakCooldown <= 0f)
                {
                    BreakCooldown = 22f;
                    BreakUntil = now + 9.0f;
                    State = V4LornPhaseState.Idle;
                    StateTimer = 1.5f;
                    TelegraphMove = "破坏 · 撕页 (9s)";
                    TelegraphQuote = "“全场被动暂停！我的自适应也停了，快趁现在爆发！”";
                    triggerBreakShockwave = true;
                }
                else if (MirrorCooldown <= 0f && !IsBreakActive(now))
                {
                    MirrorCooldown = 15f;
                    State = V4LornPhaseState.Mirror;
                    StateTimer = 1.7f;
                    TelegraphMove = "镜返 · 回字墨镜";
                    TelegraphQuote = "“我举起「回」字墨镜了——先别打我！”";
                }
                else
                {
                    State = V4LornPhaseState.Telegraph;
                    StateTimer = 1.05f;
                    TelegraphMove = "起笔 · 墨羽齐发";
                    TelegraphQuote = "“看清缝隙，墨羽来了！”";
                }
            }
            else if (State == V4LornPhaseState.Telegraph)
            {
                triggerFeatherVolley = true;
                State = V4LornPhaseState.Recover;
                StateTimer = 2.1f;
                TelegraphMove = "收笔硬直 (可全力输出!)";
                TelegraphQuote = "“呼……收笔喘口气。自适应与镜返都停了，来打我吧！”";
            }
            else if (State == V4LornPhaseState.Mirror)
            {
                State = V4LornPhaseState.Recover;
                StateTimer = 1.4f;
                TelegraphMove = "收笔硬直";
                TelegraphQuote = "“墨镜收起，轮到你出招了！”";
            }
            else
            {
                State = V4LornPhaseState.Idle;
                StateTimer = 1.4f;
                TelegraphMove = "走步观势";
                TelegraphQuote = "“好身法！下一招要来了。”";
            }
        }
    }
}
