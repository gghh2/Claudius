# SPEC : survie, besoins, chasse réelle, passer le temps

> Agent de conception « Survie & temps », 2026-12-13. **Arbitrages de l'utilisateur intégrés** (§6),
> y compris le retrait du sci-fi (plus de navette, pas d'arme à énergie). ADR : `adr_draft.md` (0001).
> Rien n'est implémenté.

## 0. Constat (état réel du code, à lire d'abord)

| Sujet | Ce qui existe déjà | Ce qui manque |
|---|---|---|
| Temps | `GameClock` : 1 min de jeu par s réelle (1 h de jeu = 1 min réelle, 1 jour = 24 min), `totalMinutes` sauvé, `OnMinuteChanged`. `DayNightCycle` lit `HourOfDay` à chaque frame (supporte un saut). `WorldDaylight.Night` = source de la nuit | Aucune API de saut. Plusieurs systèmes intègrent le temps **à la frame** (`EcosystemManager.DeltaDays` = `Time.deltaTime × minutesPerRealSecond`), d'autres comptent en **secondes réelles** (`NPCRoutine` : durées en `Time.time`, empreintes ~5 min réelles, fondus de `Campfire`) |
| Faune | **Déjà mortelle entre animaux** : `CreatureLife` (faim, `Record.health` 0..1, `toughness`, `TakeBite`, `Die`), `Carcass` (viande, pourrissement), `EcosystemModel` (naissances, Holling, recolonisation, refuges `preyRefugePerTerritory`), LOD vivant / abstrait (170 / 230 m), sauvegarde | Aucun dégât venant d'un humain (joueur, PNJ), pas de cause « Hunted », pas de dépeçage ni de butin, pas de réaction « on m'a tiré dessus ». La note « faune décorative » de STATE.md est périmée |
| Joueur | Stamina (`PlayerControllerCC`), mode furtif C (`StealthMode`), empreintes, carnet K, `PlayerRespawn` (morsure = téléportation au départ), `PlayerSaveData.health` (champ figé à 100, jamais lu) | PV, faim, soif, fatigue, arme, mort |
| PNJ | `NPCRoutine` (travail, marché, visites, nuit) ; brouillons **nuit** (`NPCRoutine.Night.cs` : `Sheltered`, lanternes, hameau allumé) et **maisons** (`NPCHome.Claim/Door`, `NPCHamlet.GatheringPoint/Campfire/SetLit`). `NPCHuntTarget` : une morsure ne fait rien | Besoins, repas, points d'eau, rôle chasseur (`NPCWorkplaces` ne reconnaît pas « chasseur »), garde-manger |
| Éco / UI | Boutiques IA (achat seulement), `EquipmentCatalog`, inventaire à items `snake_case`, `NotificationManager`, `ScreenFader`, `StaminaUI`, `UnifiedUIManager.RegisterRuntimePanel` | Revente à un marchand, panneau Attendre, HUD des jauges |
| Touches | Prises : E, F, B, C, G, I, J, K, L, M, N, T, V, R, Q, F7… | **H** libre (Attendre / Dormir), **clic gauche** libre en jeu (arme) |

Principe directeur : **brancher, pas dupliquer**. La faune garde son modèle (`AnimalRecord.health`),
la nuit garde `NPCRoutine.Night` + `NPCHome` / `NPCHamlet`, le temps garde `GameClock`.

## 1. Architecture

### 1.1 Temps : saut hybride (P1)

```
TimeSkipPanel (UI, touche H) ──Begin(request)──▶ TimeSkipDirector
   1. CanSkip ? (danger, eau, dialogue, jauge critique)
   2. Time-lapse 3-5 s : GameClock en mode Skipping, heure visuelle interpolée,
      Time.timeScale = lapseTimeScale (5 par défaut, plafond 10), entrées joueur coupées
   3. Fondu noir court (0,3 s) ─▶ GameClock.CommitSkip(toMinutes)
   4. Rattrapage ordonné : ITimeSkipListener.OnTimeSkipped(skip), par Order croissant
   5. Fondu retour, timeScale 1, toast de bilan
```

Règle clé (leçon de Kingdoms) : **aucune simulation n'avance pendant le time-lapse**. Le lapse
est purement visuel (ciel, soleil, ombres) ; `timeScale` reste à 1 et PNJ et faune sont figés pendant le défilement (révisé 2026-12-14 : plus de ×5). Toute la simulation reçoit le temps
écoulé **en un bloc** à la fin, chacun par son chemin de rattrapage. Pas d'accélération continue
de la physique ni du métabolisme, donc pas de raptor affamé ×7200 ni de PNJ qui traverse un mur.

```csharp
public enum TimeSkipKind { Wait, Sleep, Debug }

public readonly struct TimeSkip
{
    public readonly float FromMinutes, ToMinutes;   // GameClock.TotalMinutes
    public readonly TimeSkipKind Kind;
    public readonly SleepQuality Quality;           // None si Wait
    public float Hours => (ToMinutes - FromMinutes) / 60f;
}

public interface ITimeSkipListener
{
    int SkipOrder { get; }                 // 100 écosystème, 200 PNJ, 300 joueur, 400 visuels
    void OnTimeSkipped(in TimeSkip skip);
}

// Ajouts à GameClock (le reste inchangé)
public bool IsSkipping { get; }
public float SimulationDeltaMinutes { get; }      // minutes de jeu de la frame ; 0 en pause ET pendant un lapse
public static void Register(ITimeSkipListener l); public static void Unregister(ITimeSkipListener l);
internal void BeginSkip(); internal void SetVisualMinutes(float m); internal void CommitSkip(float to, TimeSkipKind k, SleepQuality q);

public class TimeSkipDirector : MonoBehaviour     // auto-créé dans Game, comme EcosystemManager
{
    public static TimeSkipDirector Instance { get; }
    public bool IsRunning { get; }
    public bool CanSkip(TimeSkipKind kind, out string reason);   // texte FR pour le panneau
    public float HoursUntil(float targetHour);                    // « jusqu'à l'aube » = lever (DayNightCycle.sunriseHour)
    public void Begin(TimeSkipKind kind, float hours);            // 1..24 h
    public void Cancel();                                         // Échap : on s'arrête à l'heure atteinte
    public event Action<TimeSkip> Completed;
}
```

- `HourOfDay` suit l'heure visuelle pendant le lapse (le ciel bouge), mais `SimulationDeltaMinutes = 0`.
- `EcosystemManager.DeltaDays` doit dériver de `GameClock.SimulationDeltaMinutes` (DRY, et gèle le
  métabolisme pendant le lapse) au lieu de recalculer `Time.deltaTime × minutesPerRealSecond`.
- Refus (`CanSkip`) : prédateur qui chasse le joueur ou à < 60 m, joueur dans l'eau,
  en dialogue / panneau bloquant, mort, ou déjà en lapse. Sauvegarde interdite pendant le lapse.
- Le lapse dure `3 s + 0,1 s × heures` (plafond 5 s), courbe ease-in-out.
- « Jusqu'à l'aube » = prochain `sunriseHour` (6 h) ; « jusqu'au soir » = prochain `sunsetHour` (18 h).

Rattrapage par système (au commit, dans cet ordre) :

| Order | Système | Rattrapage |
|---|---|---|
| 100 | `EcosystemManager` | Despawn de **tous** les vivants (retour aux records), `model.Step` en sous-pas de 0,05 jour, carcasses : `daysLeft -= jours` (supprimées si ≤ 0), `FootprintPool.ClearAll()`, puis `UpdateLod()` immédiat (respawn autour du joueur selon l'état à l'heure d'arrivée : actifs / au repos, nocturnes) |
| 150 | `HamletLarder` (P4) | Production de base du hameau sur la durée |
| 200 | `NPCRoutine` + `NPCNeeds` | `SnapToSchedule(hour)` : chaque PNJ est **téléporté** où sa routine le mettrait (nuit : `EnterShelter` chez lui, ou cercle du feu, ou point de domicile ; jour : poste de travail, marché, domicile). Agenda retiré si le jour change. Besoins intégrés selon l'horaire (§3.3). Chasses en cours résolues de façon abstraite (P5) |
| 210 | `TravellingMerchant` | En route : placé à l'étape atteinte au prorata (ou à destination) |
| 300 | `PlayerVitals` (P2) | Intégration des jauges (taux réduits en sommeil), dégâts, PV |
| 400 | Visuels | `Campfire` / `NightLight` / `MorningMist` / lucioles / ambiance sonore : `SnapNow()` (pas de fondu de 4 s après le saut) |

### 1.2 Besoins partagés joueur / PNJ (P2, P4)

Une seule mathématique, deux profils (DRY) :

```csharp
[Serializable] public struct NeedsState { public float satiety, hydration, energy; } // 0..100, 100 = bien
public enum NeedKind { Satiety, Hydration, Energy }
public enum NeedsActivity { Awake, Exerting, Sleeping }

[CreateAssetMenu] public class NeedsProfile : ScriptableObject   // Resources/Survival/PlayerNeeds, NPCNeeds
{
    public float satietyHoursToEmpty, hydrationHoursToEmpty, energyAwakeHoursToEmpty;
    public float sleepRecoveryHours;          // 0 -> 100 d'énergie
    public float sleepDrainFactor;            // faim et soif pendant le sommeil
    public float exertDrainFactor;            // sprint, nage
    public float lowThreshold, criticalThreshold;   // 50 / 25 (et 0 = vide)
}

public static class NeedsModel   // pur, sans Unity scène : testable en edit mode
{
    public static NeedsState Integrate(NeedsState s, NeedsProfile p, float hours, NeedsActivity a, float sleepQuality);
    public static float HoursUntil(NeedsState s, NeedsProfile p, NeedKind k, float level, NeedsActivity a);
    public static NeedLevel Level(float value, NeedsProfile p);    // Ok, Low, Critical, Empty
}
```

Le temps vient **toujours** de `GameClock.SimulationDeltaMinutes` (en jeu) ou de `TimeSkip.Hours`
(au saut). Mise à jour des PNJ sur `OnMinuteChanged` (1 fois par minute de jeu, pas à la frame).

### 1.3 Joueur (P2)

```csharp
public class PlayerVitals : MonoBehaviour, ITimeSkipListener   // ajouté par PlayerControllerCC, comme PlayerHuntTarget
{
    public static PlayerVitals Instance { get; }
    public float Health { get; }  public float MaxHealth => 100f;
    public NeedsState Needs { get; }
    public bool IsDead { get; }
    public event Action Changed;                       // HUD
    public event Action<NeedKind, NeedLevel> LevelCrossed;   // toasts
    public event Action<DamageCause> Died;
    public void TakeDamage(float amount, DamageCause cause, Vector3? from = null);
    public void Heal(float amount);
    public bool Consume(string itemId);                // lit ConsumableCatalog, retire de l'inventaire
    public void Drink(float hydration);
    public float PredictSafeHours(float hours, TimeSkipKind kind, SleepQuality q, out NeedKind limiting);
    public PlayerVitalsSaveData GetSaveData(); public void LoadSaveData(PlayerVitalsSaveData d);
}
public enum DamageCause { Hunger, Thirst, Exhaustion, CreatureBite, Fall, Drowning, Other }
public enum SleepQuality { None, Outdoors, Campfire, Camp, Shelter }
// Outdoors : à même le sol ; Campfire : près d'un feu (hameau ou feu du joueur) ;
// Camp : tente + sac de couchage montés par le joueur ; Shelter : lit d'une maison (NPCHome libre louée, auberge)
```

- `PlayerHuntTarget.OnBitten` appelle `PlayerVitals.TakeDamage(biteDamage espèce)` au lieu de
  `PlayerRespawn.TryCatchPlayer`. `PlayerRespawn` devient le service « mort → réapparition »
  (fondu, téléportation, invulnérabilité : on garde son code).
- `PlayerControllerCC` lit des multiplicateurs exposés par `PlayerVitals` (`MaxStaminaFactor`,
  `StaminaRegenFactor`, `SpeedFactor`, `CanSprint`) : pas de logique de survie dans le contrôleur.
- **Consommables** : `ConsumableCatalog` statique, même forme que `EquipmentCatalog` (id `snake_case`,
  nom FR, effets, prix, `cookedId`, mots-clés de rôles vendeurs). La gourde est un **équipement**
  (`EquipmentCatalog`, charges sauvées dans `EquipmentSaveData`).
- **Boire** : `WaterDrinkInteraction` sur le joueur. Pieds dans l'eau ou rive à < 1,5 m
  (`WaterLevel.Covers` + `DepthAt`) : invite « Boire (E) », +25 par gorgée de 1,5 s, maintien = jusqu'à 100.
  « Remplir la gourde (E maintenu) » si gourde non pleine. Aussi aux `WaterSource` (puits).
- **Manger** : bouton « Consommer » dans `InventoryUI` pour les consommables.
- **Cuire** (P3) : `Campfire` reçoit une interaction « Cuire (E) » : 1 portion crue → grillée en 4 s.

### 1.4 Faune mortelle par les humains (P3)

```csharp
public enum DamageSourceKind { Creature, Player, NPCHunter }
public struct DamageInfo { public float amount; public DamageSourceKind source; public HuntTarget attacker; public Vector3 point; }

// CreatureLife
public bool TakeDamage(in DamageInfo hit);   // Record.health -= amount / toughness_effective ; true si tué
// TakeBite devient un cas de TakeDamage (DRY)
// EcosystemDeathCause : + Hunted   (ajouté en fin d'enum : sérialisé par index)
// EcosystemManager.SpeciesStats : + Hunted

// CreatureBrain
public void OnAttacked(HuntTarget attacker);   // herbivore : fuite + alarme de harde ;
                                               // raptor / ours / T-rex : charge l'attaquant (meute entière pour les raptors)

// Carcass
public bool KilledByHuman { get; }  public bool Butchered { get; }
public ButcherYield Butcher();       // E « Dépecer » : 3 s, items viande + trophée, puis la carcasse reste pour les charognards
```

- Armes du joueur : voir §1.9 (fusil, arc, lance, couteau). Le coup de fusil = `FaunaAlarm.Raise(position, 300 m)` (fuite de la faune) ; le son du coup porte à **500 m au moins** (audible par le joueur quand un PNJ tire) ;
  arc, lance et couteau sont silencieux (synergie avec le mode furtif).
- Cohérence LOD : un tir ne peut toucher qu'un animal **vivant** ; les animaux abstraits ne sont
  chassables que par la simulation PNJ (§1.6).
- Carnet de faune : entrée « abattu » (comportement observé), `FaunaNotebook` inchangé sinon.
- Renouvellement : **rien à créer**, `EcosystemModel` gère naissances, dispersion, recolonisation et
  refuges. On ajoute seulement des quotas de chasse humaine (§2.4).

### 1.5 Besoins des PNJ et routine (P4)

```csharp
public class NPCNeeds : MonoBehaviour, ITimeSkipListener   // ajouté par NPC s'il manque
{
    public NeedsState State { get; }
    public NeedLevel Hunger, Thirst, Fatigue;   // dérivés
    public bool IsWounded { get; }              // chasse ratée (P5)
    public void Eat(float portions); public void Drink();
    public string DescribeForPrompt();          // null si rien de notable
}

public class HamletLarder        // un par NPCHamlet (clé zoneId), données pures + save
{
    public float Portions { get; } public float Capacity { get; }
    public bool TryTake(float portions); public void Add(float portions, string source);
}

public class WaterSource : MonoBehaviour   // puits, fontaine, point de rive ; registre statique All
{
    public enum Kind { Well, Fountain, Shore }
    public Vector3 DrinkPoint { get; }
    public static WaterSource Nearest(Vector3 from, float maxDistance);
}
```

Branchement sur la routine (pas de nouvelle machine à états, de nouvelles **courses**) :

- `NPCRoutine.Errand` reçoit `Meal`, `Drink`, `Hunt` (ajout en fin d'enum).
- `Wanted()` consulte `NPCNeeds` **avant** l'agenda : soif critique > faim critique > fatigue
  critique > agenda > besoins « bas » aux heures de repas.
- **Manger** : petit-déjeuner à la sortie de `Sheltered` (pris au garde-manger, sans trajet) ;
  déjeuner au marché si prévu, sinon sur le lieu de travail (portion emportée) ; **souper au feu**
  du hameau : `StartNight()` envoie d'abord au `GatheringPoint` (si faim < 50 et garde-manger non vide),
  repas 30-60 s réelles, puis la maison (`myHome.Door`). Un PNJ sans maison mange déjà au feu.
- **Boire** : course vers `WaterSource.Nearest` (≤ 200 m, au sec via `NPCTravel`) quand
  hydratation < 50, au plus une fois par demi-journée ; à défaut d'eau proche, boit au feu le soir.
- **Dormir** : la nuit = `Sheltered` ou `Rest` du brouillon nuit (énergie récupérée, qualité
  Shelter ou Campfire). Fatigue critique le jour : sieste (`Rest` sur place) 1 h de jeu.
- Faim nulle : le PNJ ne meurt pas (porte quêtes et boutiques), il est « affaibli » (marche ×0,85,
  reste chez lui l'après-midi) et le dit en dialogue.

### 1.6 Chasse des PNJ (P5)

```csharp
public class NPCHunter : MonoBehaviour   // ajouté aux PNJ dont le rôle contient chasseu|trappeu|pisteu|traqueu
public class HuntPartyPlanner           // statique, un appel par hameau et par aube
{
    public static HuntParty TryForm(NPCHamlet h, HamletLarder larder);   // null si pas besoin / pas assez de chasseurs
}
public class HuntParty { public List<NPCHunter> Members; public EcosystemTerritory Target; public HuntPhase Phase; }
public enum HuntPhase { Gather, Travel, Stalk, Engage, Butcher, Return, Done }

// EcosystemModel
public HumanHuntResult ResolveHumanHunt(EcosystemTerritory t, int hunters, float hours);  // kills, meat, wounded
```

- Formation à l'aube (5 h-6 h) au feu du hameau si garde-manger < 60 %. Cible choisie selon le besoin
  et le danger (§2.4). Groupe requis : lapins 1-2, raptors ≥ 3, ours ≥ 3.
- **Chasse vivante si et seulement si la proie est vivante** (même LOD que l'écosystème) : la
  meute de PNJ approche à pas lents, tire à 25-35 m (`CreatureLife.TakeDamage`, source NPCHunter),
  la proie fuit, une meute de raptors ou un ours contre-attaque (`OnAttacked`) ; un chasseur mordu
  devient `IsWounded` et se replie (immortel). Deux blessés : repli de la troupe.
- **Sinon simulée** : arrivée sur un territoire abstrait → `ResolveHumanHunt` (probabilités §2.4),
  durée 2-4 h sur place, retour avec la viande. Les morts sont des `model.Kill(..., Hunted)`.
- Retour : viande versée au garde-manger, trophées « au marché » (prix d'achat au joueur baissés).
- Saut de temps : une troupe en route est résolue de façon abstraite et replacée au hameau ou chez elle.
- Le joueur peut se joindre : rester < 40 m de la troupe pendant l'engagement = part de viande
  (1 portion) ; base de quête possible pour l'IA (« accompagne les chasseurs »), sans nouveau type.

### 1.7 Dialogue IA (P4, P5)

- `NPCWorldContext.Build` ajoute **une** ligne optionnelle (≤ 30 tokens) :
  `NPCNeeds.DescribeForPrompt()` (« Vous avez faim : le garde-manger du hameau est presque vide »,
  « Vous êtes épuisé », « Vous revenez de la chasse : deux raptors abattus ») et l'état visible du
  joueur si PV < 40 ou une jauge < 25 (« Le voyageur a l'air assoiffé »).
- **Demander à manger** : règle B2 respectée, le chat ne donne jamais rien. L'appel d'analyse
  existant (ouverture de boutique, archi C) gagne une sortie `[GIVE:item:qty]` : 1 portion de provisions au plus
  par PNJ et par jour, si garde-manger > 30 % ; sinon il propose la boutique (`[SHOP]`).
- **Acheter** : `ShopCatalogGenerator` ajoute des consommables aux catalogues des rôles marchands /
  intendants (`ConsumableCatalog.sellerRoleKeywords`).
- **Vendre** (P3) : onglet « Vendre » de `ShopUI` pour la viande et les trophées (n'existe pas).
- Garde-manger vide → l'analyse peut proposer une quête existante (FETCH / DELIVERY de viande).

### 1.8 Sauvegarde

| Donnée | Où | Rétrocompatibilité |
|---|---|---|
| `PlayerVitalsSaveData` { health, needs, lastRestPoint, hasRestPoint, deathBag? } | nouveau champ `SaveData.vitalsData` | absent = tout plein ; `PlayerSaveData.health` (figé à 100) supprimé ou aligné |
| Charges de la gourde | `EquipmentSaveData` | absent = pleine |
| Campement monté (position), sac de mort (position + contenu), arme équipée, munitions | `PlayerVitalsSaveData` / `InventorySaveData` | absent = aucun |
| Points de loot pillés (+ date) | `SaveData.lootData` | absent = tout plein |
| Stocks de boutique | `NPCSaveData.shopStock` | absent = réassort |
| `NeedsState`, `isWounded`, rôle chasseur | `NPCSaveData.needs` | absent = besoins tirés au hasard 60-100 |
| Garde-mangers | `SaveData.larderData` (par zoneId) | absent = 60 % |
| Cause `Hunted`, stats | `EcosystemSaveData` (enum en fin) | rien |
| Troupe de chasse en cours | **non sauvée** : au chargement, résolue de façon abstraite | - |

Sauvegarde automatique après un sommeil (slot « auto » si le système le permet, sinon reportée).

### 1.9 Armes du joueur (P3) et animations UAL

Quatre armes, toutes « rustiques » (aucune arme à énergie), trouvées dans le monde (§1.11) ou
achetées. Une seule en main à la fois (molette ou 1-4), clic gauche = attaque, clic droit déjà pris
par la caméra : la visée se fait **à la caméra** (réticule), sans zoom dédié en P3.

```csharp
public enum WeaponKind { Knife, Spear, Bow, Rifle }
public class WeaponDefinition { string id; WeaponKind kind; float damage; float range; float cooldown;
                                string ammoId; bool silent; bool headshotBonus; string[] sellerRoleKeywords; }
public static class WeaponCatalog { public static WeaponDefinition Get(string id); }   // même forme qu'EquipmentCatalog
public class PlayerWeapon : MonoBehaviour   // ajouté par PlayerControllerCC
{
    public WeaponDefinition Equipped { get; }
    public void Equip(string id); public bool TryAttack();
    public event Action<DamageInfo, CreatureLife> Hit;
}
public class ThrownSpear : MonoBehaviour   // projectile physique, se ramasse (E) là où il tombe ou dans la carcasse
public class Arrow : MonoBehaviour         // idem, 60 % de chance d'être récupérable
```

| Arme | id | Portée | Dégâts | Munition | Bruit | Clips UAL |
|---|---|---|---|---|---|---|
| Couteau | `couteau_de_chasse` | 1,5 m | 0,35 | - | silencieux | `Sword_Attack` / `Sword_Light_A` (estoc), `Fixing_Kneeling` (dépecer) |
| Lance | `lance` | estoc 2,2 m ; lancer 25 m | 0,7 / 0,9 | elle-même (à ramasser) | silencieux | `Sword_Attack_Standing` (estoc), `OverhandThrow` (lancer), `PickUp_Kneeling` |
| Arc | `arc_de_chasse` | 40 m | 0,6 (tête ×2) | `fleche` | silencieux | `Bow_Notch`, `Bow_Aim_Neutral/Up/Down`, `Bow_Shoot` |
| Fusil | `fusil_de_chasse` | 60 m (raycast) | 1,0 (tête ×2) | `cartouche` | `FaunaAlarm` 300 m ; son audible ≥ 500 m (rolloff dédié, écho) | **aucun clip de fusil dans UAL** : placeholder `Pistol_Aim_Neutral` / `Pistol_Shoot` / `Pistol_Reload` (prise à une main, crosse non épaulée) |

Clips communs : `Hit_Chest` / `Hit_Head` / `Hit_Shoulder_L/R` / `Hit_Stomach` / `Hit_Knockback` à
chaque dégât (morsure : `Hit_Knockback`), `Death01` / `Death02` à la mort, `Consume` (manger),
`Drink` (boire, gourde ou rivière), `PickUp_Kneeling` (fouiller, ramasser), `Interact` (puits),
`IdleToLay` / `LayToIdle` (se coucher pour dormir), `GroundSit_Enter/Idle_Loop/Exit` (attendre,
cuire au feu). Les mêmes clips servent aux PNJ (Humanoid) : `Bow_*` et `OverhandThrow` pour les
chasseurs, `Consume` / `Drink` / `GroundSit_*` pour les repas au feu.

### 1.10 Lieux de repos et campement (P2)

Plus de navette : le joueur n'a pas de base fixe. Lieux de repos, du meilleur au pire :

| Lieu | `SleepQuality` | Récup. énergie | Conditions |
|---|---|---|---|
| Lit d'une maison | Shelter | 100 % (+12,5/h), PV +8/h | lit loué à un PNJ (aubergiste, intendant : 10 cr la nuit, analyse IA `[SHOP]`) ou `NPCHome` avec lit libre attribué par une quête ; les PNJ gardent la priorité sur les lits |
| Campement monté | Camp | 90 % (+11/h), PV +6/h | `tente` + `sac_de_couchage` dans l'inventaire ; « Monter le campement (E) » sur sol plat et sec, hors village ; un seul campement à la fois (remonter ailleurs le déplace) |
| Près d'un feu | Campfire | 80 % (+10/h) | à < 6 m d'un `Campfire` de hameau ou du **feu du joueur** (recette « Feu de camp » §1.12 : `silex_et_amadou` + 1 fagot ; brûle 4 h de jeu) |
| À même le sol | Outdoors | 55 % (+7/h) | partout ailleurs ; refusé si un prédateur est à < 60 m |

- **Lieu de repos** = dernier lit, campement ou feu où le joueur a dormi ≥ 4 h : c'est le point de
  réapparition (§3.4) et le déclencheur de la sauvegarde automatique.
- Dormir dehors la nuit (Outdoors, Campfire hors hameau) : chance de réveil anticipé si un
  prédateur nocturne (raptor) passe à < 40 m au moment du commit (tiré une fois, pas d'embuscade simulée).
- Prefabs du campement (tente, couchage, feu de camp du joueur) : agent forêt / décors ; le feu
  réutilise `Campfire` (`ForceLit`, déjà prévu par le brouillon des hameaux).

### 1.11 Loot, stocks de boutique et rachat (P3)

```csharp
public class LootPoint : MonoBehaviour      // coffre, cache de chasseur, campement abandonné, carcasse ancienne
{
    public string tableId;                   // -> LootTable
    public bool Looted { get; }              // sauvé ; se regarnit après respawnDays (0 = jamais)
    public float respawnDays;
}
[CreateAssetMenu] public class LootTable : ScriptableObject { public List<LootEntry> entries; }  // id, poids, quantité min-max
public class ShopStock                       // par boutique : quantités, réassort quotidien
{
    public int Quantity(string id); public bool TryBuy(string id, int qty);
    public int BuyPrice(string id);          // ce que le marchand paie au joueur
    public bool Accepts(string id);          // par rôle : boucher/marchand -> viande ; armurier -> armes, trophées
}
```

- **Points de loot** placés à la main ou par un outil éditeur (agent forêt) : caches de chasseurs
  en lisière (flèches, cartouches, provisions), campements abandonnés (tente, sac de couchage,
  couteau), ruines (lance, arc rare). Le **fusil** est rare en loot (1 ou 2 dans le monde) ;
  l'arc et la lance s'achètent ou se trouvent ; le couteau est donné au début.
- **Stocks** : les catalogues IA (`ShopCatalogGenerator`) gardent le choix des objets, `ShopStock`
  ajoute les quantités (réassort 1 fois par jour de jeu, rattrapé au saut de temps). Munitions :
  `fleche` 2 cr, `cartouche` 4 cr ; `arc_de_chasse` 90 cr, `lance` 35 cr, `fusil_de_chasse` 260 cr.
- **Rachat** : onglet « Vendre » de `ShopUI`. Prix de rachat = 40 % du prix de vente (armes,
  équipement), barème §2.2 pour viande et trophées ; un marchand n'achète que ce que son rôle accepte.
- Sauvegarde : `LootSaveData` (ids pillés + date), `ShopStockSaveData` par PNJ marchand.

### 1.12 Ramassage et fabrication (lots C1 / C2, posés le 2026-12-14)

**Ramassage (C1).** Des points de collecte en **données** (`GatherNodeSet`, `Resources/World/GatherNodes`),
posés à côté des props existants (décor des sentiers, vignettes, hameaux, un peu d'arbres du terrain)
par `Tools/Claudius/World/Monde/Points de cueillette` (règles : `Assets/Settings/Paths/GatherNodeRules.asset`),
plus denses près des hameaux. En jeu, `GatherNodes` : maintenir E 2,5 s à genoux (`HuntInteraction`,
action `Gather`), rendement aléatoire, repousse en temps de jeu continu, points vidés sauvés par id stable.

| Matière | Id | Rendement | Repousse | Revente (`ShopGoods`) |
|---|---|---|---|---|
| Branche | `branche` | 1-3 | 24 h | 1 cr, +0,5 bois au hameau |
| Fibre | `fibre_vegetale` | 1-3 | 18 h | non |
| Silex | `silex` | 1-2 | 72 h | non |
| Herbes (lumineuses, **la nuit seulement**, 19 h - 6 h) | `herbes_medicinales` | 1-2 | 36 h | 4 cr, +1 herbe |
| Résine | `resine` | 1 | 48 h | non |

Fabriqués : `fagots_de_bois` (5 cr, +2 bois), `cuir` (14 cr, +2 peaux).

**Fabrication (C2).** `CraftingCatalog` (recettes), `CraftService` (API du panneau « Fabrication »,
agent UI), `CraftStations`. Les recettes « main » sont connues dès le départ ; les recettes de poste
s'apprennent auprès de l'artisan (voir « Apprentissage » ci-dessous). Les entrées sont prises
d'un coup à la fin du travail chronométré (tout ou rien), jamais un objet de quête. S'éloigner
de 2,5 m, être blessé ou mourir annule sans rien prendre.

| Recette | Entrées | Poste | Sortie / effet |
|---|---|---|---|
| Fagot | 4 branches | main | `fagots_de_bois` |
| Flèches | 1 branche, 1 silex, 1 fibre | main | 4 `fleche` |
| Lance | 2 branches, 1 silex, 2 fibres | main | `lance` (équipement) |
| Bandage | 3 fibres | main | `bandage` : +15 PV |
| Feu de camp | 1 fagot (`silex_et_amadou` gardé) | main | `Campfire` devant le joueur, 4 h de jeu, puis éteint ; retiré 24 h après son extinction (un fagot le ranime et remet le compte à zéro ; l'invite affiche le compte à rebours) ; 6 au plus ; sauvé |
| Cataplasme | 2 herbes, 1 fibre | feu | `cataplasme` : +35 PV sur 2 h (`PlayerVitals.HealOverTime`, sauvé) |
| Infusion | 1 herbe, 1 charge de gourde | feu | `infusion_tonique` |
| Viande séchée | 2 viandes grillées, 1 herbe | feu | `provisions_de_route` |
| Sac de couchage | 1 peau d'ours, ou 4 peaux de lapin + 2 fibres | séchoir | `sac_de_couchage` |
| Cuir tanné | 2 peaux de lapin | séchoir | `cuir` |
| Pointes de fer | 1 griffe ou 1 dent | forge | 4 `fleche_ferree` (dégâts ×1,3, tirées en premier) ; 2 cr à l'artisan + 1 bois de la réserve du hameau |

- **Postes** : main (partout) ; feu = un feu qui brûle à < 3 m (hameau ou joueur) ; forge = zone
  Engineering à < 25 m **et** un forgeron (ou rétameur, armurier) à < 8 m ; séchoir = prop `Hamlet_HideRack` à < 4 m.
- **Feux éteints** (BUG-20261214-195259) : près d'un feu, le joueur lit toujours pourquoi on ne
  cuit pas (« pas de bois : apportez un fagot », « couvert par les villageois », « rien à griller ») ;
  un fagot ranime un feu de hameau (+2 bois dans la réserve) ou le feu du joueur (+4 h).
- Nourriture des boutiques IA (« viande sèche ») : mangeable comme ration générique (satiété 25).
- Dialogue : forgeron, tanneur, guérisseur, pêcheur, chasseur savent ce qui se fabrique chez eux (`CraftingCatalog.ArtisanLine`).
- **Apprentissage des recettes** (BACKLOG 1044, décision utilisateur « option b », 2026-12-16 ; lot `recettes`) :
  - recettes « main » connues d'office ; recettes de **poste** (feu, séchoir, forge, `CraftingCatalog.NeedsLearning`)
    apprises auprès de l'artisan dont le métier les fait (`CraftRecipe.artisans`) : forgeron / rétameur (forge),
    tanneur (séchoir), guérisseur ou herboriste (cataplasme, infusion), pêcheur (poisson séché), chasseur (viande séchée) ;
  - en dialogue : le bloc « ce que vous pouvez vraiment faire » (`NPCActionPrompt`) liste ce que l'artisan peut
    apprendre au voyageur et à quel prix ; l'analyse des actions (`NPCDialogueActions`, ligne `ENSEIGNER`) exécute
    l'apprentissage quand la réplique l'enseigne vraiment (mots d'enseignement non niés + nom de la recette) ;
  - prix : feu 4, séchoir 6, forge 10 crédits (`CraftingCatalog.TeachCost`) × le facteur d'atelier de la
    réputation (`ReputationSources.CraftFeeFactor`) ; gratuit pour « un des nôtres » ; un artisan méfiant
    (Wary) n'enseigne pas ; sans les crédits, rien n'est appris (note au PNJ) ;
  - état **du personnage** (ADR 0003) : composant `PlayerRecipes` sur le GameObject du joueur, requête unique
    `TryLearnFrom` (vérifie puis applique), sauvé côté joueur (`SaveData.knownRecipesData`) ; une sauvegarde
    antérieure (champ absent) connaît toutes les recettes de poste ; une nouvelle partie n'en connaît aucune ;
  - panneau : une recette inconnue est grisée, marquée « à apprendre », avec « À apprendre auprès de : <métier> ».
    La console `craft <id>` (poste ignoré) ne demande pas la recette ; `craft learn <id|all>` l'apprend.
- Herbes lumineuses (BUG-20261215-093800) : de 19 h à 6 h seulement ; le jour, visuel caché, ni invite ni cueillette (`MaterialCatalog.InSeason`).
- Console : `craft list | stations | gather | feux | learn <id|all> | <id>`.
- Plus tard (BACKLOG) : carburant de torche, pièges, cuir et armure.

### 1.13 Inventaire : poids et capacité (F7 230645, décision « option A », 2026-12-15)

- Poids par objet (kg) : une seule table, `InventoryWeight` (Assets/Scripts/Inventory). Les familles sont lues
  depuis les catalogues : viande crue 0,5 / grillée 0,4 par portion ; poisson = kg de l'espèce (grillé ×0,8).
  Les objets générés par l'IA prennent le poids de leur catégorie ShopGoods (équipement 1,5 ; munitions 0,05 ;
  eau 1 ; service 0 ; le reste 0,5). Une note pèse 0,02 ; un objet de quête inconnu 0,5.
  Repères : branche 0,5 ; pierre 0,8 ; silex 0,3 ; fibre 0,05 ; fagot 3 ; peau de lapin 0,3 ; peau d'ours 6 ;
  flèche 0,05 ; lance 1,5 ; arc 1 ; fusil 4 ; pioche 2,5 ; tente 4 ; gourde 0,4 vide, 1,2 pleine.
  Les crédits ne pèsent rien. L'équipement possédé compte.
- Capacité : sac 20 kg ; avec la hotte, 45 kg.
- Paliers :
  - au-delà de 100 %, surchargé : marche −25 %, pas de sprint, récupération d'endurance −50 % ; les besoins
    baissent comme à l'effort tant qu'on marche ;
  - au-delà de 130 % : on ne cueille plus rien et on n'achète plus rien (« Trop lourd ») ; ce qu'on reçoit
    (don d'un PNJ, dépeçage, fabrication, récompense) est posé au sol devant le joueur, jamais perdu.
    Les objets de quête entrent toujours.
- UI :
  - inventaire : « x kg / 20 kg » et une barre (pleine = 130 %), le poids de la pile dans la fiche, le poids
    unitaire dans les caractéristiques (infobulle, boutique) ;
  - HUD : carte « Surchargé » / « Trop lourd » au-dessus des jauges ;
  - boutique : « Sac : n % », achat bloqué au-delà de 130 %.
- Poser au sol : bouton de la fiche, qui pose toute la pile, sauf les objets de mission et l'équipement.
  On reprend l'objet en marchant dessus, après s'en être éloigné une fois. Ce qui est au sol est sauvegardé côté monde.
  Un objet ordinaire disparaît après 7 jours de jeu au sol ; un objet de quête, jamais.
- Sauvegarde : le poids lui-même n'est pas sauvegardé, il se calcule à partir de l'inventaire et de l'équipement
  du joueur. Seuls les objets posés au sol le sont (`GroundItemsSaveData`, côté monde).

## 2. Équilibrage (heures de jeu ; 1 h de jeu = 1 min réelle)

### 2.1 Joueur

| Jauge (100 = bien) | Se vide en | Par heure | En sommeil | Effort (sprint, nage) |
|---|---|---|---|---|
| Satiété | 40 h | −2,5 | ×0,5 | ×1,3 |
| Hydratation | 24 h | −4,2 | ×0,5 | ×1,5 |
| Énergie | 36 h éveillé | −2,8 | **+12,5** (lit, Shelter), +11 (tente, Camp), +10 (feu), +7 (sol) | ×1,5 |

| Seuil | Effet |
|---|---|
| ≥ 50 | aucun ; régénération PV +3/h si les trois sont ≥ 50 (+8/h en sommeil abrité) |
| 25-50 « Faim / Soif / Fatigue » | toast, icône ; soif : régén. de stamina −20 % |
| 10-25 « Affamé / Assoiffé / Épuisé » | pas de régénération PV ; stamina max −25 % ; épuisé : sprint coupé |
| 0 | dégâts : faim −3 PV/h, soif −6 PV/h, fatigue −2 PV/h + vitesse −30 % + vignette |

Ordres de grandeur : de plein à mort de soif ≈ 24 + 17 = 41 h de jeu (41 min réelles) ; un rythme
normal = boire toutes les 6-8 h de jeu, manger 2 fois par jour de jeu, dormir 8 h par nuit.
Un « Attendre 24 h » sans boire s'arrête de lui-même quand l'hydratation atteindrait 10
(`PredictSafeHours`, annoncé dans le panneau avant de valider).

### 2.2 Consommables (P2 / P3)

| id | Effet | Prix | Source |
|---|---|---|---|
| `provisions_de_route` | satiété +35, hydratation −5 | 12 cr | boutiques, loot |
| `eau_de_source` (flasque) | hydratation +40 | 6 cr | boutiques, loot |
| `gourde` (équipement) | 3 gorgées de +25, se remplit à l'eau | 30 cr | boutiques |
| `infusion_tonique` | énergie +20 (2 par jour au plus d'effet) | 15 cr | boutiques |
| `tente`, `sac_de_couchage`, `silex_et_amadou` (équipement) | campement (§1.10) | 45 / 25 / 8 cr | boutiques, loot |
| `viande_crue_<espèce>` | satiété +15, 25 % : nausée (hydratation −15, PV −5) | revente 4-15 cr | dépeçage |
| `viande_grillee_<espèce>` | satiété +40, PV +5 | revente 8-30 cr | cuisson au feu |
| trophées `peau_lapin`, `griffe_raptor`, `peau_ours`, `dent_trex` | aucun | revente 3 / 25 / 60 / 150 cr | dépeçage |

Repères : une quête rapporte 40-100 cr (`QuestRewardScale`) ; une journée de survie achetée coûte
≈ 40 cr, une chasse au raptor réussie en rapporte ≈ 60-80.

### 2.3 Dégâts

| Source | Dégâts |
|---|---|
| Morsure raptor / ours / T-rex sur le joueur | 25 / 40 / 90 PV (+ 1,5 s d'invulnérabilité, recul) |
| Armes du joueur sur un animal | en « unités de morsure », ÷ `toughness` : fusil 1,0 (lapin 1 tir, raptor 2, ours 4, T-rex 12) ; arc 0,6 ; lance lancée 0,9 / estoc 0,7 ; couteau 0,35 ; tête ×2 (fusil, arc) |
| Arme d'un PNJ chasseur | 0,7 |
| Chute (option P2) | (hauteur − 6 m) × 8 PV |

PV joueur : 100. Mort à 0 → §4.4.

### 2.4 Chasse

| Espèce | Chassable par | Groupe PNJ | Succès simulé / sortie | Portions au garde-manger | Quota humain / jour |
|---|---|---|---|---|---|
| Lapin | joueur, PNJ | 1-2 | 75 % (×1 à 3 prises) | 2 par lapin | 6 |
| Vélociraptor | joueur, PNJ | ≥ 3 | 45 % × min(1, groupe / 3) ; 10 % de blessé | 4 | 1 |
| Ours | joueur, PNJ | ≥ 3 | 40 % ; 15 % de blessé | 10 | 0,5 |
| T-rex | joueur seulement | jamais | - | - | - |
| Brachiosaure | personne (intouchable : aucun dégât humain, ni adulte ni jeune) | jamais | - | - | - |

- Aucune chasse humaine sur un territoire à ≤ `preyRefugePerTerritory + 1` membres.
- Garde-manger : capacité 40 portions ; production de base +1,5 portion par habitant et par jour
  (cueillette, culture, abstraite) ; consommation 1 portion par repas, 2-3 repas par jour. Sans
  chasse, le stock baisse lentement ; c'est voulu (moteur de chasse et de quêtes).

### 2.5 PNJ

Profil `NPCNeeds` : satiété 36 h, hydratation 20 h, énergie 18 h éveillé, sommeil 8 h. Seuils
identiques au joueur. Au chargement d'une nouvelle partie : valeurs aléatoires 60-100.

## 3. UX

### 3.1 HUD des jauges (agent UI)

- En bas à gauche, à côté de la stamina : barre de PV + trois petites jauges (satiété ambre,
  hydratation bleu, énergie violet), icônes du `UITheme`. **Masquées tant qu'elles sont ≥ 75 %**
  (HUD sobre, direction réaliste), option « toujours afficher » dans Options.
- Passage de seuil : pulsation de la jauge + toast `NotificationManager` (catégorie Survie) :
  « Vous avez soif. », « Vous êtes affamé. », « Vous mourez de soif ! ».
- Dégât : flash rouge en bord d'écran ; PV < 25 : vignette rouge lente + battement de cœur.
- Masqué par `UnifiedUIManager.HudShouldHide`, comme l'horloge.

### 3.2 Panneau Attendre / Dormir (agent UI ; touche H)

```
┌ Attendre ─────────────── Jour 3 — 14:20 ┐
│ [ Attendre ]  [ Dormir ]                 │  Dormir grisé + raison si impossible
│ Durée  ◀━━━━━●━━━━━━━━▶  8 h             │  curseur 1-24 h, pas de 1 h
│ [ Jusqu'à l'aube ] [ Jusqu'au soir ]     │  (+ « Jusqu'à être reposé » en Dormir)
│ Réveil : Jour 3 — 22:20                  │
│ Satiété 62 → 42  Soif 55 → 21 ⚠          │  aperçu via PredictSafeHours
│ Sommeil : à la belle étoile (récup. 55 %)│  qualité du lieu
│              [ Échap ]   [ Attendre ⏎ ]  │
└──────────────────────────────────────────┘
```

- Raisons de refus (texte du panneau) : « Impossible : un vélociraptor vous traque. », « Pas dans
  l'eau. », « Pas en pleine course. ». Avertissement : « Vous aurez trop soif à 03:10 :
  l'attente s'arrêtera là. »
- Pendant le lapse : horloge large en haut au centre qui défile, fine barre de progression,
  « Échap : s'arrêter ». Dormir : vignette qui se ferme à 60 % (paupières), ambiance sonore à 40 %,
  cris de créatures et pas des PNJ coupés (sinon spam ×5).
- Après : toast de bilan « Vous avez dormi 8 h. Énergie 95. » ; réveil anticipé : « Réveillé par la soif. »

### 3.3 Interactions monde

`InteractionPrompt` : « Boire (E) », « Remplir la gourde (E maintenu) », « Dépecer (E) »,
« Cuire (E) » au feu, « Fouiller (E) » sur un point de loot, « Monter le campement (E) »,
« Dormir (H) » suggéré près d'un feu, d'une tente ou d'un lit.

### 3.4 Mort (arbitré : réapparition au lieu de repos)

Clip `Death01` / `Death02`, fondu au noir, panneau « Vous êtes mort — déshydratation » :
[Réapparaître] [Charger]. Réapparition au **dernier lieu de repos** (§1.10 ; sinon `PlayerSpawnPoint`),
+6 h (saut de temps de type `Debug`, sans lapse), PV 50, jauges 40. La nourriture, la viande et les
munitions portées restent dans un **sac** (`DeathBag`, un seul à la fois, sauvé) sur le lieu de la
mort ; armes, équipement et crédits sont conservés.

## 4. Phases

Chaque phase compile, se teste en Play seule et se commite après test de l'utilisateur.

### P1 : temps, Attendre / Dormir (sans effet sur des jauges)

| | Fichiers |
|---|---|
| Créés | `Time/TimeSkip.cs` (struct, enum, interface), `Time/TimeSkipDirector.cs`, `UI/TimeSkipPanel.cs` |
| Modifiés | `GameClock` (mode skip, `SimulationDeltaMinutes`, registre), `EcosystemManager` (DeltaDays depuis l'horloge, listener : despawn / sous-pas / respawn), `Carcass`, `FootprintPool` (`ClearAll`), `NPCRoutine` + `NPCRoutine.Night` (`SnapToSchedule`, pas de décision pendant le lapse), `TravellingMerchant`, `Campfire`, `NightLight`, `MorningMist`, `FireflyField`, `AmbienceSoundscape` (`SnapNow`), `DevConsole` (commande `skip <h>`), `SaveGameManager` (refus pendant le lapse) |
| Agents | **atmosphère** : `GameClock`, `TimeSkipDirector`, lapse du ciel, snaps visuels et sonores ; **UI** : panneau ; **personnages** : `SnapToSchedule` ; **faune** : rattrapage écosystème |
| Tests | 14 h → +8 h : à 22 h les PNJ sont rentrés ou au feu, aucun au milieu d'un chemin ; effectifs de l'overlay cohérents après 24 h ; aucun saut physique ; Échap à mi-lapse ; save / load juste après |
| Prérequis | brouillons nuit et maisons **fusionnés** dans Assets avant le `SnapToSchedule` |

### P2 : survie du joueur, HUD, boire, manger, mort

| | Fichiers |
|---|---|
| Créés | `Survival/NeedsState.cs`, `NeedsProfile.cs` (+ 2 assets Resources), `NeedsModel.cs`, `PlayerVitals.cs`, `ConsumableCatalog.cs`, `WaterDrinkInteraction.cs`, `Survival/RestSpot.cs` (lit, campement, feu ; qualité), `Survival/PlayerCamp.cs` (monter la tente, feu du joueur), `Survival/DeathBag.cs`, `UI/SurvivalHUD.cs`, `UI/DeathPanel.cs` |
| Modifiés | `PlayerControllerCC` (multiplicateurs), `PlayerHuntTarget` (dégâts), `PlayerRespawn` (mort → lieu de repos), `EquipmentCatalog` (+ gourde, tente, sac de couchage, silex), `InventoryUI` (Consommer), `ShopCatalogGenerator` (consommables, campement), `TimeSkipDirector` / panneau (aperçu, réveil anticipé, qualité du lieu), animateur du joueur (`Consume`, `Drink`, `IdleToLay`, `GroundSit_*`, `Hit_*`, `Death0x`), `SaveGameManager`, `NotificationManager` (catégorie), Options (Détente / Normal / Rude) |
| Agents | **principal / gameplay joueur** (pas d'agent dédié : à attribuer) : vitals, conso, eau, repos ; **UI** : HUD, panneau de mort, Consommer, aperçu, option de difficulté ; **forêt / décors** : prefabs tente, couchage, feu du joueur, lits loués |
| Tests | jauges à vitesse ×60 (`DevConsole`), boire au lac, gourde, monter le campement et dormir 8 h, mort de soif → réapparition au campement + sac récupérable, morsure de raptor = −25 PV, attente bloquée par la soif, mode Détente sans dégâts |

### P3 : faune blessable, chasse du joueur, butin

| | Fichiers |
|---|---|
| Créés | `Creatures/DamageInfo.cs`, `Player/Weapons/WeaponCatalog.cs`, `PlayerWeapon.cs`, `ThrownSpear.cs`, `Arrow.cs` (+ modèles, sons), `Creatures/CarcassInteraction.cs`, `World/CampfireCooking.cs`, `World/Loot/LootPoint.cs`, `LootTable.cs` (+ assets), `Shop/ShopStock.cs`, onglet Vendre dans `ShopUI` |
| Modifiés | `CreatureLife` (`TakeDamage`, `TakeBite` dérivé), `CreatureBrain` (`OnAttacked`, meute), `Carcass` (dépeçage, `KilledByHuman`), `EcosystemModel` / `EcosystemManager` (`Hunted`, stats), `FaunaNotebook` (abattu), `ShopCatalogGenerator` (armes, munitions par rôle), `ShopUI` (stock, vente), animateur du joueur (`Bow_*`, `OverhandThrow`, `Sword_*`, `Pistol_*` provisoire, `PickUp_Kneeling`, `Fixing_Kneeling`), `SaveGameManager` (loot, stocks) |
| Agents | **faune** : dégâts, riposte, carcasse ; **principal** : armes, projectiles ; **UI** : vente, stock, réticule, sélection d'arme ; **forêt / décors** : placement des points de loot (outil éditeur) |
| Tests | chaque arme tue un lapin ; 2 balles ou ~4 flèches pour un raptor, la meute charge le tireur ; lance lancée puis ramassée ; fusil entendu (fuite à 300 m, détonation audible à 500 m, y compris tirée par un PNJ), arc non ; dépeçage → items, cuisson, vente à 40 % ; point de loot pillé reste vide après save / load ; « Hunted » à l'overlay ; population reconstituée après 2-3 jours (saut) |

### P4 : besoins des PNJ, repas, eau, garde-manger, dialogue

| | Fichiers |
|---|---|
| Créés | `NPC/NPCNeeds.cs`, `NPC/HamletLarder.cs`, `World/WaterSource.cs` (+ placement des puits) |
| Modifiés | `NPCRoutine` (+ `Errand.Meal/Drink`, `Wanted`), `NPCRoutine.Night` (souper au feu, petit-déjeuner, récupération), `NPC` (ajout auto), `NPCWorldContext` (ligne d'état), analyse IA de boutique (`[GIVE]`), `SaveGameManager` |
| Agents | **personnages** : besoins, routine, dialogue ; **forêt / maisons** : puits et points d'eau dans chaque hameau (outil éditeur) ; **UI** : rien |
| Tests | un PNJ assoiffé va au puits ; souper au feu à la tombée de la nuit ; garde-manger vidé (console) → PNJ « affamé » en dialogue ; « tu as à manger ? » → 1 portion une fois par jour |

### P5 : chasse des PNJ en groupe

| | Fichiers |
|---|---|
| Créés | `NPC/NPCHunter.cs`, `NPC/HuntParty.cs`, `NPC/HuntPartyPlanner.cs` |
| Modifiés | `EcosystemModel` (`ResolveHumanHunt`, quotas), `CreatureBrain` (chasseurs PNJ comme cibles de riposte), `NPCHuntTarget` (blessure), `NPCWorkplaces` (+ chasseur), `WorldNPCPopulator` (≥ 2 chasseurs dans le grand hameau), `NPCNeeds` (blessé), `NPCWorldContext` (récit de chasse) |
| Agents | **personnages** : troupe, comportement, rôle ; **faune** : résolution abstraite, riposte, quotas |
| Tests | troupe formée à l'aube si garde-manger bas ; chasse vivante devant le joueur (raptors) ; même chasse loin du joueur → résolue, effectifs en baisse, garde-manger en hausse ; saut de 24 h pendant une chasse |

Dépendances : P1 → P2 ; P3 indépendant de P1/P2 (sauf cuisson ← P2) ; P4 ← P1 + brouillons nuit/maisons ;
P5 ← P3 + P4.

## 5. Risques

1. **Écosystème sur un gros pas** : 24 h = une génération de lapins (maturité 0,5 j). Sous-pas
   de 0,05 jour, vérifier à l'overlay qu'un saut ne fait pas s'effondrer ou exploser une espèce.
2. **`timeScale` ×5-10** *(écarté le 2026-12-14 : timeScale reste à 1, PNJ et faune figés pendant le défilement, voir `specs/survie_p1/NOTES.md`)* : capteurs de `CreatureLocomotion` / `ObstacleFeelers` sur de gros
   `deltaTime` (traversée de murs), coût physique (10 pas fixes par frame). Défaut ×5, plafond 10 ;
   si ça casse, ×1 avec un lapse purement visuel.
3. **Brouillons nuit / maisons non fusionnés** : P1 et P4 en dépendent. Sinon `SnapToSchedule`
   vise l'ancien `Rest` au point de domicile.
4. **Changement de genre** : la survie peut frustrer un jeu orienté dialogue et exploration. Les
   taux sont dans des ScriptableObjects ; réglage Détente / Normal / Rude (arbitré, §6).
5. **Animations manquantes** : PNJ qui visent, tirent, dépècent ; joueur qui tire ou boit ;
   dinosaures sans Death / Eat. Placeholders (pose IK, chute procédurale existante).
6. **Économie** : la boutique ne sait pas acheter au joueur ; prix à recaler avec `QuestRewardScale`.
7. **Temps pendant les dialogues** : `GameClock` avance pendant un dialogue (timeScale 0) ; les
   jauges aussi. Acceptable (le temps passe en parlant), à dire dans l'aide.
8. **Marchand ambulant en route** pendant un saut : placement au prorata à vérifier.
9. **Budget de prompt** : une ligne d'état de 30 tokens au plus ; petits modèles locaux qui
   inventent des faims : `DescribeForPrompt` ne parle que des états notables.
10. **Pas de clip de tir au fusil** dans la bibliothèque UAL : `Pistol_*` en attendant (prise
    à une main, incohérente avec un fusil). À produire (Mixamo « Rifle » ou Blender) ou à accepter.
11. **Retrait du sci-fi** (décision de l'utilisateur, hors de cette spec) : la navette est retirée
    (2026-12-14, `ShuttlePilot` supprimé ; TODO lit / camp de base → campement §1.10), `EquipmentCatalog` contient `lanterne_a_plasma`,
    `scanner_faune`, `module_endurance`, `combinaison_etanche` ; la survie ne doit dépendre d'aucun
    de ces objets. À coordonner avec l'agent qui retire la navette.
12. **Enums sérialisés par index** (`EcosystemDeathCause`, `Errand`) : ajouts en fin uniquement.

## 6. Arbitrages de l'utilisateur (2026-12-13)

1. **Armes** : fusil, couteau, arc **et** lance, trouvés dans le monde ou achetés → §1.9, §1.11
   (points de loot, stocks, rachat). Animations : bibliothèque UAL (Quaternius) ; aucun clip de fusil.
2. **Mort** : réapparition au dernier lieu de repos, sac laissé sur place → §3.4.
3. **Gibier** : lapin, raptor, ours ; T-rex par le joueur seulement ; brachiosaures intouchables → §2.4.
4. **Dormir** : partout, qualité selon le lieu → §1.10. **Le sci-fi est retiré du jeu** (on garde
   les plantes alien lumineuses, le lore des colons de Zorion, la combinaison du joueur) : plus de
   navette, donc ni lit ni camp de base dedans ; campement (tente, sac de couchage, feu) ou maisons.
   Aucune arme à énergie.
5. **Difficulté** : réglage Détente / Normal / Rude (×0,5 sans dégâts des jauges / spec / ×1,5),
   défaut Normal, dans `NeedsProfile` via un multiplicateur global.
