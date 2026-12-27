using UnityEngine;
using UnityEngine.UI;

namespace AiRougue.Runtime.V4.UI.Persona
{
    /// <summary>
    /// 程序化 Persona 风格斜切矩形 UGUI 组件（零外部贴图依赖）：
    /// 支持平行四边形倾斜、硬边错位投影与锐利描边，用于复刻 P5R / P3R 风格卡片、血条与 Cut-In。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PersonaSkewGraphic : MaskableGraphic
    {
        public float SkewX = 12f;
        public float BorderThickness = 0f;
        public Color BorderColor = Color.white;
        public Vector2 ShadowOffset = Vector2.zero;
        public Color ShadowColor = new Color(0f, 0f, 0f, 0.85f);

        public void Configure(Color fill, float skewX = 12f, float borderThickness = 0f, Color? borderColor = null, Vector2? shadowOffset = null, Color? shadowColor = null)
        {
            color = fill;
            SkewX = skewX;
            BorderThickness = borderThickness;
            if (borderColor.HasValue) BorderColor = borderColor.Value;
            if (shadowOffset.HasValue) ShadowOffset = shadowOffset.Value;
            if (shadowColor.HasValue) ShadowColor = shadowColor.Value;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 0.01f || r.height <= 0.01f) return;

            float halfSkew = Mathf.Clamp(SkewX * 0.5f, -r.width * 0.35f, r.width * 0.35f);

            // 1. 硬边错位投影（P5R 经典黑/红硬阴影）
            if (ShadowOffset.sqrMagnitude > 0.01f && ShadowColor.a > 0.01f)
            {
                AddSkewQuad(vh,
                    r.xMin + ShadowOffset.x, r.yMin + ShadowOffset.y,
                    r.xMax + ShadowOffset.x, r.yMax + ShadowOffset.y,
                    halfSkew, ShadowColor);
            }

            // 2. 外描边
            if (BorderThickness > 0.01f && BorderColor.a > 0.01f)
            {
                AddSkewQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, halfSkew, BorderColor);
                float bt = Mathf.Min(BorderThickness, Mathf.Min(r.width, r.height) * 0.4f);
                AddSkewQuad(vh, r.xMin + bt, r.yMin + bt, r.xMax - bt, r.yMax - bt, halfSkew, color);
            }
            else
            {
                AddSkewQuad(vh, r.xMin, r.yMin, r.xMax, r.yMax, halfSkew, color);
            }
        }

        private static void AddSkewQuad(VertexHelper vh, float x0, float y0, float x1, float y1, float halfSkew, Color32 col)
        {
            int idx = vh.currentVertCount;
            UIVertex v = UIVertex.simpleVert;
            v.color = col;

            v.position = new Vector3(x0 - halfSkew, y0, 0f); v.uv0 = new Vector2(0f, 0f); vh.AddVert(v);
            v.position = new Vector3(x0 + halfSkew, y1, 0f); v.uv0 = new Vector2(0f, 1f); vh.AddVert(v);
            v.position = new Vector3(x1 + halfSkew, y1, 0f); v.uv0 = new Vector2(1f, 1f); vh.AddVert(v);
            v.position = new Vector3(x1 - halfSkew, y0, 0f); v.uv0 = new Vector2(1f, 0f); vh.AddVert(v);

            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }
    }
}
