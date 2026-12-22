using System;
using AiRougue.Core.Buff.Engine;
using AiRougue.Core.Data;
using AiRougue.Core.Stats;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.CameraRig;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Projectile;
using AiRougue.Runtime.Combat.Visual;
using UnityEngine;

namespace AiRougue.Runtime.Combat.Player
{
    /// <summary>
    /// 玩家控制器：XZ 平面移动、鼠标瞄准、按职业攻击行为普攻、数字键热切换职业。
    /// </summary>
    public class PlayerController : MonoBehaviour, ICombatActor
    {
        public const string DefaultCharacterId = "char_melee";
        private const string MeleeCharacterId = "char_melee";
        private const string ArcherCharacterId = "char_archer";
        private const string MageCharacterId = "char_mage";

        private static readonly Plane GroundPlane = new Plane(Vector3.up, Vector3.zero);

        [SerializeField] private bool allowHotSwitchKeys = true;

        private CombatBridge bridge;
        private ProjectilePool projectilePool;
        private GameConfigDatabase configDb;
        private AssetCatalog catalog;
        private TopDownCameraFollow cameraFollow;
        private AttackBehaviorRegistry attackRegistry;
        private CharacterController characterController;
        private SpriteBillboard billboard;
        private UnityEngine.Camera aimCamera;

        private CharacterDef currentCharacter;
        private IAttackBehavior currentAttackBehavior;
        private BuffEngine buffEngine;
        private int actorId;

        public event Action<CharacterDef> OnCharacterSwitched;

        public void SetBuffEngine(BuffEngine engine)
        {
            if (buffEngine != null)
            {
                buffEngine.OnFormChanged -= HandleFormChanged;
            }

            buffEngine = engine;
            if (buffEngine != null)
            {
                buffEngine.OnFormChanged += HandleFormChanged;
                if (!string.IsNullOrEmpty(buffEngine.CurrentFormId))
                {
                    HandleFormChanged(buffEngine.CurrentFormId);
                }
            }

            SyncMaxHpFromStats(false);
        }

        public void GrantInvulnerability(float duration)
        {
            invulnerableTimer = Mathf.Max(invulnerableTimer, Mathf.Max(0.1f, duration));
        }

        private void HandleFormChanged(string newFormId)
        {
            if (string.IsNullOrEmpty(newFormId) || attackRegistry == null)
            {
                return;
            }

            IAttackBehavior formBehavior;
            if (attackRegistry.TryGet(newFormId, out formBehavior))
            {
                currentAttackBehavior = formBehavior;
            }
        }

        public void SyncMaxHpFromStats(bool healToFull)
        {
            if (buffEngine == null)
            {
                return;
            }

            float newMax = buffEngine.Stats.GetFinal(StatType.MaxHp);
            float delta = newMax - currentMaxHp;
            currentMaxHp = newMax;
            if (healToFull)
            {
                currentHp = currentMaxHp;
            }
            else if (delta > 0f)
            {
                currentHp = Mathf.Min(currentMaxHp, currentHp + delta);
            }
            else
            {
                currentHp = Mathf.Min(currentMaxHp, currentHp);
            }
        }
        private float currentMaxHp;
        private float currentHp;
        private float currentShield;
        private float attackCooldownRemaining;
        private float stunTimer;
        private float invulnerableTimer;
        private Vector3 aimDirection = Vector3.forward;
        private bool isAlive;
        private bool initialized;

        public int ActorId
        {
            get { return actorId; }
        }

        public CombatTeam Team
        {
            get { return CombatTeam.Player; }
        }

        public Vector3 Position
        {
            get { return transform.position; }
        }

        public float CurrentHp
        {
            get { return currentHp; }
        }

        public float MaxHp
        {
            get { return currentMaxHp; }
        }

        public bool IsAlive
        {
            get { return isAlive && currentHp > 0f; }
        }

        public CharacterDef CurrentCharacter
        {
            get { return currentCharacter; }
        }

        public float CurrentShield
        {
            get { return currentShield; }
        }

        public Vector3 AimDirection
        {
            get { return aimDirection; }
        }

        public float AttackCooldownRemaining
        {
            get { return Mathf.Max(0f, attackCooldownRemaining); }
        }

        public void Initialize(
            CombatBridge bridge,
            ProjectilePool pool,
            GameConfigDatabase configDb,
            AssetCatalog catalog,
            TopDownCameraFollow cameraFollow,
            string startCharacterId = "char_melee")
        {
            this.bridge = bridge;
            this.projectilePool = pool;
            this.configDb = configDb;
            this.catalog = catalog;
            this.cameraFollow = cameraFollow;

            EnsureCharacterController();
            Vector3 grounded = transform.position;
            grounded.y = 0f;
            transform.position = grounded;

            if (attackRegistry == null)
            {
                attackRegistry = AttackBehaviorRegistry.CreateDefault();
            }

            if (this.bridge != null)
            {
                if (actorId == 0)
                {
                    actorId = this.bridge.AllocateActorId();
                }

                this.bridge.RegisterActor(this);
            }

            if (this.cameraFollow != null)
            {
                this.cameraFollow.SetTarget(transform);
            }

            string initialId = string.IsNullOrEmpty(startCharacterId) ? DefaultCharacterId : startCharacterId;
            if (!SwitchCharacter(initialId))
            {
                SwitchCharacter(DefaultCharacterId);
            }

            initialized = currentCharacter != null;
        }

        public bool SwitchCharacter(string characterId)
        {
            if (configDb == null || string.IsNullOrEmpty(characterId))
            {
                return false;
            }

            CharacterDef character;
            if (!configDb.TryGetCharacter(characterId, out character)
                || character == null
                || character.BaseStats == null)
            {
                return false;
            }

            currentCharacter = character;
            currentMaxHp = character.BaseStats.MaxHp;
            currentHp = currentMaxHp;
            currentShield = 0f;
            stunTimer = 0f;
            attackCooldownRemaining = 0f;
            isAlive = true;

            if (attackRegistry == null)
            {
                attackRegistry = AttackBehaviorRegistry.CreateDefault();
            }

            currentAttackBehavior = null;
            if (!attackRegistry.TryGet(character.AttackBehaviorId, out currentAttackBehavior))
            {
                Debug.LogWarning("PlayerController 未找到攻击行为: " + character.AttackBehaviorId);
            }

            RefreshBillboardSprite(character.VisualId);
            if (OnCharacterSwitched != null)
            {
                OnCharacterSwitched(character);
            }

            return true;
        }

        private void Update()
        {
            if (!initialized || currentCharacter == null)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (attackCooldownRemaining > 0f)
            {
                attackCooldownRemaining = Mathf.Max(0f, attackCooldownRemaining - deltaTime);
            }

            if (invulnerableTimer > 0f)
            {
                invulnerableTimer = Mathf.Max(0f, invulnerableTimer - deltaTime);
            }

            HandleCharacterSwitchInput();

            if (!isAlive)
            {
                return;
            }

            UpdateAimDirection();

            if (stunTimer > 0f)
            {
                stunTimer -= deltaTime;
                if (stunTimer < 0f)
                {
                    stunTimer = 0f;
                }

                return;
            }

            HandleMovement(deltaTime);
            HandleAttackInput();
        }

        private void EnsureCharacterController()
        {
            characterController = GetComponent<CharacterController>();
            if (characterController == null)
            {
                characterController = gameObject.AddComponent<CharacterController>();
                characterController.height = 1.8f;
                characterController.radius = 0.35f;
                characterController.center = new Vector3(0f, 0.9f, 0f);
            }
        }

        private SpriteBillboard EnsureBillboard()
        {
            if (billboard == null)
            {
                billboard = GetComponentInChildren<SpriteBillboard>();
            }

            if (billboard == null)
            {
                GameObject visualObject = new GameObject("Visual");
                visualObject.transform.SetParent(transform, false);
                visualObject.transform.localPosition = Vector3.zero;
                billboard = visualObject.GetComponent<SpriteBillboard>();
                if (billboard == null)
                {
                    billboard = visualObject.AddComponent<SpriteBillboard>();
                }
            }

            return billboard;
        }

        private void RefreshBillboardSprite(string visualId)
        {
            SpriteBillboard targetBillboard = EnsureBillboard();
            if (targetBillboard == null)
            {
                return;
            }

            Sprite sprite = catalog != null
                ? catalog.GetVisualSprite(visualId)
                : PlaceholderVisualFactory.GetStandingPlaceholder(visualId);
            targetBillboard.SetSprite(sprite);
            targetBillboard.SetFacingRight(aimDirection.x >= 0f);
        }

        private void UpdateAimDirection()
        {
            if (aimCamera == null)
            {
                aimCamera = UnityEngine.Camera.main;
                if (aimCamera == null && cameraFollow != null)
                {
                    aimCamera = cameraFollow.GetComponent<UnityEngine.Camera>();
                }
            }

            if (aimCamera != null)
            {
                Ray ray = aimCamera.ScreenPointToRay(Input.mousePosition);
                float enter;
                if (GroundPlane.Raycast(ray, out enter))
                {
                    Vector3 hitPoint = ray.GetPoint(enter);
                    Vector3 delta = hitPoint - transform.position;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > 0.0001f)
                    {
                        aimDirection = delta.normalized;
                    }
                }
            }

            if (billboard != null)
            {
                billboard.SetFacingRight(aimDirection.x >= 0f);
            }
        }

        private void HandleCharacterSwitchInput()
        {
            if (!allowHotSwitchKeys)
            {
                return;
            }

            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            {
                SwitchCharacter(MeleeCharacterId);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            {
                SwitchCharacter(ArcherCharacterId);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
            {
                SwitchCharacter(MageCharacterId);
            }
        }

        private void HandleMovement(float deltaTime)
        {
            float horizontal = 0f;
            float vertical = 0f;

            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
            {
                horizontal -= 1f;
            }

            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
            {
                horizontal += 1f;
            }

            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
            {
                vertical -= 1f;
            }

            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
            {
                vertical += 1f;
            }

            Vector3 move = new Vector3(horizontal, 0f, vertical);
            if (move.sqrMagnitude <= 0.0001f)
            {
                return;
            }

            move.Normalize();
            float speed = buffEngine != null
                ? buffEngine.Stats.GetFinal(StatType.MoveSpeed)
                : currentCharacter.BaseStats.MoveSpeed;
            Vector3 displacement = move * (speed * deltaTime);

            if (characterController != null && characterController.enabled)
            {
                characterController.Move(displacement);
            }
            else
            {
                transform.position += displacement;
            }

            Vector3 grounded = transform.position;
            if (Mathf.Abs(grounded.y) > 0.0001f)
            {
                grounded.y = 0f;
                transform.position = grounded;
            }
        }

        private void HandleAttackInput()
        {
            if (attackCooldownRemaining > 0f)
            {
                return;
            }

            if (!Input.GetMouseButton(0))
            {
                return;
            }

            if (currentAttackBehavior == null || bridge == null)
            {
                return;
            }

            BaseStatsDef baseStats = currentCharacter.BaseStats;
            float attackSpeed = buffEngine != null ? buffEngine.Stats.GetFinal(StatType.AttackSpeed) : baseStats.AttackSpeed;
            if (attackSpeed <= 0f) attackSpeed = 1f;
            attackCooldownRemaining = 1f / attackSpeed;

            float critChance = buffEngine != null ? buffEngine.Stats.GetFinal(StatType.CritChance) : baseStats.CritChance;
            float critMultiplier = buffEngine != null ? buffEngine.Stats.GetFinal(StatType.CritDamage) : baseStats.CritMultiplier;
            float baseDamage = buffEngine != null ? buffEngine.Stats.GetFinal(StatType.AttackDamage) : baseStats.AttackDamage;

            bool isCrit = critChance > 0f && UnityEngine.Random.value < critChance;
            float damage = baseDamage;
            if (isCrit)
            {
                damage *= critMultiplier > 0f ? critMultiplier : 1f;
            }

            AttackContext context = new AttackContext();
            context.Attacker = this;
            context.CharacterDef = currentCharacter;
            context.Origin = transform.position + Vector3.up * 0.6f;
            context.AimDirection = aimDirection;
            context.Damage = damage;
            context.IsCrit = isCrit;
            context.CombatBridge = bridge;
            context.ProjectilePool = projectilePool;
            context.CameraFollow = cameraFollow;
            currentAttackBehavior.Execute(context);
        }

        public void TakeDamage(float amount, int sourceActorId, bool isCrit, int projectileId = 0)
        {
            if (!isAlive)
            {
                return;
            }

            float damage = Mathf.Max(0f, amount);
            if (damage <= 0f)
            {
                return;
            }

            // 主动护盾无敌检查（active_shield 10秒无敌）
            if (invulnerableTimer > 0f)
            {
                if (billboard != null)
                {
                    billboard.TriggerHitFlash(Color.yellow, 0.06f);
                }

                return;
            }

            // E_block 格挡检查（优先于闪避与护盾；syn_ironwall 格挡成功 +10 护盾）
            float ironwallShield;
            if (buffEngine != null && buffEngine.TryConsumeBlockCharge(out ironwallShield))
            {
                if (ironwallShield > 0f)
                {
                    AddShield(ironwallShield);
                }

                if (billboard != null)
                {
                    billboard.TriggerHitFlash(Color.cyan);
                }

                return;
            }

            // 闪避判定
            if (buffEngine != null)
            {
                float dodge = buffEngine.Stats.GetFinal(StatType.Dodge);
                if (dodge > 0f && UnityEngine.Random.value < dodge)
                {
                    if (bridge != null)
                    {
                        bridge.EmitDodge(sourceActorId, actorId, Position);
                    }

                    return;
                }

                float dr = buffEngine.Stats.GetFinal(StatType.DamageReduction);
                damage *= Mathf.Clamp01(1f - dr);
            }

            float remaining = damage;
            if (currentShield > 0f)
            {
                float absorbed = Mathf.Min(currentShield, remaining);
                currentShield -= absorbed;
                remaining -= absorbed;
            }

            if (remaining > 0f)
            {
                currentHp = Mathf.Max(0f, currentHp - remaining);
            }

            bool died = currentHp <= 0f;
            if (died)
            {
                currentHp = 0f;
                isAlive = false;
            }

            if (billboard != null)
            {
                billboard.TriggerHitFlash(Color.red);
            }

            if (bridge != null)
            {
                bridge.EmitHurt(sourceActorId, actorId, Position, damage);
            }
        }

        public void Heal(float amount)
        {
            if (!isAlive || amount <= 0f)
            {
                return;
            }

            currentHp = Mathf.Min(currentMaxHp, currentHp + amount);
        }

        public void AddShield(float amount)
        {
            if (!isAlive || amount <= 0f)
            {
                return;
            }

            currentShield += amount;
        }

        public void ApplyStun(float duration)
        {
            if (!isAlive || duration <= 0f)
            {
                return;
            }

            stunTimer = Mathf.Max(stunTimer, duration);
        }

        private void OnDestroy()
        {
            if (bridge != null && actorId != 0)
            {
                bridge.UnregisterActor(this);
            }
        }
    }
}
