using UnityEngine;

public class PlayerStats : ValueBase, IDamageable
{
    [Header("Audio Feedback")]
    [SerializeField] private AudioClip hurtAudio;
    [SerializeField] private AudioClip loseAudio;

    [Header("Potions")]
    [Tooltip("Potions the player starts with if none were saved yet (useful for testing combat).")]
    [SerializeField] private int startingPotions = 0;

    private int _potions = 0;
    public int Potions { get { return _potions; } }
    private float _attackDamage = 50f;
    public float AttackDamage { get { return _attackDamage; } }

    private void Start()
    {
        AddHP(maxValue);

        float saved = GameManager.Instance.SavedPlayerHealth;
        if (saved > 0)
        {
            currentValue = saved;
            OnValueChanged?.Invoke(0, currentValue, maxValue);
        }

        // Potions survive scene changes through the GameManager.
        int savedPotions = GameManager.Instance.SavedPotions;
        _potions = savedPotions >= 0 ? savedPotions : startingPotions;
        GameManager.Instance.SavedPotions = _potions;
    }

    // Reduce player hp
    public void Damage(float damageValue)
    {
        base.ReduceValue(damageValue);
        OnValueChanged?.Invoke(0, currentValue, maxValue);

        // Lethal hit plays the lose sound (in KillPlayer); otherwise play the hurt sound
        if (currentValue > 0)
            PlaySound(hurtAudio);

        VerifyLife();
    }

    private void PlaySound(AudioClip clip)
    {
        if (clip != null)
            AudioManager.Instance.PlaySound(clip);
    }

    // Check if player died
    private void VerifyLife()
    {
        if (currentValue <= 0)
        {
            KillPlayer();
        }
    }

    // Trigger player death 
    private void KillPlayer()
    {
        // Death logic
        PlaySound(loseAudio);
        //GameManager.Instance.DisplayDeathScreen();
    }

    public void AddHP(float value)
    {
        base.IncreaseValue(value);
        OnValueChanged?.Invoke(0, currentValue, maxValue);
    }

    public bool CanDamage()
    {
        return currentValue > 0;
    }
    public void AddPotions(int amount)
    {
        _potions = Mathf.Max(0, _potions + amount);

        if (GameManager.Instance != null)
            GameManager.Instance.SavedPotions = _potions;
    }
    public void AddDamage(float amount)
    {
        _attackDamage += amount;
    }
}