using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Every sound / spoken line the turn-based combat can produce.
/// Assign one AudioClip per cue in the CombatAudioAnnouncer inspector.
/// </summary>
public enum CombatCue
{
    // Flow
    CombatStart,
    YourTurn,
    RoundStart,
    RoundEnd,
    Victory,
    Defeat,

    // Menu
    MenuStartRound,
    MenuUsePotion,

    // Potion
    PotionHeal,
    PotionNone,
    HealthFull,
    PotionBeep,         // short beep, played once per potion owned when checking status

    // Round outcomes
    AttackHit,
    AttackMiss,
    DefendSuccess,

    // Status
    LowHealthWarning,
    PlayerHealthy,
    PlayerWounded,
    PlayerCritical,
    EnemyHealthy,
    EnemyWounded,
    EnemyCritical,
}

/// <summary>
/// Central place for all combat audio feedback (made for blind / low-vision players).
/// Every cue can have an AudioClip and a spoken text. The text is sent to <see cref="OnSpeak"/>
/// so a screen reader / text-to-speech plugin can read it out. If no TTS is hooked up, the text
/// is only logged and the clips carry all the information.
/// </summary>
public class CombatAudioAnnouncer : MonoBehaviour
{
    [Serializable]
    public class CueEntry
    {
        public CombatCue cue;
        public AudioClip clip;
        [Tooltip("Text sent to the text-to-speech hook. Leave empty to use the built-in default.")]
        public string spokenText;
    }

    /// <summary>
    /// Subscribe a text-to-speech / screen reader plugin here (e.g. CombatAudioAnnouncer.OnSpeak += Tts.Speak).
    /// </summary>
    public static event Action<string> OnSpeak;

    [Header("Cues")]
    [SerializeField] private List<CueEntry> cues = new List<CueEntry>();

    [Header("Timing")]
    [Tooltip("How long to wait for a cue that has text but no clip.")]
    [SerializeField][Min(0f)] private float textOnlyWait = 0.6f;

    [Tooltip("Never wait longer than this for a single cue.")]
    [SerializeField][Min(0.1f)] private float maxWaitPerCue = 5f;

    [Header("Debug")]
    [SerializeField] private bool logSpokenText = true;

    private readonly Dictionary<CombatCue, CueEntry> _lookup = new Dictionary<CombatCue, CueEntry>();

    private void Awake()
    {
        BuildLookup();
    }

    private void Reset()
    {
        FillMissingEntries();
    }

    [ContextMenu("Add Missing Cue Slots")]
    private void FillMissingEntries()
    {
        foreach (CombatCue cue in Enum.GetValues(typeof(CombatCue)))
        {
            bool found = false;
            for (int i = 0; i < cues.Count; i++)
            {
                if (cues[i].cue == cue) { found = true; break; }
            }

            if (!found)
                cues.Add(new CueEntry { cue = cue });
        }
    }

    private void BuildLookup()
    {
        _lookup.Clear();
        foreach (CueEntry entry in cues)
            _lookup[entry.cue] = entry;
    }

    // ---------------------------------------------------------------- public API

    /// <summary>Plays a cue without waiting for it to finish.</summary>
    /// <param name="overrideText">null = use the cue's text, "" = say nothing, anything else = say that instead.</param>
    public void Play(CombatCue cue, string overrideText = null)
    {
        Say(cue, overrideText, out _);
    }

    /// <summary>Plays a cue and waits until it has (about) finished. Use with yield return.</summary>
    public IEnumerator PlayAndWait(CombatCue cue, string overrideText = null)
    {
        float duration = Say(cue, overrideText, out bool hadContent);
        if (hadContent && duration > 0f)
            yield return new WaitForSeconds(duration);
    }

    /// <summary>Sends a line to the text-to-speech hook (no clip).</summary>
    public void Speak(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        if (logSpokenText)
            Debug.Log($"[Speak] {text}");

        OnSpeak?.Invoke(text);
    }

    // ---------------------------------------------------------------- internals

    private float Say(CombatCue cue, string overrideText, out bool hadContent)
    {
        if (_lookup.Count == 0)
            BuildLookup();

        _lookup.TryGetValue(cue, out CueEntry entry);

        AudioClip clip = entry != null ? entry.clip : null;

        string text = overrideText;
        if (text == null)
            text = (entry != null && !string.IsNullOrWhiteSpace(entry.spokenText)) ? entry.spokenText : DefaultText(cue);

        bool hasText = !string.IsNullOrWhiteSpace(text);
        hadContent = clip != null || hasText;

        if (clip != null && AudioManager.Instance != null)
            AudioManager.Instance.PlaySound(clip);

        Speak(text);

        if (clip != null)
            return Mathf.Min(clip.length, maxWaitPerCue);

        return hasText ? textOnlyWait : 0f;
    }

    private static string DefaultText(CombatCue cue)
    {
        switch (cue)
        {
            case CombatCue.CombatStart:
                return "Combat started. Use up and down arrows to choose, Enter to confirm. " +
                       "Press H for status, R to repeat the option. " +
                       "During a round, press F to attack and J to defend when you hear the cue.";
            case CombatCue.YourTurn:         return "Your turn.";
            case CombatCue.RoundStart:       return "Round start.";
            case CombatCue.RoundEnd:         return "Round over.";
            case CombatCue.Victory:          return "Victory!";
            case CombatCue.Defeat:           return "You were defeated.";

            case CombatCue.MenuStartRound:   return "Start round.";
            case CombatCue.MenuUsePotion:    return "Use potion.";

            case CombatCue.PotionHeal:       return "Potion used. Health restored.";
            case CombatCue.PotionNone:       return "You have no potions.";
            case CombatCue.HealthFull:       return "Your health is already full.";
            case CombatCue.PotionBeep:       return "";

            case CombatCue.AttackHit:        return "Hit!";
            case CombatCue.AttackMiss:       return "Missed.";
            case CombatCue.DefendSuccess:    return "Blocked!";

            case CombatCue.LowHealthWarning: return "Warning. Low health.";
            case CombatCue.PlayerHealthy:    return "Your health is good.";
            case CombatCue.PlayerWounded:    return "You are wounded.";
            case CombatCue.PlayerCritical:   return "Your health is critical.";
            case CombatCue.EnemyHealthy:     return "The enemy is healthy.";
            case CombatCue.EnemyWounded:     return "The enemy is wounded.";
            case CombatCue.EnemyCritical:    return "The enemy is almost dead.";
            default:                         return "";
        }
    }
}
