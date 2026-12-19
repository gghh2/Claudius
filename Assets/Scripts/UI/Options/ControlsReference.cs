using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Single source of truth for the « Contrôles » page of the options screen:
/// one line per action, label and key together. Built from the bindings
/// actually read in code (Input.GetKey* / GetAxis / KeyCode, AZERTY axes of
/// ProjectSettings/InputManager.asset). Display only: no rebinding yet.
///
/// When a feature adds a key, add its line here. Upcoming: weapons (dégainer,
/// tirer, recharger...).
/// </summary>
public static class ControlsReference
{
    public enum Category { Deplacement, Camera, Interaction, Interface, Outils, Manette, ManetteMenus, Debogage }

    public struct Binding
    {
        public Category category;
        public string action;
        public string keys;
        public Binding(Category category, string action, string keys)
        {
            this.category = category;
            this.action = action;
            this.keys = keys;
        }
    }

    public static string Title(Category c)
    {
        switch (c)
        {
            case Category.Deplacement: return "Déplacement";
            case Category.Camera: return "Caméra";
            case Category.Interaction: return "Interaction";
            case Category.Interface: return "Interface";
            case Category.Outils: return "Outils";
            case Category.Manette: return "Manette Xbox : en jeu";
            case Category.ManetteMenus: return "Manette Xbox : menus et combinaisons (Back maintenu)";
            default: return "Débogage";
        }
    }

    static Binding B(Category c, string action, string keys) => new Binding(c, action, keys);
    static string K(params KeyCode[] codes)
    {
        var parts = new string[codes.Length];
        for (int i = 0; i < codes.Length; i++) parts[i] = KeyName(codes[i]);
        return string.Join(" / ", parts);
    }

    /// <summary>Every binding, in display order (category, then line).</summary>
    public static readonly IReadOnlyList<Binding> All = new List<Binding>
    {
        // Player: PlayerControllerCC, StealthMode, SwimmingController (via PlayerControllerCC)
        B(Category.Deplacement, "Avancer / reculer / gauche / droite", "Z Q S D  ou  Flèches"),
        B(Category.Deplacement, "Sprinter (maintenir, consomme l'endurance)", K(KeyCode.LeftShift)),
        B(Category.Deplacement, "Marcher / courir (bascule ; course par défaut)", K(KeyCode.W)),
        B(Category.Deplacement, "Sauter", K(KeyCode.Space)),
        B(Category.Deplacement, "Discrétion (accroupi)", K(KeyCode.C)),
        B(Category.Deplacement, "Nager : battement vers le haut", K(KeyCode.Space)),
        B(Category.Deplacement, "Nager vite (maintenir)", K(KeyCode.LeftShift)),
        B(Category.Deplacement, "Bête de bât : monter / descendre", K(KeyCode.E)),
        B(Category.Deplacement, "Bête de bât : mener / renvoyer à l'enclos (maintenir)", K(KeyCode.E)),
        B(Category.Deplacement, "En selle : trot (maintenir, fatigue la bête)", K(KeyCode.LeftShift)),

        // CameraFollow (+ FOV in the options)
        B(Category.Camera, "Tourner la caméra", "Souris"),
        B(Category.Camera, "Zoom", "Molette"),
        B(Category.Camera, "Réinitialiser le zoom", K(KeyCode.R)),
        B(Category.Camera, "Vue subjective / 3e personne", K(KeyCode.V)),
        B(Category.Camera, "Champ de vision", "Options > Affichage"),

        // NPC, QuestObject, LoreNote, Shop, PlayerTorch, Binoculars, FaunaScanner, DialogueUI
        B(Category.Interaction, "Parler / ramasser / lire", K(KeyCode.E)),
        B(Category.Interaction, "Ouvrir la boutique (près d'un marchand)", K(KeyCode.B)),
        B(Category.Interaction, "Lampe torche", K(KeyCode.T)),
        B(Category.Interaction, "Boire au bord de l'eau / remplir la gourde (maintenir)", K(KeyCode.E)),
        B(Category.Interaction, "Recueillir la pluie dans la gourde (sous la pluie, maintenir)", K(KeyCode.E)),
        B(Category.Interaction, "Boire à la gourde", K(KeyCode.X)),
        // PlayerWeapon, HuntInteraction (SPEC_survie P3)
        B(Category.Interaction, "En main : couteau / lance / arc / canne à pêche (même touche : ranger ; pendant le geste : annuler)", "1 / 2 / 3 / 4"),
        // PlayerBorrowedTool (outils posés dans le monde)
        B(Category.Interaction, "Prendre un outil posé (balai, fourche, hache sur un billot…) / le reposer à sa place ou au sol", K(KeyCode.E)),
        B(Category.Interaction, "Outil emprunté : balayer, ratisser le foin, faucher, gratter une peau (au séchoir)", "Maintenir le clic gauche"),
        B(Category.Interaction, "Attaquer / tirer (visée au centre de l'écran)", "Clic gauche"),
        B(Category.Interaction, "Arc : bander puis tirer ; lance : lancer", "Maintenir puis relâcher le clic gauche"),
        B(Category.Interaction, "Ramasser une flèche / la lance", K(KeyCode.E)),
        B(Category.Interaction, "Dépecer une carcasse / griller la viande au feu (maintenir)", K(KeyCode.E)),
        // FaunaObservationTracker, Binoculars (same key: the binoculars zoom while observing)
        B(Category.Interaction, "Observer la faune (maintenir ; avec les jumelles : vue rapprochée)", K(KeyCode.O)),
        B(Category.Interaction, "Identifier la créature visée (carnet du naturaliste)", K(KeyCode.N)),
        B(Category.Interaction, "Dialogue : envoyer", K(KeyCode.Return)),
        B(Category.Interaction, "Dialogue : compléter la suggestion", K(KeyCode.Tab)),
        B(Category.Interaction, "Dialogue : accepter / refuser une mission (hors saisie)", K(KeyCode.A) + " / " + K(KeyCode.R)),
        B(Category.Interaction, "Dialogue : rendre une mission, remettre les objets, livrer", K(KeyCode.A)),

        // WorldMapUI, UnifiedUIManager, FaunaNotebookUI, PauseMenuUI
        B(Category.Interface, "Carte", K(KeyCode.M)),
        B(Category.Interface, "Carte : recentrer / déplacer / zoom", "Espace / Clic gauche + glisser / Molette"),
        B(Category.Interface, "Inventaire", K(KeyCode.I)),
        B(Category.Interface, "Paniers de sa bête de bât (inventaire près d'elle, onglet « Bête »)", K(KeyCode.I)),
        B(Category.Interface, "Journal de missions", K(KeyCode.J)),
        B(Category.Interface, "Journal d'aventure", K(KeyCode.L)),
        B(Category.Interface, "Carnet du naturaliste", K(KeyCode.K)),
        B(Category.Interface, "Fabriquer", K(KeyCode.P)),
        B(Category.Interface, "Passer le temps : attendre / dormir", K(KeyCode.H)),
        B(Category.Interface, "Passer le temps : durée / valider", "Flèches gauche droite, molette / " + K(KeyCode.Return)),
        B(Category.Interface, "Carnet du naturaliste : tourner les pages", "Flèche gauche / droite"),
        B(Category.Interface, "Pause / fermer un panneau", K(KeyCode.Escape)),
        B(Category.Interface, "Pause : reprendre / options / quitter", "C / O / Q"),

        // SaveGameManager, BugReporter
        B(Category.Outils, "Sauvegarde rapide", K(KeyCode.F5)),
        B(Category.Outils, "Chargement rapide", K(KeyCode.F9)),
        B(Category.Outils, "Signaler un bug", K(KeyCode.F7)),

        // Xbox pad (GameInput; axes from Tools/Claudius/Input/Manette - installer les axes)
        B(Category.Manette, "Se déplacer", "Stick gauche"),
        B(Category.Manette, "Sprinter (jusqu'à l'arrêt du stick)", "Clic stick gauche"),
        B(Category.Manette, "Tourner la vue", "Stick droit"),
        B(Category.Manette, "S'accroupir (discrétion)", "Clic stick droit"),
        B(Category.Manette, "Vue subjective / 3e personne", "Clic stick droit maintenu"),
        B(Category.Manette, "Sauter / nager vers le haut", "A"),
        B(Category.Manette, "Action : parler, ramasser, dépecer, boire (maintenir si besoin)", "B"),
        B(Category.Manette, "Boire à la gourde", "X"),
        B(Category.Manette, "Lampe torche", "Y (appui bref)"),
        B(Category.Manette, "Observer la faune (jumelles)", "Y maintenu"),
        B(Category.Manette, "Frapper / tirer (maintenir puis relâcher : bander l'arc, lancer la lance)", "RT"),
        B(Category.Manette, "Viser (stick droit plus fin)", "LT maintenu"),
        B(Category.Manette, "Arme précédente / suivante (zoom caméra si le zoom est libre)", "LB / RB"),
        B(Category.Manette, "Carte", "Start"),
        B(Category.Manette, "Pause", "Back (appui bref)"),
        B(Category.Manette, "Inventaire / Fabriquer / Missions / Carnet", "Croix haut / droite / bas / gauche"),
        B(Category.ManetteMenus, "Choisir / valider", "Stick gauche / A"),
        B(Category.ManetteMenus, "Retour / fermer le panneau", "B ou Back"),
        B(Category.ManetteMenus, "Onglet précédent / suivant", "LB / RB"),
        B(Category.ManetteMenus, "Faire défiler", "Stick droit"),
        B(Category.ManetteMenus, "Carnet : page ; temps : heures ; carte : zoom", "LT / RT"),
        B(Category.ManetteMenus, "Carte : déplacer / recentrer", "Stick gauche / X"),
        B(Category.ManetteMenus, "Dialogue : réponse toute faite / envoyer", "Croix haut bas / A"),
        B(Category.ManetteMenus, "Dialogue : accepter (ou remettre) / refuser une mission", "Y / X"),
        B(Category.ManetteMenus, "Passer le temps", "Back + A"),
        B(Category.ManetteMenus, "Boutique (près d'un marchand)", "Back + B"),
        B(Category.ManetteMenus, "Marcher / courir", "Back + X"),
        B(Category.ManetteMenus, "Signaler un bug", "Back + Y"),
        B(Category.ManetteMenus, "Journal d'aventure", "Back + LB"),
        B(Category.ManetteMenus, "Identifier la créature visée", "Back + RB"),
        B(Category.ManetteMenus, "Sauvegarde rapide", "Back + Start"),

        // Debug only (shown when the master debug mode is on)
        B(Category.Debogage, "Console de développement", K(KeyCode.BackQuote) + " / " + K(KeyCode.F11)),
        B(Category.Debogage, "Mode débogage général (si déjà actif)", K(KeyCode.F12)),
        B(Category.Debogage, "Joueur : action de test", K(KeyCode.F1)),
        B(Category.Debogage, "Compagnon : action de test", K(KeyCode.F8)),
        B(Category.Debogage, "Relevé d'éclairage", K(KeyCode.F10)),
        B(Category.Debogage, "PNJ : humeur, activité et besoins (superposition)", K(KeyCode.Tab)),
        B(Category.Debogage, "Écosystème : page suivante / précédente", "Ctrl + Page préc. / Page suiv."),
    };

    /// <summary>Readable French key name.</summary>
    public static string KeyName(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.LeftShift: return "Maj gauche";
            case KeyCode.RightShift: return "Maj droite";
            case KeyCode.LeftControl: return "Ctrl gauche";
            case KeyCode.RightControl: return "Ctrl droit";
            case KeyCode.LeftAlt: return "Alt";
            case KeyCode.Space: return "Espace";
            case KeyCode.Return: return "Entrée";
            case KeyCode.KeypadEnter: return "Entrée (pavé)";
            case KeyCode.Escape: return "Échap";
            case KeyCode.Tab: return "Tab";
            case KeyCode.BackQuote: return "²";
            case KeyCode.PageUp: return "Page préc.";
            case KeyCode.PageDown: return "Page suiv.";
            case KeyCode.LeftArrow: return "Flèche gauche";
            case KeyCode.RightArrow: return "Flèche droite";
            case KeyCode.UpArrow: return "Flèche haut";
            case KeyCode.DownArrow: return "Flèche bas";
            case KeyCode.Mouse0: return "Clic gauche";
            case KeyCode.Mouse1: return "Clic droit";
            case KeyCode.Mouse2: return "Clic molette";
            default: return key.ToString();
        }
    }
}
