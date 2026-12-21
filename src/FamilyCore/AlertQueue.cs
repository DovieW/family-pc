namespace FamilyPC;

// The permanent, sequenced event log is also the durable notification queue.
// Only an opaque subscription ID and a cursor are needed to resume delivery.
public sealed partial class History
{
    // A push contains a sequence number, never a household identifier.
    // Resolve it only after the dashboard has verified the paired phone.
    public FamilyEvent? ProgramEvent(Device device,long id)=>
        FindNotice(device,id) is {Kind:"product",Event:"installed" or "updated" or "removed"} item?item:null;

    public (string Child,DateOnly End)? WeeklyEvent(Device device,long id)
    {
        if(FindNotice(device,id) is not {Kind:"week",Event:"digest",Child.Length:>0} item)return null;
        var sent=DateOnly.FromDateTime(device.LocalTime(item.At));
        // The digest covers the last completed Monday through Sunday, including
        // when the first boot that week is on a day other than Monday.
        return (item.Child,WeekStart(sent).AddDays(-1));
    }

    private FamilyEvent? FindNotice(Device device,long id)
    {
        if(id<=0 || !File.Exists(path))return null;
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="PRAGMA user_version";
        if(Convert.ToInt64(cmd.ExecuteScalar())<2)return null;
        cmd.CommandText="""
            SELECT seq,child,event,kind,target,at,note,request_id FROM timeline
            WHERE seq=$id
            """;
        cmd.Parameters.AddWithValue("$id",id);
        using var reader=cmd.ExecuteReader();
        if(!reader.Read())return null;
        var item=ReadEvent(reader);
        return item.Child.Length==0 || device.Children.Any(child=>child.Id==item.Child)?item:null;
    }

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
        cmd.CommandText="SELECT COUNT(*) FROM requests WHERE status='pending' AND (kind NOT IN ('time','category','together','profile') OR created>=$day)";
        zone??=TimeZoneInfo.Utc;
        cmd.Parameters.AddWithValue("$day",now.HasValue?
            StartOf(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now.Value,zone).Date),zone):long.MinValue);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}
