using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class ShopItem
{
    public string itemName;
    public int price = 50;
    [Tooltip("Optionnel — description courte affichée dans la boutique.")]
    public string description;
}

/// <summary>
/// Composant à attacher à un PNJ marchand. Expose un catalogue d'objets
/// achetables. La touche B (configurable) près du PNJ ouvre la boutique.
/// </summary>
public class Shop : MonoBehaviour
{
    [Tooltip("Nom affiché en titre de la boutique. Si vide, le nom du NPC est utilisé.")]
    public string shopName;
    public List<ShopItem> catalog = new List<ShopItem>();

    [Tooltip("Touche pour ouvrir la boutique quand le joueur est à portée.")]
    public KeyCode openKey = KeyCode.B;

    [Tooltip("Rayon du trigger de détection (mètres).")]
    public float triggerRadius = 3.5f;

    bool playerInRange;

    /// <summary>The player stands at the counter (inside the trigger): the keeper looks at them (<see cref="NPCAnimator"/>).</summary>
    public bool PlayerInRange => playerInRange;

    /// <summary>Something to sell (an empty Shop is still waiting for its AI catalogue).</summary>
    public bool HasCatalog => catalog != null && catalog.Count > 0;

    /// <summary>Closed for now by the game (the guided-start mentor during her lessons), whatever the catalogue.
    /// Single decision: <see cref="GuidedStartDirector.IsMentorShopLocked"/>.</summary>
    public bool IsLocked => GuidedStartDirector.IsMentorShopLocked(Npc);

    /// <summary>Open to the player: something to sell and not locked. What [B], the « Boutique » tab,
    /// the prompts and the AI (NPCData.hasShop) go by.</summary>
    public bool IsTrading => HasCatalog && !IsLocked;

    /// <summary>The NPC buys the traveller's goods (its shop, or its trade: <see cref="ShopBuyers"/>), even while
    /// its shelf is locked (BUG-20261217-221533).</summary>
    public bool Buys => ShopBuyers.Buys(this);

    /// <summary>[B] / the dialogue tab open something: the whole shop, else its « Vendre » tab alone.</summary>
    public bool CanOpen => IsTrading || Buys;

    NPC npc;
    NPC Npc => npc != null ? npc : (npc = GetComponent<NPC>());
    SphereCollider triggerCol;

    void Awake()
    {
        // Le NPC peut déjà avoir un Collider non-trigger (corps physique).
        // On ajoute notre propre trigger pour détecter le joueur sans
        // interférer avec la collision physique du NPC.
        triggerCol = gameObject.AddComponent<SphereCollider>();
        triggerCol.isTrigger = true;
        triggerCol.radius = triggerRadius;
    }

    void Update()
    {
        // Defenses cumulees pour eviter une ouverture parasite pendant un
        // dialogue (la frappe B fuyait vers Shop dans des fenetres de focus
        // transitoires apres Enter).
        bool isTyping = UIInputUtils.IsTypingInInputField();
        bool dialogueOpen = DialogueUI.Instance != null && DialogueUI.Instance.IsDialogueOpen();
        bool blockedByUI = UnifiedUIManager.Instance != null && UnifiedUIManager.Instance.IsBlockingGameplay();
        // Open, or closed by this very press: ShopUI handles the toggle (BUG-20261215-223825).
        if (ShopUI.OwnsEscape) return;

        // Boutique vide (catalogue pas encore genere ou intentionnellement
        // vide pour ce role) ou fermee (mentore du debut guide) -> pas d'interaction possible.
        if (playerInRange && GameInput.Down(GameAction.Shop, openKey) && !isTyping && !dialogueOpen && !blockedByUI && CanOpen)
        {
            if (ShopUI.Instance == null)
            {
                var go = new GameObject("ShopUI");
                go.AddComponent<ShopUI>();
            }
            ShopUI.Instance.OpenFor(this, sell: !IsTrading);
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.transform.root.CompareTag("Player"))
        {
            playerInRange = true;
            // L'affichage "[B] Boutique" est desormais fusionne dans
            // NPCNameDisplay (cf. NPC.ShowInteractionPrompt) — pas de
            // billboard separe pour eviter le chevauchement.
        }
    }

    void OnTriggerExit(Collider other)
    {
        if (other.transform.root.CompareTag("Player"))
        {
            playerInRange = false;
        }
    }

    public string GetShopName()
    {
        if (!string.IsNullOrWhiteSpace(shopName)) return shopName;
        var npc = GetComponent<NPC>();
        if (npc == null || string.IsNullOrEmpty(npc.npcName)) return "Boutique";
        // « Boutique d'Oriane », « Boutique de Lucas » (BUG-20261217-221720).
        bool elide = "AEIOUHÂÉÈÊÎÔÛaeiouhâéèêîôû".IndexOf(npc.npcName[0]) >= 0;
        return elide ? $"Boutique d'{npc.npcName}" : $"Boutique de {npc.npcName}";
    }
}
