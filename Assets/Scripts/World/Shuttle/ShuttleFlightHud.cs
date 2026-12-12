using UnityEngine;

/// <summary>
/// Petit tableau de bord IMGUI (OnGUI) pendant le pilotage : vitesse, moteur,
/// flight assist, limiteur / regulateur et jauge de poussee. Equivalent minimal
/// du VehicleDashboard "SHIP" de DyingStar. Provisoire : a remplacer par un
/// panel UGUI si le pilotage devient une feature centrale.
/// </summary>
public static class ShuttleFlightHud
{
    static GUIStyle style;

    public static void Draw(float speedMs, bool engineOn, bool assistOn, ShuttleSpeedControl speed, float thrustShare)
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 16,
                richText = true,
                padding = new RectOffset(10, 10, 8, 8),
            };
        }

        string engine = engineOn ? "<color=#7CFC7C>ON</color>" : "<color=#FF6060>OFF</color>";
        string assist = assistOn ? "<color=#7CFC7C>ON</color>" : "<color=#FFB040>OFF (derive)</color>";
        string regulation;
        if (speed.CruiseOn) regulation = $"<color=#7CFC7C>REGULATEUR {speed.SetSpeed * 3.6f:0} km/h</color>";
        else if (speed.LimiterOn) regulation = $"<color=#FFB040>LIMITEUR {speed.SetSpeed * 3.6f:0} km/h</color>";
        else regulation = $"consigne {speed.SetSpeed * 3.6f:0} km/h";

        string text =
            $"<b>{speedMs * 3.6f:0} km/h</b>\n" +
            $"Moteur {engine}   Assist {assist}\n" +
            $"{regulation}\n" +
            $"Poussee {Mathf.RoundToInt(thrustShare * 100f)} %";

        GUI.Box(new Rect(20f, Screen.height - 130f, 320f, 110f), text, style);
    }
}
