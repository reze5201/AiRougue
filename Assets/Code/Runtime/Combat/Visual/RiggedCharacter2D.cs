using System.Collections.Generic;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Visual
{
    public enum RigCharacterPreset
    {
        HeroYubai = 0,
        BoneSoldier = 1,
        SwampFrog = 2,
        WindArcher = 3,
        WoodBeetle = 4,
        VolcanoGolem = 5,
        FrostGuard = 6,
        PaperMinion = 7
    }

    public enum RigWeaponVisualKind
    {
        TwinDaggers = 0,
        StarfallBow = 1,
        AbyssStaff = 2,
        TitanHammer = 3,
        EnemySpear = 4,
        EnemyLantern = 5,
        EnemyBow = 6,
        EnemyClub = 7
    }

    /// <summary>
    /// 《未竟之页》分件刚体 2D 骨骼动画组件（零外部包依赖，60 FPS 流畅关节插值 + 3 节物理飘带围巾）：
    /// 14 根真实层级骨骼（Root → Hip → LegL/LegR + Torso → BackCloak + 3节 ScarfChain + Head/Eyes + ArmL + ArmR → WeaponPivot），
    /// 支持待机呼吸/眨眼、真实双腿奔跑步态、3 段连招挥砍/施法、360° 翻滚空翻与受击后仰闪白，
    /// 所有骨骼共享 AiRougue/PaperBillboard Shader 与 MaterialPropertyBlock（零每帧 GC）。
    /// </summary>
    public sealed class RiggedCharacter2D : MonoBehaviour
    {
        private static readonly int FlashAmountId = Shader.PropertyToID("_FlashAmount");
        private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");
        private static readonly int StatusColorId = Shader.PropertyToID("_StatusColor");
        private static readonly int StatusAmountId = Shader.PropertyToID("_StatusAmount");

        private static Material sharedRigMaterial;
        private static readonly Dictionary<string, Sprite> PartSpriteCache = new Dictionary<string, Sprite>(64);
        private static readonly Dictionary<string, Sprite> LoadedArtPartCache = new Dictionary<string, Sprite>(32);

        private UnityEngine.Camera cachedCamera;
        private MaterialPropertyBlock propBlock;
        private readonly List<SpriteRenderer> allRenderers = new List<SpriteRenderer>(16);

        // 骨骼层级节点
        private Transform flipPivot;
        private Transform shadowTf;
        private Transform rootBone;
        private Transform hipBone;
        private Transform torsoBone;
        private Transform headBone;
        private Transform eyesTf;
        private Transform armLBone;
        private Transform armRBone;
        private Transform legLBone;
        private Transform legRBone;
        private Transform backCloakBone;
        private Transform weaponPivot;
        private Transform offhandWeaponPivot;
        private Transform scarf0;
        private Transform scarf1;
        private Transform scarf2;

        private SpriteRenderer weaponRenderer;
        private SpriteRenderer offhandRenderer;

        // 动画状态机与阻尼弹簧状态
        private RigCharacterPreset activePreset = RigCharacterPreset.HeroYubai;
        private RigWeaponVisualKind activeWeapon = RigWeaponVisualKind.TwinDaggers;
        private Vector3 baseScale = Vector3.one;
        private Vector3 lastWorldPos;
        private bool hasLastPos;
        private bool facingRight = true;
        private float currentFlipX = 1f;
        private float idlePhase;
        private float walkPhase;
        private float moveBlend;
        private float smoothedSpeed;

        // 攻击 / 翻滚 / 受击 / 眨眼
        private float attackTimer;
        private float attackDuration = 0.28f;
        private int attackComboStep;
        private bool attackIsRanged;

        private float rollTimer;
        private float rollDuration = 0.26f;

        private float hurtTimer;
        private float hurtDuration = 0.22f;

        private float blinkCooldown = 2.6f;
        private float blinkTimer;

        // 3 节围巾弹簧角速度
        private float scarfVel0, scarfAng0;
        private float scarfVel1, scarfAng1;
        private float scarfVel2, scarfAng2;

        // 受击闪白与状态染色
        private Color flashColor = Color.white;
        private float flashTimer;
        private float flashDuration = 0.09f;
        private Color statusColor = Color.white;
        private float statusAmount;
        private bool built;

        public void Initialize(RigCharacterPreset preset, Vector3 scale, RigWeaponVisualKind weapon = RigWeaponVisualKind.TwinDaggers)
        {
            activePreset = preset;
            activeWeapon = weapon;
            baseScale = scale.sqrMagnitude > 0.0001f ? scale : Vector3.one;
            idlePhase = Random.Range(0f, Mathf.PI * 2f);
            blinkCooldown = Random.Range(1.8f, 4.2f);
            flashTimer = 0f;
            statusAmount = 0f;
            attackTimer = 0f;
            rollTimer = 0f;
            hurtTimer = 0f;
            moveBlend = 0f;
            hasLastPos = false;

            EnsureMaterial();
            RebuildSkeleton();
            transform.localScale = baseScale;
        }

        public void SetBaseScale(Vector3 scale)
        {
            baseScale = scale.sqrMagnitude > 0.0001f ? scale : Vector3.one;
            transform.localScale = baseScale;
        }

        public void SetWeaponVisual(RigWeaponVisualKind weapon)
        {
            activeWeapon = weapon;
            if (!built) return;
            ApplyWeaponSprites();
        }

        public void SetWeaponByCarrierId(string carrierDefId)
        {
            if (carrierDefId == "carrier_starfall_bow") SetWeaponVisual(RigWeaponVisualKind.StarfallBow);
            else if (carrierDefId == "carrier_abyss_staff") SetWeaponVisual(RigWeaponVisualKind.AbyssStaff);
            else if (carrierDefId == "carrier_titan_hammer") SetWeaponVisual(RigWeaponVisualKind.TitanHammer);
            else SetWeaponVisual(RigWeaponVisualKind.TwinDaggers);
        }

        public void SetFacingRight(bool right)
        {
            facingRight = right;
        }

        public void TriggerAttack(int comboStep = 0, bool isRanged = false, float duration = 0.28f)
        {
            attackComboStep = comboStep % 3;
            attackIsRanged = isRanged;
            attackDuration = Mathf.Max(0.16f, duration);
            attackTimer = attackDuration;
        }

        public void TriggerRoll(float duration = 0.24f)
        {
            rollDuration = Mathf.Max(0.16f, duration);
            rollTimer = rollDuration;
        }

        public void TriggerHurt()
        {
            hurtDuration = 0.22f;
            hurtTimer = hurtDuration;
        }

        public void TriggerHitFlash(Color color, float duration = 0.09f)
        {
            flashColor = color;
            flashDuration = Mathf.Max(0.03f, duration);
            flashTimer = flashDuration;
            if (color == Color.white || color == Color.red) TriggerHurt();
            PushShaderProperties();
        }

        public void SetStatusTint(Color color, float amount)
        {
            statusColor = color;
            statusAmount = Mathf.Clamp01(amount);
            PushShaderProperties();
        }

        private void LateUpdate()
        {
            if (!built) return;
            float dt = Time.deltaTime;
            if (dt <= 0.00001f) dt = Time.unscaledDeltaTime;

            FaceCamera();
            UpdateLocomotionMetrics(dt);
            UpdateBoneAnimation(dt);
            UpdateFlashAndStatus(dt);
        }

        private void FaceCamera()
        {
            if (cachedCamera == null) cachedCamera = UnityEngine.Camera.main;
            if (cachedCamera == null) return;
            transform.rotation = cachedCamera.transform.rotation;
        }

        private void UpdateLocomotionMetrics(float dt)
        {
            Transform refTf = transform.parent != null ? transform.parent : transform;
            Vector3 curPos = refTf.position;
            float instSpeed = 0f;
            if (hasLastPos && dt > 0.0001f)
            {
                Vector3 delta = curPos - lastWorldPos;
                delta.y = 0f;
                instSpeed = delta.magnitude / dt;
            }
            lastWorldPos = curPos;
            hasLastPos = true;

            smoothedSpeed = Mathf.Lerp(smoothedSpeed, Mathf.Min(instSpeed, 14f), 1f - Mathf.Exp(-14f * dt));
            float targetMove = Mathf.Clamp01(smoothedSpeed / 4.2f);
            moveBlend = Mathf.Lerp(moveBlend, targetMove, 1f - Mathf.Exp(-12f * dt));

            idlePhase += dt * 3.0f;
            if (moveBlend > 0.04f)
            {
                float strideRate = activePreset == RigCharacterPreset.SwampFrog ? 11.5f : 13.5f;
                walkPhase += dt * (strideRate * (0.45f + 0.65f * moveBlend));
            }
            else
            {
                // 平滑回中，不生硬跳变
                walkPhase = Mathf.LerpAngle(walkPhase * Mathf.Rad2Deg, 0f, dt * 8f) * Mathf.Deg2Rad;
            }
        }

        private void UpdateBoneAnimation(float dt)
        {
            // 1. 丝滑水平翻转（纸片翻面感，不生硬跳变）
            float targetFlip = facingRight ? 1f : -1f;
            currentFlipX = Mathf.Lerp(currentFlipX, targetFlip, 1f - Mathf.Exp(-22f * dt));
            if (Mathf.Abs(currentFlipX) < 0.08f) currentFlipX = targetFlip * 0.08f;
            flipPivot.localScale = new Vector3(currentFlipX, 1f, 1f);

            // 2. 眨眼控制
            if (eyesTf != null)
            {
                if (blinkTimer > 0f)
                {
                    blinkTimer -= dt;
                    eyesTf.localScale = new Vector3(1f, 0.14f, 1f);
                }
                else
                {
                    eyesTf.localScale = Vector3.one;
                    blinkCooldown -= dt;
                    if (blinkCooldown <= 0f)
                    {
                        blinkTimer = 0.11f;
                        blinkCooldown = Random.Range(2.4f, 4.8f);
                    }
                }
            }

            // 3. 基础呼吸与奔跑步态计算
            float breath = Mathf.Sin(idlePhase);
            float strideSin = Mathf.Sin(walkPhase);
            float strideCos = Mathf.Cos(walkPhase);
            float bounce = Mathf.Abs(strideSin) * moveBlend;

            bool isHopper = activePreset == RigCharacterPreset.SwampFrog;
            float hipBobY = isHopper
                ? (bounce * 0.24f + breath * 0.02f * (1f - moveBlend))
                : (bounce * 0.10f + breath * 0.022f * (1f - moveBlend));

            float legAmp = isHopper ? 32f : 38f;
            float legLAng = strideSin * legAmp * moveBlend;
            float legRAng = -strideSin * legAmp * moveBlend;
            float legLiftL = Mathf.Max(0f, strideCos) * 0.07f * moveBlend;
            float legLiftR = Mathf.Max(0f, -strideCos) * 0.07f * moveBlend;

            float torsoTilt = -10f * moveBlend + breath * 1.8f * (1f - moveBlend);
            float headTilt = 4f * moveBlend + Mathf.Sin(idlePhase - 0.6f) * 3.0f;

            float armLAng = -strideSin * 30f * moveBlend - 8f + breath * 3f;
            float armRAng = strideSin * 28f * moveBlend + 12f - breath * 3f;
            float weaponExtraAng = 0f;

            Vector3 rootOffset = Vector3.zero;
            Vector3 rootScale = Vector3.one;
            float rootRotZ = 0f;

            // 4. 翻滚 360° 空翻动画
            if (rollTimer > 0f)
            {
                rollTimer = Mathf.Max(0f, rollTimer - dt);
                float p = 1f - (rollTimer / rollDuration);
                rootRotZ = -360f * SmoothStep(p);
                float arc = Mathf.Sin(p * Mathf.PI);
                rootOffset.y += arc * 0.34f;
                rootScale = new Vector3(1.12f, 0.88f, 1f);
                legLAng = 52f;
                legRAng = -48f;
                armLAng = -60f;
                armRAng = 60f;
            }

            // 5. 三段连招攻击 / 远程蓄力释放动画（带预备帧→爆发挥斩→收势回弹）
            if (attackTimer > 0f)
            {
                attackTimer = Mathf.Max(0f, attackTimer - dt);
                float p = 1f - (attackTimer / attackDuration);

                if (attackIsRanged)
                {
                    if (p < 0.28f)
                    {
                        float t = p / 0.28f;
                        armRAng = Mathf.Lerp(10f, 58f, t);
                        armLAng = Mathf.Lerp(-8f, 44f, t);
                        torsoTilt += Mathf.Lerp(0f, 9f, t);
                    }
                    else
                    {
                        float t = (p - 0.28f) / 0.72f;
                        float recoil = Mathf.Sin(t * Mathf.PI) * (1f - t);
                        armRAng = Mathf.Lerp(42f, 12f, t) + recoil * 18f;
                        armLAng = Mathf.Lerp(26f, -8f, t);
                        torsoTilt += recoil * 12f;
                        rootOffset.x -= recoil * 0.12f;
                    }
                }
                else
                {
                    // 近战 3 段不同挥砍轨线
                    if (p < 0.22f)
                    {
                        // 蓄力预备帧
                        float t = p / 0.22f;
                        float wind = attackComboStep == 1 ? -75f : (attackComboStep == 2 ? 128f : 96f);
                        armRAng = Mathf.Lerp(armRAng, wind, t);
                        armLAng = Mathf.Lerp(armLAng, -wind * 0.5f, t);
                        torsoTilt += Mathf.Lerp(0f, 14f, t);
                        rootScale = new Vector3(0.92f, 1.09f, 1f);
                    }
                    else if (p < 0.56f)
                    {
                        // 爆发斩击帧
                        float t = SmoothStep((p - 0.22f) / 0.34f);
                        float fromAng = attackComboStep == 1 ? -75f : (attackComboStep == 2 ? 128f : 96f);
                        float toAng = attackComboStep == 1 ? 102f : (attackComboStep == 2 ? -96f : -78f);
                        armRAng = Mathf.Lerp(fromAng, toAng, t);
                        armLAng = Mathf.Lerp(-fromAng * 0.5f, -toAng * 0.65f, t);
                        weaponExtraAng = attackComboStep == 2 ? Mathf.Lerp(25f, -45f, t) : Mathf.Lerp(15f, -30f, t);
                        torsoTilt -= Mathf.Lerp(0f, attackComboStep == 2 ? 22f : 14f, t);
                        rootOffset.x += Mathf.Sin(t * Mathf.PI) * (attackComboStep == 2 ? 0.22f : 0.14f);
                        rootScale = new Vector3(1.13f, 0.90f, 1f);
                    }
                    else
                    {
                        // 流畅收势回弹
                        float t = (p - 0.56f) / 0.44f;
                        float endAng = attackComboStep == 1 ? 102f : (attackComboStep == 2 ? -96f : -78f);
                        armRAng = Mathf.Lerp(endAng, 12f, t);
                        armLAng = Mathf.Lerp(-endAng * 0.65f, -8f, t);
                        weaponExtraAng = Mathf.Lerp(-30f, 0f, t);
                    }
                }
            }

            // 6. 受击后仰硬直
            if (hurtTimer > 0f)
            {
                hurtTimer = Mathf.Max(0f, hurtTimer - dt);
                float p = hurtTimer / hurtDuration;
                torsoTilt += p * 24f;
                headTilt += p * 14f;
                rootOffset.x -= p * 0.14f;
                rootScale = new Vector3(0.90f + 0.10f * (1f - p), 1.12f - 0.12f * (1f - p), 1f);
            }

            // 7. 应用到骨骼 Transform
            rootBone.localPosition = rootOffset;
            rootBone.localScale = rootScale;
            rootBone.localRotation = Quaternion.Euler(0f, 0f, rootRotZ);

            hipBone.localPosition = new Vector3(0f, 0.36f + hipBobY, 0f);
            legLBone.localPosition = new Vector3(-0.12f, -0.02f + legLiftL, 0.02f);
            legRBone.localPosition = new Vector3(0.12f, -0.02f + legLiftR, -0.02f);
            legLBone.localRotation = Quaternion.Euler(0f, 0f, legLAng);
            legRBone.localRotation = Quaternion.Euler(0f, 0f, legRAng);

            torsoBone.localPosition = new Vector3(0f, 0.04f, 0f);
            torsoBone.localScale = new Vector3(1f - breath * 0.022f, 1f + breath * 0.026f, 1f);
            torsoBone.localRotation = Quaternion.Euler(0f, 0f, torsoTilt);

            headBone.localRotation = Quaternion.Euler(0f, 0f, headTilt);
            armLBone.localRotation = Quaternion.Euler(0f, 0f, armLAng);
            armRBone.localRotation = Quaternion.Euler(0f, 0f, armRAng);
            if (weaponPivot != null) weaponPivot.localRotation = Quaternion.Euler(0f, 0f, weaponExtraAng);

            // 8. 披风与 3 节珊瑚红围巾弹簧飘动（越跑越飘逸！）
            float windBase = 16f + moveBlend * 52f + (rollTimer > 0f ? 42f : 0f) + (attackTimer > 0f ? 20f : 0f);
            float targetScarf0 = windBase + Mathf.Sin(idlePhase * 1.9f) * (8f + moveBlend * 10f);
            float targetScarf1 = 10f + moveBlend * 16f + Mathf.Sin(idlePhase * 2.1f - 1.0f) * (12f + moveBlend * 14f);
            float targetScarf2 = 8f + moveBlend * 14f + Mathf.Sin(idlePhase * 2.3f - 2.0f) * (16f + moveBlend * 16f);

            scarfAng0 = StepSpring(scarfAng0, ref scarfVel0, targetScarf0, 120f, 12f, dt);
            scarfAng1 = StepSpring(scarfAng1, ref scarfVel1, targetScarf1, 100f, 10f, dt);
            scarfAng2 = StepSpring(scarfAng2, ref scarfVel2, targetScarf2, 85f, 9f, dt);

            if (scarf0 != null) scarf0.localRotation = Quaternion.Euler(0f, 0f, scarfAng0);
            if (scarf1 != null) scarf1.localRotation = Quaternion.Euler(0f, 0f, scarfAng1);
            if (scarf2 != null) scarf2.localRotation = Quaternion.Euler(0f, 0f, scarfAng2);
            if (backCloakBone != null)
            {
                backCloakBone.localRotation = Quaternion.Euler(0f, 0f, 6f + moveBlend * 22f + Mathf.Sin(idlePhase * 1.5f) * 4f);
            }

            if (shadowTf != null)
            {
                float shadowScale = Mathf.Clamp(1f - (hipBobY + rootOffset.y) * 0.7f, 0.65f, 1.08f);
                shadowTf.localScale = new Vector3(shadowScale, shadowScale * 0.48f, 1f);
            }
        }

        private void UpdateFlashAndStatus(float dt)
        {
            if (flashTimer > 0f)
            {
                flashTimer = Mathf.Max(0f, flashTimer - dt);
                PushShaderProperties();
            }
            else if (statusAmount > 0.001f)
            {
                PushShaderProperties();
            }
        }

        private void PushShaderProperties()
        {
            if (propBlock == null) propBlock = new MaterialPropertyBlock();
            float flashVal = flashTimer > 0f ? Mathf.Clamp01(flashTimer / flashDuration) : 0f;
            for (int i = 0; i < allRenderers.Count; i++)
            {
                SpriteRenderer sr = allRenderers[i];
                if (sr == null) continue;
                sr.GetPropertyBlock(propBlock);
                propBlock.SetFloat(FlashAmountId, flashVal);
                propBlock.SetColor(FlashColorId, flashColor);
                propBlock.SetColor(StatusColorId, statusColor);
                propBlock.SetFloat(StatusAmountId, statusAmount);
                sr.SetPropertyBlock(propBlock);
            }
        }

        private void RebuildSkeleton()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Destroy(transform.GetChild(i).gameObject);
            }
            allRenderers.Clear();
            eyesTf = null;
            scarf0 = null;
            scarf1 = null;
            scarf2 = null;

            Color inkOutline = new Color(0.10f, 0.12f, 0.20f, 1f);
            RigPalette pal = GetPresetPalette(activePreset);
            bool isHero = activePreset == RigCharacterPreset.HeroYubai;

            // 尝试加载手绘分件透明贴图（优先 Assets/Resources/RigParts/，缺失则自动回退程序化几何部件）
            Sprite artHead = LoadRigPartSprite(GetHeadPartName(activePreset));
            Sprite artTorso = LoadRigPartSprite(isHero ? "hero_torso" : "base_torso");
            Sprite artCloak = LoadRigPartSprite(isHero ? "hero_cloak" : "base_cloak");
            Sprite artArm = LoadRigPartSprite(isHero ? "hero_arm" : "base_arm");
            Sprite artLeg = LoadRigPartSprite(isHero ? "hero_leg" : "base_leg");
            Sprite artScarfCollar = isHero ? LoadRigPartSprite("hero_scarf_collar") : null;
            Sprite artScarfTail = isHero ? LoadRigPartSprite("hero_scarf_tail") : null;

            Color bodyTint = isHero ? Color.white : BoostTint(pal.Torso);
            Color cloakTint = isHero ? Color.white : BoostTint(pal.Cloak);
            Color armTint = isHero ? Color.white : BoostTint(pal.Arm);
            Color legTint = isHero ? Color.white : BoostTint(pal.Leg);

            // 地面柔和投影
            GameObject shadowGo = new GameObject("GroundShadow");
            shadowGo.transform.SetParent(transform, false);
            shadowGo.transform.localPosition = new Vector3(0f, 0.02f, 0.08f);
            shadowTf = shadowGo.transform;
            SpriteRenderer shadowSr = shadowGo.AddComponent<SpriteRenderer>();
            shadowSr.sprite = GetOrCreateOvalSprite("shadow_oval", new Color(0.08f, 0.11f, 0.18f, 0.34f), Color.clear, 64, 32);
            shadowSr.sortingOrder = -20;

            flipPivot = CreateNode("FlipPivot", transform, Vector3.zero);
            rootBone = CreateNode("RootBone", flipPivot, Vector3.zero);
            hipBone = CreateNode("HipBone", rootBone, new Vector3(0f, 0.38f, 0f));

            // 双腿（骨盆子节点）
            legLBone = CreateNode("LegLBone", hipBone, new Vector3(-0.11f, 0.00f, 0.02f));
            SpriteRenderer legLSr = AddLimbPart(
                legLBone,
                "LegL",
                artLeg != null ? artLeg : GetOrCreateCapsuleSprite("leg_" + activePreset, pal.Leg, inkOutline),
                artLeg != null ? new Vector3(0.01f, -0.19f, 0f) : new Vector3(0f, -0.17f, 0f),
                artLeg != null ? new Vector3(0.50f, 0.50f, 1f) : new Vector3(0.24f, 0.40f, 1f),
                -4);
            if (artLeg != null) legLSr.color = legTint;

            legRBone = CreateNode("LegRBone", hipBone, new Vector3(0.11f, 0.00f, -0.02f));
            SpriteRenderer legRSr = AddLimbPart(
                legRBone,
                "LegR",
                artLeg != null ? artLeg : GetOrCreateCapsuleSprite("leg_" + activePreset, pal.Leg, inkOutline),
                artLeg != null ? new Vector3(0.01f, -0.19f, 0f) : new Vector3(0f, -0.17f, 0f),
                artLeg != null ? new Vector3(0.50f, 0.50f, 1f) : new Vector3(0.24f, 0.40f, 1f),
                2);
            if (artLeg != null) legRSr.color = legTint;

            // 躯干
            torsoBone = CreateNode("TorsoBone", hipBone, new Vector3(0f, 0.04f, 0f));

            // 背后斗篷/披风
            backCloakBone = CreateNode("BackCloakBone", torsoBone, new Vector3(-0.04f, 0.46f, 0.05f));
            SpriteRenderer cloakSr = AddLimbPart(
                backCloakBone,
                "Cloak",
                artCloak != null ? artCloak : GetOrCreateTrapezoidSprite("cloak_" + activePreset, pal.Cloak, inkOutline),
                artCloak != null ? new Vector3(-0.06f, -0.26f, 0f) : new Vector3(-0.10f, -0.26f, 0f),
                artCloak != null ? new Vector3(0.78f, 0.78f, 1f) : new Vector3(0.66f, 0.62f, 1f),
                -8);
            if (artCloak != null) cloakSr.color = cloakTint;

            // 躯干上衣
            SpriteRenderer torsoSr = AddLimbPart(
                torsoBone,
                "TorsoVis",
                artTorso != null ? artTorso : GetOrCreateRoundedBoxSprite("torso_" + activePreset, pal.Torso, pal.Trim, inkOutline),
                new Vector3(0f, 0.24f, 0f),
                artTorso != null ? new Vector3(0.64f, 0.64f, 1f) : new Vector3(0.50f, 0.52f, 1f),
                0);
            if (artTorso != null) torsoSr.color = bodyTint;

            if (artTorso == null && isHero)
            {
                AddLimbPart(torsoBone, "TypeBox", GetOrCreateRoundedBoxSprite("typebox", new Color(0.58f, 0.39f, 0.22f), new Color(0.95f, 0.82f, 0.42f), inkOutline), new Vector3(-0.22f, 0.08f, -0.03f), new Vector3(0.26f, 0.20f, 1f), 4);
                AddLimbPart(torsoBone, "NibBrooch", GetOrCreateOvalSprite("brooch_gold", new Color(0.98f, 0.80f, 0.26f), inkOutline, 32, 32), new Vector3(0.05f, 0.38f, -0.04f), new Vector3(0.11f, 0.11f, 1f), 6);
            }
            else if (activePreset == RigCharacterPreset.VolcanoGolem)
            {
                AddLimbPart(torsoBone, "KilnBelly", GetOrCreateOvalSprite("kiln_glow", new Color(1.0f, 0.62f, 0.16f), inkOutline, 48, 48), new Vector3(0.05f, 0.22f, -0.04f), new Vector3(0.24f, 0.24f, 1f), 5);
            }

            // 物理飘带围巾（主角挂接手绘珊瑚红书签尾带，随奔跑/攻击物理弹簧飘扬）
            if (pal.HasScarf)
            {
                scarf0 = CreateNode("Scarf0", torsoBone, new Vector3(-0.12f, 0.45f, 0.03f));
                if (artScarfTail != null)
                {
                    AddLimbPart(scarf0, "ScarfTailArt", artScarfTail, new Vector3(-0.26f, -0.02f, 0f), new Vector3(0.68f, 0.68f, 1f), -5);
                }
                else
                {
                    AddLimbPart(scarf0, "ScarfSeg0", GetOrCreateCapsuleSprite("scarf_" + activePreset, pal.Scarf, inkOutline), new Vector3(-0.16f, -0.02f, 0f), new Vector3(0.36f, 0.15f, 1f), -5);
                    scarf1 = CreateNode("Scarf1", scarf0, new Vector3(-0.28f, -0.02f, 0f));
                    AddLimbPart(scarf1, "ScarfSeg1", GetOrCreateCapsuleSprite("scarf_" + activePreset, pal.Scarf, inkOutline), new Vector3(-0.15f, 0f, 0f), new Vector3(0.34f, 0.14f, 1f), -6);
                    scarf2 = CreateNode("Scarf2", scarf1, new Vector3(-0.26f, 0f, 0f));
                    AddLimbPart(scarf2, "ScarfSeg2", GetOrCreateTrapezoidSprite("scarf_tip_" + activePreset, pal.Scarf, inkOutline), new Vector3(-0.14f, 0f, 0f), new Vector3(0.30f, 0.15f, 1f), -7);
                }
            }

            // 左臂（副手）
            armLBone = CreateNode("ArmLBone", torsoBone, new Vector3(-0.18f, 0.39f, 0.03f));
            SpriteRenderer armLSr = AddLimbPart(
                armLBone,
                "ArmL",
                artArm != null ? artArm : GetOrCreateCapsuleSprite("arm_" + activePreset, pal.Arm, inkOutline),
                artArm != null ? new Vector3(0f, -0.17f, 0f) : new Vector3(0f, -0.15f, 0f),
                artArm != null ? new Vector3(0.48f, 0.48f, 1f) : new Vector3(0.20f, 0.34f, 1f),
                -3);
            if (artArm != null) armLSr.color = armTint;
            offhandWeaponPivot = CreateNode("OffhandWeapon", armLBone, new Vector3(0.02f, artArm != null ? -0.34f : -0.28f, -0.01f));
            offhandRenderer = AddLimbPart(offhandWeaponPivot, "OffhandVis", null, new Vector3(0.14f, 0.02f, 0f), Vector3.one, -2);

            // 头部（2.5 头身大头比例，优先使用手绘角色/怪物头部立绘）
            headBone = CreateNode("HeadBone", torsoBone, new Vector3(0f, 0.46f, -0.02f));
            if (artHead != null)
            {
                float headScale = isHero ? 0.78f : 0.80f;
                AddLimbPart(headBone, "HeadArt", artHead, new Vector3(0.02f, 0.30f, 0f), new Vector3(headScale, headScale, 1f), 7);
            }
            else
            {
                AddLimbPart(headBone, "HeadBase", GetOrCreateOvalSprite("head_" + activePreset, pal.Skin, inkOutline, 80, 76), new Vector3(0f, 0.25f, 0f), new Vector3(0.58f, 0.54f, 1f), 5);
                AddLimbPart(headBone, "HairCrown", GetOrCreateHairSprite("hair_" + activePreset, pal.Hair, pal.HairStreak, inkOutline), new Vector3(-0.02f, 0.34f, -0.01f), new Vector3(0.66f, 0.46f, 1f), 7);
                eyesTf = CreateNode("Eyes", headBone, new Vector3(0.10f, 0.22f, -0.02f));
                AddLimbPart(eyesTf, "EyeL", GetOrCreateOvalSprite("eye_" + activePreset, pal.Eye, Color.clear, 20, 24), new Vector3(-0.08f, 0f, 0f), new Vector3(0.085f, 0.11f, 1f), 8);
                AddLimbPart(eyesTf, "EyeR", GetOrCreateOvalSprite("eye_" + activePreset, pal.Eye, Color.clear, 20, 24), new Vector3(0.08f, 0f, 0f), new Vector3(0.085f, 0.11f, 1f), 8);
            }

            // 主角专属珊瑚红围巾领圈
            if (isHero)
            {
                if (artScarfCollar != null)
                {
                    AddLimbPart(headBone, "ScarfCollarArt", artScarfCollar, new Vector3(0.01f, 0.03f, -0.03f), new Vector3(0.50f, 0.50f, 1f), 9);
                }
                else
                {
                    AddLimbPart(headBone, "ScarfCollar", GetOrCreateCapsuleSprite("collar_coral", pal.Scarf, inkOutline), new Vector3(0f, 0.01f, -0.03f), new Vector3(0.52f, 0.17f, 1f), 9);
                }
            }
            else if (artHead == null && activePreset == RigCharacterPreset.PaperMinion)
            {
                AddLimbPart(headBone, "RedSeal", GetOrCreateRoundedBoxSprite("seal_red", new Color(0.92f, 0.18f, 0.18f), new Color(1f, 0.85f, 0.4f), inkOutline), new Vector3(0.06f, 0.34f, -0.03f), new Vector3(0.14f, 0.14f, 1f), 9);
            }

            // 右臂（主手武器挂点）
            armRBone = CreateNode("ArmRBone", torsoBone, new Vector3(0.18f, 0.39f, -0.04f));
            SpriteRenderer armRSr = AddLimbPart(
                armRBone,
                "ArmR",
                artArm != null ? artArm : GetOrCreateCapsuleSprite("arm_" + activePreset, pal.Arm, inkOutline),
                artArm != null ? new Vector3(0f, -0.17f, 0f) : new Vector3(0f, -0.15f, 0f),
                artArm != null ? new Vector3(0.48f, 0.48f, 1f) : new Vector3(0.20f, 0.34f, 1f),
                10);
            if (artArm != null) armRSr.color = armTint;
            weaponPivot = CreateNode("WeaponPivot", armRBone, new Vector3(0.03f, artArm != null ? -0.34f : -0.28f, -0.02f));
            weaponRenderer = AddLimbPart(weaponPivot, "WeaponVis", null, new Vector3(0.22f, 0.04f, 0f), Vector3.one, 12);

            ApplyWeaponSprites();
            built = true;
            PushShaderProperties();
        }

        private void ApplyWeaponSprites()
        {
            Color ink = new Color(0.10f, 0.12f, 0.20f, 1f);
            if (offhandRenderer != null)
            {
                offhandRenderer.sprite = null;
                offhandRenderer.color = Color.white;
            }

            if (weaponRenderer == null) return;
            weaponRenderer.color = Color.white;

            switch (activeWeapon)
            {
                case RigWeaponVisualKind.TwinDaggers:
                {
                    Sprite artDagger = LoadRigPartSprite("wpn_twin_daggers");
                    if (artDagger != null)
                    {
                        weaponRenderer.sprite = artDagger;
                        weaponRenderer.transform.localPosition = new Vector3(0.28f, 0.03f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.86f, 0.86f, 1f);
                        if (offhandRenderer != null)
                        {
                            offhandRenderer.sprite = artDagger;
                            offhandRenderer.color = new Color(0.92f, 0.96f, 1.0f, 1f);
                            offhandRenderer.transform.localPosition = new Vector3(0.22f, 0.02f, 0f);
                            offhandRenderer.transform.localScale = new Vector3(0.76f, 0.76f, 1f);
                        }
                    }
                    else
                    {
                        weaponRenderer.sprite = GetOrCreateSwordSprite("wpn_dagger_black", new Color(0.18f, 0.22f, 0.32f), new Color(0.92f, 0.24f, 0.24f), ink);
                        weaponRenderer.transform.localPosition = new Vector3(0.24f, 0.05f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.66f, 0.28f, 1f);
                        if (offhandRenderer != null)
                        {
                            offhandRenderer.sprite = GetOrCreateSwordSprite("wpn_dagger_white", new Color(0.97f, 0.95f, 0.90f), new Color(0.92f, 0.24f, 0.24f), ink);
                            offhandRenderer.transform.localPosition = new Vector3(0.20f, 0.04f, 0f);
                            offhandRenderer.transform.localScale = new Vector3(0.60f, 0.26f, 1f);
                        }
                    }
                    break;
                }

                case RigWeaponVisualKind.StarfallBow:
                case RigWeaponVisualKind.EnemyBow:
                {
                    Sprite artBow = LoadRigPartSprite("wpn_starfall_bow");
                    if (artBow != null)
                    {
                        weaponRenderer.sprite = artBow;
                        weaponRenderer.color = activeWeapon == RigWeaponVisualKind.StarfallBow ? Color.white : new Color(0.76f, 0.94f, 1.0f, 1f);
                        weaponRenderer.transform.localPosition = new Vector3(0.14f, 0.06f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.98f, 0.98f, 1f);
                    }
                    else
                    {
                        weaponRenderer.sprite = GetOrCreateBowSprite("wpn_bow_" + activeWeapon, activeWeapon == RigWeaponVisualKind.StarfallBow ? new Color(0.18f, 0.28f, 0.56f) : new Color(0.32f, 0.64f, 0.78f), new Color(0.98f, 0.84f, 0.32f), ink);
                        weaponRenderer.transform.localPosition = new Vector3(0.20f, 0.08f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.46f, 0.86f, 1f);
                    }
                    break;
                }

                case RigWeaponVisualKind.AbyssStaff:
                case RigWeaponVisualKind.EnemyLantern:
                {
                    Sprite artStaff = LoadRigPartSprite("wpn_abyss_staff");
                    if (artStaff != null)
                    {
                        weaponRenderer.sprite = artStaff;
                        weaponRenderer.color = activeWeapon == RigWeaponVisualKind.AbyssStaff ? Color.white : new Color(0.76f, 1.0f, 0.72f, 1f);
                        weaponRenderer.transform.localPosition = new Vector3(0.14f, 0.24f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(1.16f, 1.16f, 1f);
                    }
                    else
                    {
                        weaponRenderer.sprite = GetOrCreateStaffSprite("wpn_staff_" + activeWeapon, new Color(0.38f, 0.26f, 0.18f), activeWeapon == RigWeaponVisualKind.AbyssStaff ? new Color(0.98f, 0.82f, 0.30f) : new Color(0.55f, 0.96f, 0.42f), ink);
                        weaponRenderer.transform.localPosition = new Vector3(0.22f, 0.16f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.36f, 1.05f, 1f);
                    }
                    break;
                }

                case RigWeaponVisualKind.TitanHammer:
                case RigWeaponVisualKind.EnemyClub:
                {
                    Sprite artHammer = LoadRigPartSprite("wpn_titan_hammer");
                    if (artHammer != null)
                    {
                        weaponRenderer.sprite = artHammer;
                        weaponRenderer.color = activeWeapon == RigWeaponVisualKind.TitanHammer ? Color.white : new Color(0.86f, 0.74f, 0.72f, 1f);
                        weaponRenderer.transform.localPosition = new Vector3(0.18f, 0.20f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(1.02f, 1.02f, 1f);
                    }
                    else
                    {
                        weaponRenderer.sprite = GetOrCreateHammerSprite("wpn_hammer_" + activeWeapon, new Color(0.42f, 0.32f, 0.22f), new Color(0.84f, 0.64f, 0.24f), new Color(0.92f, 0.20f, 0.20f), ink);
                        weaponRenderer.transform.localPosition = new Vector3(0.26f, 0.14f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.62f, 0.92f, 1f);
                    }
                    break;
                }

                default:
                {
                    Sprite artBlade = LoadRigPartSprite("wpn_twin_daggers");
                    if (artBlade != null)
                    {
                        weaponRenderer.sprite = artBlade;
                        weaponRenderer.color = new Color(0.86f, 0.90f, 0.96f, 1f);
                        weaponRenderer.transform.localPosition = new Vector3(0.30f, 0.05f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.98f, 0.72f, 1f);
                    }
                    else
                    {
                        weaponRenderer.sprite = GetOrCreateSwordSprite("wpn_spear", new Color(0.84f, 0.88f, 0.92f), new Color(0.76f, 0.56f, 0.26f), ink);
                        weaponRenderer.transform.localPosition = new Vector3(0.28f, 0.06f, 0f);
                        weaponRenderer.transform.localScale = new Vector3(0.82f, 0.24f, 1f);
                    }
                    break;
                }
            }
        }

        private static string GetHeadPartName(RigCharacterPreset preset)
        {
            switch (preset)
            {
                case RigCharacterPreset.HeroYubai: return "hero_head";
                case RigCharacterPreset.BoneSoldier: return "enemy_bone_head";
                case RigCharacterPreset.SwampFrog: return "enemy_swamp_head";
                case RigCharacterPreset.WindArcher: return "enemy_wind_head";
                case RigCharacterPreset.WoodBeetle: return "enemy_beetle_head";
                case RigCharacterPreset.VolcanoGolem: return "enemy_golem_head";
                case RigCharacterPreset.FrostGuard: return "enemy_frost_head";
                case RigCharacterPreset.PaperMinion: return "minion_paper_head";
                default: return "hero_head";
            }
        }

        private static Color BoostTint(Color c)
        {
            return new Color(
                Mathf.Clamp01(c.r * 1.15f + 0.08f),
                Mathf.Clamp01(c.g * 1.15f + 0.08f),
                Mathf.Clamp01(c.b * 1.15f + 0.08f),
                1f);
        }

        private static Sprite LoadRigPartSprite(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            Sprite cached;
            if (LoadedArtPartCache.TryGetValue(partName, out cached))
            {
                return cached;
            }

            string resPath = "RigParts/" + partName;
            Sprite sp = Resources.Load<Sprite>(resPath);
            if (sp == null)
            {
                Texture2D tex = Resources.Load<Texture2D>(resPath);
                if (tex != null)
                {
                    sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 256f);
                    sp.name = partName + "_RuntimeSprite";
                }
            }

            LoadedArtPartCache[partName] = sp;
            return sp;
        }

        private SpriteRenderer AddLimbPart(Transform parent, string name, Sprite sp, Vector3 localPos, Vector3 localScale, int sortOrder)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingOrder = sortOrder;
            if (sharedRigMaterial != null) sr.sharedMaterial = sharedRigMaterial;
            allRenderers.Add(sr);
            return sr;
        }

        private static Transform CreateNode(string name, Transform parent, Vector3 localPos)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }

        private static void EnsureMaterial()
        {
            if (sharedRigMaterial != null) return;
            Shader shader = Shader.Find("AiRougue/PaperBillboard");
            if (shader != null)
            {
                sharedRigMaterial = new Material(shader) { name = "AiRougue_Rig2D_Shared" };
            }
        }

        private static float SmoothStep(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private static float StepSpring(float value, ref float vel, float target, float stiffness, float damping, float dt)
        {
            float force = (target - value) * stiffness - vel * damping;
            vel += force * dt;
            return value + vel * dt;
        }

        private struct RigPalette
        {
            public Color Skin, Hair, HairStreak, Eye, Torso, Trim, Cloak, Arm, Leg, Scarf;
            public bool HasScarf;
        }

        private static RigPalette GetPresetPalette(RigCharacterPreset preset)
        {
            switch (preset)
            {
                case RigCharacterPreset.BoneSoldier:
                    return new RigPalette
                    {
                        Skin = new Color(0.95f, 0.92f, 0.84f), Hair = new Color(0.84f, 0.78f, 0.68f), HairStreak = new Color(0.98f, 0.78f, 0.28f),
                        Eye = new Color(0.98f, 0.72f, 0.18f), Torso = new Color(0.88f, 0.82f, 0.70f), Trim = new Color(0.56f, 0.42f, 0.54f),
                        Cloak = new Color(0.52f, 0.38f, 0.50f), Arm = new Color(0.92f, 0.88f, 0.80f), Leg = new Color(0.58f, 0.48f, 0.38f),
                        Scarf = new Color(0.94f, 0.74f, 0.28f), HasScarf = true
                    };
                case RigCharacterPreset.SwampFrog:
                    return new RigPalette
                    {
                        Skin = new Color(0.32f, 0.76f, 0.56f), Hair = new Color(0.22f, 0.58f, 0.38f), HairStreak = new Color(0.96f, 0.66f, 0.76f),
                        Eye = new Color(0.98f, 0.88f, 0.22f), Torso = new Color(0.26f, 0.66f, 0.54f), Trim = new Color(0.92f, 0.76f, 0.28f),
                        Cloak = new Color(0.84f, 0.90f, 0.82f), Arm = new Color(0.32f, 0.76f, 0.56f), Leg = new Color(0.22f, 0.54f, 0.44f),
                        Scarf = new Color(0.62f, 0.94f, 0.36f), HasScarf = true
                    };
                case RigCharacterPreset.WindArcher:
                    return new RigPalette
                    {
                        Skin = new Color(0.96f, 0.94f, 0.88f), Hair = new Color(0.38f, 0.74f, 0.90f), HairStreak = new Color(0.96f, 0.86f, 0.44f),
                        Eye = new Color(0.16f, 0.46f, 0.64f), Torso = new Color(0.32f, 0.66f, 0.86f), Trim = new Color(0.94f, 0.82f, 0.40f),
                        Cloak = new Color(0.94f, 0.91f, 0.84f), Arm = new Color(0.42f, 0.74f, 0.88f), Leg = new Color(0.44f, 0.38f, 0.30f),
                        Scarf = new Color(0.42f, 0.96f, 0.84f), HasScarf = true
                    };
                case RigCharacterPreset.WoodBeetle:
                    return new RigPalette
                    {
                        Skin = new Color(0.24f, 0.62f, 0.40f), Hair = new Color(0.92f, 0.40f, 0.36f), HairStreak = new Color(0.98f, 0.92f, 0.48f),
                        Eye = new Color(1.0f, 0.86f, 0.30f), Torso = new Color(0.18f, 0.52f, 0.36f), Trim = new Color(0.92f, 0.42f, 0.40f),
                        Cloak = new Color(0.34f, 0.72f, 0.42f), Arm = new Color(0.24f, 0.58f, 0.38f), Leg = new Color(0.26f, 0.34f, 0.22f),
                        Scarf = new Color(0.84f, 0.72f, 1.0f), HasScarf = true
                    };
                case RigCharacterPreset.VolcanoGolem:
                    return new RigPalette
                    {
                        Skin = new Color(0.26f, 0.22f, 0.24f), Hair = new Color(0.96f, 0.48f, 0.16f), HairStreak = new Color(0.24f, 0.78f, 0.74f),
                        Eye = new Color(1.0f, 0.76f, 0.20f), Torso = new Color(0.32f, 0.24f, 0.24f), Trim = new Color(0.24f, 0.76f, 0.72f),
                        Cloak = new Color(0.68f, 0.28f, 0.18f), Arm = new Color(0.28f, 0.24f, 0.26f), Leg = new Color(0.22f, 0.18f, 0.20f),
                        Scarf = new Color(1.0f, 0.56f, 0.16f), HasScarf = false
                    };
                case RigCharacterPreset.FrostGuard:
                    return new RigPalette
                    {
                        Skin = new Color(0.84f, 0.94f, 0.99f), Hair = new Color(0.46f, 0.78f, 0.98f), HairStreak = Color.white,
                        Eye = new Color(0.22f, 0.56f, 0.96f), Torso = new Color(0.58f, 0.84f, 0.98f), Trim = new Color(0.22f, 0.34f, 0.62f),
                        Cloak = new Color(0.24f, 0.36f, 0.64f), Arm = new Color(0.70f, 0.90f, 0.99f), Leg = new Color(0.26f, 0.38f, 0.62f),
                        Scarf = new Color(0.88f, 0.96f, 1.0f), HasScarf = true
                    };
                case RigCharacterPreset.PaperMinion:
                    return new RigPalette
                    {
                        Skin = new Color(0.98f, 0.96f, 0.90f), Hair = new Color(0.92f, 0.89f, 0.82f), HairStreak = new Color(0.92f, 0.18f, 0.18f),
                        Eye = new Color(0.14f, 0.16f, 0.24f), Torso = new Color(0.96f, 0.93f, 0.86f), Trim = new Color(0.18f, 0.22f, 0.34f),
                        Cloak = new Color(0.90f, 0.86f, 0.78f), Arm = new Color(0.95f, 0.92f, 0.85f), Leg = new Color(0.22f, 0.25f, 0.34f),
                        Scarf = new Color(0.92f, 0.20f, 0.22f), HasScarf = false
                    };
                default: // HeroYubai：乳白短斗篷 + 靛青内衫 + 珊瑚红长围巾 + 深墨短发与纸白挑染！
                    return new RigPalette
                    {
                        Skin = new Color(1.00f, 0.91f, 0.82f),
                        Hair = new Color(0.14f, 0.17f, 0.26f),
                        HairStreak = new Color(0.98f, 0.97f, 0.94f),
                        Eye = new Color(0.16f, 0.22f, 0.36f),
                        Torso = new Color(0.20f, 0.27f, 0.48f),
                        Trim = new Color(0.96f, 0.80f, 0.34f),
                        Cloak = new Color(0.97f, 0.95f, 0.90f),
                        Arm = new Color(0.96f, 0.93f, 0.87f),
                        Leg = new Color(0.28f, 0.22f, 0.19f),
                        Scarf = new Color(0.95f, 0.28f, 0.26f),
                        HasScarf = true
                    };
            }
        }

        // ==================== 程序化高质感纸墨描边部件图库（静态缓存，零 GC） ====================

        private static Sprite GetOrCreateOvalSprite(string key, Color fill, Color outline, int w, int h)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            Texture2D tex = NewTex(w, h);
            float cx = (w - 1) * 0.5f, cy = (h - 1) * 0.5f;
            float rx = w * 0.44f, ry = h * 0.44f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - cx) / rx, ny = (y - cy) / ry;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    Color c = Color.clear;
                    if (d <= 1.0f)
                    {
                        if (outline.a > 0.01f && d > 0.84f) c = outline;
                        else c = ShadeCel(fill, ny);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, w);
        }

        private static Sprite GetOrCreateCapsuleSprite(string key, Color fill, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int w = 48, h = 64;
            Texture2D tex = NewTex(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - 23.5f) / 16f;
                    float py = Mathf.Clamp(y, 18f, 46f);
                    float ny = (y - py) / 15f;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    Color c = Color.clear;
                    if (d <= 1.0f)
                    {
                        c = d > 0.80f ? outline : ShadeCel(fill, (y - 32f) / 30f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, 64);
        }

        private static Sprite GetOrCreateRoundedBoxSprite(string key, Color fill, Color trim, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int s = 64;
            Texture2D tex = NewTex(s, s);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Abs(x - 31.5f) - 16f);
                    float dy = Mathf.Max(0f, Mathf.Abs(y - 31.5f) - 18f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = Color.clear;
                    if (d <= 10f)
                    {
                        if (d > 6.8f) c = outline;
                        else if (y >= 15 && y <= 20) c = trim;
                        else c = ShadeCel(fill, (y - 32f) / 28f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, s);
        }

        private static Sprite GetOrCreateTrapezoidSprite(string key, Color fill, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int s = 64;
            Texture2D tex = NewTex(s, s);
            for (int y = 0; y < s; y++)
            {
                float t = y / (float)(s - 1);
                float halfW = Mathf.Lerp(26f, 12f, t);
                for (int x = 0; x < s; x++)
                {
                    float dx = Mathf.Abs(x - 31.5f);
                    Color c = Color.clear;
                    if (y >= 6 && y <= 58 && dx <= halfW)
                    {
                        bool edge = (y <= 10 || y >= 54 || dx >= halfW - 3.6f);
                        c = edge ? outline : ShadeCel(fill, t * 2f - 1f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, s);
        }

        private static Sprite GetOrCreateHairSprite(string key, Color hair, Color streak, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int w = 80, h = 64;
            Texture2D tex = NewTex(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - 39.5f) / 34f;
                    float ny = (y - 26f) / 28f;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    bool bangCut = y < 22 + Mathf.Sin(x * 0.32f) * 6f && x > 22 && x < 62;
                    Color c = Color.clear;
                    if (d <= 1.0f && !bangCut)
                    {
                        bool isEdge = d > 0.86f || (y < 26 + Mathf.Sin(x * 0.32f) * 6f && x > 20 && x < 64);
                        if (isEdge) c = outline;
                        else
                        {
                            // 右侧一缕亮白留白挑染！
                            bool inStreak = (x >= 46 && x <= 57 && y >= 22 && y <= 50);
                            c = ShadeCel(inStreak ? streak : hair, ny);
                        }
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, w);
        }

        private static Sprite GetOrCreateSwordSprite(string key, Color blade, Color guard, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int w = 96, h = 40;
            Texture2D tex = NewTex(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = Color.clear;
                    int cy = Mathf.Abs(y - 20);
                    if (x >= 6 && x < 24 && cy <= 4) c = (cy >= 3 || x <= 8) ? outline : guard;
                    else if (x >= 24 && x < 31 && cy <= 13) c = (cy >= 11 || x == 24 || x == 30) ? outline : guard;
                    else if (x >= 31 && x < 90)
                    {
                        float half = Mathf.Lerp(9f, 1.2f, (x - 31f) / 59f);
                        if (cy <= half) c = (cy >= half - 2.4f || x >= 87) ? outline : ShadeCel(blade, (y - 20f) / 10f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, w);
        }

        private static Sprite GetOrCreateBowSprite(string key, Color wood, Color gold, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int w = 64, h = 96;
            Texture2D tex = NewTex(w, h);
            for (int y = 0; y < h; y++)
            {
                float ny = (y - 47.5f) / 40f;
                float curveX = 20f + (1f - ny * ny) * 28f;
                for (int x = 0; x < w; x++)
                {
                    Color c = Color.clear;
                    if (Mathf.Abs(ny) <= 1f)
                    {
                        float dArc = Mathf.Abs(x - curveX);
                        if (dArc <= 6f) c = dArc > 3.6f ? outline : (Mathf.Abs(ny) > 0.78f ? gold : wood);
                        else if (Mathf.Abs(x - 20f) <= 1.5f) c = gold;
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, h);
        }

        private static Sprite GetOrCreateStaffSprite(string key, Color shaft, Color orb, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int w = 48, h = 96;
            Texture2D tex = NewTex(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = Color.clear;
                    float dx = x - 23.5f;
                    float dyOrb = y - 76f;
                    float dOrb = Mathf.Sqrt(dx * dx + dyOrb * dyOrb);
                    if (dOrb <= 14f) c = dOrb > 11f ? outline : ShadeCel(orb, dyOrb / 14f);
                    else if (y >= 8 && y <= 68 && Mathf.Abs(dx) <= 4.5f) c = Mathf.Abs(dx) > 2.6f ? outline : shaft;
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, h);
        }

        private static Sprite GetOrCreateHammerSprite(string key, Color shaft, Color head, Color seal, Color outline)
        {
            Sprite cached;
            if (PartSpriteCache.TryGetValue(key, out cached) && cached != null) return cached;
            const int w = 64, h = 96;
            Texture2D tex = NewTex(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color c = Color.clear;
                    float dx = Mathf.Abs(x - 31.5f);
                    if (y >= 62 && y <= 90 && dx <= 24f)
                    {
                        bool edge = (y <= 65 || y >= 87 || dx >= 21f);
                        c = edge ? outline : (y >= 72 && y <= 80 && dx <= 10f ? seal : ShadeCel(head, (y - 76f) / 16f));
                    }
                    else if (y >= 8 && y < 64 && dx <= 5f)
                    {
                        c = dx > 3f ? outline : shaft;
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            return FinalizeSprite(key, tex, h);
        }

        private static Color ShadeCel(Color baseCol, float verticalNorm)
        {
            float mult = verticalNorm > 0.25f ? 1.12f : (verticalNorm < -0.30f ? 0.84f : 1.0f);
            return new Color(Mathf.Clamp01(baseCol.r * mult), Mathf.Clamp01(baseCol.g * mult), Mathf.Clamp01(baseCol.b * mult), baseCol.a);
        }

        private static Texture2D NewTex(int w, int h)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Color[] clear = new Color[w * h];
            tex.SetPixels(clear);
            return tex;
        }

        private static Sprite FinalizeSprite(string key, Texture2D tex, float ppu)
        {
            tex.Apply(false, true);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
            PartSpriteCache[key] = sp;
            return sp;
        }
    }
}
