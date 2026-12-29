using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    public enum UiEase
    {
        Linear = 0,
        OutCubic = 1,
        OutExpo = 2,
        OutBack = 3,
        InOutQuad = 4,
        OutQuad = 5
    }

    /// <summary>
    /// 零外部依赖、零每帧 GC 的类 DOTween 轻量动效引擎（严格基于 unscaledDeltaTime，暂停界面内同样丝滑 60FPS）：
    /// 支持 DOScale / DOAnchorPos / DOFade / DOPunchScale / DOShake / 弹窗弹入 / 列表错峰滑入。
    /// </summary>
    public sealed class UiTweenRunner : MonoBehaviour
    {
        private enum TweenKind
        {
            Scale = 0,
            AnchorPos = 1,
            Fade = 2,
            PunchScale = 3,
            ShakeAnchor = 4
        }

        private struct ActiveTween
        {
            public TweenKind Kind;
            public RectTransform Rect;
            public CanvasGroup Group;
            public Vector3 FromV3;
            public Vector3 ToV3;
            public float FromF;
            public float ToF;
            public float Delay;
            public float Elapsed;
            public float Duration;
            public UiEase Ease;
            public bool Active;
        }

        private static UiTweenRunner instance;
        private readonly List<ActiveTween> tweens = new List<ActiveTween>(96);

        public static UiTweenRunner Ensure()
        {
            if (instance != null) return instance;
            GameObject go = new GameObject("V4_UiTweenRunner");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<UiTweenRunner>();
            return instance;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            tweens.Clear();
        }

        private void Update()
        {
            if (tweens.Count == 0) return;
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            for (int i = tweens.Count - 1; i >= 0; i--)
            {
                ActiveTween tw = tweens[i];
                if (!tw.Active)
                {
                    tweens.RemoveAt(i);
                    continue;
                }

                if ((tw.Kind == TweenKind.Fade && tw.Group == null) || (tw.Kind != TweenKind.Fade && tw.Rect == null))
                {
                    tweens.RemoveAt(i);
                    continue;
                }

                if (tw.Delay > 0f)
                {
                    tw.Delay -= dt;
                    tweens[i] = tw;
                    continue;
                }

                tw.Elapsed += dt;
                float u = tw.Duration > 0.0001f ? Mathf.Clamp01(tw.Elapsed / tw.Duration) : 1f;
                float e = EvaluateEase(tw.Ease, u);

                switch (tw.Kind)
                {
                    case TweenKind.Scale:
                        tw.Rect.localScale = Vector3.LerpUnclamped(tw.FromV3, tw.ToV3, e);
                        break;

                    case TweenKind.AnchorPos:
                        Vector3 p = Vector3.LerpUnclamped(tw.FromV3, tw.ToV3, e);
                        tw.Rect.anchoredPosition = new Vector2(p.x, p.y);
                        break;

                    case TweenKind.Fade:
                        tw.Group.alpha = Mathf.LerpUnclamped(tw.FromF, tw.ToF, e);
                        break;

                    case TweenKind.PunchScale:
                    {
                        float damp = (1f - u) * Mathf.Sin(u * Mathf.PI * 2.5f);
                        float s = 1f + tw.ToF * damp;
                        tw.Rect.localScale = new Vector3(tw.FromV3.x * s, tw.FromV3.y * s, tw.FromV3.z);
                        if (u >= 1f) tw.Rect.localScale = tw.FromV3;
                        break;
                    }

                    case TweenKind.ShakeAnchor:
                    {
                        float mag = tw.ToF * (1f - u);
                        float sx = Mathf.Sin(tw.Elapsed * 76f) * mag;
                        float sy = Mathf.Cos(tw.Elapsed * 62f) * mag * 0.55f;
                        tw.Rect.anchoredPosition = u >= 1f
                            ? new Vector2(tw.FromV3.x, tw.FromV3.y)
                            : new Vector2(tw.FromV3.x + sx, tw.FromV3.y + sy);
                        break;
                    }
                }

                if (u >= 1f)
                {
                    tweens.RemoveAt(i);
                }
                else
                {
                    tweens[i] = tw;
                }
            }
        }

        private void AddOrReplace(ActiveTween next)
        {
            for (int i = tweens.Count - 1; i >= 0; i--)
            {
                ActiveTween cur = tweens[i];
                if (cur.Kind == next.Kind && cur.Rect == next.Rect && cur.Group == next.Group)
                {
                    tweens.RemoveAt(i);
                }
            }
            tweens.Add(next);
        }

        public void RunScale(RectTransform rt, Vector3 from, Vector3 to, float dur, UiEase ease, float delay)
        {
            if (rt == null) return;
            rt.localScale = from;
            AddOrReplace(new ActiveTween
            {
                Kind = TweenKind.Scale,
                Rect = rt,
                FromV3 = from,
                ToV3 = to,
                Duration = dur,
                Ease = ease,
                Delay = delay,
                Active = true
            });
        }

        public void RunAnchorPos(RectTransform rt, Vector2 from, Vector2 to, float dur, UiEase ease, float delay)
        {
            if (rt == null) return;
            rt.anchoredPosition = from;
            AddOrReplace(new ActiveTween
            {
                Kind = TweenKind.AnchorPos,
                Rect = rt,
                FromV3 = new Vector3(from.x, from.y, 0f),
                ToV3 = new Vector3(to.x, to.y, 0f),
                Duration = dur,
                Ease = ease,
                Delay = delay,
                Active = true
            });
        }

        public void RunFade(CanvasGroup cg, float from, float to, float dur, UiEase ease, float delay)
        {
            if (cg == null) return;
            cg.alpha = from;
            AddOrReplace(new ActiveTween
            {
                Kind = TweenKind.Fade,
                Group = cg,
                FromF = from,
                ToF = to,
                Duration = dur,
                Ease = ease,
                Delay = delay,
                Active = true
            });
        }

        public void RunPunchScale(RectTransform rt, float punchAmount, float dur)
        {
            if (rt == null) return;
            AddOrReplace(new ActiveTween
            {
                Kind = TweenKind.PunchScale,
                Rect = rt,
                FromV3 = Vector3.one,
                ToF = punchAmount,
                Duration = dur,
                Ease = UiEase.Linear,
                Active = true
            });
        }

        public void RunShake(RectTransform rt, Vector2 basePos, float strength, float dur)
        {
            if (rt == null) return;
            AddOrReplace(new ActiveTween
            {
                Kind = TweenKind.ShakeAnchor,
                Rect = rt,
                FromV3 = new Vector3(basePos.x, basePos.y, 0f),
                ToF = strength,
                Duration = dur,
                Ease = UiEase.Linear,
                Active = true
            });
        }

        private static float EvaluateEase(UiEase ease, float t)
        {
            switch (ease)
            {
                case UiEase.OutCubic:
                {
                    float inv = 1f - t;
                    return 1f - inv * inv * inv;
                }
                case UiEase.OutQuad:
                {
                    float inv = 1f - t;
                    return 1f - inv * inv;
                }
                case UiEase.OutExpo:
                    return t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * t);
                case UiEase.OutBack:
                {
                    const float c1 = 1.70158f;
                    const float c3 = c1 + 1f;
                    float tm1 = t - 1f;
                    return 1f + c3 * tm1 * tm1 * tm1 + c1 * tm1 * tm1;
                }
                case UiEase.InOutQuad:
                    return t < 0.5f ? 2f * t * t : 1f - Mathf.Pow(-2f * t + 2f, 2f) * 0.5f;
                default:
                    return t;
            }
        }
    }

    public static class UiTween
    {
        public static void DOScale(RectTransform rt, Vector3 to, float dur, UiEase ease = UiEase.OutBack, float delay = 0f)
        {
            if (rt == null) return;
            UiTweenRunner.Ensure().RunScale(rt, rt.localScale, to, dur, ease, delay);
        }

        public static void DOScaleFrom(RectTransform rt, Vector3 from, Vector3 to, float dur, UiEase ease = UiEase.OutBack, float delay = 0f)
        {
            if (rt == null) return;
            UiTweenRunner.Ensure().RunScale(rt, from, to, dur, ease, delay);
        }

        public static void DOAnchorPos(RectTransform rt, Vector2 to, float dur, UiEase ease = UiEase.OutExpo, float delay = 0f)
        {
            if (rt == null) return;
            UiTweenRunner.Ensure().RunAnchorPos(rt, rt.anchoredPosition, to, dur, ease, delay);
        }

        public static void DOAnchorPosFrom(RectTransform rt, Vector2 from, Vector2 to, float dur, UiEase ease = UiEase.OutExpo, float delay = 0f)
        {
            if (rt == null) return;
            UiTweenRunner.Ensure().RunAnchorPos(rt, from, to, dur, ease, delay);
        }

        public static void DOFade(GameObject go, float from, float to, float dur, UiEase ease = UiEase.OutCubic, float delay = 0f)
        {
            if (go == null) return;
            CanvasGroup cg = go.GetComponent<CanvasGroup>();
            if (cg == null) cg = go.AddComponent<CanvasGroup>();
            UiTweenRunner.Ensure().RunFade(cg, from, to, dur, ease, delay);
        }

        public static void DOPunchScale(RectTransform rt, float punch = 0.14f, float dur = 0.24f)
        {
            if (rt == null) return;
            UiTweenRunner.Ensure().RunPunchScale(rt, punch, dur);
        }

        public static void DOShake(RectTransform rt, Vector2 basePos, float strength = 10f, float dur = 0.24f)
        {
            if (rt == null) return;
            UiTweenRunner.Ensure().RunShake(rt, basePos, strength, dur);
        }

        public static void AnimateModalOpen(GameObject rootGo, RectTransform frameRt)
        {
            if (rootGo != null) DOFade(rootGo, 0f, 1f, 0.18f, UiEase.OutCubic);
            if (frameRt != null)
            {
                DOScaleFrom(frameRt, new Vector3(0.93f, 0.93f, 1f), Vector3.one, 0.24f, UiEase.OutBack);
            }
        }

        public static void StaggerPopChildren(Transform container, float stepDelay = 0.035f, int maxAnimated = 12)
        {
            if (container == null) return;
            int count = Mathf.Min(container.childCount, maxAnimated);
            for (int i = 0; i < count; i++)
            {
                RectTransform child = container.GetChild(i) as RectTransform;
                if (child == null || !child.gameObject.activeSelf) continue;
                float delay = i * stepDelay;
                DOFade(child.gameObject, 0f, 1f, 0.18f, UiEase.OutCubic, delay);
                DOScaleFrom(child, new Vector3(0.92f, 0.92f, 1f), Vector3.one, 0.24f, UiEase.OutBack, delay);
            }
        }
    }

    /// <summary>
    /// 按钮与卡片通用微动效组件：悬停弹性微抬 + 按下微缩回弹 + 焦点主按钮呼吸脉动。
    /// </summary>
    public sealed class UiMotionInteractable : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private RectTransform rt;
        private Selectable selectable;
        private float hoverScale = 1.035f;
        private float pressScale = 0.96f;
        private bool breathingCta;
        private bool isHovered;
        private bool isPressed;

        public void Configure(float hover = 1.035f, float press = 0.96f, bool breathe = false)
        {
            hoverScale = hover;
            pressScale = press;
            breathingCta = breathe;
        }

        private void Awake()
        {
            rt = transform as RectTransform;
            selectable = GetComponent<Selectable>();
        }

        private void OnDisable()
        {
            isHovered = false;
            isPressed = false;
            if (rt != null) rt.localScale = Vector3.one;
        }

        private void Update()
        {
            if (!breathingCta || isHovered || isPressed || rt == null) return;
            if (selectable != null && !selectable.interactable) return;
            float s = 1f + Mathf.Sin(Time.unscaledTime * 3.2f) * 0.018f;
            rt.localScale = new Vector3(s, s, 1f);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (selectable != null && !selectable.interactable) return;
            isHovered = true;
            if (rt != null) UiTween.DOScale(rt, new Vector3(hoverScale, hoverScale, 1f), 0.14f, UiEase.OutBack);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            isHovered = false;
            isPressed = false;
            if (rt != null) UiTween.DOScale(rt, Vector3.one, 0.14f, UiEase.OutCubic);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (selectable != null && !selectable.interactable) return;
            isPressed = true;
            if (rt != null) UiTween.DOScale(rt, new Vector3(pressScale, pressScale, 1f), 0.07f, UiEase.OutQuad);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            isPressed = false;
            if (rt != null)
            {
                Vector3 target = isHovered ? new Vector3(hoverScale, hoverScale, 1f) : Vector3.one;
                UiTween.DOScale(rt, target, 0.16f, UiEase.OutBack);
            }
        }
    }
}
