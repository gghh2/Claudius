using UnityEngine;

/// <summary>
/// Debug overlay of the ecosystem (DebugSystem.Ecosystem): population per
/// species (total / live), births and deaths, curves over time, recent news,
/// and fast-forward buttons for the ecosystem clock (also Ctrl+PageUp /
/// Ctrl+PageDown). Added by <see cref="EcosystemManager"/>.
/// </summary>
public class EcosystemDebugOverlay : MonoBehaviour
{
    static readonly float[] Speeds = { 1f, 10f, 60f, 300f, 1000f };
    static readonly Color[] Colors =
    {
        new Color(0.95f, 0.85f, 0.55f), // rabbit
        new Color(0.45f, 0.85f, 0.45f), // brachiosaurus
        new Color(0.95f, 0.45f, 0.3f),  // raptor
        new Color(0.6f, 0.4f, 0.25f),   // bear
        new Color(0.85f, 0.25f, 0.85f), // T-rex
        Color.cyan, Color.white
    };

    Texture2D pixel;
    GUIStyle label;

    void Update()
    {
        if (!GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem)) return;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (!ctrl) return;
        if (Input.GetKeyDown(KeyCode.PageUp)) Shift(1);
        if (Input.GetKeyDown(KeyCode.PageDown)) Shift(-1);
    }

    static void Shift(int direction)
    {
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null) return;
        int index = 0;
        for (int i = 0; i < Speeds.Length; i++) if (Mathf.Approximately(Speeds[i], m.SimulationSpeed)) index = i;
        m.SimulationSpeed = Speeds[Mathf.Clamp(index + direction, 0, Speeds.Length - 1)];
        Debug.Log($"[Ecosystem] Vitesse de l'ecosysteme : x{m.SimulationSpeed}");
    }

    void OnGUI()
    {
        if (!GlobalDebugManager.IsDebugEnabled(DebugSystem.Ecosystem)) return;
        EcosystemManager m = EcosystemManager.Instance;
        if (m == null || !m.Initialized) return;
        if (pixel == null)
        {
            pixel = new Texture2D(1, 1);
            pixel.SetPixel(0, 0, Color.white);
            pixel.Apply();
            label = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true };
        }

        const float W = 420f, H = 330f;
        var box = new Rect(10f, Screen.height - H - 10f, W, H);
        GUI.color = new Color(0f, 0f, 0f, 0.75f);
        GUI.DrawTexture(box, pixel);
        GUI.color = Color.white;

        float y = box.y + 6f;
        GUI.Label(new Rect(box.x + 8f, y, W, 18f),
            $"<b>ECOSYSTEME</b>  jour {m.Model.Day:0.00}  {(EcosystemManager.IsDaytime ? "jour" : "nuit")}  x{m.SimulationSpeed:0}  vivants {m.LiveCount}/{m.Config.maxLiveAnimals}", label);
        y += 20f;

        for (int i = 0; i < m.Config.species.Count; i++)
        {
            EcosystemSpeciesProfile p = m.Config.species[i];
            if (p == null) continue;
            EcosystemManager.SpeciesStats s = m.Stats(p.species);
            string hex = ColorUtility.ToHtmlStringRGB(Colors[i % Colors.Length]);
            GUI.Label(new Rect(box.x + 8f, y, W, 18f),
                $"<color=#{hex}>{p.species,-14}</color> {m.Model.Count(p.species),3} ({m.LiveCountOf(p.species)} vivants)  " +
                $"nes {s.Births}  vieux {s.OldAge}  faim {s.Starved}  manges {s.Eaten}  chasses {s.Hunted}  tues {s.Kills}", label);
            y += 16f;
        }

        var graph = new Rect(box.x + 8f, y + 4f, W - 16f, 130f);
        DrawGraph(m, graph);
        y = graph.yMax + 4f;

        string news = EcosystemLore.BuildNewsLine();
        GUI.Label(new Rect(box.x + 8f, y, W - 16f, 34f), news.Length > 0 ? news : "(pas de nouvelles)", label);
        y += 36f;

        float bx = box.x + 8f;
        foreach (float speed in Speeds)
        {
            if (GUI.Button(new Rect(bx, y, 56f, 20f), "x" + speed)) m.SimulationSpeed = speed;
            bx += 60f;
        }
    }

    void DrawGraph(EcosystemManager m, Rect r)
    {
        GUI.color = new Color(1f, 1f, 1f, 0.08f);
        GUI.DrawTexture(r, pixel);
        var history = m.History;
        if (history.Count < 2) { GUI.color = Color.white; return; }

        int max = 1;
        foreach (EcosystemManager.HistorySample s in history)
            foreach (int c in s.Counts) max = Mathf.Max(max, c);

        int n = m.Config.species.Count;
        for (int sp = 0; sp < n; sp++)
        {
            GUI.color = Colors[sp % Colors.Length];
            for (int i = 0; i < history.Count; i++)
            {
                float x = r.x + r.width * i / (history.Count - 1);
                float v = sp < history[i].Counts.Length ? history[i].Counts[sp] : 0;
                float py = r.yMax - r.height * v / max;
                GUI.DrawTexture(new Rect(x, py - 1f, 2f, 2f), pixel);
            }
        }
        GUI.color = Color.white;
        GUI.Label(new Rect(r.x + 2f, r.y, 80f, 16f), max.ToString(), label);
        GUI.Label(new Rect(r.x + 2f, r.yMax - 16f, 200f, 16f), $"j {history[0].Day:0.0} → {history[history.Count - 1].Day:0.0}", label);
    }
}
