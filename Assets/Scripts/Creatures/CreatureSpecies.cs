using UnityEngine;

/// <summary>Especes de creatures connues du jeu.</summary>
public enum CreatureSpeciesId { Unknown, Velociraptor, TRex, Brachiosaurus, Rabbit, Bear, Protoceratops, Triceratops, Ankylosaurus }

/// <summary>
/// Identification de l'espece d'une creature a partir du nom de son objet
/// (« Velociraptor », « TRex (2) »...) et noms francais pour les prompts IA.
/// Table explicite : le nom de l'objet n'est jamais formate tel quel.
/// </summary>
public static class CreatureSpecies
{
    public static CreatureSpeciesId Identify(CreatureBrain creature)
    {
        return creature != null ? Identify(creature.name) : CreatureSpeciesId.Unknown;
    }

    public static CreatureSpeciesId Identify(string objectName)
    {
        if (string.IsNullOrEmpty(objectName)) return CreatureSpeciesId.Unknown;
        string n = objectName.ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
        if (n.Contains("raptor")) return CreatureSpeciesId.Velociraptor;
        if (n.Contains("trex") || n.Contains("tyranno")) return CreatureSpeciesId.TRex;
        if (n.Contains("brachio")) return CreatureSpeciesId.Brachiosaurus;
        if (n.Contains("rabbit") || n.Contains("lapin")) return CreatureSpeciesId.Rabbit;
        if (n.StartsWith("bear")) return CreatureSpeciesId.Bear;
        if (n.Contains("protocera")) return CreatureSpeciesId.Protoceratops;
        if (n.Contains("tricera")) return CreatureSpeciesId.Triceratops;
        if (n.Contains("ankylo")) return CreatureSpeciesId.Ankylosaurus;
        return CreatureSpeciesId.Unknown;
    }

    /// <summary>Nom francais au pluriel (« vélociraptors »).</summary>
    public static string PluralName(CreatureSpeciesId species)
    {
        switch (species)
        {
            case CreatureSpeciesId.Velociraptor:  return "vélociraptors";
            case CreatureSpeciesId.TRex:          return "T-rex";
            case CreatureSpeciesId.Brachiosaurus: return "brachiosaures";
            case CreatureSpeciesId.Rabbit:        return "lapins";
            case CreatureSpeciesId.Bear:          return "ours";
            case CreatureSpeciesId.Protoceratops: return "protocératops";
            case CreatureSpeciesId.Triceratops:   return "tricératops";
            case CreatureSpeciesId.Ankylosaurus:  return "ankylosaures";
            default:                              return "bêtes sauvages";
        }
    }

    /// <summary>Nom francais avec article indefini (« un vélociraptor »).</summary>
    public static string WithArticle(CreatureSpeciesId species)
    {
        switch (species)
        {
            case CreatureSpeciesId.Velociraptor:  return "un vélociraptor";
            case CreatureSpeciesId.TRex:          return "un T-rex";
            case CreatureSpeciesId.Brachiosaurus: return "un brachiosaure";
            case CreatureSpeciesId.Rabbit:        return "un lapin";
            case CreatureSpeciesId.Bear:          return "un ours";
            case CreatureSpeciesId.Protoceratops: return "un protocératops";
            case CreatureSpeciesId.Triceratops:   return "un tricératops";
            case CreatureSpeciesId.Ankylosaurus:  return "un ankylosaure";
            default:                              return "une bête sauvage";
        }
    }

    /// <summary>Nom francais au singulier, sans article (« vélociraptor »).</summary>
    public static string SingularName(CreatureSpeciesId species)
    {
        string withArticle = WithArticle(species);
        int space = withArticle.IndexOf(' ');
        return space >= 0 ? withArticle.Substring(space + 1) : withArticle;
    }
}
