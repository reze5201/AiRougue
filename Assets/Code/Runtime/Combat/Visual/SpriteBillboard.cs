using UnityEngine;

namespace AiRougue.Runtime.Combat.Visual
{
    /// <summary>
    /// 3D 地形 + 2D 纸片人表现组件：始终朝向俯视角相机，支持左右翻转、受击闪白与脚底占位阴影。
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class SpriteBillboard : MonoBehaviour
    {
        [SerializeField] private bool lockYAxisOnly;
        [SerializeField] private bool createGroundShadow = true;
        [SerializeField] private float shadowRadius = 0.45f;

        private SpriteRenderer spriteRenderer;
        private UnityEngine.Camera cachedCamera;
        private Color baseColor = Color.white;
        private Color flashColor = Color.white;
        private float flashTimer;

        private static Sprite cachedShadowSprite;

        private void Awake()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer != null)
            {
                baseColor = spriteRenderer.color;
            }

            if (createGroundShadow)
            {
                EnsureShadowChild();
            }
        }

        public void SetSprite(Sprite sprite)
        {
            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponent<SpriteRenderer>();
            }

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = sprite;
            }
        }

        public void SetBaseColor(Color color)
        {
            baseColor = color;
            if (flashTimer <= 0f && spriteRenderer != null)
            {
                spriteRenderer.color = baseColor;
            }
        }

        public void SetFacingRight(bool facingRight)
        {
            if (spriteRenderer != null)
            {
                spriteRenderer.flipX = !facingRight;
            }
        }

        public void TriggerHitFlash(Color color, float duration = 0.09f)
        {
            if (spriteRenderer == null)
            {
                return;
            }

            flashColor = color;
            flashTimer = Mathf.Max(0.01f, duration);
            spriteRenderer.color = flashColor;
        }

        private void Update()
        {
            if (flashTimer > 0f)
            {
                flashTimer -= Time.deltaTime;
                if (flashTimer <= 0f && spriteRenderer != null)
                {
                    spriteRenderer.color = baseColor;
                }
            }
        }

        private void LateUpdate()
        {
            if (cachedCamera == null)
            {
                cachedCamera = UnityEngine.Camera.main;
            }

            if (cachedCamera == null)
            {
                return;
            }

            if (lockYAxisOnly)
            {
                Vector3 forward = cachedCamera.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude > 0.0001f)
                {
                    transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
                }
            }
            else
            {
                transform.rotation = cachedCamera.transform.rotation;
            }
        }

        private void EnsureShadowChild()
        {
            Transform parent = transform.parent;
            if (parent == null || parent.Find("GroundShadow") != null)
            {
                return;
            }

            GameObject shadowGo = new GameObject("GroundShadow");
            shadowGo.transform.SetParent(parent, false);
            shadowGo.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            shadowGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            float diameter = shadowRadius * 2f;
            shadowGo.transform.localScale = new Vector3(diameter, diameter, 1f);

            SpriteRenderer shadowRenderer = shadowGo.AddComponent<SpriteRenderer>();
            shadowRenderer.sprite = GetOrCreateShadowSprite();
            shadowRenderer.color = new Color(0f, 0f, 0f, 0.35f);
            shadowRenderer.sortingOrder = -10;
        }

        private static Sprite GetOrCreateShadowSprite()
        {
            if (cachedShadowSprite != null)
            {
                return cachedShadowSprite;
            }

            const int size = 32;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float invRadius = 1f / half;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) * invRadius;
                    float dy = (y - half) * invRadius;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    byte alpha = dist <= 1f ? (byte)Mathf.RoundToInt((1f - dist * dist) * 255f) : (byte)0;
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            cachedShadowSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
            cachedShadowSprite.name = "ProceduralGroundShadow";
            return cachedShadowSprite;
        }
    }
}
