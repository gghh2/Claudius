using System;
using UnityEngine;

/// <summary>
/// Porte-monnaie du joueur. Singleton persistant. Notifie les changements
/// via l'événement OnCreditsChanged pour que l'UI ou d'autres systèmes
/// s'y abonnent sans coupler.
/// </summary>
public class PlayerWallet : MonoBehaviour
{
    public static PlayerWallet Instance { get; private set; }

    [SerializeField] private int credits = 0;
    public int Credits => credits;

    /// <summary>Émis quand le solde change. Paramètre : nouveau solde.</summary>
    public event Action<int> OnCreditsChanged;

    /// <summary>True while OnCreditsChanged is raised by LoadCredits (lets the HUD skip its gain/loss feedback).</summary>
    public bool LastChangeWasLoad { get; private set; }

    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (transform.parent != null) transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
        }
    }

    /// <param name="notify">False: the caller shows the gain in its own toast (no « +N crédits » toast here).</param>
    public void AddCredits(int amount, bool notify = true)
    {
        if (amount <= 0) return;
        credits += amount;
        LastChangeWasLoad = false;
        OnCreditsChanged?.Invoke(credits);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[Wallet] +{amount} crédits (total: {credits})");

        if (notify && NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess($"+{amount} crédits");
    }

    public bool SpendCredits(int amount)
    {
        if (amount <= 0) return true;
        if (credits < amount) return false;

        credits -= amount;
        LastChangeWasLoad = false;
        OnCreditsChanged?.Invoke(credits);

        if (GlobalDebugManager.IsDebugEnabled(DebugSystem.Quest))
            Debug.Log($"[Wallet] -{amount} crédits (total: {credits})");

        return true;
    }

    /// <summary>Charge un solde depuis une sauvegarde. N'émet pas de toast.</summary>
    public void LoadCredits(int amount)
    {
        credits = Mathf.Max(0, amount);
        LastChangeWasLoad = true;
        OnCreditsChanged?.Invoke(credits);
        LastChangeWasLoad = false;
    }
}
