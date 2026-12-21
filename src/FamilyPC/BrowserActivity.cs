using System.Collections.Concurrent;

namespace FamilyPC;

public sealed record BrowserSignal(string Version,bool Focused=false,bool Audible=false,string? Url=null,
    string? Title=null,bool Blocked=false,bool Probe=false)
{
    public void Validate()
    {
        Guard.That(Version.Length<=20 && System.Version.TryParse(Version,out var version) &&
            version.Major>=1 && (Url?.Length??0)<=8192 && (Title?.Length??0)<=320 &&
            (!Probe || !Focused && Url==null && Title==null && !Audible && !Blocked) &&
            (Focused || !Audible && Url==null && Title==null && !Blocked),
            "Invalid browser report.");
    }
}

public sealed record ReportingMode(string Level,bool Media,bool Required)
{
    public static ReportingMode From(ChildOptions o)=>new(
        o.Activity && o.WebHistory ? o.FullHistory?"full":"domains":"off",
        o.Activity && o.Accounting=="playback",o.InternetControl && o.Websites && o.RequireChrome);
}

public sealed record BrowserReading(DateTimeOffset At,string Version,PageSample? Page,bool Playing)
{
    public bool Alive(DateTimeOffset now) => (now-At).TotalSeconds is >=0 and <=75;
    public bool Current => System.Version.TryParse(Version,out var v) && v>=new Version(2,0,0);
}

// Reporting is limited to the foreground physical console. The SID comes from
// the pipe and is never selected by the extension.
public sealed class BrowserActivity
{
    private readonly ConcurrentDictionary<string,BrowserReading> latest=new();
    public BrowserReading? Read(string child)=>latest.GetValueOrDefault(child);
    public void Clear(string child)=>latest.TryRemove(child,out _);

    public ReportingMode Accept(string child, ChildOptions settings, BrowserSignal signal,
        DateTimeOffset now,bool active, History db,TimeZoneInfo zone)
    {
        signal.Validate();
        var mode=ReportingMode.From(settings);
        var previous=Read(child);
        if(signal.Probe)return mode;
        bool focused=active && signal.Focused;
        PageSample? sample=null;
        if(focused && mode.Level!="off" && PageInfo.Parse(signal.Url,signal.Title,mode.Level=="full") is {} page)
        {
            var old=previous?.Page;
            bool same=old!=null && previous!.Alive(now) && old.Page.Host==page.Host && old.Page.Url==page.Url &&
                old.Blocked==signal.Blocked;
            sample=same ? old! with {Page=page} : new(Guid.NewGuid().ToString("N"),now,page,signal.Blocked);
            if (!same || old!.Page!=page)
            {
                db.Seen(child,sample,zone);
                if(signal.Blocked)db.Event(child,"blocked","site",page.Host,now);
            }
        }
        latest[child]=new(now,signal.Version,signal.Blocked?null:sample,focused && mode.Media && signal.Audible);
        return mode;
    }
}
