using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace FamilyPC;

public sealed record AlertOptions(bool Detailed=true,bool Requests=true,bool Reminders=true,bool Decisions=false,
    bool Expirations=true,bool Health=true,bool Blocked=false,string? QuietStart=null,string? QuietEnd=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool Programs=false,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool Digest=false)
{
    private static TimeOnly Parse(string? value)=>TimeOnly.ParseExact(value??"","HH:mm",CultureInfo.InvariantCulture);
    public void Validate()
    {
        if(QuietStart==null && QuietEnd==null)return;
        Guard.That(Parse(QuietStart)!=Parse(QuietEnd),"Choose different start and end times.");
    }
    public bool Quiet(TimeOnly local)=>QuietStart!=null && local.IsBetween(Parse(QuietStart),Parse(QuietEnd));

    internal PushNotice? Notice(FamilyEvent item,string child,int count,DateTimeOffset now)
    {
        if(item.At>now.AddMinutes(1) || item.At<now.AddHours(-12))return null;
        bool request=item.Event is "requested" or "cutoff" or "reminded";
        bool health=item.Event is "alert" or "recovered";
        string? title=item.Event switch
        {
            "digest" when Digest && item.Kind=="week"=>"Weekly digest ready",
            "cutoff" when Requests=>"Time is up",
            "requested" when Requests=>"New request",
            "reminded" when Reminders=>"Request reminder",
            "approved" or "declined" or "adult needed" when Decisions=>"Request "+item.Event,
            "expired" or "revoked" when Expirations && !Wish.EndsToday(item.Kind)=>"Permission "+item.Event,
            "alert" when Health=>"Check protection",
            "recovered" when Health=>"Protection restored",
            "blocked" when Blocked=>"Access blocked",
            "installed" or "updated" or "removed" when Programs && item.Kind=="product"=>"Program "+item.Event,
            _=>null
        };
        if(title==null)return null;
        string kind=item.Kind switch
        {
            "time"=>"Extra time","category"=>"Activity time","profile"=>"Change profile","together"=>"Use together",
            "hours"=>"Scheduled hours","usb"=>"USB drive","site"=>"Website",
            "app"=>"Program","internet"=>"Internet access","install"=>"Install a program","chrome"=>"Chrome reporting",
            "session"=>"Session control","companion"=>"Child dashboard","programs"=>"Program controls","storage"=>"USB storage",
            "browser"=>"Browser policy","chromeRecovery"=>"Chrome exception",
            "companionRecovery"=>"Recovery exception","computer"=>"PC health","product"=>item.Child.Length==0?"Computer":"Profile",_=>"Family PC"
        };
        // Never include URLs, titles, notes, device addresses or raw diagnostic messages.
        string target="";
        if(Detailed && !health && item.Target.Length>0)
        {
            try
            {
                target=item.Kind switch
                {
                    "site"=>Guard.Domain(item.Target),
                    "app" or "internet"=>Guard.App(item.Target),
                    "product" when item.Target.Length<=80 && item.Target.All(c=>char.IsLetterOrDigit(c) || " ._+()-".Contains(c))=>item.Target,
                    "install" when item.Target.Length<=60 && item.Target.All(c=>char.IsLetterOrDigit(c) || " ._+-".Contains(c))=>item.Target,
                    _=>""
                };
            }
            catch(InvalidDataException){}
        }
        var text=item.Event=="digest"?"Open Family PC to review the week.":Detailed?(item.Child.Length==0?"Shared PC":child)+" · "+kind+(target==""?"":" · "+target):"Open Family PC on your home network.";
        string id=item.Id.ToString(CultureInfo.InvariantCulture);
        string route=request?"inbox":health?"devices":item.Kind=="product"?"programs/"+id:
            item.Event=="digest"?"digest/"+id:"history";
        return new(title,text,route,"family-"+id,count);
    }
}

public sealed record AlertChoice(PushAddress? Address,AlertOptions Options);
internal sealed record Registration(string Id,PushAddress Address,AlertOptions Options,long From,DateTimeOffset Since,
    string? Test=null);
internal sealed record Delivery(string Id,long Through,string State="Ready",DateTimeOffset? At=null,
    DateTimeOffset? Retry=null,int Attempts=0,string? Tested=null,bool Expired=false,bool ExpirySent=false,[property:JsonIgnore] string? RetryTag=null);
internal sealed class Alerts(Files files,Device device,Pairings phones,bool demo=false)
{
    private readonly object gate=new();
    private string AddressFile(string id)=>files.PathOf("control/alerts-"+id+".json");
    private string StatusFile(string id)=>files.PathOf("reports/alerts-"+id+".json");
    // 0.5 reads both of the files above with strict JSON. Keep optional
    // extensions outside those records, scoped to a particular subscription.
    private string ProgramFile(string phone)=>files.PathOf("control/program-notices-"+phone+".json");
    private string DigestFile(string phone)=>files.PathOf("control/digest-notices-"+phone+".json");
    private string RetryFile(string phone)=>files.PathOf("reports/notice-attempt-"+phone+".json");
    private sealed record Attempt(string Id,long Through,int Attempts,DateTimeOffset? Retry,string Tag);
    private static T? Optional<T>(string path) where T:class
    {
        if(!File.Exists(path))return null;
        try{return Files.Read<T>(path);}
        catch(FileNotFoundException){return null;}
    }
    private Registration? Read(string id)
    {
        Guard.That(Guid.TryParseExact(id,"N",out _),"Choose a paired phone.");
        var value=Optional<Registration>(AddressFile(id));
        if(value==null)return null;
        return value with {Options=value.Options with {
            Programs=Optional<string>(ProgramFile(id))==value.Id,
            Digest=Optional<string>(DigestFile(id))==value.Id}};
    }
    private void Store(string phone,Registration value)
    {
        // Stop an old opt-in first. A new opt-in takes effect only after
        // its registration and all other preferences are in place.
        if(!value.Options.Programs)File.Delete(ProgramFile(phone));
        if(!value.Options.Digest)File.Delete(DigestFile(phone));
        Files.Write(AddressFile(phone),value with {Options=value.Options with {Programs=false,Digest=false}});
        if(value.Options.Digest)Files.Write(DigestFile(phone),value.Id);
        if(value.Options.Programs)Files.Write(ProgramFile(phone),value.Id);
    }
    private Delivery State(string phone,Registration registration)
    {
        var status=Optional<Delivery>(StatusFile(phone));
        if(status?.Id!=registration.Id)return new(registration.Id,registration.From);
        if(status.Attempts>0 && Optional<Attempt>(RetryFile(phone)) is {} attempt &&
            attempt.Id==status.Id && attempt.Through==status.Through && attempt.Attempts==status.Attempts &&
            attempt.Retry==status.Retry)return status with {RetryTag=attempt.Tag};
        return status;
    }

    internal object Status(string phone)
    {
        var settings=files.LoadPolicy(device).Checks.Notifications;
        string path=files.PathOf("push-public.json");
        var subscription=demo?null:Read(phone);
        var state=subscription==null?null:State(phone,subscription);
        return new
        {
            available=settings && !demo && File.Exists(path),enabled=settings,demo,
            subscribed=subscription!=null && state?.Expired!=true,expired=state?.Expired==true,
            key=!demo && File.Exists(path)?Files.Read<string>(path):null,
            options=subscription?.Options??new AlertOptions(),state=state?.State,at=state?.At
        };
    }
    public void Remove(string phone)
    {
        if(Guid.TryParseExact(phone,"N",out _))lock(gate)
        {
            File.Delete(AddressFile(phone));
            File.Delete(ProgramFile(phone));
            File.Delete(DigestFile(phone));
        }
    }

    public void Save(string phone,AlertChoice choice,DateTimeOffset now)
    {
        Guard.That(!demo && Guid.TryParseExact(phone,"N",out _),"Pair this phone first.");
        if(choice.Address==null){Remove(phone);return;}
        choice.Address.Validate();choice.Options.Validate();
        Guard.That(files.LoadPolicy(device).Checks.Notifications && File.Exists(files.PathOf("push-public.json")),
            "Enable phone alerts on the PC and wait for the worker.");
        lock(gate)
        {
            var active=phones.Active();
            Guard.That(active.Any(p=>p.Id==phone),"The pairing has expired.");
            Registration? existing=null;
            foreach(var paired in active)
            {
                var prior=Read(paired.Id);
                if(prior==null || prior.Address.Endpoint!=choice.Address.Endpoint)continue;
                Guard.That(!State(paired.Id,prior).Expired,
                    "This notification address expired. Reopen Phone alerts and enable a new subscription.");
                if(paired.Id!=phone)Remove(paired.Id);
                else if(prior.Address==choice.Address)existing=prior;
            }
            // Options belong to the same subscription. Preserve the queue cursor,
            // backoff and pending test when the phone hasn't rotated its keys.
            Store(phone,existing!=null?existing with {Options=choice.Options}:
                new Registration(Guid.NewGuid().ToString("N"),choice.Address,choice.Options,files.History.NewestEvent(),now));
        }
    }
    public void Test(string phone)
    {
        lock(gate)
        {
            var record=Read(phone)??throw new InvalidDataException("Turn on alerts for this phone first.");
            Guard.That(files.LoadPolicy(device).Checks.Notifications,"Phone alerts are off.");
            Guard.That(!State(phone,record).Expired,"Reopen Phone alerts and enable a new subscription.");
            Store(phone,record with {Test=Guid.NewGuid().ToString("N")});
        }
    }

    public async Task Tick(ECDsa? signing,HttpClient client,DateTimeOffset now,CancellationToken token)
    {
        var paired=phones.Active();
        var local=TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,device.Zone()).DateTime);
        var policy=files.LoadPolicy(device);
        var controls=policy.Checks;
        bool enabled=controls.Notifications;
        foreach(string file in Directory.EnumerateFiles(files.PathOf("control"),"alerts-*.json"))
        {
            var stale=Path.GetFileNameWithoutExtension(file)["alerts-".Length..];
            if(Guid.TryParseExact(stale,"N",out _) && !paired.Any(p=>p.Id==stale) && File.GetLastWriteTimeUtc(file)<now.AddMinutes(-1))
                Remove(stale);
        }
        // The dashboard owns subscriptions. The worker owns delivery status.
        // Discard the cursor of a removed or expired pairing, even while alerts are off.
        foreach(string file in Directory.EnumerateFiles(files.PathOf("reports"),"alerts-*.json"))
        {
            var id=Path.GetFileNameWithoutExtension(file)["alerts-".Length..];
            if(Guid.TryParseExact(id,"N",out _) && (!paired.Any(p=>p.Id==id) || !File.Exists(AddressFile(id))))
            {
                File.Delete(file);
                File.Delete(RetryFile(id));
            }
        }
        long? newest=null;
        long floor=files.NotificationFloor();
        int? pending=null;
        foreach(var phone in paired)
        {
            var registration=Read(phone.Id);
            if(registration==null)continue;
            var opts=registration.Options;
            opts.Validate();
            var state=State(phone.Id,registration);
            void Save(Delivery next)
            {
                if(state==next)return;
                if(next.RetryTag is {} tag)
                    Files.Write(RetryFile(phone.Id),new Attempt(next.Id,next.Through,next.Attempts,next.Retry,tag));
                Files.Write(StatusFile(phone.Id),next);
                if(next.RetryTag==null)File.Delete(RetryFile(phone.Id));
                state=next;
            }
            if(state.Expired)continue;
            long latest=newest??=files.History.NewestEvent();
            if(!enabled)
            {
                Save(state with{Through=latest,Tested=registration.Test,State="Paused",Retry=null,Attempts=0,RetryTag=null});
                continue;
            }
            if(state.State=="Paused" || state.Through<floor || state.Through>latest)
            {
                long resume=state.Through>latest ? (floor>0 ? floor : latest) : Math.Max(floor,state.Through);
                Save(state with{Through=Math.Min(resume,latest),State="Ready",Retry=null,Attempts=0,RetryTag=null});
            }
            if(signing==null || state.Retry>now)continue;
            bool test=registration.Test!=state.Tested;
            bool expiring=!test && phone.Expires<=now.AddDays(7) && !state.ExpirySent;
            PushNotice? notice=null;
            long cursor=state.Through;
            if(!test && !expiring && latest<=cursor)continue;
            int count=pending??=files.History.Pending(now,device.Zone());
            if(test)notice=new("Family PC","Alerts are working on this phone.","devices","family-test",count);
            else if(opts.Quiet(local))continue;
            else if(expiring)notice=new("Renew this pairing","Pair again on the home network within seven days.","devices","family-pair",count);
            else if(latest>cursor)
            {
                long skipped=cursor;
                foreach(var item in files.History.After(cursor))
                {
                    var name=item.Kind is ("computer" or "product") && item.Child.Length==0?device.Name:device.Children.FirstOrDefault(c=>c.Id==item.Child)?.Name;
                    bool staleTime=Wish.EndsToday(item.Kind) && item.Event is ("requested" or "cutoff" or "reminded") &&
                        TimeZoneInfo.ConvertTime(item.At,device.Zone()).Date<TimeZoneInfo.ConvertTime(now,device.Zone()).Date;
                    if(!staleTime && (item.Kind!="product" || controls.Inventory) && item.At>=registration.Since.AddSeconds(-1) && name!=null &&
                        (item.Event!="digest" || policy.Plan.For(item.Child).Features.Digest))
                        notice=opts.Notice(item,name,count,now);
                    if(notice!=null){cursor=item.Id;break;}
                    skipped=item.Id;
                }
                if(skipped>state.Through)Save(notice==null && state.Attempts>0?
                    state with {Through=skipped,Retry=null,Attempts=0,RetryTag=null,State="Ready"}:
                    state with {Through=skipped});
            }
            if(notice==null)continue;
            if(!files.LoadPolicy(device).Checks.Notifications || files.NotificationFloor()!=floor)return;
            if(Read(phone.Id)!=registration || !phones.Active().Any(p=>p.Id==phone.Id))continue;
            HttpStatusCode code=HttpStatusCode.ServiceUnavailable;
            try
            {
                using var request=WebPush.Request(signing,registration.Address,notice,now);
                using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
                code=response.StatusCode;
            }
            catch(Exception e) when(!token.IsCancellationRequested && e is HttpRequestException or OperationCanceledException){}
            if((int)code is >=200 and <300)
                Save(state with{Through=cursor,At=now,Retry=null,Attempts=0,RetryTag=null,State="Accepted by push service",
                    Tested=registration.Test,ExpirySent=state.ExpirySent||expiring});
            else if(code is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                Save(state with{Expired=true,At=now,Retry=null,Attempts=0,RetryTag=null,State="Subscription expired. Subscribe again."});
            else
            {
                // The previous event may since have expired or become muted.
                // Keep attempts with one event (or one explicit phone test).
                string key=test?"test-"+registration.Test:notice.Tag;
                int retry=state.RetryTag==key?state.Attempts+1:1;
                Save(retry>=6 ? state with {Through=cursor,Retry=now.AddMinutes(30),Attempts=0,RetryTag=null,Tested=registration.Test,
                    State="Check push delivery",At=now} :
                    state with {Attempts=retry,RetryTag=key,Retry=now.AddSeconds(15*Math.Pow(2,retry-1)),State="Retrying delivery",At=now});
            }
        }
    }
}

internal sealed class AlertWorker(Files files,Device device,LocalVault vault,ILogger<AlertWorker> log):ServiceLoop(log)
{
    protected override async Task RunLoop(CancellationToken token)
    {
        var delivery=new Alerts(files,device,new Pairings(files,TimeProvider.System));
        using var client=new HttpClient(new SocketsHttpHandler {AllowAutoRedirect=false,UseCookies=false,
            PooledConnectionLifetime=TimeSpan.FromMinutes(10)}){Timeout=TimeSpan.FromSeconds(8)};
        ECDsa? key=null;
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            do
            {
                try
                {
                    bool active=files.LoadPolicy(device).Checks.Notifications;
                    if(active)key??=WebPush.Open(files,vault);
                    else if(key!=null){key.Dispose();key=null;}
                    await delivery.Tick(key,client,DateTimeOffset.UtcNow,token);
                }
                catch(Exception error) when(!token.IsCancellationRequested)
                { log.LogWarning("Phone alerts need review ({Kind}).",error.GetType().Name); }
            }while(await timer.WaitForNextTickAsync(token));
        }
        finally{key?.Dispose();}
    }
}
