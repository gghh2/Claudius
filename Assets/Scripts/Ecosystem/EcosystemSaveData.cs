using System.Collections.Generic;

/// <summary>
/// Saved ecosystem: clock, territories and every animal (age, hunger,
/// health, last position). The live instances are rebuilt from it by the
/// level of detail of <see cref="EcosystemManager"/>.
/// </summary>
[System.Serializable]
public class EcosystemSaveData
{
    public float day;
    public int nextId;
    public List<EcosystemTerritory> territories = new List<EcosystemTerritory>();
    public List<AnimalRecord> animals = new List<AnimalRecord>();
}
