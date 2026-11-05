using System.Collections;
using UnityEngine;
using UnityEngine.Events;

public enum CombatPhase
{
    Intro,
    PlayerMenu,
    RoundInProgress,
    Finished,
}

/// <summary>
/// Old-school, Pokemon-like turn flow, fully playable by audio only.
///
/// Menu (Up/Down or W/S to move, Enter to confirm, 1/2 as shortcuts):
///   1. Start round  -> a round is 2-3 events. Each event is either
///                      - the enemy attacks  (defense window opens, press the defend key), or
///                      - the enemy leaves an opening (attack window opens, press the attack key).
///   2. Use potion   -> heals 40 HP.
/// H = status (health bands + potion beeps), R = repeat the current option.
///
/// The existing ActionWindowController / PlayerCombatController do the timing and the damage;
/// this class only decides WHEN a window opens and waits for it to be consumed or to expire.
/// </summary>
public class TurnBasedCombatManager : MonoBehaviour
{
    private enum RoundEventType { EnemyAttack, PlayerOpening }
    private enum EventOutcome { None, AttackHit, AttackMissed, DefenseSuccess, DefenseFailed }

    [Header("References (auto-found if left empty)")]
    [SerializeField] private PlayerCombatController playerCombat;
    [SerializeField] private PlayerStats playerStats;
    [SerializeField] private EnemyHealth enemyHealth;
    [SerializeField] private EnemyCombatController enemyCombat;
    [SerializeField] private CombatAudioAnnouncer announcer;

    [Header("Potion")]
    [SerializeField][Min(0f)] private float potionHealAmount = 40f;
    [Tooltip("If true, drinking a potion costs the turn: the enemy gets one free attack afterwards.")]
    [SerializeField] private bool potionConsumesTurn = false;

    [Header("Round")]
    [SerializeField][Min(1)] private int minEventsPerRound = 2;
    [SerializeField][Min(1)] private int maxEventsPerRound = 3;
    [Tooltip("Chance (0-1) that an event is an enemy attack. Otherwise the player gets an opening to attack.")]
    [SerializeField][Range(0f, 1f)] private float enemyAttackChance = 0.5f;
    [Tooltip("Silence between two events of the same round.")]
    [SerializeField][Min(0f)] private float delayBetweenEvents = 0.8f;
    [Tooltip("Pause after a failed defense so the hurt sound can finish.")]
    [SerializeField][Min(0f)] private float hurtFeedbackPause = 0.6f;
    [Tooltip("Extra seconds on top of the window time before an event is force-closed (safety net).")]
    [SerializeField][Min(0.5f)] private float eventTimeoutMargin = 1.5f;

    [Header("Spoken lines for enemy actions (audio clips stay on EnemyCombatController)")]
    [SerializeField] private string enemyAttackText = "Enemy attacks! Defend!";
    [SerializeField] private string enemyOpeningText = "Enemy is open! Attack!";

    [Header("Health bands")]
    [Tooltip("Health fraction at or below which the 'critical' cue plays / the low health warning triggers.")]
    [SerializeField][Range(0f, 1f)] private float criticalThreshold = 0.3f;
    [Tooltip("Health fraction at or below which the 'wounded' cue plays.")]
    [SerializeField][Range(0f, 1f)] private float woundedThreshold = 0.6f;
    [SerializeField][Min(1)] private int maxPotionBeeps = 5;

    [Header("End of combat")]
    [SerializeField][Min(0f)] private float defeatDelay = 2f;
    [Tooltip("Reload the scene (through GameManager) after a defeat.")]
    [SerializeField] private bool restartOnDefeat = true;
    public UnityEvent onVictory;
    public UnityEvent onDefeat;

    [Header("Input Keys")]
    [SerializeField] private KeyCode confirmKey = KeyCode.Return;
    [SerializeField] private KeyCode confirmKeyAlt = KeyCode.KeypadEnter;
    [SerializeField] private KeyCode statusKey = KeyCode.H;
    [SerializeField] private KeyCode repeatKey = KeyCode.R;

    public CombatPhase Phase { get; private set; } = CombatPhase.Intro;

    private static readonly CombatCue[] MenuCues = { CombatCue.MenuStartRound, CombatCue.MenuUsePotion };

    private int _menuIndex;
    private bool _inputLocked = true;

    // Round event tracking
    private bool _eventActive;
    private bool _eventResolved;
    private RoundEventType _activeEvent;
    private EventOutcome _outcome;

    // ------------------------------------------------------------------ setup

    private void Awake()
    {
        if (playerCombat == null) playerCombat = FindFirstObjectByType<PlayerCombatController>();
        if (playerStats == null && playerCombat != null) playerStats = playerCombat.GetComponent<PlayerStats>();
        if (enemyHealth == null) enemyHealth = FindFirstObjectByType<EnemyHealth>();
        if (enemyCombat == null) enemyCombat = FindFirstObjectByType<EnemyCombatController>();
        if (announcer == null) announcer = FindFirstObjectByType<CombatAudioAnnouncer>();

        if (maxEventsPerRound < minEventsPerRound)
            maxEventsPerRound = minEventsPerRound;
    }

    private void Start()
    {
        if (!ValidateReferences())
        {
            enabled = false;
            return;
        }

        SubscribeToWindows();
        StartCoroutine(IntroRoutine());
    }

    private void OnDestroy()
    {
        UnsubscribeFromWindows();
    }

    private bool ValidateReferences()
    {
        bool ok = true;
        if (playerCombat == null) { Debug.LogError("[TurnBasedCombat] PlayerCombatController not found.", this); ok = false; }
        if (playerStats == null) { Debug.LogError("[TurnBasedCombat] PlayerStats not found.", this); ok = false; }
        if (enemyHealth == null) { Debug.LogError("[TurnBasedCombat] EnemyHealth not found.", this); ok = false; }
        if (announcer == null) { Debug.LogError("[TurnBasedCombat] CombatAudioAnnouncer not found.", this); ok = false; }
        if (playerCombat != null && (playerCombat._AttackWindow == null || playerCombat._DefenseWindow == null))
        {
            Debug.LogError("[TurnBasedCombat] The player's attack/defense windows are not assigned.", this);
            ok = false;
        }
        if (enemyCombat == null)
            Debug.LogWarning("[TurnBasedCombat] EnemyCombatController not found - enemy actions will have no sound.", this);

        return ok;
    }

    // ------------------------------------------------------------------ window events

    private void SubscribeToWindows()
    {
        playerCombat._AttackWindow.OnWindowConsumed += OnAttackConsumed;
        playerCombat._AttackWindow.OnWindowExpired += OnAttackExpired;
        playerCombat._DefenseWindow.OnWindowConsumed += OnDefenseConsumed;
        playerCombat._DefenseWindow.OnWindowExpired += OnDefenseExpired;
    }

    private void UnsubscribeFromWindows()
    {
        if (playerCombat == null)
            return;

        if (playerCombat._AttackWindow != null)
        {
            playerCombat._AttackWindow.OnWindowConsumed -= OnAttackConsumed;
            playerCombat._AttackWindow.OnWindowExpired -= OnAttackExpired;
        }

        if (playerCombat._DefenseWindow != null)
        {
            playerCombat._DefenseWindow.OnWindowConsumed -= OnDefenseConsumed;
            playerCombat._DefenseWindow.OnWindowExpired -= OnDefenseExpired;
        }
    }

    private void OnAttackConsumed(ActionWindowSnapshot s) => Resolve(RoundEventType.PlayerOpening, EventOutcome.AttackHit);
    private void OnAttackExpired(ActionWindowSnapshot s) => Resolve(RoundEventType.PlayerOpening, EventOutcome.AttackMissed);
    private void OnDefenseConsumed(ActionWindowSnapshot s) => Resolve(RoundEventType.EnemyAttack, EventOutcome.DefenseSuccess);
    private void OnDefenseExpired(ActionWindowSnapshot s) => Resolve(RoundEventType.EnemyAttack, EventOutcome.DefenseFailed);

    private void Resolve(RoundEventType type, EventOutcome outcome)
    {
        if (!_eventActive || _activeEvent != type)
            return;

        _outcome = outcome;
        _eventResolved = true;
    }

    // ------------------------------------------------------------------ menu input

    private void Update()
    {
        if (Phase != CombatPhase.PlayerMenu || _inputLocked)
            return;

        if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
        {
            MoveSelection(-1);
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
        {
            MoveSelection(1);
        }
        else if (Input.GetKeyDown(confirmKey) || Input.GetKeyDown(confirmKeyAlt))
        {
            ConfirmSelection();
        }
        else if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
        {
            _menuIndex = 0;
            ConfirmSelection();
        }
        else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
        {
            _menuIndex = 1;
            ConfirmSelection();
        }
        else if (Input.GetKeyDown(repeatKey))
        {
            AnnounceCurrentOption();
        }
        else if (Input.GetKeyDown(statusKey))
        {
            StartCoroutine(StatusRoutine());
        }
    }

    private void MoveSelection(int direction)
    {
        _menuIndex = (_menuIndex + direction + MenuCues.Length) % MenuCues.Length;
        AnnounceCurrentOption();
    }

    private void AnnounceCurrentOption()
    {
        // Potion option also tells how many potions are left.
        string text = _menuIndex == 1 ? $"Use potion. {playerStats.Potions} left." : null;
        announcer.Play(MenuCues[_menuIndex], text);
    }

    private void ConfirmSelection()
    {
        switch (_menuIndex)
        {
            case 0: StartCoroutine(RoundRoutine()); break;
            case 1: StartCoroutine(PotionRoutine()); break;
        }
    }

    // ------------------------------------------------------------------ flow

    private IEnumerator IntroRoutine()
    {
        Phase = CombatPhase.Intro;
        _inputLocked = true;

        yield return null; // let every other Start() run first

        yield return announcer.PlayAndWait(CombatCue.CombatStart);
        yield return StartCoroutine(EnterMenuRoutine());
    }

    private IEnumerator EnterMenuRoutine()
    {
        Phase = CombatPhase.PlayerMenu;
        _inputLocked = true;
        _menuIndex = 0;

        if (HealthFraction(playerStats) <= criticalThreshold)
            yield return announcer.PlayAndWait(CombatCue.LowHealthWarning);

        yield return announcer.PlayAndWait(CombatCue.YourTurn);

        AnnounceCurrentOption();
        _inputLocked = false;
    }

    private IEnumerator PotionRoutine()
    {
        _inputLocked = true;
        bool used = false;

        if (playerStats.Potions <= 0)
        {
            yield return announcer.PlayAndWait(CombatCue.PotionNone);
        }
        else if (playerStats.CurrentValue >= playerStats.MaxValue)
        {
            yield return announcer.PlayAndWait(CombatCue.HealthFull);
        }
        else
        {
            playerStats.AddPotions(3);
            playerStats.AddHP(potionHealAmount);
            used = true;

            string text = $"Potion used. You recovered {potionHealAmount:0} health. " +
                          $"Health is now {Percent(playerStats)} percent. {playerStats.Potions} potions left.";
            yield return announcer.PlayAndWait(CombatCue.PotionHeal, text);
        }

        if (used && potionConsumesTurn)
        {
            Phase = CombatPhase.RoundInProgress;
            yield return StartCoroutine(RunEvent(RoundEventType.EnemyAttack));

            if (CheckCombatEnd())
                yield break;
        }

        yield return StartCoroutine(EnterMenuRoutine());
    }

    private IEnumerator StatusRoutine()
    {
        _inputLocked = true;

        float playerFraction = HealthFraction(playerStats);
        float enemyFraction = HealthFraction(enemyHealth);

        yield return announcer.PlayAndWait(PlayerBandCue(playerFraction), $"Your health is {Percent(playerStats)} percent.");
        yield return announcer.PlayAndWait(EnemyBandCue(enemyFraction), $"Enemy health is {Percent(enemyHealth)} percent.");

        int potions = playerStats.Potions;
        if (potions <= 0)
        {
            yield return announcer.PlayAndWait(CombatCue.PotionNone);
        }
        else
        {
            announcer.Speak($"{potions} potions.");
            int beeps = Mathf.Min(potions, maxPotionBeeps);
            for (int i = 0; i < beeps; i++)
                yield return announcer.PlayAndWait(CombatCue.PotionBeep, "");
        }

        AnnounceCurrentOption();
        _inputLocked = false;
    }

    private IEnumerator RoundRoutine()
    {
        Phase = CombatPhase.RoundInProgress;
        _inputLocked = true;

        yield return announcer.PlayAndWait(CombatCue.RoundStart);

        int eventCount = Random.Range(minEventsPerRound, maxEventsPerRound + 1);

        for (int i = 0; i < eventCount; i++)
        {
            RoundEventType type = Random.value < enemyAttackChance
                ? RoundEventType.EnemyAttack
                : RoundEventType.PlayerOpening;

            yield return StartCoroutine(RunEvent(type));

            if (CheckCombatEnd())
                yield break;

            if (i < eventCount - 1 && delayBetweenEvents > 0f)
                yield return new WaitForSeconds(delayBetweenEvents);
        }

        yield return announcer.PlayAndWait(CombatCue.RoundEnd);
        yield return StartCoroutine(EnterMenuRoutine());
    }

    /// <summary>Plays the enemy cue, opens the matching window and waits for it to be consumed or to expire.</summary>
    private IEnumerator RunEvent(RoundEventType type)
    {
        _eventResolved = false;
        _outcome = EventOutcome.None;
        _activeEvent = type;
        _eventActive = true;

        ActionWindowController window;

        if (type == RoundEventType.EnemyAttack)
        {
            window = playerCombat._DefenseWindow;
            if (enemyCombat != null) enemyCombat.PlayAttackCue();
            announcer.Speak(enemyAttackText);
        }
        else
        {
            window = playerCombat._AttackWindow;
            if (enemyCombat != null) enemyCombat.PlayBreakPostureCue();
            announcer.Speak(enemyOpeningText);
        }

        window.OpenWindow();

        float timeout = window.StartupDelay + window.WindowDuration + eventTimeoutMargin;
        float waited = 0f;

        while (!_eventResolved && waited < timeout)
        {
            waited += Time.deltaTime;
            yield return null;
        }

        _eventActive = false;

        if (!_eventResolved)
        {
            Debug.LogWarning("[TurnBasedCombat] Event timed out without a result; closing the window.", this);
            window.CancelWindow();
            yield break;
        }

        switch (_outcome)
        {
            case EventOutcome.AttackHit:
                yield return announcer.PlayAndWait(CombatCue.AttackHit);
                break;
            case EventOutcome.AttackMissed:
                yield return announcer.PlayAndWait(CombatCue.AttackMiss);
                break;
            case EventOutcome.DefenseSuccess:
                yield return announcer.PlayAndWait(CombatCue.DefendSuccess);
                break;
            case EventOutcome.DefenseFailed:
                // PlayerStats already plays the hurt sound; just give it room to finish.
                announcer.Speak("You were hit!");
                if (hurtFeedbackPause > 0f)
                    yield return new WaitForSeconds(hurtFeedbackPause);
                break;
        }
    }

    // ------------------------------------------------------------------ end of combat

    private bool CheckCombatEnd()
    {
        if (enemyHealth.CurrentValue <= 0f)
        {
            StartCoroutine(EndRoutine(true));
            return true;
        }

        if (playerStats.CurrentValue <= 0f)
        {
            StartCoroutine(EndRoutine(false));
            return true;
        }

        return false;
    }

    private IEnumerator EndRoutine(bool won)
    {
        Phase = CombatPhase.Finished;
        _inputLocked = true;

        if (won)
        {
            // EnemyHealth already plays its win sound and returns to the map (CombatManager.returnToMapDelay).
            // Raise that delay if your Victory cue is long.
            yield return announcer.PlayAndWait(CombatCue.Victory);
            onVictory?.Invoke();
        }
        else
        {
            yield return announcer.PlayAndWait(CombatCue.Defeat);
            onDefeat?.Invoke();

            if (restartOnDefeat)
            {
                yield return new WaitForSeconds(defeatDelay);
                GameManager.Instance.RestartScene();
            }
        }
    }

    // ------------------------------------------------------------------ helpers

    private static float HealthFraction(ValueBase value)
    {
        return value.MaxValue > 0f ? Mathf.Clamp01(value.CurrentValue / value.MaxValue) : 0f;
    }

    private static int Percent(ValueBase value)
    {
        return Mathf.RoundToInt(HealthFraction(value) * 100f);
    }

    private CombatCue PlayerBandCue(float fraction)
    {
        if (fraction <= criticalThreshold) return CombatCue.PlayerCritical;
        if (fraction <= woundedThreshold) return CombatCue.PlayerWounded;
        return CombatCue.PlayerHealthy;
    }

    private CombatCue EnemyBandCue(float fraction)
    {
        if (fraction <= criticalThreshold) return CombatCue.EnemyCritical;
        if (fraction <= woundedThreshold) return CombatCue.EnemyWounded;
        return CombatCue.EnemyHealthy;
    }
}
