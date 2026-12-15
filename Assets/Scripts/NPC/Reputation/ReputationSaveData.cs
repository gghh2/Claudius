using System;
using System.Collections.Generic;

/// <summary>
/// Hamlet reputation in the save (<see cref="SaveGameManager"/>, SPEC_reputation). JsonUtility gives an
/// empty object for an older save: <see cref="hasData"/> is then false and every hamlet starts at 0.
/// </summary>
[Serializable]
public class ReputationSaveData
{
    [Serializable]
    public class HamletEntry
    {
        public string zoneId;
        public float score;
        public int lastContactDay;
    }

    [Serializable]
    public class BiasEntry
    {
        public string npcName;
        public float value;
    }

    [Serializable]
    public class DeedEntry
    {
        public int id;
        public string zoneId;
        public float delta;
        public string text;
        public int day;
    }

    [Serializable]
    public class GainEntry
    {
        public string zoneId;
        public int day;
        public float sold;
        public float gift;
    }

    public bool hasData;
    public List<HamletEntry> hamlets = new List<HamletEntry>();
    public List<BiasEntry> bias = new List<BiasEntry>();
    public List<DeedEntry> deeds = new List<DeedEntry>();
    /// <summary>« deedId|zoneId » already credited by gossip.</summary>
    public List<string> credited = new List<string>();
    public List<GainEntry> gains = new List<GainEntry>();
    public int nextDeedId = 1;
    public int lastDecayDay = -1;

    public static ReputationSaveData Capture()
    {
        var data = new ReputationSaveData { hasData = true, nextDeedId = HamletReputation.NextDeedId, lastDecayDay = HamletReputation.LastDecayDay };
        foreach (var kv in HamletReputation.AllScores)
            data.hamlets.Add(new HamletEntry { zoneId = kv.Key, score = kv.Value, lastContactDay = HamletReputation.LastContact(kv.Key) });
        foreach (var kv in HamletReputation.AllBias)
            data.bias.Add(new BiasEntry { npcName = kv.Key, value = kv.Value });
        foreach (HamletReputation.Deed d in HamletReputation.AllDeeds)
            data.deeds.Add(new DeedEntry { id = d.id, zoneId = d.zoneId, delta = d.delta, text = d.text, day = d.day });
        data.credited.AddRange(HamletReputation.AllCredited);
        foreach (var kv in HamletReputation.AllGains)
            data.gains.Add(new GainEntry { zoneId = kv.Key, day = kv.Value.day, sold = kv.Value.sold, gift = kv.Value.gift });
        return data;
    }

    /// <summary>Replaces the live reputation (an older save: everything back to 0).</summary>
    public static void Apply(ReputationSaveData data) => HamletReputation.Restore(data);
}
