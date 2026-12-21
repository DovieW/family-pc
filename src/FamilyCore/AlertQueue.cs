namespace FamilyPC;

// The permanent, sequenced event log is also the durable notification queue.
// Only an opaque subscription ID and a cursor are needed to resume delivery.
public sealed partial class History
{
    public long NewestEvent()
    {
        if(!File.Exists(path))return 0;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT COALESCE(MAX(seq),0) FROM timeline";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
    public FamilyEvent[] After(long cursor)
    {
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            SELECT seq,child,event,kind,target,at,NULL,NULL FROM timeline
            WHERE seq>$id ORDER BY seq LIMIT 100
            """;
        cmd.Parameters.AddWithValue("$id",cursor);
        using var reader=cmd.ExecuteReader();
        List<FamilyEvent> result=[];
        while(reader.Read())result.Add(ReadEvent(reader));
        return [..result];
    }
    public int Pending(DateTimeOffset? now=null,TimeZoneInfo? zone=null)
    {
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT COUNT(*) FROM requests WHERE status='pending' AND (kind!='time' OR created>=$day)";
        zone??=TimeZoneInfo.Utc;
        cmd.Parameters.AddWithValue("$day",now.HasValue?
            StartOf(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now.Value,zone).Date),zone):long.MinValue);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}
