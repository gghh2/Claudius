# ADR 0009 — Dialogue IA en multi : l'hôte seul appelle l'IA, un joueur par PNJ

**Date :** 2026-12-18 · **Statut :** accepté (lot mp_dialogue)

## Contexte
ETUDE_MULTIJOUEUR §3.5, §4.5, §7.8, §7.9 ; règle CLAUDE.md « seul l'hôte appelle IAIProvider ».

## Décision
- Seul l'hôte appelle l'IA. Tout appel IA d'un client passe par l'hôte (`NetAIRelay`), pas seulement le dialogue.
- Le client envoie ses répliques et les lignes de son personnage (sac, notes, apparence, lieu d'où il vient,
  revente) ; l'hôte construit le prompt, fait le chat puis l'analyse (B2) et renvoie réplique, missions, boutique.
- Un joueur par PNJ : verrou tenu par l'hôte (joueur de l'hôte compris), libéré à la fermeture, à la
  déconnexion, après 180 s sans réplique, ou à l'ouverture d'un autre PNJ. Le second joueur attend (« X parle
  déjà avec Y ») avec nouvel essai automatique.
- Mémoire indexée par PNJ, chez l'hôte (côté monde), chaque réplique marquée de son interlocuteur.
- Les actions du PNJ (suivre, donner, vendre…) s'exécutent chez le client tant que le monde n'est pas partagé.

## Conséquences
- Aucune clé IA chez les clients ; toute la charge IA est sur l'hôte.
- Identité d'un PNJ = son nom : fiable seulement avec une population partagée (étape 3).
- Passer les actions chez l'hôte quand le personnage du client y sera stocké.
