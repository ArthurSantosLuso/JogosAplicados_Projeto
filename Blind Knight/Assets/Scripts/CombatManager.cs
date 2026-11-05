using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class CombatManager : MonoBehaviour
{

    #region Singleton stuff
    private static CombatManager _instance;

    public static CombatManager Instance
    {
        get
        {
            if (_instance == null)
                FindFirstObjectByType<CombatManager>().Init();

            return _instance;
        }
    }
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        FindReferences();
    }
    private void FindReferences()
    {
        if (uiHandler == null)
            uiHandler = FindFirstObjectByType<UIHandler>();

        if (player == null)
            player = FindFirstObjectByType<GameObject>();

        if (enemy == null)
            enemy = FindFirstObjectByType<GameObject>();
    }

    void Awake()
    {
        if (_instance == null)
            Init();
        else if (_instance != this)
            Destroy(gameObject);
    }

    private void Init()
    {
        _instance = this;
    }
    #endregion

    [SerializeField]
    private UIHandler uiHandler;

    [SerializeField]
    private GameObject player;

    [SerializeField]
    private GameObject enemy;

    public GameObject CurrentEnemy { get { return enemy; } }

    public GameObject Player { get { return player; } }

    public float SavedPlayerHealth { get; set; }
    public Vector3 SavedPlayerPosition { get; set; }
    public List<string> ClearedEventsIds { get; set; } = new();

    private PlayerStats playerStats;

    private void Start()
    {
        playerStats = player.GetComponent<PlayerStats>();
        if (uiHandler != null)
        {
            player.GetComponent<PlayerStats>().OnValueChanged += uiHandler.SetBarValue;
            enemy.GetComponent<EnemyHealth>().OnValueChangedEnemy += uiHandler.SetCurrentEnemyHealthBar;
        }
    }

    public void DisplayDeathScreen()
    {
        uiHandler.ShowDeathScreen();
    }

    private void RestartScene()
    {
        SceneManager.LoadScene(0);
    }

    [Header("Win Feedback")]
    [Tooltip("Seconds to wait before leaving the combat scene so the win sound can finish.")]
    [SerializeField] private float returnToMapDelay = 2f;

    private bool returningToMap;

    public void ReturnToMap()
    {
        if (returningToMap)
            return;

        returningToMap = true;
        GameManager.Instance.SavedPlayerHealth = playerStats.CurrentValue;
        StartCoroutine(ReturnToMapRoutine());
    }

    private IEnumerator ReturnToMapRoutine()
    {
        yield return new WaitForSeconds(returnToMapDelay);
        SceneManager.LoadScene(0);
    }
}