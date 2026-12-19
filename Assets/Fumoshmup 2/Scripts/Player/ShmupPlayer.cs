using FumoShmup2;
using rinCore;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

#region Hit
public partial class ShmupPlayer : IHit
{
    Coroutine currentHit;
    [System.Serializable]
    class HitRoutineData
    {
        public Volume HitVolume;
        public ACWrapper HitSound;
        public ACWrapper DeathSound;
    }
    [SerializeField] HitRoutineData hitData = new();
    private float iframesEndTime = 0f;
    public delegate void IframesDurationActivation(float duration);
    public static event IframesDurationActivation WhenIframesActivatedGetDuration;
    public delegate void PlayerDeathAction();
    public static event PlayerDeathAction WhenPlayerDieFrame;
    public static event PlayerDeathAction WhenPlayerRespawnFrame;
    public void SetCurrentIFrames(float duration)
    {
        CurrentIFramesDamageReductionPercent = 100f;
        iframesEndTime = Time.time + duration;
        WhenIframesActivatedGetDuration?.Invoke(duration);
    }
    [SerializeField] float hitIframesDuration = 2.25f;
    public override bool HasIframes
    {
        get
        {
            if (iframesEndTime == 0f)
            {
                return false;
            }
            if (iframesEndTime > Time.time)
            {
                return true;
            }
            return false;
        }
    }
    public float IframesDurationLeft => (iframesEndTime - Time.time).Max(0f);

    public override Cardinal Facing => Cardinal.Up;

    public void SendHit(IHit.HitPacket packet, out float damageDealt)
    {
        damageDealt = 0f;
        if (!StartHitRoutine())
        {
            return;
        }
        damageDealt = 500f;
    }
    bool StartHitRoutine()
    {
        if (currentHit != null)
        {
            return false;
        }
        if (HasIframes)
            return false;
        currentHit = GlobalCoroutineRunner.StartRoutine("Player Hit", CO_Hit(), false);
        return true;

        IEnumerator CO_Hit()
        {
            bool hasSession = GameSession.CurrentAs(out ShmupSession session);
            IEnumerator KillAndRespawn()
            {
                WhenPlayerDieFrame?.Invoke();
                manualAliveFlag = false;
                gameObject.SetActive(false);
                hitData.DeathSound.Play(CurrentPosition);
                int lifePool = session.GetInt(ShmupSession.keys.CurrentLives);
                bool canRespawn = lifePool > 0;
                if (lifePool > 0)
                {
                    lifePool--;
                    session.SetInt(ShmupSession.keys.CurrentLives, lifePool, 0, 6);
                }

                IEnumerator Respawn()
                {
                    void DefeatText()
                    {
                        ShmupTextBuilderUI.CreateText("Defeat!", new()
                        {
                            color = ColorHelper.White,
                            duration = 1.15f,
                            fontSize = 18,
                            horizontalAlignment = TMPro.HorizontalAlignmentOptions.Center,
                            verticalAlignment = TMPro.VerticalAlignmentOptions.Middle,
                            a01 = new(0.2f, 0.4f),
                            b01 = new(0.8f, 0.6f),
                            fadeIn = 0.15f
                        });
                    }

                    if (session.CanContinue)
                    {
                        yield return 1f.WaitForSeconds();
                        bool continued = false;
                        void Yes()
                        {
                            continued = true;
                            session.TryContinue();
                        }
                        void No()
                        {
                            session.ExitToMenu();
                        }
                        ContinueButtons.Show(out WaitUntil continueWait, Yes, No);
                        TimeSlowHandler.AddDurationlessTimescale("Continue Stall", 0f);
                        yield return continueWait;
                        TimeSlowHandler.RemoveDurationlessTimescale("Continue Stall");
                        if (!continued)
                            yield break;
                    }
                    else
                    {
                        yield return 0.25f.WaitForSeconds();
                        DefeatText();
                        yield return 2f.WaitForSeconds();
                        session.ExitToMenu();
                        yield break;
                    }
                }
                if (canRespawn)
                    yield return 1f.WaitForSeconds();
                else
                    yield return Respawn();

                WhenPlayerRespawnFrame?.Invoke();
                Vector2 v = new Vector2Shmup(0.5f, 0.2f).Vector2Now;
                manualAliveFlag = true;
                transform.position = v;
                gameObject.SetActive(true);
                SetCurrentIFrames(hitIframesDuration);
                int currentBombs = session.GetInt(ShmupSession.keys.CurrentBombs);
                session.SetInt(ShmupSession.keys.CurrentBombs, currentBombs.Max(session.GetInt(ShmupSession.keys.StartingBombs)), 0, 6);
            }

            hitData.HitSound.Play(CurrentPosition);
            if (ShmupPracticeMode.Invincibility)
            {
                SetCurrentIFrames(0.05f);
                currentHit = null;
                yield break;
            }

            SetCurrentIFrames(hitIframesDuration);

            bool cancelable = hasSession && session.GetInt(ShmupSession.keys.CurrentBombs) > 0;
            if (!cancelable)
            {
                yield return KillAndRespawn();
                currentHit = null;
                yield break;
            }
            hitData.HitVolume.weight = 1f;
            bool cancelled = false;
            float endUnscaled = 0.2f;
            while (endUnscaled > 0f && !cancelled)//cancelling window
            {
                TimeSlowHandler.AddSlow("HitCancel", 0.05f, 0.2f, 0f);
                if (GeneralManager.IsPaused)
                {
                    yield return null;
                    continue;
                }
                if (ShmupInput.BombJustPressed && PlayerBomb.TryTriggerBomb(this))
                {
                    cancelled = true;
                }

                endUnscaled -= Time.unscaledDeltaTime;
                yield return null;
            }
            TimeSlowHandler.RemoveSlow("HitCancel");
            hitData.HitVolume.weight = 0f;
            if (!cancelled)//no cancel, death
            {
                yield return KillAndRespawn();
            }
            else
            {

            }
            currentHit = null;
        }
    }

    protected override bool WhenProjectileHit(rinCore.Bullet.Projectile.HitPacket packet, out float processedDealtDamage)
    {
        SendHit(new IHit.HitPacket()
        {
            damagePacket = new()
            {
                BaseDamage = packet.Damage,
                Owner = packet.Sender as ShmupUnit,
            },
            position = packet.Point
        }, out processedDealtDamage);
        return processedDealtDamage > 0f;
    }
}
#endregion
public partial class ShmupPlayer : ShmupUnit
{
    [field: SerializeField] public Collider2D PlayerUnitCollider { get; private set; }
    [field: SerializeField] public ACWrapper SweepSound { get; private set; }
    [SerializeField] List<Collider2D> playerHitboxes = new List<Collider2D>();
    public override IEnumerable<Collider2D> Hitboxes
    {
        get
        {
            foreach (var item in playerHitboxes)
            {
                yield return item;
            }
        }
    }
    [SerializeField]
    Transform centerObject;
    public override Vector2 CurrentPosition => centerObject == null ? base.CurrentPosition : centerObject.position;
    private bool manualAliveFlag = true;
    [SerializeField] InputActionReference focusKey;
    [SerializeField] InputActionReference bombKey;
    public static bool BlockProjectileSpawning
    {
        get
        {
            return false;
        }
    }

    protected override bool CalculateAlive()
    {
        return manualAliveFlag;
    }
    protected override void WhenAwake()
    {
        base.WhenAwake();
        Player = this;
    }
    protected override void WhenDestroy()
    {
        base.WhenDestroy();
        if (Player == this)
            Player = null;
    }
    protected override void WhenStart()
    {
        base.WhenStart();
    }


    protected override void WhenDisable()
    {

    }

    protected override void WhenEnable()
    {

    }

    protected override void WhenUpdate(ExternalMovement movement)
    {

        if (GeneralManager.IsPaused)
            return;
        void MoveLoop()
        {
            Vector2 input = GenericInput.Move;
            IShmupMover.MoveSuccess moveResult = IShmupMover.MoveSuccess.Default;
            if (focusKey.IsPressed())
            {
                if (shmupMovers[1] is IShmupMover mover)
                {
                    mover.Move(this, input, out moveResult);
                    return;
                }
            }
            else
            {
                if (shmupMovers[0] is IShmupMover mover)
                {
                    mover.Move(this, input, out moveResult);
                    return;
                }
            }
        }
        if (bombKey.JustPressed() && currentHit == null)
        {
            PlayerBomb.TryTriggerBomb(this);
        }
        MoveLoop();
        ShmupWorldspace.MapToWorldspaceUnclamped(0.5f, 0.5f, out Vector2 space);
    }
}