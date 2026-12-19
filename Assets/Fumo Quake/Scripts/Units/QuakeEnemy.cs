using rinCore;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace FumoQuake
{
    public interface IStrafe
    {
        public bool TryStrafe(ref Vector3 velocity, ITargetting target);
    }
    public interface IHealthState
    {
        public float HealthState_CurrentHealth { get; }
        public float HealthState_MaxHealth { get; }
        public float HealthState_CurrentHealthOfMaxHealth01 =>
            HealthState_MaxHealth <= 0f
                ? 0f
                : Mathf.Clamp01(HealthState_CurrentHealth / Mathf.Max(1f, HealthState_MaxHealth));
        public float HealthState_OfMaxHealth(float percent) => HealthState_MaxHealth * (percent / 100f);
    }
    [SelectionBase]
    public abstract class QuakeEnemy : MonoBehaviour, IFumoUnit, ITargetting, IHealthState
    {
        protected static class HitProcessing
        {
            public static void KillExplosion(QuakeEnemy e)
            {
                GeneralManager.FunnyExplosion(new()
                {
                    is3d = true,
                    playSound = false,
                    position = e.Center,
                    scale = 0.75f
                });
            }
            public static void ProcessHit(QuakeEnemy e, IQuakeHitable.HitPacket packet, Action<QuakeEnemy> extras = null)
            {
                float processed = packet.Damage.Multiply(QuakeSession.IsQuadDamage ? 9f : 1f);
                float damageTaken = processed.Clamp(0f, e.CurrentHealth);
                e.CurrentHealth -= damageTaken;
                if (damageTaken > 0f)
                {
                    e.Action_DamageAlert(packet);
                    e.Action_Alert_OthersWithRange(AliveEnemies, packet, 10f);
                }
                if (e.CurrentHealth < 0f + Mathf.Epsilon && e.IsAlive)
                {
                    e.Kill(extras);
                }
            }
        }
        #region Particle Death
        [SerializeField] ParticleSystem killParticleTemplate;
        [SerializeField] ParticleSystem partsParticleTemplate;
        [SerializeField] int partsCount = 4;
        protected void TriggerKillParticle()
        {
            if (killParticleTemplate != null)
            {
                Vector3 pos = Center.LerpUnclamped(transform.position, 0.5f);
                var item = Instantiate(killParticleTemplate, pos, Quaternion.identity);
                item.Play();
                Destroy(item.gameObject, 1f);

                if (partsParticleTemplate != null && partsCount > 0)
                {
                    var parts = Instantiate(partsParticleTemplate, pos, Quaternion.identity);
                    var tsa = parts.textureSheetAnimation;
                    if (tsa.enabled)
                    {
                        tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 1f);
                    }
                    parts.Emit(partsCount);

                    Destroy(parts.gameObject, 2f);
                }
            }
        }
        #endregion
        #region Targetting
        Coroutine loseTarget;
        public void Action_LockTarget(ITargetting newTarget, float duration)
        {
            IEnumerator CO_Run(float time)
            {
                while (this != null && time > 0f)
                {
                    time -= Time.deltaTime;
                    yield return null;
                }
                this.target = null;
                loseTarget = null;
            }
            if (loseTarget != null)
                StopCoroutine(loseTarget);

            this.target = newTarget;
            loseTarget = StartCoroutine(CO_Run(duration));
        }
        #endregion
        #region Vision
        [SerializeField] RinRaycast scan;
        [SerializeField] RinRaycast alertFriends;
        public Vector3 Center => box.bounds.center;
        public Ray TargetRay(Vector3 other) => new()
        {
            direction = other - Center,
            origin = Center
        };
        public bool Action_DamageAlert(IQuakeHitable.HitPacket packet)
        {
            if (packet.Sender == null)
            {
                return false;
            }
            return Action_AlertAndLockTarget(AliveEnemies, packet.Sender);
        }
        public bool Action_Alert_OthersWithRange(IEnumerable<QuakeEnemy> others, IQuakeHitable.HitPacket packet, float range)
        {
            bool changed = false;
            if (packet.Sender == null)
                return false;
            foreach (var item in others.Where(x => x.CurrentPosition.SquareDistanceToLessThan(this.CurrentPosition, range)))
            {
                changed = true;
                item.Action_LockTarget(packet.Sender, 5f);
            }
            return changed;
        }
        public bool Action_AlertAndLockTarget(IEnumerable<QuakeEnemy> others, ITargetting target)
        {
            if (target == null)
                return false;
            Action_LockTarget(target, 5f);
            bool anyAlerted = false;
            foreach (var item in others.Where(x => x != this && x.target == null && x.CurrentPosition.SquareDistanceToLessThan(CurrentPosition, alertFriends.distance)))
            {
                float distance = item.box.bounds.center.DistanceTo(box.bounds.center);

                if (distance < 0.0001f)
                    continue;

                Ray r = new()
                {
                    direction = (item.box.bounds.center - box.bounds.center) / distance,
                    origin = box.bounds.center
                };
                if (Physics.Raycast(r, out RaycastHit hit, distance, alertFriends.mask, QueryTriggerInteraction.Ignore))
                {
                    QuakeEnemy other = hit.collider.GetComponentInParent<QuakeEnemy>();
                    if (other != null)
                    {
#if UNITY_EDITOR
                        Debug.DrawLine(r.origin, hit.point, ColorHelper.Raw.PastelCyan, 0.5f);
#endif
                        other.Action_LockTarget(target, 5f);
                        anyAlerted = true;
                    }
                    else
                    {
#if UNITY_EDITOR
                        Debug.DrawLine(r.origin, hit.point, ColorHelper.Gray.Gray1, 0.5f);
#endif
                    }
                }
            }
            return anyAlerted;
        }
        public bool CanSee(ITargetting target)
        {
            if (target == null)
                return false;
            return CanSee(target.Center, scan.distance, out ITargetting result) && result != null;
        }
        public bool CanSee<T>(Vector3 target, float distance, out T other)
        {
            other = default;
            if (target.SquareDistanceToGreaterThan(transform.position, distance))
                return false;
            Vector3 center = box.bounds.center;
            Ray r = new(center, (target - center).ScaleToMagnitude(scan.distance));
            if (Physics.Raycast(r, out RaycastHit hit, distance, scan.mask, QueryTriggerInteraction.Ignore))
            {
                other = hit.collider.GetComponentInParent<T>();
#if UNITY_EDITOR
                Debug.DrawLine(r.origin, hit.point, other != null ? ColorHelper.Raw.PastelGreen : ColorHelper.Raw.PastelRed, 0.5f);
#endif
                return other != null;
            }
            other = default;
            return false;
        }
        #endregion
        #region Walking Animation
        [SerializeField] protected Animator WalkingAnimator;
        [SerializeField] private string WalkingAnimStringKey = "WALKVELOCITY";
        Vector3 _walkingAnimBackingfield;
        protected Vector3 CurrentWalkingAnimationVelocity_WithSideEffects
        {
            get
            {
                return _walkingAnimBackingfield;
            }
            set
            {
                _walkingAnimBackingfield = value;
                if (WalkingAnimator != null) WalkingAnimator.SetFloat(WalkingAnimStringKey, value.magnitude);
            }
        }
        #endregion
        #region Gun
        public WeaponsController gun;
        #endregion
        #region Health & state
        public float CurrentHealth = 100f;
        public float StartingHealth { get; private set; }
        #endregion
        #region Pathfinding Algo
        public Vector3 lastKnownTarget;
        public void Path_DirectlyTowards(IFumoUnit other)
        {
            if (other == null || !other.IsAlive)
            {
                if (navigation.Nav.HasDestination)
                    return;
                if (navigation.Nav.TryProjectToNavmesh(lastKnownTarget + RNG.SeededRandomInsideUnitSphere * 3f, out Vector3 celebration, 5f))
                {
                    navigation.SetNewTarget(celebration);
                }
                return;
            }

            Vector3 targetPos = other.CurrentPosition;
            bool PathTowards = (other.IsAlive && other.CurrentPosition.SquareDistanceToGreaterThan(transform.position, 3f)) ||
                other.IsAlive && other is ITargetting target && !CanSee(target);

            if (!PathTowards)
            {
                navigation.Nav.StopPath();
                return;
            }

            if (!navigation.Nav.TryProjectToNavmesh(targetPos, out Vector3 navPos, 5f))
            {
                if (NavMesh.FindClosestEdge(targetPos, out NavMeshHit hit, NavMesh.AllAreas))
                {
                    navPos = hit.position;
                }
                else
                {
                    navigation.Nav.StopPath();
                    return;
                }
            }

            navigation.SetNewTarget(navPos);
            lastKnownTarget = navPos;
        }
        public void Path_AwayFrom(IFumoUnit other)
        {
            if (other == null || !other.IsAlive)
            {
                if (navigation.Nav.HasDestination)
                    return;
                if (navigation.Nav.TryProjectToNavmesh(lastKnownTarget + RNG.SeededRandomInsideUnitSphere * 3f, out Vector3 celebration, 5f))
                {
                    navigation.SetNewTarget(celebration);
                }
                return;
            }

            Vector3 awayFrom = transform.position - other.CurrentPosition;
            Vector3 targetPos = transform.position + awayFrom.normalized * 5f;
            if (navigation.Nav.TryProjectToNavmesh(targetPos, out Vector3 navPos, 5f))
            {
                navigation.SetNewTarget(navPos);
                lastKnownTarget = navPos;
            }
        }
        #endregion
        #region Alive Enemies Lookup
        static HashSet<QuakeEnemy> aliveEnemiesLookup;
        public static IEnumerable<QuakeEnemy> AliveEnemies
        {
            get
            {
                if (aliveEnemiesLookup == null)
                    yield break;
                foreach (var item in aliveEnemiesLookup.ToList())
                {
                    yield return item;
                }
            }
        }
        private static void MaintainAlive(QuakeEnemy e, bool state)
        {
            if (aliveEnemiesLookup == null) aliveEnemiesLookup = new();
            aliveEnemiesLookup.RemoveWhere(x => x == null);
            switch (state)
            {
                case true:
                    aliveEnemiesLookup.Add(e);
                    break;
                default:
                    aliveEnemiesLookup.Remove(e);
                    break;
            }
        }
        #endregion
        #region QDT
        public static void TriggerQDT(QuakeEnemy e)
        {
            if (e == null)
                return;
            foreach (var item in e.GetComponentsInChildren<IQuakeDeathTrigger>())
            {
                if (item == null)
                {
                    continue;
                }
                item.Run(e);
            }
        }
        public static Action<QuakeEnemy> WhenEnemyKilled;
        public void Kill(Action<QuakeEnemy> extras = null)
        {
            IsAlive = false;
            extras?.Invoke(this);
            TriggerQDT(this);
            TriggerKillParticle();
            Destroy(gameObject);
            WhenEnemyKilled?.Invoke(this);
        }
        #endregion
        #region Tewi Explosion
        protected bool Tewi_TryCollideWith(IFumoUnit targetUnit, bool? conditionOverride = null)
        {
            bool condition = conditionOverride ??
                target != null && target.TargetActive && targetUnit != null && Center.SquareDistanceToLessThan(targetUnit.Center, 2f);

            if (condition)
            {
                GeneralManager.FunnyExplosion(new()
                {
                    is3d = true,
                    playSound = true,
                    position = Center,
                    scale = 2.5f
                });

                float explosionRadius = 7f;

                foreach (var item in Physics.OverlapSphere(Center, explosionRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    Vector3 rawDirection = item.bounds.center - Center;
                    if (rawDirection.sqrMagnitude < 0.001f) continue;

                    Vector3 direction = rawDirection.normalized;
                    Ray explosiveRay = new Ray(Center, direction);

                    if (Physics.Raycast(explosiveRay, out RaycastHit damageHit, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        if (damageHit.transform.TryGetComponent(out IQuakeHitable hitable) && hitable.IsPlayer)
                        {
                            float distanceToHit = (damageHit.point - Center).magnitude;
                            float damagePercent = Mathf.Clamp01(distanceToHit / 5f);
                            float baseDamage = Mathf.Lerp(60f, 20f, damagePercent);

                            hitable.Hit(new()
                            {
                                Damage = baseDamage.Multiply(RNG.FloatRange(0.5f, 1f)),
                                HitPoint = damageHit.point,
                                Sender = this,
                            });
                        }
                    }

                    if (Physics.Raycast(explosiveRay, out RaycastHit launchHit, explosionRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        float launchDistance = (launchHit.point - Center).magnitude;
                        float launchPercent = Mathf.Clamp01(launchDistance / explosionRadius);
                        float calculatedForce = Mathf.Lerp(25f, 9f, launchPercent);

                        launchHit.collider.AddImpactVelocity(new Impact(launchHit, explosiveRay, calculatedForce));
                    }
                }

                IsAlive = false;
                Destroy(gameObject);
                return true;
            }
            return false;
        }
        #endregion
        [SerializeField] protected BoxCollider box;
        public BoxCollider UnitCollider => box;
        public Rigidbody UnitRB => navigation.rb;
        [SerializeField] protected QGrounded grounded;
        [SerializeField] public RunnableObjectNavigator navigation;
        protected ITargetting target;
        protected Vector3 Origin;
        protected float nextScanTime;
        public float SpawnTime { get; private set; }
        private void Awake()
        {
            Origin = transform.position;
            WhenAwake();
        }
        protected abstract void WhenAwake();
        private void Start()
        {
            if (gun != null)
            {
                RandomAttackTime = gun.RandomAggressionTimeAfterLock(0.6f, 1.25f);
            }
            StartingHealth = CurrentHealth;
            WhenStart();
        }
        protected abstract void WhenStart();
        private void OnEnable()
        {
            MaintainAlive(this, true);
            SpawnTime = Time.time;
            groundKillTime = Time.time + 5f;
            WhenEnable();
        }
        protected abstract void WhenEnable();
        private void OnDisable()
        {
            MaintainAlive(this, false);
            WhenDisable();
        }
        protected abstract void WhenDisable();
        float groundKillTime;
        private void Update()
        {
            if (grounded.IsGrounded)
            {
                groundKillTime = Time.time + 5f;
            }
            else
            {
                if (Time.time >= groundKillTime)
                {
                    Kill();
                }
            }
            if (GeneralManager.IsPaused || SceneLoader.IsLoading)
                return;
            IFumoUnit targetUnit = IFumoUnit.Player;

            if (Time.time > SpawnTime + 0.5f)
                Think(targetUnit, Time.deltaTime);

            Vector3 anim_Velocity = navigation.LastFrameMoveVelocity;
            if (!navigation.HasPath && grounded.IsGrounded)
            {
                anim_Velocity = Vector3.zero;
            }
            else if (!grounded.IsGrounded)
            {
                anim_Velocity = new Vector3(UnitRB.linearVelocity.x, 0f, UnitRB.linearVelocity.z);
            }
            CurrentWalkingAnimationVelocity_WithSideEffects = anim_Velocity;
        }
        protected float StallTimeEnd = 0;
        public bool Stalled => Time.time < StallTimeEnd;
        protected float RandomAttackTime;
        protected float nextPathTick;
        public bool IsAlive { get; set; } = true;
        public Vector3 CurrentPosition => transform.position;

        public GameObject unitGameObject => gameObject;

        public bool TargetActive => IsAlive;

        public IEnumerable<Transform> RandomOrderedTargets
        {
            get
            {
                yield return transform;
            }
        }

        public float HealthState_CurrentHealth => CurrentHealth;
        public float HealthState_MaxHealth => StartingHealth;

        protected abstract void WhenThink(ITargetting target, IFumoUnit targetUnit, float dt);
        protected void Pathing(ref float pathTick, Action<IFumoUnit> a, IFumoUnit target)
        {
            if (Time.time < pathTick)
            {
                return;
            }
            pathTick = (Time.time.Max(pathTick)) + 0.1f;
            if (target == null)
                return;
            a?.Invoke(target);
        }
        protected void Pathing(ref float pathTick, Action<QuakeEnemy, IFumoUnit> a, IFumoUnit target)
        {
            if (Time.time < pathTick)
            {
                return;
            }
            pathTick = (Time.time.Max(pathTick)) + 0.1f;
            if (target == null)
                return;
            a?.Invoke(this, target);
        }
        void Think(IFumoUnit targetUnit, float dt)
        {
            if (Stalled)
            {
                navigation.StopMovement();
                return;
            }

            if (Time.time > nextScanTime)
            {
                ITargetting visibleTarget = null;
                if (targetUnit != null &&
                    CanSee(targetUnit.CurrentPosition, scan.distance, out visibleTarget))
                {
                    Action_AlertAndLockTarget(AliveEnemies, visibleTarget);
                    //this sets this.target.
                    //it always scans and if it finds the constant player(IFumoUnit)
                    //it will start chasing the ITargetting it finds.
                }
                nextScanTime = Time.time + 0.5f;

                if (this.target == null && visibleTarget == null)
                {
                    navigation.SetNewTarget(Origin);
                }
            }
            WhenThink(this.target, targetUnit, dt);
        }
        public void SnapTo(Vector3 v, Vector3? offset = null)
        {
            transform.position = v + new Vector3(0f, 0.25f, 0f);
        }
        public void SnapTo(Transform t)
        {
            SnapTo(t.position);
        }
    }
}
