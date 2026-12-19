using Unity.Netcode;

/// <summary>
/// A quest token (<see cref="QuestToken"/>) on the wire: a client asks the host to accept a mission, the host
/// sends the token of a group quest so each client can rebuild its local quest objects (until the world is shared,
/// ETUDE_MULTIJOUEUR step 3). Nullable enums travel as -1.
/// </summary>
public struct NetQuestToken : INetworkSerializable
{
    public string QuestId, ObjectName, TargetName, ZoneName, Description;
    public int Type, ZoneType, ObjectType, Quantity;

    public static NetQuestToken From(QuestToken t) => new NetQuestToken
    {
        QuestId = t.questId,
        ObjectName = t.objectName,
        TargetName = t.targetName,
        ZoneName = t.zoneName,
        Description = NetQuestText.Clip(t.description),
        Type = (int)t.questType,
        ZoneType = t.zoneType.HasValue ? (int)t.zoneType.Value : -1,
        ObjectType = t.objectType.HasValue ? (int)t.objectType.Value : -1,
        Quantity = t.quantity,
    };

    public QuestToken ToToken() => new QuestToken((QuestType)Type, QuestId)
    {
        objectName = NetQuestText.OrNull(ObjectName),
        targetName = NetQuestText.OrNull(TargetName),
        zoneName = NetQuestText.OrNull(ZoneName),
        description = Description ?? "",
        zoneType = ZoneType >= 0 ? (QuestZoneType?)ZoneType : null,
        objectType = ObjectType >= 0 ? (QuestObjectType?)ObjectType : null,
        quantity = Quantity < 1 ? 1 : Quantity,
    };

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        NetQuestText.Str(s, ref QuestId);
        NetQuestText.Str(s, ref ObjectName);
        NetQuestText.Str(s, ref TargetName);
        NetQuestText.Str(s, ref ZoneName);
        NetQuestText.Str(s, ref Description);
        s.SerializeValue(ref Type);
        s.SerializeValue(ref ZoneType);
        s.SerializeValue(ref ObjectType);
        s.SerializeValue(ref Quantity);
    }
}

/// <summary>
/// One entry of the group quest journal as the host sends it to the clients (mirror of <see cref="JournalQuest"/>,
/// plus who accepted it and, while the quest runs on the host, its token).
/// </summary>
public struct NetQuestEntry : INetworkSerializable
{
    public string QuestId, Title, Description, Giver, Zone, ObjectName, AcceptedBy;
    public int Status, Type, Progress, Max;
    public bool HasToken;
    public NetQuestToken Token;

    public static NetQuestEntry From(JournalQuest q, string acceptedBy, QuestToken token)
    {
        var e = new NetQuestEntry
        {
            QuestId = q.questId,
            Title = NetQuestText.Clip(q.questTitle),
            Description = NetQuestText.Clip(q.description),
            Giver = q.giverNPCName,
            Zone = q.zoneName,
            ObjectName = q.objectName,
            AcceptedBy = acceptedBy,
            Status = (int)q.status,
            Type = (int)q.questType,
            Progress = q.currentProgress,
            Max = q.maxProgress,
            HasToken = token != null,
        };
        if (token != null) e.Token = NetQuestToken.From(token);
        return e;
    }

    /// <summary>Copies the entry into a journal quest (client mirror).</summary>
    public void ApplyTo(JournalQuest q)
    {
        q.questId = QuestId;
        q.questTitle = Title ?? "";
        q.description = Description ?? "";
        q.giverNPCName = NetQuestText.OrNull(Giver);
        q.zoneName = Zone ?? "";
        q.objectName = NetQuestText.OrNull(ObjectName);
        q.status = (QuestStatus)Status;
        q.questType = (QuestType)Type;
        q.currentProgress = Progress;
        q.maxProgress = Max;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        NetQuestText.Str(s, ref QuestId);
        NetQuestText.Str(s, ref Title);
        NetQuestText.Str(s, ref Description);
        NetQuestText.Str(s, ref Giver);
        NetQuestText.Str(s, ref Zone);
        NetQuestText.Str(s, ref ObjectName);
        NetQuestText.Str(s, ref AcceptedBy);
        s.SerializeValue(ref Status);
        s.SerializeValue(ref Type);
        s.SerializeValue(ref Progress);
        s.SerializeValue(ref Max);
        s.SerializeValue(ref HasToken);
        if (HasToken) Token.NetworkSerialize(s);
    }
}

/// <summary>String helpers of the quest messages (NGO cannot write a null string).</summary>
public static class NetQuestText
{
    /// <summary>Longest description sent (characters): one entry stays far below the transport payload.</summary>
    public const int MaxChars = 600;

    public static void Str<T>(BufferSerializer<T> s, ref string v) where T : IReaderWriter
    {
        if (s.IsWriter && v == null) v = "";
        s.SerializeValue(ref v);
    }

    public static string Clip(string v) => v != null && v.Length > MaxChars ? v.Substring(0, MaxChars) : v;

    public static string OrNull(string v) => string.IsNullOrEmpty(v) ? null : v;
}
