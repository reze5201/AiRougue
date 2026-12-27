using System;
using AiRougue.Core.Combat;
using AiRougue.Core.V4.Data;
using AiRougue.Core.V4.Engine;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.V4.Combat
{
    /// <summary>
    /// V4 玩家控制器：
    /// 1. 严格区分「主动走动位移」与「翻滚/闪现位移」（翻滚绝不反馈给 T_MOVE）；
    /// 2. 完整支持耐力/法力恢复、减速/破绽代价 Debuff、无敌帧状态反馈与毒圈无视无敌掉血；
    /// 3. 复用 Art Pack 1 的 SpriteBillboard 程序化动效与 Shader 闪白。
    /// </summary>
    public sealed class V4PlayerController : MonoBehaviour
    {
        private static readonly Plane GroundPlane = new Plane(Vector3.up, Vector3.zero);

        private CharacterController characterController;
        private RiggedCharacter2D characterRig;
        private SpriteBillboard billboard;
        private SpriteBillboard ajuBillboard;
        private Transform ajuTransform;
        private int animComboStep;
        private TopDownCameraFollow cameraFollow;
        private UnityEngine.Camera aimCamera;
        private AssetCatalog assetCatalog;

        private V4PlayerRuntimeState state;
        private V4SafetyGuard safetyGuard;
        private V4CarrierInstance weaponCarrier;

        private Vector3 aimDirection = Vector3.forward;
        private Vector3 aimWorldPoint = Vector3.zero;
        private Vector3 lastMoveDirection = Vector3.forward;
        private float baseMoveSpeed = 6.2f;
        private float attackCooldownRemaining;
        private float slowAmount;
        private float slowRemaining;
        private float fragileAmount;
        private float fragileRemaining;
        private float selfRootRemaining;
        private float poisonTintTimer;

        public float ExternalMoveSpeedMultiplier { get; set; }
        public float ExternalAttackSpeedMultiplier { get; set; }
        public float ExternalStaminaRegenMultiplier { get; set; }
        public bool IsStandingStill { get; private set; }
        public Vector3 AimWorldPoint { get { return aimWorldPoint; } }

        // 翻滚平滑插值状态（翻滚位移不计入 T_MOVE）
        private float rollTimer;
        private float rollDuration;
        private Vector3 rollVelocity;

        public Vector3 AimDirection { get { return aimDirection; } }
        public Vector3 MoveDirection { get { return lastMoveDirection; } }
        public bool IsAlive { get { return state != null && state.CurrentHp > 0f; } }

        public event Action<float, bool> OnDisplacementStep; // (meters, isDisplacementSkill)
        public event Action<Vector3, Vector3, V4CarrierInstance> OnPrimaryAttack;
        public event Action OnActiveSkillPressed;
        public event Action<float> OnShieldAbsorbed;

        public void Initialize(
            V4PlayerRuntimeState runtimeState,
            V4SafetyGuard guard,
            V4CarrierInstance initialWeapon,
            AssetCatalog catalog,
            TopDownCameraFollow camFollow)
        {
            state = runtimeState;
            safetyGuard = guard;
            weaponCarrier = initialWeapon;
            assetCatalog = catalog;
            cameraFollow = camFollow;

            characterController = GetComponent<CharacterController>();
            if (characterController == null)
            {
                characterController = gameObject.AddComponent<CharacterController>();
                characterController.height = 1.8f;
                characterController.radius = 0.36f;
                characterController.center = new Vector3(0f, 0.9f, 0f);
            }

            SetupVisual(initialWeapon != null ? initialWeapon.Def.VisualId : "char_melee");

            if (cameraFollow != null)
            {
                cameraFollow.SetTarget(transform);
            }

            SyncStateTransform();
        }

        public void SetWeaponCarrier(V4CarrierInstance weapon)
        {
            weaponCarrier = weapon;
            if (weapon != null && characterRig != null)
            {
                characterRig.SetWeaponByCarrierId(weapon.Def.Id);
            }
            if (weapon != null && billboard != null && assetCatalog != null)
            {
                string visId = assetCatalog.HasVisualSprite("hero_yubai") ? "hero_yubai" : weapon.Def.VisualId;
                billboard.SetSprite(assetCatalog.GetVisualSprite(visId));
            }
        }

        public void TeleportTo(Vector3 worldPos)
        {
            worldPos.y = 0f;
            if (characterController != null) characterController.enabled = false;
            transform.position = worldPos;
            if (characterController != null) characterController.enabled = true;
            SyncStateTransform();
        }

        public void ExecuteRollDisplacement(Vector3 dir, float distance, bool invulnGranted)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = lastMoveDirection;
            dir.Normalize();

            rollDuration = 0.18f;
            rollTimer = rollDuration;
            rollVelocity = dir * (distance / rollDuration);

            if (characterRig != null)
            {
                characterRig.TriggerRoll(rollDuration);
                if (invulnGranted) characterRig.TriggerHitFlash(new Color(0.55f, 0.95f, 1f, 1f), 0.16f);
            }
            if (billboard != null)
            {
                billboard.TriggerAttackLunge(dir, 0.18f);
                if (invulnGranted)
                {
                    billboard.TriggerHitFlash(new Color(0.55f, 0.95f, 1f, 1f), 0.16f);
                }
            }
        }

        public void ExecuteBlinkDisplacement(Vector3 dir, float distance)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = lastMoveDirection;
            dir.Normalize();

            Vector3 delta = dir * distance;
            MoveInternal(delta);
            if (OnDisplacementStep != null)
            {
                OnDisplacementStep(distance, true);
            }

            AnimatedShaderVfx.SpawnShockwave(transform.position, 1.3f, new Color(0.45f, 0.92f, 1f, 1f), 0.18f);
        }

        public void ApplySelfDebuff(V4CostType costType, float value, float duration)
        {
            if (costType == V4CostType.Slow)
            {
                slowAmount = Mathf.Clamp(Mathf.Max(slowAmount, value), 0f, 0.65f);
                slowRemaining = Mathf.Max(slowRemaining, duration);
            }
            else if (costType == V4CostType.Fragile)
            {
                fragileAmount = Mathf.Clamp(Mathf.Max(fragileAmount, value), 0f, 1.0f);
                fragileRemaining = Mathf.Max(fragileRemaining, duration);
            }
            else if (costType == V4CostType.SelfRoot)
            {
                selfRootRemaining = Mathf.Max(selfRootRemaining, duration > 0f ? duration : value);
            }
        }

        public void DashForward(Vector3 dir, float distance)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) dir = aimDirection;
            dir.Normalize();
            MoveInternal(dir * distance);
            SyncStateTransform();
        }

        public void OverrideAttackCooldown(float seconds)
        {
            attackCooldownRemaining = Mathf.Max(0.08f, seconds);
        }

        public float ApplyIncomingEnemyDamage(float rawDamage, float now, bool isShatterSlam, out bool dodgedByInvuln)
        {
            dodgedByInvuln = false;
            if (!IsAlive || rawDamage <= 0f) return 0f;

            if (isShatterSlam && safetyGuard != null)
            {
                // 终局 Boss 破妄重击：击碎无敌并施加 2s 封锁
                safetyGuard.ShatterInvulnerability(now, 2.0f);
                if (characterRig != null) characterRig.TriggerHitFlash(new Color(1f, 0.15f, 0.25f, 1f), 0.2f);
                if (billboard != null) billboard.TriggerHitFlash(new Color(1f, 0.15f, 0.25f, 1f), 0.2f);
            }
            else if (safetyGuard != null && safetyGuard.IsInvulnerableAt(now))
            {
                dodgedByInvuln = true;
                if (characterRig != null) characterRig.TriggerHitFlash(new Color(0.6f, 0.96f, 1f, 1f), 0.07f);
                if (billboard != null) billboard.TriggerHitFlash(new Color(0.6f, 0.96f, 1f, 1f), 0.07f);
                return 0f;
            }

            float finalDmg = rawDamage * (fragileRemaining > 0f ? (1f + fragileAmount) : 1f);
            // 优先消耗护盾
            if (state.CurrentShield > 0f)
            {
                float absorbed = Mathf.Min(state.CurrentShield, finalDmg);
                state.CurrentShield -= absorbed;
                finalDmg -= absorbed;
                if (absorbed > 0f && OnShieldAbsorbed != null)
                {
                    OnShieldAbsorbed(absorbed);
                }
            }

            if (finalDmg > 0f)
            {
                state.CurrentHp = Mathf.Max(0f, state.CurrentHp - finalDmg);
            }
            if (characterRig != null) characterRig.TriggerHitFlash(Color.red, 0.10f);
            if (billboard != null) billboard.TriggerHitFlash(Color.red, 0.09f);
            if (cameraFollow != null) cameraFollow.AddShake(0.14f, 0.10f);
            return finalDmg;
        }

        /// <summary>
        /// 毒圈外持续掉血：按 §4.2 & §6.3 严格无视普通无敌帧。
        /// </summary>
        public float ApplyPoisonDamage(float damage)
        {
            if (!IsAlive || damage <= 0f) return 0f;
            state.CurrentHp = Mathf.Max(0f, state.CurrentHp - damage);
            poisonTintTimer = 0.45f;
            if (characterRig != null) characterRig.SetStatusTint(new Color(0.95f, 0.95f, 0.92f, 1f), 0.40f);
            if (billboard != null)
            {
                billboard.SetStatusTint(new Color(0.95f, 0.95f, 0.92f, 1f), 0.40f);
            }
            return damage;
        }

        public void TriggerReviveFlash()
        {
            if (characterRig != null) characterRig.TriggerHitFlash(new Color(1f, 0.92f, 0.38f, 1f), 0.35f);
            if (billboard != null)
            {
                billboard.TriggerHitFlash(new Color(1f, 0.92f, 0.38f, 1f), 0.35f);
            }

            AnimatedShaderVfx.SpawnShockwave(transform.position, 5.0f, new Color(1f, 0.86f, 0.25f, 1f), 0.40f);
        }

        private void Update()
        {
            if (state == null || !IsAlive || Time.timeScale <= 0f)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // 耐力与法力自然回复（接入耐力强化加成）
            float extStam = ExternalStaminaRegenMultiplier > 0.1f ? ExternalStaminaRegenMultiplier : 1f;
            state.CurrentStamina = Mathf.Min(state.MaxStamina, state.CurrentStamina + 26f * extStam * dt);
            state.CurrentMana = Mathf.Min(state.MaxMana, state.CurrentMana + 18f * dt);

            if (attackCooldownRemaining > 0f) attackCooldownRemaining = Mathf.Max(0f, attackCooldownRemaining - dt);
            if (slowRemaining > 0f)
            {
                slowRemaining -= dt;
                if (slowRemaining <= 0f) slowAmount = 0f;
            }

            if (fragileRemaining > 0f)
            {
                fragileRemaining -= dt;
                if (fragileRemaining <= 0f) fragileAmount = 0f;
            }
            if (selfRootRemaining > 0f)
            {
                selfRootRemaining = Mathf.Max(0f, selfRootRemaining - dt);
            }
            if (poisonTintTimer > 0f)
            {
                poisonTintTimer = Mathf.Max(0f, poisonTintTimer - dt);
            }

            // 合并状态染色：无敌淡青高亮优先，其次蚀环纸白褪色，否则恢复正常
            bool inv = safetyGuard != null && safetyGuard.IsInvulnerableAt(Time.time);
            Color stCol = inv ? new Color(0.45f, 0.95f, 1f, 1f) : (poisonTintTimer > 0f ? new Color(0.95f, 0.95f, 0.92f, 1f) : Color.white);
            float stAmt = inv ? 0.45f : (poisonTintTimer > 0f ? 0.40f : 0f);
            if (characterRig != null) characterRig.SetStatusTint(stCol, stAmt);
            if (billboard != null) billboard.SetStatusTint(stCol, stAmt);

            UpdateAimDirection();
            UpdateMovement(dt);
            UpdateCombatInput();
            SyncStateTransform();
        }

        private void UpdateMovement(float dt)
        {
            if (rollTimer > 0f)
            {
                IsStandingStill = false;
                float stepDt = Mathf.Min(dt, rollTimer);
                rollTimer -= stepDt;
                Vector3 rollDelta = rollVelocity * stepDt;
                MoveInternal(rollDelta);
                // 翻滚位移标记为 isDisplacementSkill = true，绝不计入 T_MOVE！
                if (OnDisplacementStep != null)
                {
                    OnDisplacementStep(rollDelta.magnitude, true);
                }
                return;
            }

            float h = 0f;
            float v = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) h -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) h += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) v -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) v += 1f;

            Vector3 move = new Vector3(h, 0f, v);
            if (move.sqrMagnitude > 0.0001f && selfRootRemaining <= 0f)
            {
                IsStandingStill = false;
                move.Normalize();
                lastMoveDirection = move;
                float extMult = ExternalMoveSpeedMultiplier > 0.1f ? ExternalMoveSpeedMultiplier : 1f;
                float effectiveSpeed = baseMoveSpeed * extMult * (1f - slowAmount);
                Vector3 delta = move * (effectiveSpeed * dt);
                Vector3 before = transform.position;
                MoveInternal(delta);
                Vector3 actual = transform.position - before;
                actual.y = 0f;
                float moved = actual.magnitude;
                if (moved > 0.0001f && OnDisplacementStep != null)
                {
                    OnDisplacementStep(moved, false);
                }
            }
            else
            {
                IsStandingStill = true;
            }
        }

        private void UpdateCombatInput()
        {
            bool pointerOverUi = UnityEngine.EventSystems.EventSystem.current != null
                && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
            if (Input.GetMouseButton(0) && !pointerOverUi && attackCooldownRemaining <= 0f && weaponCarrier != null)
            {
                float extAtk = ExternalAttackSpeedMultiplier > 0.1f ? ExternalAttackSpeedMultiplier : 1f;
                float atkSpeed = (weaponCarrier.Def.BaseAttackSpeed > 0.1f ? weaponCarrier.Def.BaseAttackSpeed : 1.5f) * extAtk;
                attackCooldownRemaining = 1f / atkSpeed;

                bool isRanged = weaponCarrier.Def.BaseAttackRange >= 6.0f;
                if (characterRig != null)
                {
                    characterRig.TriggerAttack(animComboStep, isRanged, Mathf.Min(0.32f, attackCooldownRemaining * 0.95f));
                    animComboStep = (animComboStep + 1) % 3;
                }
                if (billboard != null)
                {
                    billboard.TriggerAttackLunge(aimDirection, 0.13f);
                }

                if (OnPrimaryAttack != null)
                {
                    OnPrimaryAttack(transform.position + Vector3.up * 0.6f, aimDirection, weaponCarrier);
                }
            }

            if (Input.GetKeyDown(KeyCode.Q) || Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(1))
            {
                if (OnActiveSkillPressed != null)
                {
                    OnActiveSkillPressed();
                }
            }
        }

        private void UpdateAimDirection()
        {
            if (aimCamera == null)
            {
                aimCamera = UnityEngine.Camera.main;
            }

            if (aimCamera != null)
            {
                Ray ray = aimCamera.ScreenPointToRay(Input.mousePosition);
                float enter;
                if (GroundPlane.Raycast(ray, out enter))
                {
                    Vector3 hit = ray.GetPoint(enter);
                    aimWorldPoint = new Vector3(hit.x, 0f, hit.z);
                    Vector3 delta = hit - transform.position;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > 0.001f)
                    {
                        aimDirection = delta.normalized;
                    }
                }
            }

            if (characterRig != null)
            {
                characterRig.SetFacingRight(aimDirection.x >= 0f);
            }
            if (billboard != null)
            {
                billboard.SetFacingRight(aimDirection.x >= 0f);
            }

            // 句读灵·阿句肩侧悬浮轻飘伴随
            if (ajuTransform != null)
            {
                float side = aimDirection.x >= 0f ? -0.92f : 0.92f;
                float bob = Mathf.Sin(Time.time * 3.8f) * 0.14f;
                Vector3 targetLocal = new Vector3(side, 0.86f + bob, -0.35f);
                ajuTransform.localPosition = Vector3.Lerp(ajuTransform.localPosition, targetLocal, Time.deltaTime * 8f);
                if (ajuBillboard != null) ajuBillboard.SetFacingRight(aimDirection.x >= 0f);
            }
        }

        private void MoveInternal(Vector3 delta)
        {
            if (characterController != null && characterController.enabled)
            {
                characterController.Move(delta);
            }
            else
            {
                transform.position += delta;
            }

            Vector3 p = transform.position;
            p.y = 0f;
            transform.position = p;
        }

        private void SyncStateTransform()
        {
            if (state == null) return;
            state.Position = new Vec3(transform.position.x, 0f, transform.position.z);
            state.MoveDirection = new Vec3(lastMoveDirection.x, 0f, lastMoveDirection.z);
        }

        private void SetupVisual(string visualId)
        {
            Transform oldVis = transform.Find("Visual");
            if (oldVis != null) oldVis.gameObject.SetActive(false);
            billboard = null;

            Transform rigTf = transform.Find("RiggedVisual");
            if (rigTf == null)
            {
                GameObject rigGo = new GameObject("RiggedVisual");
                rigGo.transform.SetParent(transform, false);
                rigTf = rigGo.transform;
                characterRig = rigGo.AddComponent<RiggedCharacter2D>();
            }
            else
            {
                characterRig = rigTf.GetComponent<RiggedCharacter2D>();
                if (characterRig == null) characterRig = rigTf.gameObject.AddComponent<RiggedCharacter2D>();
            }

            RigWeaponVisualKind wKind = RigWeaponVisualKind.TwinDaggers;
            if (weaponCarrier != null && weaponCarrier.Def != null)
            {
                if (weaponCarrier.Def.Id == "carrier_starfall_bow") wKind = RigWeaponVisualKind.StarfallBow;
                else if (weaponCarrier.Def.Id == "carrier_abyss_staff") wKind = RigWeaponVisualKind.AbyssStaff;
                else if (weaponCarrier.Def.Id == "carrier_titan_hammer") wKind = RigWeaponVisualKind.TitanHammer;
            }
            characterRig.Initialize(RigCharacterPreset.HeroYubai, new Vector3(1.18f, 1.18f, 1f), wKind);

            // 生成悬浮陪伴的句读灵·阿句（逗号墨灵）
            Transform ajuTf = transform.Find("AjuCompanion");
            if (ajuTf == null)
            {
                GameObject ajuGo = new GameObject("AjuCompanion");
                ajuGo.transform.SetParent(transform, false);
                ajuGo.transform.localPosition = new Vector3(-0.92f, 0.86f, -0.35f);
                ajuTf = ajuGo.transform;
                ajuBillboard = ajuGo.AddComponent<SpriteBillboard>();
            }
            else
            {
                ajuBillboard = ajuTf.GetComponent<SpriteBillboard>();
                if (ajuBillboard == null) ajuBillboard = ajuTf.gameObject.AddComponent<SpriteBillboard>();
            }
            ajuTransform = ajuTf;
            ajuBillboard.SetBaseScale(new Vector3(0.56f, 0.56f, 1f));
            string ajuKey = (assetCatalog != null && assetCatalog.HasVisualSprite("familiar_aju")) ? "familiar_aju" : "familiar_main";
            Sprite ajuSp = assetCatalog != null
                ? assetCatalog.GetVisualSprite(ajuKey)
                : PlaceholderVisualFactory.GetStandingPlaceholder(ajuKey);
            ajuBillboard.SetSprite(ajuSp);
            ajuBillboard.SetBaseColor(Color.white);
        }
    }
}
