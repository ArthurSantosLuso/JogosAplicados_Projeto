using UnityEngine;

/// <summary>
/// Enemy audio cues for the turn-based combat.
/// The enemy no longer acts on its own timer: TurnBasedCombatManager decides when it attacks
/// or leaves an opening, and calls these methods to play the matching warning sound.
/// </summary>
public class EnemyCombatController : MonoBehaviour
{
    [SerializeField]
    private AudioClip breakPostureAudio;
    [SerializeField]
    private AudioClip attackAudio;

    /// <summary>Warning sound: the enemy is attacking, the player must defend.</summary>
    public void PlayAttackCue()
    {
        Debug.Log("Enemy is attacking! defend!!!!");
        PlaySound(attackAudio);
    }

    /// <summary>Warning sound: the enemy left an opening, the player must attack.</summary>
    public void PlayBreakPostureCue()
    {
        Debug.Log("Enemy broke posture! Attack it!!!!");
        PlaySound(breakPostureAudio);
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip != null)
            AudioManager.Instance.PlaySound(clip);
    }
}