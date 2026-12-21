namespace FamilyPC;

// A running service and a recent database write say nothing about whether
// this worker was able to apply the enrolled settings. Report only control
// categories. The updater also checks the actual process and release IDs.
internal sealed record ActivationHealth(string ReleaseId,int ProcessId,int Revision,long SampleMs,string[] Pending)
{
    public bool Ready=>Pending.Length==0;
    public static ActivationHealth Check(Device device,Policy policy,Usage usage,DateTimeOffset now,
        Func<string,bool>? chromeOpen=null)
    {
        var pending=new HashSet<string>();
        if(policy.Revision!=usage.Revision || (now-usage.Updated).TotalSeconds is < -5 or > 35)
            pending.Add("fresh worker report");
        foreach(var child in device.Children)
        {
            if(!usage.Now.TryGetValue(child.Id,out var r) || r.Coverage is not {} c)
            {
                pending.Add("child protection report");
                continue;
            }
            if(r.SessionStatus().State=="unavailable")pending.Add("session control");
            if(!device.Enforce)continue;
            var rule=policy.Rules[child.Id];
            var options=rule.Controls;
            bool active=r.State is "active" or "idle";
            // An unloaded user hive is expected before the first sign-in.
            // Launch and network policy can be checked even without a session.
            void Required(string name,Protection p,bool enabled,bool waitForProfile=false)
            {
                if(p.State=="unavailable" || (enabled && p.State is not ("applied" or "verified") &&
                    !(waitForProfile && r.State=="away" && p.State=="configured")) ||
                    (!enabled && p.State!="disabled"))pending.Add(name);
            }
            Required("Windows launch rules",c.Launch,options.ProgramControl);
            Required("internet controls",c.Internet,options.InternetControl);
            Required("browser policy",c.Websites,options.Websites || options.BlockIncognito || options.BlockGuest,true);
            Required("storage policy",c.Storage,rule.StorageBlocked(now),true);
            if(active && options.RequireCompanion && options.Activity && options.AppLimits && c.Companion.State!="verified")
                pending.Add("child dashboard");
            if(active && options.RequireChrome && options.InternetControl && options.Websites &&
                (c.Chrome.State=="unavailable" || (c.Chrome.State!="verified" &&
                    (r.App=="chrome" || chromeOpen?.Invoke(child.Id)==true))))pending.Add("Chrome reporting");
        }
        return new(new DirectoryInfo(AppContext.BaseDirectory).Name,Environment.ProcessId,usage.Revision,
            usage.Updated.ToUnixTimeMilliseconds(),[..pending.Order(StringComparer.Ordinal)]);
    }
}
