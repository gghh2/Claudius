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

    /// <summary>Every note placed in the scene (network state, lot mp_requetes_2).</summary>
    static readonly System.Collections.Generic.List<LoreNote> placed = new System.Collections.Generic.List<LoreNote>();
    /// <summary>Same on every machine: the object's name and where it lies (its content may be drawn at random).</summary>
    string netKey;
    /// <summary>A network client: title and content came from the host (no draw of its own).</summary>
    bool netSynced;
    /// <summary>A network client: the pick-up waits for the host's answer.</summary>
    bool takePending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { placed.Clear(); }

    void Awake()
    {
        Vector3 p = transform.position;
        netKey = $"{name}@{Mathf.RoundToInt(p.x * 2f)},{Mathf.RoundToInt(p.y * 2f)},{Mathf.RoundToInt(p.z * 2f)}";
        placed.Add(this);
    }

    void Start()
    {
        // Si la note est déjà connue (ramassée + persistée via save), on se
        // supprime à l'init pour éviter le respawn au scene-reload.
        if (DespawnIfAlreadyFound()) return;

        // Contenu aléatoire : remplace titre + contenu par une entrée
        // piochée dans le catalogue commun (non répétante par session).
        if (useRandomContent && !netSynced)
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
        // Only the aimed note takes E, in both views (BUG-20261217-222842). First person: its line under the
        // reticle instead of the floating label; third person: the floating label, while aimed.
        bool firstPerson = InteractionAim.FirstPerson;
        if (playerInRange) InteractionAim.Offer(this, firstPerson ? $"Ramasser : {title} ({GameInput.Label(GameAction.Interact, "E")})" : null);
        if (promptObj != null)
        {
            bool showLabel = playerInRange && !firstPerson && InteractionAim.IsTarget(this);
            if (promptObj.activeSelf != showLabel) promptObj.SetActive(showLabel);
            if (showLabel && promptText != null) promptText.text = $"{title}\n{GameInput.Bracket(GameAction.Interact)} Ramasser";
        }

        if (playerInRange && GameInput.Down(GameAction.Interact, pickupKey) && !UIInputUtils.IsTypingInInputField() && InteractionAim.IsTarget(this))
        {
            TryPickUp(PlayerRegistry.LocalIdentity);   // E on this machine: the local player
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
        }
        // Rebuilt on each show: the key follows the device (« [B] » with the pad).
        if (show && promptText != null) promptText.text = $"{title}\n{GameInput.Bracket(GameAction.Interact)} Ramasser";
        if (promptObj != null) promptObj.SetActive(show);
    }

    void OnDestroy()
    {
        placed.Remove(this);
        // Prompt + beam non parentés, à détruire manuellement.
        if (promptObj != null) Destroy(promptObj);
        if (beamObj != null) Destroy(beamObj);
    }

    /// <summary>
    /// World request (ADR 0003, <see cref="RequestFeedback"/>): <paramref name="who"/> picks the note up.
    /// World: the note gone, known to the <see cref="LoreLibrary"/> (the group's knowledge). Character: the readable
    /// item in the bag of <paramref name="who"/>; his toast and his adventure journal.
    /// </summary>
    public bool TryPickUp(PlayerIdentity who)
    {
        if (who == null || this == null) return false;
        if (WorldRequests.Routes(who)) return SendTake(who);   // a network client: the note is the host's
        LoreLibrary.GetOrCreate().RegisterNote(noteId, title, content);

        // L'objet va dans l'inventaire — il reste lisible via le panel Reader.
        if (who.Inventory != null)
        {
            who.Inventory.AddItem(title, 1, "", content);
        }

        RequestFeedback.Success(who, $"Note trouvée : {title}");

        if (RequestFeedback.ShowsHere(who) && AdventureJournalUI.Instance != null)
            AdventureJournalUI.Instance.LogGameEvent($"J'ai trouvé une note : « {title} ». {content}");

        Destroy(gameObject);
        return true;
    }

    // ───────────────────────── Network (lot mp_requetes_2) ─────────────────────────
    // The notes lying in the world are the host's (its draw of their content, the group's library): the clients get
    // which notes are still there and their content (NetWorldObjects); a client's pick-up is a request.

    const string TakeRequest = "note.take";
    /// <summary>A client picks a note up this close to his avatar at most (m).</summary>
    const float RemoteReach = 5f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void RegisterRequests() => WorldRequests.Register(TakeRequest, HostTake);

    bool SendTake(PlayerIdentity who)
    {
        if (takePending) return false;
        takePending = true;
        PlayerInventory inv = who.Inventory;
        WorldRequests.Send(TakeRequest, new RequestArgs().S(netKey), reply =>
        {
            if (this != null) takePending = false;
            if (reply.Ok)
            {
                string id = reply.Result.Str(0), noteTitle = reply.Result.Str(1), noteContent = reply.Result.Str(2);
                LoreLibrary.GetOrCreate().RegisterNote(id, noteTitle, noteContent);   // this machine's copy (journal, reading)
                if (inv != null) inv.AddItem(noteTitle, 1, "", noteContent);
                if (AdventureJournalUI.Instance != null)
                    AdventureJournalUI.Instance.LogGameEvent($"J'ai trouvé une note : « {noteTitle} ». {noteContent}");
                if (this != null) Destroy(gameObject);
            }
            WorldRequests.Show(reply);
        });
        return true;
    }

    /// <summary>Host: args (note key). Result: note id, title, content.</summary>
    static void HostTake(RequestActor actor, RequestArgs args, RequestReply reply)
    {
        LoreNote note = placed.Find(n => n != null && n.netKey == args.Str(0));
        if (note == null) { reply.Refuse("Quelqu'un a déjà pris cette note.", NotificationType.Info); return; }
        if (!actor.Within(note.transform.position, RemoteReach)) { reply.Refuse("Vous êtes trop loin de la note."); return; }
        LoreLibrary.GetOrCreate().RegisterNote(note.noteId, note.title, note.content);   // the group's knowledge (the host's NPCs)
        reply.Result.S(note.noteId).S(note.title).S(note.content);
        reply.Done($"Note trouvée : {note.title}");
        Destroy(note.gameObject);
        NetWorldObjects.MarkDirty();
    }

    /// <summary>One note still in the host's world.</summary>
    [System.Serializable]
    public class NetEntry
    {
        public string key;
        public string id;
        public string title;
        public string content;
    }

    /// <summary>Host: the notes still lying in the world, with their content.</summary>
    internal static System.Collections.Generic.List<NetEntry> NetCapture()
    {
        var list = new System.Collections.Generic.List<NetEntry>();
        foreach (LoreNote n in placed)
            if (n != null && n.isActiveAndEnabled)
                list.Add(new NetEntry { key = n.netKey, id = n.noteId, title = n.title, content = n.content });
        return list;
    }

    /// <summary>Client: a note gone on the host goes here; the others take the host's content.</summary>
    internal static void NetApply(System.Collections.Generic.List<NetEntry> list)
    {
        var byKey = new System.Collections.Generic.Dictionary<string, NetEntry>();
        if (list != null) foreach (NetEntry e in list) if (e != null && e.key != null) byKey[e.key] = e;
        for (int i = placed.Count - 1; i >= 0; i--)
        {
            LoreNote n = placed[i];
            if (n == null || !n.isActiveAndEnabled) continue;   // an inactive one is not in the host's list either
            if (!byKey.TryGetValue(n.netKey, out NetEntry e)) { Destroy(n.gameObject); continue; }
            n.noteId = e.id;
            n.title = e.title;
            n.content = e.content;
            n.netSynced = true;
        }
    }
}
