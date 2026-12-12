using System;
using UnityEngine;

/// <summary>
/// Touches de la navette + lecture clavier/souris -> ShuttleFlightInput.
/// Ancien Input Manager (Input.GetKey / KeyCode).
///
/// Les KeyCode sont ceux des CARACTERES AZERTY que le joueur voit (Z, Q, A...),
/// cf. commit d00994d. Le schema reprend DyingStar (W/S, A/D, Q/E en QWERTY =
/// Z/S, Q/D, A/E en AZERTY, Espace/Ctrl, X frein, M moteur, T limiteur,
/// Ctrl+T regulateur, molette = vitesse, clic droit tenu = vue libre).
/// </summary>
[Serializable]
public class ShuttleControls
{
    [Header("Embarquer / debarquer")]
    public KeyCode keyEnter = KeyCode.E;
    public KeyCode keyExit = KeyCode.F;

    [Header("Translation")]
    public KeyCode keyForward = KeyCode.Z;
    public KeyCode keyBackward = KeyCode.S;
    public KeyCode keyStrafeLeft = KeyCode.Q;
    public KeyCode keyStrafeRight = KeyCode.D;
    public KeyCode keyStrafeUp = KeyCode.Space;
    public KeyCode keyStrafeDown = KeyCode.LeftControl;

    [Header("Rotation (tangage / lacet = souris)")]
    public KeyCode keyRollLeft = KeyCode.A;
    public KeyCode keyRollRight = KeyCode.E;

    [Header("Systemes")]
    [Tooltip("Frein : ramene TOUS les axes au repos et stoppe les rotations.")]
    public KeyCode keyBrake = KeyCode.X;
    [Tooltip("Moteur ON/OFF. Coupe : ni poussee ni sustentation, la navette tombe. " +
        "M (Moteur) et pas I comme DyingStar : I ouvre l'inventaire dans Claudius.")]
    public KeyCode keyEngine = KeyCode.M;
    [Tooltip("Flight assist ON/OFF. OFF = derive spatiale (un axe relache garde sa vitesse).")]
    public KeyCode keyFlightAssist = KeyCode.V;
    [Tooltip("Limiteur de vitesse ON/OFF (seul). Avec Ctrl (keyStrafeDown) tenu : regulateur.")]
    public KeyCode keySpeedControl = KeyCode.T;
    [Tooltip("Bouton souris tenu pour la vue libre (0 gauche, 1 droit, 2 milieu).")]
    public int freeLookMouseButton = 1;

    [Header("Souris")]
    [Tooltip("Gain souris -> vitesse de rotation. Axe = (deplacement souris / seconde) x gain, " +
        "borne a -1..1. Avec la sensibilite Mouse X/Y par defaut (0.1), 0.03 = ~330 px/s pour " +
        "une rotation a pleine vitesse.")]
    public float mouseSteerGain = 0.03f;
    public bool invertMouseY = false;

    public bool FreeLookHeld => Input.GetMouseButton(freeLookMouseButton);

    public static Vector2 MouseDelta => new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));

    /// <summary>Lit l'input de vol de cette frame. La souris ne pilote pas pendant la vue libre.</summary>
    public ShuttleFlightInput ReadFlightInput(float deltaTime)
    {
        var input = new ShuttleFlightInput
        {
            throttle = Axis(keyBackward, keyForward),
            strafe = Axis(keyStrafeLeft, keyStrafeRight),
            lift = Axis(keyStrafeDown, keyStrafeUp),
            roll = Axis(keyRollLeft, keyRollRight),
            brake = Input.GetKey(keyBrake),
        };

        if (!FreeLookHeld && deltaTime > 0f)
        {
            // Deplacement souris -> vitesse (par seconde) -> axe -1..1 (rate command).
            Vector2 rate = MouseDelta / deltaTime * mouseSteerGain;
            input.yaw = Mathf.Clamp(rate.x, -1f, 1f);
            input.pitch = Mathf.Clamp(invertMouseY ? -rate.y : rate.y, -1f, 1f);
        }
        return input;
    }

    /// <summary>Ctrl+T : on teste la touche "descendre" (Ctrl gauche) ou Ctrl droit.</summary>
    public bool CruiseModifierHeld => Input.GetKey(keyStrafeDown) || Input.GetKey(KeyCode.RightControl);

    /// <summary>Crans de molette cette frame (+1 = plus vite).</summary>
    public static int ScrollNotches
    {
        get
        {
            float y = Input.mouseScrollDelta.y;
            return y > 0.01f ? 1 : (y < -0.01f ? -1 : 0);
        }
    }

    static float Axis(KeyCode negative, KeyCode positive)
    {
        float v = 0f;
        if (Input.GetKey(positive)) v += 1f;
        if (Input.GetKey(negative)) v -= 1f;
        return v;
    }
}
