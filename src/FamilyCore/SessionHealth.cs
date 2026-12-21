namespace FamilyPC;

// Keep the on-disk reading compatible with earlier releases. The warning and
// console state travel together even if a browser or network receipt is pending.
public static class SessionHealth
{
    public static Protection SessionStatus(this Reading reading)
    {
        if(!string.IsNullOrWhiteSpace(reading.Warning))return Protection.Missing(reading.Warning);
        return reading.State switch
        {
            "active" or "idle"=>Protection.Verified("Windows session readable"),
            "locked"=>Protection.Verified("Windows session locked"),
            "away"=>Protection.Verified("No active console session for this child"),
            _=>Protection.Missing("Cannot read the Windows session.")
        };
    }

    public static Dictionary<string,string> Issues(this Reading reading)
    {
        var issues=reading.Coverage?.Issues()??new();
        if(reading.SessionStatus() is {State:"unavailable"} status)issues["Session control"]=status.Detail;
        return issues;
    }
}

// Windows accepts disconnect requests asynchronously. A successful call is
// not proof that the child actually reached sign-in.
public sealed class SessionWatch
{
    private (int Id,DateTimeOffset At)? requested;
    public string? Observe(int? waiting,DateTimeOffset now)
    {
        if(waiting is not int session){requested=null;return null;}
        if(requested is not {} previous || previous.Id!=session || previous.At>now)
            requested=(session,now);
        else if(now-previous.At>=TimeSpan.FromSeconds(10))
            return "Windows has not confirmed the return to sign-in. Check the PC.";
        return null;
    }
}

public sealed partial class History
{
    public void ProtectionChange(string child,string kind,Protection? previous,Protection current,DateTimeOffset now)
    {
        if(current.State=="unavailable" && current!=previous)
            Event(child,"alert",kind,current.Detail,now);
        if(previous?.State=="unavailable" && current.State is "verified" or "applied")
            Event(child,"recovered",kind,current.Detail,now);
    }
}
