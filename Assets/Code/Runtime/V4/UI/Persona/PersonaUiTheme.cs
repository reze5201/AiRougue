using System;
using UnityEngine;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    public enum PersonaThemeMode
    {
        Auto = 0, // 默认：墨稿朱批（黑灰白 + 唯一朱绯红）
        P5R = 1,  // 墨稿朱批（黑灰白 + 唯一朱绯红）
        P3R = 2   // 极简纯墨（纯粹黑灰白无彩色）
    }

    public struct PersonaPalette
    {
        public string Id;
        public Color Bg;
        public Color BgCard;
        public Color BgElevated;
        public Color BgDeep;
        public Color Accent;
        public Color AccentBright;
        public Color AccentSoft;
        public Color Contrast;
        public Color Text;
        public Color TextMuted;
        public Color Border;
        public Color BorderSubtle;
        public Color Shadow;
        public Color HpFill;
        public Color HpGhost;
        public Color ShieldFill;
        public Color StaminaFill;
        public Color ManaFill;
        public Color Gold;
        public Color Danger;
    }

    public static class PersonaUiTheme
    {
        private const string PrefKey = "AiRougue_PersonaThemeMode";

        // 严格统一单色系：纯黑/炭灰/银白中性基底 + 唯一「朱绯红」撞色（零黄、零蓝、零青、零紫杂色）
        // 1. 墨稿朱批（默认全游戏唯一主题）：92% 无彩色纯黑灰白 + 8% 朱绯红焦点
        public static readonly PersonaPalette P5R = new PersonaPalette
        {
            Id = "ink_crimson",
            Bg = new Color(0.047f, 0.047f, 0.058f, 0.97f),        // #0C0C0F 纯粹哑光炭黑
            BgCard = new Color(0.078f, 0.078f, 0.094f, 0.97f),    // #141418 哑光暗灰卡片
            BgElevated = new Color(0.114f, 0.114f, 0.137f, 0.97f),// #1D1D23 悬浮层深灰
            BgDeep = new Color(0.027f, 0.027f, 0.035f, 0.99f),    // #070709 极暗槽底
            Accent = new Color(0.90f, 0.16f, 0.23f, 1f),          // #E5283B 唯一主撞色：朱绯红
            AccentBright = new Color(1.00f, 0.28f, 0.34f, 1f),    // #FF4757 朱绯亮阶
            AccentSoft = new Color(0.90f, 0.16f, 0.23f, 0.14f),   // 极轻朱红底晕
            Contrast = new Color(0.95f, 0.95f, 0.97f, 1f),        // #F2F2F7 素白强对比（绝不引入黄/蓝）
            Text = new Color(0.925f, 0.925f, 0.937f, 1f),         // #ECECEF 主字素白
            TextMuted = new Color(0.510f, 0.510f, 0.556f, 1f),    // #82828E 次字沉灰
            Border = new Color(0.180f, 0.180f, 0.216f, 0.96f),    // #2E2E37 静默暗灰细边
            BorderSubtle = new Color(0.133f, 0.133f, 0.160f, 0.92f),
            Shadow = new Color(0.00f, 0.00f, 0.00f, 0.92f),
            HpFill = new Color(0.90f, 0.16f, 0.23f, 1f),          // 血条：唯一朱绯红
            HpGhost = new Color(0.92f, 0.92f, 0.94f, 0.95f),      // 延迟残影：素银白
            ShieldFill = new Color(0.94f, 0.94f, 0.96f, 0.95f),   // 护盾叠条：纯银白
            StaminaFill = new Color(0.72f, 0.72f, 0.76f, 1f),     // 耐力条：浅银灰
            ManaFill = new Color(0.42f, 0.42f, 0.47f, 1f),        // 法力条：中炭灰
            Gold = new Color(0.925f, 0.925f, 0.937f, 1f),         // 统一素白（彻底移除黄色杂色）
            Danger = new Color(1.00f, 0.25f, 0.31f, 1f)           // 警示：同色系亮朱红
        };

        // 2. 极简纯墨（可选无彩色变体：纯粹黑灰白，仅在受击/极危瞬闪朱红）
        public static readonly PersonaPalette P3R = new PersonaPalette
        {
            Id = "ink_mono",
            Bg = new Color(0.043f, 0.043f, 0.050f, 0.97f),
            BgCard = new Color(0.074f, 0.074f, 0.086f, 0.97f),
            BgElevated = new Color(0.114f, 0.114f, 0.130f, 0.97f),
            BgDeep = new Color(0.024f, 0.024f, 0.030f, 0.99f),
            Accent = new Color(0.94f, 0.94f, 0.96f, 1f),          // 纯白高对比
            AccentBright = new Color(1.00f, 1.00f, 1.00f, 1f),
            AccentSoft = new Color(1.00f, 1.00f, 1.00f, 0.10f),
            Contrast = new Color(1.00f, 1.00f, 1.00f, 1f),
            Text = new Color(0.925f, 0.925f, 0.937f, 1f),
            TextMuted = new Color(0.50f, 0.50f, 0.54f, 1f),
            Border = new Color(0.185f, 0.185f, 0.215f, 0.96f),
            BorderSubtle = new Color(0.130f, 0.130f, 0.155f, 0.92f),
            Shadow = new Color(0.00f, 0.00f, 0.00f, 0.94f),
            HpFill = new Color(0.88f, 0.17f, 0.24f, 1f),          // 血条保持暗朱红辨识
            HpGhost = new Color(0.92f, 0.92f, 0.94f, 0.92f),
            ShieldFill = new Color(0.96f, 0.96f, 0.98f, 0.95f),
            StaminaFill = new Color(0.70f, 0.70f, 0.74f, 1f),
            ManaFill = new Color(0.40f, 0.40f, 0.45f, 1f),
            Gold = new Color(0.925f, 0.925f, 0.937f, 1f),
            Danger = new Color(0.94f, 0.20f, 0.26f, 1f)
        };

        // 3. 兼容旧引用：与墨稿朱批完全统一，绝不在终页试炼混入黄色
        public static readonly PersonaPalette LornGold = P5R;

        public static PersonaThemeMode LoadSavedMode()
        {
            int raw = PlayerPrefs.GetInt(PrefKey, 0);
            if (raw < 0 || raw > 2) raw = 0;
            return (PersonaThemeMode)raw;
        }

        public static void SaveMode(PersonaThemeMode mode)
        {
            PlayerPrefs.SetInt(PrefKey, (int)mode);
            PlayerPrefs.Save();
        }

        public static PersonaPalette Resolve(PersonaThemeMode mode, bool isNightOrFinal, bool isLornTrial)
        {
            // 始终保持全界面严格单色系统一（默认墨黑+朱绯红，不随昼夜/试炼乱变蓝黄）
            return mode == PersonaThemeMode.P3R ? P3R : P5R;
        }

        public static string GetModeLabel(PersonaThemeMode mode)
        {
            return mode == PersonaThemeMode.P3R ? "极简纯墨" : "墨黑朱批";
        }
    }

    public static class PersonaUiFactory
    {
        private static Font cachedFont;

        public static Font GetUiFont()
        {
            if (cachedFont != null) return cachedFont;

            // 优先从系统加载中文字体，保证 Windows/macOS 下所有中文词条、古字、标题清晰无方块
            try
            {
                string[] preferred = { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "SimHei", "Noto Sans CJK SC", "Arial" };
                cachedFont = Font.CreateDynamicFontFromOSFont(preferred, 18);
            }
            catch { }

            if (cachedFont == null)
            {
                try { cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            }
            if (cachedFont == null)
            {
                try { cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
            }
            return cachedFont;
        }

        public static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.localScale = Vector3.one;
            return rt;
        }

        public static void Stretch(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static PersonaSkewGraphic CreateSkewPanel(
            string name,
            Transform parent,
            Color fill,
            float skewX = 12f,
            float borderThickness = 0f,
            Color? borderColor = null,
            Vector2? shadowOffset = null,
            Color? shadowColor = null)
        {
            RectTransform rt = CreateRect(name, parent);
            PersonaSkewGraphic g = rt.gameObject.AddComponent<PersonaSkewGraphic>();
            g.Configure(fill, skewX, borderThickness, borderColor, shadowOffset, shadowColor);
            return g;
        }

        public static Image CreateSolidImage(string name, Transform parent, Color col)
        {
            RectTransform rt = CreateRect(name, parent);
            Image img = rt.gameObject.AddComponent<Image>();
            img.color = col;
            return img;
        }

        public static Text CreateText(
            string name,
            Transform parent,
            string content,
            int fontSize,
            Color color,
            TextAnchor align = TextAnchor.MiddleLeft,
            FontStyle style = FontStyle.Normal,
            bool shadow = true)
        {
            RectTransform rt = CreateRect(name, parent);
            Text t = rt.gameObject.AddComponent<Text>();
            t.font = GetUiFont();
            t.text = content ?? string.Empty;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.fontStyle = style;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            if (shadow)
            {
                Shadow sh = rt.gameObject.AddComponent<Shadow>();
                sh.effectColor = new Color(0f, 0f, 0f, 0.78f);
                sh.effectDistance = new Vector2(1.5f, -1.5f);
            }
            return t;
        }

        public static Button CreateSkewButton(
            string name,
            Transform parent,
            string label,
            int fontSize,
            Color bg,
            Color textColor,
            Color borderColor,
            Action onClick,
            float skewX = 10f,
            float border = 1.5f,
            bool breathingCta = false)
        {
            PersonaSkewGraphic panel = CreateSkewPanel(name, parent, bg, skewX, border, borderColor, new Vector2(4f, -4f), new Color(0f, 0f, 0f, 0.88f));
            Button btn = panel.gameObject.AddComponent<Button>();
            btn.targetGraphic = panel;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.24f, 1.24f, 1.28f, 1f);
            cb.pressedColor = new Color(0.84f, 0.84f, 0.88f, 1f);
            cb.disabledColor = new Color(0.42f, 0.44f, 0.48f, 0.55f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            UiMotionInteractable fx = panel.gameObject.AddComponent<UiMotionInteractable>();
            fx.Configure(breathingCta ? 1.045f : 1.032f, 0.96f, breathingCta);

            Text txt = CreateText("Label", panel.transform, label, fontSize, textColor, TextAnchor.MiddleCenter, FontStyle.Bold, true);
            Stretch(txt.rectTransform, 10f, 4f, 10f, 4f);

            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        public static ScrollRect CreateScrollView(string name, Transform parent, out RectTransform contentRt, float spacing = 8f)
        {
            RectTransform root = CreateRect(name, parent);
            Image bg = root.gameObject.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.01f);
            ScrollRect sr = root.gameObject.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 36f;
            sr.movementType = ScrollRect.MovementType.Clamped;

            RectTransform viewport = CreateRect("Viewport", root);
            Stretch(viewport);
            Image vpImg = viewport.gameObject.AddComponent<Image>();
            vpImg.color = Color.white;
            Mask mask = viewport.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = false;

            contentRt = CreateRect("Content", viewport);
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;

            VerticalLayoutGroup vlg = contentRt.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = contentRt.gameObject.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.viewport = viewport;
            sr.content = contentRt;
            return sr;
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(parent.GetChild(i).gameObject);
            }
        }
    }
}
