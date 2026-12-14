using UnityEngine;
using TMPro;

/// <summary>
/// Indice écrit trouvable dans le monde (parchemin, gravure, holotape...).
/// À attacher à un GameObject avec un Collider trigger.
/// Touche E à proximité ramasse la note : ajoutée à l'inventaire (objet
/// lisible avec contenu), enregistrée dans la <see cref="LoreLibrary"/>
/// pour l'injection IA, et journalisée.
/// </summary>
[RequireComponent(typeof(Collider))]
public class LoreNote : MonoBehaviour
{
    [Tooltip("Identifiant unique de la note (snake_case). Utilisé pour la persistance.")]
    public string noteId;
    [Tooltip("Titre court affiché au joueur. Ignoré si useRandomContent.")]
    public string title = "Note";
    [Tooltip("Contenu : court paragraphe injecté dans la mémoire des PNJ et lisible dans le journal. Ignoré si useRandomContent.")]
    [TextArea(3, 6)]
    public string content;
    [Tooltip("Touche pour ramasser quand le joueur est dans le trigger.")]
    public KeyCode pickupKey = KeyCode.E;

    [Header("Aléatoire")]
    [Tooltip("Si vrai, le titre et le contenu sont tirés du LoreContentLibrary " +
        "au lieu d'utiliser ceux serialises. Chaque entrée n'est tirée qu'une " +
        "fois par session.")]
    public bool useRandomContent = true;
    [Tooltip("Si vrai, applique une rotation Y aléatoire à la note au démarrage " +
        "pour casser l'alignement régulier.")]
    public bool randomizeYRotation = true;

    [Header("Beam lumineux")]
    [Tooltip("Pilier de lumière au-dessus de la note pour la repérer de loin.")]
    public bool showBeam = true;
    [Tooltip("Couleur du beam.")]
    public Color beamColor = new Color(1f, 0.85f, 0.4f, 0.8f);
    [Tooltip("Hauteur du beam (m).")]
    public float beamHeight = 2.37f;
    [Tooltip("Largeur du beam (m) — c'est un quad billboard, pas un cylindre.")]
    public float beamRadius = 0.05f;
    [Tooltip("Intensité du shader BeaconBeam (additif).")]
    public float beamIntensity = 0.71f;

    bool playerInRange;
    GameObject promptObj;
    TextMeshPro promptText;
    GameObject beamObj;

    void Start()
    {
        // Si la note est déjà connue (ramassée + persistée via save), on se
        // supprime à l'init pour éviter le respawn au scene-reload.
        if (DespawnIfAlreadyFound()) return;

        // Contenu aléatoire : remplace titre + contenu par une entrée
        // piochée dans le catalogue commun (non répétante par session).
        if (useRandomContent)
        {
            var entry = LoreContentLibrary.PickRandom();
            title = entry.title;
            content = entry.content;
            // Génère un id stable basé sur le titre pour la persistance.
            if (string.IsNullOrEmpty(noteId))
                noteId = "note_" + title.GetHashCode().ToString("X");
        }

        // Rotation Y aléatoire — casse l'alignement régulier des notes posées.
        if (randomizeYRotation)
        {
            var e = transform.eulerAngles;
            transform.eulerAngles = new Vector3(e.x, Random.Range(0f, 360f), e.z);
        }

        // Beam lumineux pour identifier la note de loin.
        if (showBeam) CreateBeam();
    }

    /// <summary>
    /// Removes this note from the world if the player already picked it up
    /// (known to the <see cref="LoreLibrary"/>). Called at Start and again
    /// when a save is restored: loading from the menu runs Start BEFORE the
    /// save is applied, when the library is still empty.
    /// </summary>
    public bool DespawnIfAlreadyFound()
    {
        if (LoreLibrary.Instance == null || string.IsNullOrEmpty(noteId)
            || !LoreLibrary.Instance.HasNote(noteId))
            return false;
        Destroy(gameObject);
        return true;
    }

    void CreateBeam()
    {
        // Quad (rectangle plat) qui billboard vers la camera autour de l'axe Y.
        // Plus performant qu'un cylindre et le shader BeaconBeam est concu pour
        // un quad (fade vertical bas->haut + fade horizontal centre->bords).
        beamObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        beamObj.name = $"LoreNoteBeam_{noteId}";
        var col = beamObj.GetComponent<Collider>();
        if (col != null) Destroy(col);

        // Quad Unity : 1m x 1m face +Z. On le redimensionne en largeur (X) et
        // hauteur (Y). Pivot par defaut au centre -> on offset la position
        // pour que le bas du beam touche la note.
        beamObj.transform.position = transform.position + Vector3.up * (beamHeight * 0.5f);
        beamObj.transform.localScale = new Vector3(beamRadius * 2f, beamHeight, 1f);

        var renderer = beamObj.GetComponent<Renderer>();
        if (renderer != null)
        {
            var shader = Shader.Find("LandConquest/BeaconBeam");
            if (shader != null)
            {
                var mat = new Material(shader);
                mat.SetColor("_Color", beamColor);
                mat.SetFloat("_Intensity", beamIntensity);
                mat.SetFloat("_FadeStart", 0.2f);
                renderer.sharedMaterial = mat;
            }
            else
            {
                Debug.LogWarning("[LoreNote] Shader 'LandConquest/BeaconBeam' introuvable — beam rendu en URP Lit fallback.");
                var fallback = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (fallback != null)
                {
                    var mat = new Material(fallback);
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", beamColor);
                    if (mat.HasProperty("_EmissionColor")) { mat.SetColor("_EmissionColor", new Color(beamColor.r, beamColor.g, beamColor.b) * 3f); mat.EnableKeyword("_EMISSION"); }
                    renderer.sharedMaterial = mat;
                }
            }
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (other.transform.root.CompareTag("Player"))
        {
            playerInRange = true;
            ShowPrompt(true);
        }
    }

    void OnTriggerExit(Collider other)
    {
        if (other.transform.root.CompareTag("Player"))
        {
            playerInRange = false;
            ShowPrompt(false);
        }
    }

    void Update()
    {
        // First person: only the aimed note takes E, with its line under the reticle
        // instead of the floating label.
        bool firstPerson = InteractionAim.FirstPerson;
        if (playerInRange && firstPerson) InteractionAim.Offer(this, $"Ramasser : {title} (E)");
        if (promptObj != null)
        {
            bool showLabel = playerInRange && !firstPerson;
            if (promptObj.activeSelf != showLabel) promptObj.SetActive(showLabel);
        }

        if (playerInRange && Input.GetKeyDown(pickupKey) && !UIInputUtils.IsTypingInInputField() && InteractionAim.IsTarget(this))
        {
            Pickup();
        }

        var cam = Camera.main;

        // Prompt : suivi position + billboard camera.
        if (promptObj != null && promptObj.activeSelf)
        {
            promptObj.transform.position = transform.position + Vector3.up * 1.2f;
            if (cam != null)
                promptObj.transform.rotation = Quaternion.LookRotation(cam.transform.forward);
        }

        // Beam : suivi position + scale (live depuis l'Inspector) + billboard
        // SUR L'AXE Y SEULEMENT (le quad tourne pour faire face à la caméra
        // sans s'incliner — il reste vertical comme une vraie colonne).
        if (beamObj != null && cam != null)
        {
            beamObj.transform.position = transform.position + Vector3.up * (beamHeight * 0.5f);
            beamObj.transform.localScale = new Vector3(beamRadius * 2f, beamHeight, 1f);

            // Mise à jour live des propriétés du shader (couleur / intensité).
            var rend = beamObj.GetComponent<Renderer>();
            if (rend != null && rend.sharedMaterial != null)
            {
                var mat = rend.sharedMaterial;
                if (mat.HasProperty("_Color") && mat.GetColor("_Color") != beamColor)
                    mat.SetColor("_Color", beamColor);
                if (mat.HasProperty("_Intensity") && !Mathf.Approximately(mat.GetFloat("_Intensity"), beamIntensity))
                    mat.SetFloat("_Intensity", beamIntensity);
            }

            Vector3 toCam = cam.transform.position - beamObj.transform.position;
            toCam.y = 0;
            if (toCam.sqrMagnitude > 0.001f)
            {
                // -toCam pour orienter la face +Z du quad vers la caméra.
                beamObj.transform.rotation = Quaternion.LookRotation(-toCam.normalized, Vector3.up);
            }
        }
    }

    void ShowPrompt(bool show)
    {
        if (show && promptObj == null)
        {
            promptObj = new GameObject($"LoreNotePrompt_{noteId}");
            // Pas de SetParent — évite l'héritage du scale déformé du cube.
            promptObj.transform.position = transform.position + Vector3.up * 1.2f;
            promptObj.transform.localScale = Vector3.one;

            promptText = promptObj.AddComponent<TextMeshPro>();
            promptText.fontSize = 3;
            promptText.alignment = TextAlignmentOptions.Center;
            promptText.color = new Color(1f, 0.92f, 0.55f);
            promptText.fontStyle = FontStyles.Normal;
            promptText.outlineWidth = 0f;
            promptText.text = $"{title}\n[E] Ramasser";
        }
        if (promptObj != null) promptObj.SetActive(show);
    }

    void OnDestroy()
    {
        // Prompt + beam non parentés, à détruire manuellement.
        if (promptObj != null) Destroy(promptObj);
        if (beamObj != null) Destroy(beamObj);
    }

    void Pickup()
    {
        LoreLibrary.GetOrCreate().RegisterNote(noteId, title, content);

        // L'objet va dans l'inventaire — il reste lisible via le panel Reader.
        if (PlayerInventory.Instance != null)
        {
            PlayerInventory.Instance.AddItem(title, 1, "", content);
        }

        if (NotificationManager.Instance != null)
            NotificationManager.Instance.ShowSuccess($"Note trouvée : {title}");

        if (AdventureJournalUI.Instance != null)
            AdventureJournalUI.Instance.LogGameEvent($"J'ai trouvé une note : « {title} ». {content}");

        Destroy(gameObject);
    }
}
