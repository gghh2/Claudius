using UnityEngine;

/// <summary>Steps of the guided start (SPEC_debut_de_partie §3.3 + user decision 7). Saved as an int: append only.</summary>
public enum GuidedStep
{
    Talk = 0,
    Gather = 1,
    Arrows = 2,
    Hide = 3,
    Meal = 4,
    Fishing = 5,
    Shop = 6,
    Defense = 7,
    Sleep = 8,
    Done = 9,
}

/// <summary>
/// Data of the guided start: the fixed mentor (user decision 3), the scripted mission texts, the
/// mentor's prompt lines (never a key: keys belong to the hints) and the completion lines.
/// Tune the texts here, not in the director.
/// </summary>
public static class GuidedStartSteps
{
    // ----- Fixed mentor -----
    public const string MentorName = "Oriane Fauvel";
    public const string MentorRole = "Chasseuse";
    public const string MentorDescription =
        "Chasseuse d'une quarantaine d'années, voix posée, patiente avec les nouveaux venus. Parle peu mais juste, " +
        "aime transmettre le pistage appris de son père. Pragmatique, un humour sec, jamais méprisante.";
    public static readonly Color MentorColor = new Color(0.72f, 0.45f, 0.22f);

    // ----- Fixed arrival hamlet (user decision of 2026-12-16) -----
    /// <summary>
    /// Zone id of the hamlet every guided start arrives at (NPCHamlet.ZoneId, case and accents ignored; the display
    /// name « Le Poste de garde » works too). Missing from the scene -> the didactic score picks one, as before.
    /// Le Poste de garde (user decision of 2026-12-16, instead of l'Herboristerie): 245 m from the scene start
    /// (35, -187), well over GuidedStartAdapters.MinArrivalFromStartMeters (150 m): a visible journey. The player comes
    /// from l'Ancien labyrinthe (125 m, the nearest hamlet at 60 m or more), on the south-west side. Its hide rack is
    /// 11 m from the fire, a woodpile, vegetable beds and a tin shelter around, the watchtower (lookout) and the NavMesh
    /// pilot zone; the nearest shop is at le Marché (~150 m: the shop lesson names it), rabbits are ensured near the fire.
    /// </summary>
    public const string ArrivalHamletZoneId = "poste_de_garde";

    // ----- Gather step -----
    public const int GatherBranches = 3;
    public const int GatherFibres = 2;
    public const int GatherFlints = 1;
    public static int GatherTotal => GatherBranches + GatherFibres + GatherFlints;

    /// <summary>Snake_case id carried by the quest token (objectName): ties a journal quest to its step.</summary>
    public static string IdOf(GuidedStep step) => "apprentissage_" + step.ToString().ToLowerInvariant();

    public static bool TryParse(string objectName, out GuidedStep step)
    {
        step = GuidedStep.Done;
        if (string.IsNullOrEmpty(objectName)) return false;
        for (GuidedStep s = GuidedStep.Gather; s < GuidedStep.Done; s++)
            if (IdOf(s) == objectName) { step = s; return true; }
        return false;
    }

    /// <summary>Progress units of a step (journal x / y).</summary>
    public static int Quantity(GuidedStep step) => step == GuidedStep.Gather ? GatherTotal : 1;

    /// <summary>Scripted mission sentence (journal and proposal): the AI never writes it.</summary>
    public static string Mission(GuidedStep step)
    {
        switch (step)
        {
            case GuidedStep.Gather:  return $"Ramasser {GatherBranches} branches, {GatherFibres} fibres végétales et {GatherFlints} silex";
            case GuidedStep.Arrows:  return "Fabriquer des flèches";
            case GuidedStep.Hide:    return "Rapporter une peau, de lapin de préférence";
            case GuidedStep.Meal:    return "Griller de la viande et la manger au feu";
            case GuidedStep.Fishing: return "Pêcher un poisson";
            case GuidedStep.Shop:    return "Acheter quelque chose à un marchand";
            case GuidedStep.Defense: return "Aider à défendre le hameau contre les prédateurs";
            case GuidedStep.Sleep:   return "Passer la nuit au hameau";
            default:                 return string.Empty;
        }
    }

    /// <summary>What the mentor knows of the step, for her own words (chat prompt). No key, no command.</summary>
    public static string MentorBrief(GuidedStep step)
    {
        switch (step)
        {
            case GuidedStep.Talk:
                return "Vous venez de repérer le nouvel arrivant. Accueillez-le simplement et proposez-lui de lui montrer comment on vit ici.";
            case GuidedStep.Gather:
                return "Première leçon : ramasser des branches, des fibres végétales et un silex autour du hameau. " +
                       "Ces matériaux serviront ensuite à fabriquer des flèches ; il les garde.";
            case GuidedStep.Arrows:
                return "Deuxième leçon : fabriquer des flèches à la main, avec une branche, un silex et une fibre.";
            case GuidedStep.Hide:
                return "Troisième leçon : chasser un petit gibier, s'approcher accroupi, tirer, puis dépecer la carcasse " +
                       "et vous rapporter la peau. Vous lui prêtez votre vieil arc pour cela.";
            case GuidedStep.Meal:
                return "Quatrième leçon : griller la viande au feu, s'asseoir et manger. La faim et la soif ne pardonnent pas ici.";
            case GuidedStep.Fishing:
                return "Cinquième leçon : pêcher un poisson à la rivière ou à l'étang le plus proche. " +
                       "Vous lui donnez une ligne s'il n'en a pas ; on lance, on attend la touche, puis on ferre au bon moment.";
            case GuidedStep.Shop:
                return "Sixième leçon : acheter quelque chose à un marchand, pour savoir ce qui se troque et à quel prix.";
            case GuidedStep.Defense:
                return "Septième leçon : des prédateurs rôdent autour des réserves la nuit. Il doit aider à les chasser " +
                       "(le bruit, le feu ou une arme les font fuir).";
            case GuidedStep.Sleep:
                return "Dernière leçon : passer la nuit à l'abri au hameau, près du feu ou sous un toit, pour reprendre des forces.";
            default:
                return string.Empty;
        }
    }

    /// <summary>What the player did once the step is done, for the mentor's words at the hand-in (chat prompt).</summary>
    public static string Accomplished(GuidedStep step)
    {
        switch (step)
        {
            case GuidedStep.Gather:  return "il a ramassé les branches, les fibres végétales et le silex demandés, et il les garde pour ses flèches";
            case GuidedStep.Arrows:  return "il a fabriqué ses premières flèches";
            case GuidedStep.Hide:    return "il a chassé, dépecé le gibier et vous rapporte une peau";
            case GuidedStep.Meal:    return "il a grillé de la viande au feu et l'a mangée";
            case GuidedStep.Fishing: return "il a pêché un poisson";
            case GuidedStep.Shop:    return "il a acheté quelque chose à un marchand";
            case GuidedStep.Defense: return "il a aidé à chasser les prédateurs qui rôdaient autour du hameau";
            case GuidedStep.Sleep:   return "il a passé la nuit à l'abri au hameau";
            default:                 return "il a fait ce que vous lui avez demandé";
        }
    }

    /// <summary>The hand-in takes something from the player: only the hide (removed by the director). Every other step: nothing.</summary>
    public static bool HandInTakesItem(GuidedStep step) => step == GuidedStep.Hide;

    /// <summary>Scripted line of the mentor when a step is handed in.</summary>
    public static string CompletionLine(GuidedStep step, string mentor)
    {
        switch (step)
        {
            case GuidedStep.Gather:  return $"{mentor}: Bien. Gardez-les, on en fera des flèches.";
            case GuidedStep.Arrows:  return $"{mentor}: Elles voleront droit. Il vous faut maintenant du gibier.";
            case GuidedStep.Hide:    return $"{mentor}: Belle peau. Elle séchera au séchoir. Vous avez faim, je parie.";
            case GuidedStep.Meal:    return $"{mentor}: Ventre plein, tête claire. On continue quand vous voulez.";
            case GuidedStep.Fishing: return $"{mentor}: La rivière nourrit aussi. Ne l'oubliez pas les jours sans gibier.";
            case GuidedStep.Shop:    return $"{mentor}: Vous savez marchander maintenant. Gardez quelques pièces pour les mauvais jours.";
            case GuidedStep.Defense: return $"{mentor}: Vous n'avez pas reculé. Le hameau s'en souviendra.";
            case GuidedStep.Sleep:   return $"{mentor}: Vous voilà prêt. Prenez ma lance, elle vous servira mieux qu'à moi.";
            default:                 return $"{mentor}: Bien.";
        }
    }

    /// <summary>Black-screen line of a new game (user decision 1: on foot, from another hamlet).</summary>
    public static string ArrivalLine(string fromHamlet, string toHamlet)
    {
        if (!string.IsNullOrEmpty(fromHamlet) && !string.IsNullOrEmpty(toHamlet))
            return $"Après des jours de marche depuis {Lower(fromHamlet)}, vous arrivez {At(toHamlet)}.";
        return "Vous arrivez au hameau après des jours de marche.";
    }

    /// <summary>« à Marché », « au Poste de garde », « aux Sources », « à l'Oratoire ».</summary>
    static string At(string place)
    {
        if (place.StartsWith("Le ")) return "au " + place.Substring(3);
        if (place.StartsWith("Les ")) return "aux " + place.Substring(4);
        return "à " + Lower(place);
    }

    /// <summary>Leading article in lower case inside a sentence (« la Grange », « l'Oratoire »).</summary>
    static string Lower(string place)
    {
        foreach (string a in new[] { "Le ", "La ", "Les ", "L'" })
            if (place.StartsWith(a)) return a.ToLowerInvariant() + place.Substring(a.Length);
        return place;
    }

    public const string BeckonToast = "Quelqu'un vous fait signe près du feu.";

    /// <summary>Fact given to the mentor when the thread ends (her role is then removed).</summary>
    public static string ReleaseFact(bool gaveSpear) =>
        "Vous avez fini d'accueillir le nouvel arrivant : il sait désormais se débrouiller seul. " +
        (gaveSpear ? "Vous lui avez offert votre lance. " : "Vous lui avez offert des flèches. ") +
        "Vous êtes de nouveau une chasseuse du hameau parmi les autres ; ne lui proposez plus de leçon.";

    /// <summary>Adventure journal entry at the end of the thread.</summary>
    public static string JournalEntry(string mentor, string hamlet) =>
        $"{mentor} m'a appris à vivre ici" + (string.IsNullOrEmpty(hamlet) ? "" : ", à " + hamlet) +
        " : ramasser, fabriquer, chasser, cuire, me défendre et dormir à l'abri. Je suis libre d'aller où je veux.";
}
