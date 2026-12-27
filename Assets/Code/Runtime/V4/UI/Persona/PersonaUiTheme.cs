using System;
using UnityEngine;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    public enum PersonaThemeMode
    {
        Auto = 0, // 白天 P3R 蔚蓝 / 夜晚&终局 P5R 炽红 / 洛恩试炼 晨金
        P5R = 1,
        P3R = 2
    }

    public struct PersonaPalette
    {
        public string Id;
        public Color Bg;
        public Color BgCard;
        public Color Accent;
        public Color AccentBright;
        public Color AccentSoft;
        public Color Text;
        public Color TextMuted;
        public Color Border;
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

        public static readonly PersonaPalette P5R = new PersonaPalette
        {
            Id = "p5r",
            Bg = new Color(0.05f, 0.05f, 0.08f, 0.94f),
            BgCard = new Color(0.09f, 0.09f, 0.13f, 0.96f),
            Accent = new Color(0.90f, 0.11f, 0.17f, 1f),
            AccentBright = new Color(1.00f, 0.25f, 0.30f, 1f),
            AccentSoft = new Color(0.90f, 0.11f, 0.17f, 0.22f),
            Text = new Color(0.98f, 0.97f, 0.95f, 1f),
            TextMuted = new Color(0.76f, 0.75f, 0.78f, 1f),
            Border = new Color(0.96f, 0.96f, 0.96f, 0.92f),
            Shadow = new Color(0.00f, 0.00f, 0.00f, 0.88f),
            HpFill = new Color(0.92f, 0.15f, 0.21f, 1f),
            HpGhost = new Color(1.00f, 0.88f, 0.45f, 0.95f),
            ShieldFill = new Color(0.32f, 0.85f, 1.00f, 0.92f),
            StaminaFill = new Color(0.24f, 0.85f, 0.45f, 1f),
            ManaFill = new Color(0.26f, 0.58f, 1.00f, 1f),
            Gold = new Color(1.00f, 0.82f, 0.28f, 1f),
            Danger = new Color(1.00f, 0.38f, 0.22f, 1f)
        };

        public static readonly PersonaPalette P3R = new PersonaPalette
        {
            Id = "p3r",
            Bg = new Color(0.03f, 0.08f, 0.16f, 0.93f),
            BgCard = new Color(0.06f, 0.13f, 0.24f, 0.95f),
            Accent = new Color(0.09f, 0.65f, 1.00f, 1f),
            AccentBright = new Color(0.37f, 0.90f, 1.00f, 1f),
            AccentSoft = new Color(0.09f, 0.65f, 1.00f, 0.22f),
            Text = new Color(0.94f, 0.98f, 1.00f, 1f),
            TextMuted = new Color(0.68f, 0.82f, 0.94f, 1f),
            Border = new Color(0.45f, 0.88f, 1.00f, 0.90f),
            Shadow = new Color(0.01f, 0.04f, 0.10f, 0.88f),
            HpFill = new Color(0.14f, 0.72f, 1.00f, 1f),
            HpGhost = new Color(0.98f, 0.98f, 1.00f, 0.95f),
            ShieldFill = new Color(0.55f, 0.96f, 1.00f, 0.95f),
            StaminaFill = new Color(0.22f, 0.92f, 0.68f, 1f),
            ManaFill = new Color(0.48f, 0.62f, 1.00f, 1f),
            Gold = new Color(1.00f, 0.85f, 0.36f, 1f),
            Danger = new Color(1.00f, 0.36f, 0.32f, 1f)
        };

        public static readonly PersonaPalette LornGold = new PersonaPalette
        {
            Id = "gold",
            Bg = new Color(0.08f, 0.07f, 0.05f, 0.94f),
            BgCard = new Color(0.13f, 0.11f, 0.08f, 0.96f),
            Accent = new Color(0.95f, 0.72f, 0.22f, 1f),
            AccentBright = new Color(1.00f, 0.92f, 0.62f, 1f),
            AccentSoft = new Color(0.95f, 0.72f, 0.22f, 0.24f),
            Text = new Color(1.00f, 0.98f, 0.92f, 1f),
            TextMuted = new Color(0.84f, 0.78f, 0.64f, 1f),
            Border = new Color(1.00f, 0.86f, 0.45f, 0.95f),
            Shadow = new Color(0.02f, 0.01f, 0.00f, 0.90f),
            HpFill = new Color(0.95f, 0.68f, 0.18f, 1f),
            HpGhost = new Color(1.00f, 0.97f, 0.82f, 0.95f),
            ShieldFill = new Color(0.45f, 0.92f, 1.00f, 0.92f),
            StaminaFill = new Color(0.32f, 0.86f, 0.48f, 1f),
            ManaFill = new Color(0.36f, 0.68f, 1.00f, 1f),
            Gold = new Color(1.00f, 0.88f, 0.38f, 1f),
            Danger = new Color(1.00f, 0.35f, 0.24f, 1f)
        };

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
            if (isLornTrial) return LornGold;
            if (mode == PersonaThemeMode.P5R) return P5R;
            if (mode == PersonaThemeMode.P3R) return P3R;
            return isNightOrFinal ? P5R : P3R;
        }

        public static string GetModeLabel(PersonaThemeMode mode)
        {
            switch (mode)
            {
                case PersonaThemeMode.P5R: return "P5R 炽红";
                case PersonaThemeMode.P3R: return "P3R 蔚蓝";
                default: return "双魂自动";
            }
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
            float border = 2f)
        {
            PersonaSkewGraphic panel = CreateSkewPanel(name, parent, bg, skewX, border, borderColor, new Vector2(4f, -4f), new Color(0f, 0f, 0f, 0.85f));
            Button btn = panel.gameObject.AddComponent<Button>();
            btn.targetGraphic = panel;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            cb.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            cb.disabledColor = new Color(0.55f, 0.55f, 0.58f, 0.70f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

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
