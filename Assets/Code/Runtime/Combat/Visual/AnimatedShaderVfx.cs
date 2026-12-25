using UnityEngine;

namespace AiRougue.Runtime.Combat.Visual
{
    /// <summary>
    /// 轻量自销毁 Shader 特效播放器：驱动 AiRougue/ShockwaveRing 与 AiRougue/SlashArc 的 _Progress（0→1）。
    /// 使用共享材质 + MaterialPropertyBlock，避免频繁材质实例化与 GC。
    /// </summary>
    public class AnimatedShaderVfx : MonoBehaviour
    {
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int ProgressId = Shader.PropertyToID("_Progress");

        private static Material shockwaveMat;
        private static Material slashArcMat;

        private Renderer targetRenderer;
        private MaterialPropertyBlock propBlock;
        private Color vfxColor = Color.white;
        private float duration = 0.2f;
        private float elapsed;
        private Vector3 startScale;
        private Vector3 endScale;
        private bool initialized;

        public static void SpawnShockwave(Vector3 position, float radius, Color color, float duration = 0.26f)
        {
            Shader shader = Shader.Find("AiRougue/ShockwaveRing");
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "ShockwaveRingVfx";
            StripCollider(go);

            go.transform.position = new Vector3(position.x, 0.08f, position.z);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            float diameter = Mathf.Max(0.8f, radius * 2.1f);
            Vector3 sStart = new Vector3(diameter * 0.72f, diameter * 0.72f, 1f);
            Vector3 sEnd = new Vector3(diameter * 1.08f, diameter * 1.08f, 1f);
            go.transform.localScale = sStart;

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && shader != null)
            {
                if (shockwaveMat == null)
                {
                    shockwaveMat = new Material(shader);
                    shockwaveMat.name = "AiRougue_ShockwaveRing_Shared";
                }

                r.sharedMaterial = shockwaveMat;
            }
            else if (r != null)
            {
                Shader fallback = Shader.Find("Sprites/Default");
                if (fallback != null)
                {
                    Material m = new Material(fallback);
                    m.color = new Color(color.r, color.g, color.b, 0.55f);
                    r.sharedMaterial = m;
                }
            }

            AnimatedShaderVfx vfx = go.AddComponent<AnimatedShaderVfx>();
            vfx.Play(r, color, Mathf.Max(0.06f, duration), sStart, sEnd);
        }

        public static void SpawnSlashArc(Vector3 origin, Vector3 aimDirection, float range, Color color, float duration = 0.16f)
        {
            Shader shader = Shader.Find("AiRougue/SlashArc");
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "SlashArcVfx";
            StripCollider(go);

            Vector3 aim = aimDirection;
            aim.y = 0f;
            if (aim.sqrMagnitude < 0.0001f) aim = Vector3.forward;
            aim.Normalize();

            float yaw = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;
            go.transform.position = new Vector3(origin.x, 0.42f, origin.z);
            // Quad 默认朝向 -Z，绕 X 转 90° 后局部 +Y 指向世界 +Z（前方），再按 yaw 旋转对准瞄准方向
            go.transform.rotation = Quaternion.Euler(90f, yaw, 0f);
            float diameter = Mathf.Max(1.6f, range * 2.05f);
            Vector3 scale = new Vector3(diameter, diameter, 1f);
            go.transform.localScale = scale;

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && shader != null)
            {
                if (slashArcMat == null)
                {
                    slashArcMat = new Material(shader);
                    slashArcMat.name = "AiRougue_SlashArc_Shared";
                }

                r.sharedMaterial = slashArcMat;
            }
            else if (r != null)
            {
                Shader fallback = Shader.Find("Sprites/Default");
                if (fallback != null)
                {
                    Material m = new Material(fallback);
                    m.color = new Color(color.r, color.g, color.b, 0.7f);
                    r.sharedMaterial = m;
                }
            }

            AnimatedShaderVfx vfx = go.AddComponent<AnimatedShaderVfx>();
            vfx.Play(r, color, Mathf.Max(0.05f, duration), scale * 0.92f, scale * 1.06f);
        }

        private void Play(Renderer r, Color color, float dur, Vector3 s0, Vector3 s1)
        {
            targetRenderer = r;
            vfxColor = color;
            duration = dur;
            startScale = s0;
            endScale = s1;
            elapsed = 0f;
            initialized = true;
            propBlock = new MaterialPropertyBlock();
            ApplyFrame(0f);

            if (!Application.isPlaying)
            {
                DestroyImmediate(gameObject);
            }
        }

        private void Update()
        {
            if (!initialized)
            {
                return;
            }

            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            ApplyFrame(t);

            if (elapsed >= duration)
            {
                Destroy(gameObject);
            }
        }

        private void ApplyFrame(float t)
        {
            transform.localScale = Vector3.Lerp(startScale, endScale, t);
            if (targetRenderer != null && propBlock != null)
            {
                targetRenderer.GetPropertyBlock(propBlock);
                propBlock.SetColor(ColorId, vfxColor);
                propBlock.SetFloat(ProgressId, t);
                targetRenderer.SetPropertyBlock(propBlock);
            }
        }

        private static void StripCollider(GameObject go)
        {
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(col);
                }
                else
                {
                    DestroyImmediate(col);
                }
            }
        }
    }
}
