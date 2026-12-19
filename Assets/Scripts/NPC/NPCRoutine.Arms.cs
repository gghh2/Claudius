using UnityEngine;

/// <summary>
/// The guards' and the hunters' arms (BUG-20261217-215323 « les gardes n'ont pas d'armes, pas de lances »), sober:
///   - a guard (a SecurityArea trade: garde, soldat, guetteur, sentinelle...) holds its spear at rest in the right
///     hand while it stands guard or makes its rounds at its post (Errand.Work), goes to look at a happening
///     (Errand.Watch) or the hamlet is alarmed (NPCRoutine.Alarm.cs); the spear is on its back the rest of the day:
///     on the way, at a meal, seated, climbing to the lookout (the lookout keeps it on the back up there too), the
///     lantern in hand at night, a tool in hand;
///   - a hunter by trade (chasseur, pisteur..., <see cref="NPCWorkplaces.IsHunterRole"/>) carries a bow or a spear
///     on the back (by its name, stable; the spear when the bow has no model); the hunt's spear (NPCRoutine.Hunt.cs)
///     still goes on the back during a hunt;
///   - on its night watch at the fire (NPCRoutine.NightWatch.cs), a guard stands with its spear in hand; its lantern
///     already in the right hand, the spear goes in the left one;
///   - fighting a beast (<see cref="NPCDefender"/>), the spear is the fight's (<see cref="NPCStrikePose"/>): neither
///     this hand spear nor the back spear then.
/// Nothing is changed in a bed, indoors (the body is hidden) or away. Not saved: read from the role and the state.
/// Hooks: NPCRoutine.Chores.cs LateUpdate (<see cref="UpdateArms"/>), NPCRoutine.Hunt.cs (<see cref="ApplyBackArms"/>).
/// </summary>
public partial class NPCRoutine
{
    enum ArmsRole { Unknown, None, Guard, HunterSpear, HunterBow }

    ArmsRole armsRole;
    string armsRoleOf;           // the npcRole the arms were read from (a role renamed by the AI is read again)
    bool armsSpearOnBack, armsBowOnBack;
    GameObject guardSpear;       // the guard's spear in hand, built on first need
    bool guardSpearFailed;       // no humanoid right hand: never tried again
    GameObject guardSpearLeft;   // the night watch's spear in the left hand (the lantern is in the right one)
    bool guardSpearLeftFailed;
    NPCDefender armsDefender;

    /// <summary>Every frame (LateUpdate): the guard's spear in hand or on the back, the hunter's weapon on the back.</summary>
    void UpdateArms()
    {
        ArmsRole role = ReadArmsRole();
        if (role == ArmsRole.None)
        {
            if (armsSpearOnBack || armsBowOnBack || guardSpear != null || guardSpearLeft != null)
            {
                armsSpearOnBack = armsBowOnBack = false;
                ShowGuardSpear(false);
                ShowGuardSpearLeft(false);
                ApplyBackArms();
            }
            return;
        }
        if (sheltered) return;   // indoors: the body is hidden, the gear left as it is

        if (armsDefender == null) TryGetComponent(out armsDefender);
        bool fighting = armsDefender != null && armsDefender.IsEngaged;
        bool lying = Current == State.Rest && !(inVigil && !napping);   // asleep by the fire: nothing (the vigil, seated, keeps it on the back)
        bool shown = !lying && Current != State.Away && Current != State.Sheltered;
        bool duty = role == ArmsRole.Guard && shown && !fighting && GuardOnDuty();
        bool hand = duty && HandsFreeForArms();
        // On the night watch, standing by the fire with its lantern: the spear in the other hand.
        bool left = duty && !hand && OnNightWatch && LanternShown && !Posed && !daySeated && lookoutPhase == LookoutPhase.None;

        ShowGuardSpear(hand);
        ShowGuardSpearLeft(left);
        armsSpearOnBack = shown && !hand && !left && !fighting && (role == ArmsRole.Guard || role == ArmsRole.HunterSpear);
        armsBowOnBack = shown && role == ArmsRole.HunterBow;
        ApplyBackArms();
    }

    /// <summary>The back spear (the hunt's or its own) and the bow, on the back rack (NPCBackGear).</summary>
    void ApplyBackArms()
    {
        bool fighting = armsDefender != null && armsDefender.IsEngaged;
        bool spear = (HuntSpearShown || armsSpearOnBack) && !fighting;
        bool bow = armsBowOnBack;
        NPCBackGear gear = BackGearRack(spear || bow);
        if (gear == null) return;
        gear.Set(BackItem.Spear, spear);
        gear.Set(BackItem.Bow, bow);
    }

    /// <summary>The role's arms, read again when the role text changes.</summary>
    ArmsRole ReadArmsRole()
    {
        string role = npc != null ? npc.npcRole : null;
        if (armsRole != ArmsRole.Unknown && ReferenceEquals(role, armsRoleOf)) return armsRole;
        armsRoleOf = role;
        if (NPCWorkplaces.TryGetWorkType(role, out QuestZoneType type) && type == QuestZoneType.SecurityArea) armsRole = ArmsRole.Guard;
        else if (NPCWorkplaces.IsHunterRole(role)) armsRole = HunterWeapon();
        else armsRole = ArmsRole.None;
        return armsRole;
    }

    /// <summary>A hunter's own weapon: the bow for about half of them (by name), the spear without a bow model.</summary>
    ArmsRole HunterWeapon()
    {
        HeldWeaponProps props = HeldWeaponProps.Load();
        if (props == null || props.bow == null || props.bow.prefab == null) return ArmsRole.HunterSpear;
        int h = 0;
        foreach (char c in NpcName) h = h * 31 + c;
        return (h & 1) == 0 ? ArmsRole.HunterBow : ArmsRole.HunterSpear;
    }

    /// <summary>On guard: at its post (standing, its rounds, a chat there), going to see a happening, the hamlet alarmed.</summary>
    bool GuardOnDuty()
    {
        if (IsAlarmed || OnNightWatch) return true;   // woken by an alarm, or keeping the night watch (NightWatch.cs)
        if (Current == State.Travel) return travelErrand == Errand.Watch;   // walking to its post: on the back
        return CurrentErrand == Errand.Work || CurrentErrand == Errand.Watch;
    }

    /// <summary>The right hand is free: not seated, no lantern, no tool, not eating, not on the lookout's ladder.</summary>
    bool HandsFreeForArms()
    {
        return !Posed && !daySeated && !LanternShown && lookoutPhase == LookoutPhase.None && !choreBout
               && !ToolInHands && Time.time >= needsBusyUntil;   // a tool put away at the belt / on the back leaves it free (outil_dos)
    }

    void ShowGuardSpear(bool on)
    {
        if (on && guardSpear == null && !guardSpearFailed)
        {
            Animator body = animator != null ? animator.GetComponent<Animator>() : null;
            if (body == null) return;   // the model is not up yet: tried again next frame
            GameObject spear = NPCChoreTools.BuildSpear();   // at rest: tip high, the butt below the fist
            if (spear != null && NPCChoreTools.Attach(spear, body, HumanBodyBones.RightHand)) guardSpear = spear;
            else
            {
                if (spear != null) Destroy(spear);
                guardSpearFailed = true;
            }
        }
        if (guardSpear != null && guardSpear.activeSelf != on) guardSpear.SetActive(on);
    }

    void ShowGuardSpearLeft(bool on)
    {
        if (on && guardSpearLeft == null && !guardSpearLeftFailed)
        {
            Animator body = animator != null ? animator.GetComponent<Animator>() : null;
            if (body == null) return;
            GameObject spear = NPCChoreTools.BuildSpear();
            if (spear != null && NPCChoreTools.Attach(spear, body, HumanBodyBones.LeftHand)) guardSpearLeft = spear;
            else
            {
                if (spear != null) Destroy(spear);
                guardSpearLeftFailed = true;
            }
        }
        if (guardSpearLeft != null && guardSpearLeft.activeSelf != on) guardSpearLeft.SetActive(on);
    }
}
