using UnityEngine;

namespace AiRougue.Runtime.Combat.Visual
{
    /// <summary>
    /// 3D 地形 + 2D 纸片人表现组件：
    /// 始终朝向俯视角相机，内置纯白受击闪烁 / 元素状态染色 Shader（零 GC MaterialPropertyBlock），
    /// 并提供 2.5D Q 版纸片人程序化动效（待机呼吸、移动弹跳+摇摆、攻击前冲缩放），同时支持后续无缝挂接 Animator 序列帧。
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class SpriteBillboard : MonoBehaviour
    {
        private static readonly int FlashAmountId = Shader.PropertyToID("_FlashAmount");
        private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");
        private static readonly int StatusColorId = Shader.PropertyToID("_StatusColor");
        private static readonly int StatusAmountId = Shader.PropertyToID("_StatusAmount");

        [SerializeField] private bool lockYAxisOnly;
        [SerializeField] private bool createGroundShadow = true;
        [SerializeField] private float shadowRadius = 0.48f;
        [SerializeField] private bool enableProceduralMotion = true;

        private SpriteRenderer spriteRenderer;
        private UnityEngine.Camera cachedCamera;
        private MaterialPropertyBlock propBlock;
        private Color baseColor = Color.white;
        private Color flashColor = Color.white;
        private float flashTimer;
        private float flashDuration = 0.09f;

        private Color statusColor = Color.white;
        private float statusAmount;

        // 程序化 2.5D 动效状态
        private Vector3 baseLocalPos;
        private Vector3 baseLocalScale = Vector3.one;
        private bool baseTransformCaptured;
        private Vector3 lastParentPos;
        private bool hasLastParentPos;
        private float idlePhase;
        private float walkPhase;
        private float smoothedMoveFactor;
        private float currentTiltDegrees;
        private float lungeTimer;
        private float lungeDuration = 0.14f;
        private Vector3 lungeWorldDir;
        private bool facingRight = true;
        private float smoothedFlipScaleX = 1f;

        private static Sprite cachedShadowSprite;
        private static Material sharedBillboardMaterial;
        private bool usingCustomShader;

        private void Awake()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer != null)
            {
                baseColor = spriteRenderer.color;
                TryApplyCustomShader();
            }

            CaptureBaseTransform();
            idlePhase = Random.Range(0f, Mathf.PI * 2f);

            if (createGroundShadow)
            {
                EnsureShadowChild();
            }
        }

        private void CaptureBaseTransform()
        {
            if (baseTransformCaptured)
            {
                return;
            }

            baseLocalPos = transform.localPosition;
            baseLocalScale = transform.localScale;
            if (baseLocalScale.sqrMagnitude < 0.0001f)
            {
                baseLocalScale = Vector3.one;
            }

            baseTransformCaptured = true;
            if (transform.parent != null)
            {
                lastParentPos = transform.parent.position;
                hasLastParentPos = true;
            }
        }

        private void TryApplyCustomShader()
        {
            if (spriteRenderer == null)
            {
                return;
            }

            if (sharedBillboardMaterial == null)
            {
                Shader shader = Shader.Find("AiRougue/PaperBillboard");
                if (shader != null)
                {
                    sharedBillboardMaterial = new Material(shader);
                    sharedBillboardMaterial.name = "AiRougue_PaperBillboard_Shared";
                }
            }

            if (sharedBillboardMaterial != null)
            {
                spriteRenderer.sharedMaterial = sharedBillboardMaterial;
                usingCustomShader = true;
                if (propBlock == null)
                {
                    propBlock = new MaterialPropertyBlock();
                }
            }
        }

        public void SetProceduralMotionEnabled(bool enabled)
        {
            enableProceduralMotion = enabled;
            if (!enabled && baseTransformCaptured)
            {
                transform.localPosition = baseLocalPos;
                transform.localScale = baseLocalScale;
                currentTiltDegrees = 0f;
            }
        }

        public void SetBaseScale(Vector3 scale)
        {
            baseLocalScale = scale;
            baseTransformCaptured = true;
            transform.localScale = scale;
        }

        public void SetSprite(Sprite sprite)
        {
            if (spriteRenderer == null)
            {
                spriteRenderer = GetComponent<SpriteRenderer>();
                TryApplyCustomShader();
            }

            if (spriteRenderer != null)
            {
                spriteRenderer.sprite = sprite;
            }
        }

        public void SetBaseColor(Color color)
        {
            baseColor = color;
            if (spriteRenderer != null && (usingCustomShader || flashTimer <= 0f))
            {
                spriteRenderer.color = baseColor;
            }
        }

        public void SetFacingRight(bool right)
        {
            facingRight = right;
        }

        /// <summary>
        /// 可选挂接 Unity Animator 序列帧控制器，随时升级为手绘多帧动画。
        /// </summary>
        public void SetAnimatorController(RuntimeAnimatorController controller)
        {
            if (controller == null)
            {
                return;
            }

            Animator anim = GetComponent<Animator>();
            if (anim == null)
            {
                anim = gameObject.AddComponent<Animator>();
            }

            anim.runtimeAnimatorController = controller;
        }

        public void TriggerHitFlash(Color color, float duration = 0.09f)
        {
            if (spriteRenderer == null)
            {
                return;
            }

            flashColor = color;
            flashDuration = Mathf.Max(0.02f, duration);
            flashTimer = flashDuration;
            if (!usingCustomShader)
            {
                spriteRenderer.color = flashColor;
            }
            else
            {
                PushShaderProperties();
            }
        }

        /// <summary>
        /// 触发攻击前冲与弹压感（近战挥砍/远程射击/施法通用）。
        /// </summary>
        public void TriggerAttackLunge(Vector3 aimWorldDirection, float duration = 0.14f)
        {
            if (!enableProceduralMotion)
            {
                return;
            }

            aimWorldDirection.y = 0f;
            lungeWorldDir = aimWorldDirection.sqrMagnitude > 0.0001f ? aimWorldDirection.normalized : Vector3.forward;
            lungeDuration = Mathf.Max(0.05f, duration);
            lungeTimer = lungeDuration;
        }

        /// <summary>
        /// 设置冰冻/灼烧/中毒等持续状态叠色（intensity = 0 清除）。
        /// </summary>
        public void SetStatusTint(Color color, float intensity)
        {
            float clamped = Mathf.Clamp01(intensity);
            if (Mathf.Approximately(statusAmount, clamped) && statusColor == color)
            {
                return;
            }

            statusColor = color;
            statusAmount = clamped;
            if (usingCustomShader)
            {
                PushShaderProperties();
            }
            else if (spriteRenderer != null && flashTimer <= 0f)
            {
                spriteRenderer.color = Color.Lerp(baseColor, statusColor, statusAmount * 0.55f);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (flashTimer > 0f)
            {
                flashTimer = Mathf.Max(0f, flashTimer - dt);
                if (usingCustomShader)
                {
                    PushShaderProperties();
                }
                else if (flashTimer <= 0f && spriteRenderer != null)
                {
                    spriteRenderer.color = statusAmount > 0.01f
                        ? Color.Lerp(baseColor, statusColor, statusAmount * 0.55f)
                        : baseColor;
                }
            }

            if (enableProceduralMotion)
            {
                UpdateProceduralMotion(dt);
            }
        }

        private void UpdateProceduralMotion(float dt)
        {
            CaptureBaseTransform();

            float speed = 0f;
            if (transform.parent != null)
            {
                Vector3 curPos = transform.parent.position;
                if (hasLastParentPos)
                {
                    Vector3 delta = curPos - lastParentPos;
                    delta.y = 0f;
                    speed = delta.magnitude / dt;
                }

                lastParentPos = curPos;
                hasLastParentPos = true;
            }

            float targetMove = Mathf.Clamp01(speed / 2.2f);
            smoothedMoveFactor = Mathf.MoveTowards(smoothedMoveFactor, targetMove, dt * 10f);

            idlePhase += dt * 3.1f;
            if (smoothedMoveFactor > 0.05f)
            {
                walkPhase += dt * (9.5f + Mathf.Clamp(speed, 0f, 8f) * 0.7f);
            }
            else
            {
                walkPhase = Mathf.MoveTowards(walkPhase, Mathf.Round(walkPhase / Mathf.PI) * Mathf.PI, dt * 8f);
            }

            // 丝滑纸片翻面缩放（消除硬切 flipX 卡顿感）
            float targetFlip = facingRight ? 1f : -1f;
            smoothedFlipScaleX = Mathf.Lerp(smoothedFlipScaleX, targetFlip, 1f - Mathf.Exp(-20f * dt));
            if (Mathf.Abs(smoothedFlipScaleX) < 0.08f) smoothedFlipScaleX = targetFlip * 0.08f;

            // 1. 待机呼吸 + 行走弹跳
            float breathe = Mathf.Sin(idlePhase) * 0.036f * (1f - smoothedMoveFactor * 0.5f);
            float hop = Mathf.Abs(Mathf.Sin(walkPhase)) * 0.16f * smoothedMoveFactor;
            float walkStretch = Mathf.Sin(walkPhase * 2f) * 0.055f * smoothedMoveFactor;
            currentTiltDegrees = Mathf.Sin(walkPhase) * 7.5f * smoothedMoveFactor;

            float sx = 1f - breathe - walkStretch;
            float sy = 1f + breathe + walkStretch;
            Vector3 offsetLocal = new Vector3(0f, hop, 0f);

            // 2. 攻击前冲（预备蓄力 → 爆发前冲拉伸）
            if (lungeTimer > 0f)
            {
                lungeTimer = Mathf.Max(0f, lungeTimer - dt);
                float t = 1f - (lungeTimer / lungeDuration);
                float impulse = t < 0.25f ? -Mathf.Sin((t / 0.25f) * Mathf.PI * 0.5f) * 0.35f : Mathf.Sin(((t - 0.25f) / 0.75f) * Mathf.PI);
                sx += impulse * 0.16f;
                sy -= impulse * 0.09f;

                if (transform.parent != null)
                {
                    Vector3 localLunge = transform.parent.InverseTransformDirection(lungeWorldDir);
                    offsetLocal += localLunge * (impulse * 0.28f);
                }

                float lungeTilt = !facingRight ? 12f : -12f;
                currentTiltDegrees += lungeTilt * impulse;
            }

            transform.localPosition = baseLocalPos + offsetLocal;
            transform.localScale = new Vector3(
                baseLocalScale.x * sx * smoothedFlipScaleX,
                baseLocalScale.y * sy,
                baseLocalScale.z);
        }

        private void PushShaderProperties()
        {
            if (spriteRenderer == null || !usingCustomShader)
            {
                return;
            }

            if (propBlock == null)
            {
                propBlock = new MaterialPropertyBlock();
            }

            spriteRenderer.GetPropertyBlock(propBlock);
            float flashAmt = flashTimer > 0f ? Mathf.Clamp01(flashTimer / flashDuration) : 0f;
            propBlock.SetFloat(FlashAmountId, flashAmt);
            propBlock.SetColor(FlashColorId, flashColor);
            propBlock.SetColor(StatusColorId, statusColor);
            propBlock.SetFloat(StatusAmountId, statusAmount);
            spriteRenderer.SetPropertyBlock(propBlock);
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

            Quaternion baseRot;
            if (lockYAxisOnly)
            {
                Vector3 forward = cachedCamera.transform.forward;
                forward.y = 0f;
                baseRot = forward.sqrMagnitude > 0.0001f
                    ? Quaternion.LookRotation(forward.normalized, Vector3.up)
                    : Quaternion.identity;
            }
            else
            {
                baseRot = cachedCamera.transform.rotation;
            }

            if (enableProceduralMotion && Mathf.Abs(currentTiltDegrees) > 0.01f)
            {
                transform.rotation = baseRot * Quaternion.Euler(0f, 0f, currentTiltDegrees);
            }
            else
            {
                transform.rotation = baseRot;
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
            shadowRenderer.color = new Color(0f, 0f, 0f, 0.38f);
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
