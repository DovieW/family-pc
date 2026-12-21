namespace FamilyPC;

public sealed record Protection(string State,string Detail)
{
    public static Protection Off(string why="Disabled by parent")=>new("disabled",why);
    public static Protection Pending(string why)=>new("configured",why);
    public static Protection Missing(string why)=>new("unavailable",why);
    // Display marker only. The worker always verifies restrictions independently.
    public static readonly Protection OfflineOnly=Verified("Exempt activities only · offline desktop verified");
    public static Protection Applied(string why)=>new("applied",why);
    public static Protection Verified(string why)=>new("verified",why);
}

public sealed record Coverage(Protection Companion,Protection Chrome,Protection Launch,Protection Internet,
    Protection Websites,Protection Storage,string? Domain=null,bool Playing=false)
{
    public Dictionary<string,string> Issues()
    {
        var issues=new Dictionary<string,string>();
        void Add(string name,Protection current)
        {
            if(current.State=="unavailable")issues[name]=current.Detail;
        }
        Add("Child dashboard",Companion);
        Add("Chrome reporting",Chrome);
        Add("Windows launch rules",Launch);
        Add("Internet controls",Internet);
        Add("Browser policy",Websites);
        Add("USB storage",Storage);
        return issues;
    }

    public Coverage Visible(ChildOptions options) => this with
    {
        Domain=options.Activity && options.WebHistory ? Domain : null,
        Playing=options.Activity && options.Accounting=="playback" && Playing
    };
}

public sealed record RecoveryActions(bool Restart,bool Lock,bool PauseChrome,Protection ChildApp,Protection Extension);

// One instance per enrolled profile. Closing Chrome or switching sessions is
// different from missing required reports while the browser is in use.
public sealed class Recovery
{
    private DateTimeOffset? appLost, chromeLost;
    private int attempts;
    private static readonly int[] Delays=[10,30,65,100];

    public RecoveryActions Check(Rule rule, DateTimeOffset now,bool enforce,bool unlocked,bool companion,
        bool chromeOpen,bool extension,string? version=null,DateTimeOffset? lastSignal=null,bool cutoffFailed=false)
    {
        var o=rule.Controls;
        var required=o.RequireChrome && o.Websites && o.InternetControl;
        bool recover=o.RecoverCompanion && enforce;
        bool needApp=o.Activity && o.AppLimits && o.RequireCompanion;
        if (!unlocked || companion) {appLost=null;attempts=0;}
        else if(appLost==null || appLost>now)appLost=now;
        if(!unlocked || !chromeOpen || extension && !cutoffFailed) chromeLost=null;
        else if(chromeLost==null || chromeLost>now)
            chromeLost=lastSignal.HasValue && now-lastSignal.Value<=TimeSpan.FromMinutes(2) && lastSignal<=now?lastSignal:now;
        var missing=(now-appLost)?.TotalSeconds??0;
        var browserGap=(now-chromeLost)?.TotalSeconds??0;
        bool restart=recover && appLost!=null && attempts<Delays.Length && missing>=Delays[attempts];
        if(restart) attempts++;
        bool lockSession=enforce && needApp && missing>=120 && !rule.Has("companionRecovery","",now);
        bool pause=enforce && required && browserGap>=120 && !rule.Has("chromeRecovery","",now);
        Protection appState=!unlocked?Protection.Pending("Waiting for child sign-in"):
            companion?Protection.Verified("Child dashboard connected"):
            lockSession?Protection.Missing("App reporting lost. Returning to sign-in."):
            rule.Has("companionRecovery","",now)?Protection.Missing("Parent recovery exception is active"):
            missing>=10?Protection.Missing(recover?"Attempting to recover the child dashboard":"No child dashboard connection"):
            Protection.Pending("Waiting for the child dashboard");
        Protection chromeState=!required && !(o.Requests && o.ChromeRequests) && !(o.Activity && o.WebHistory)
            ?Protection.Off():
            !unlocked || !chromeOpen?Protection.Pending("Waiting for an open Chrome window"):
            cutoffFailed?Protection.Missing(pause?"Chrome could not stop a limited tab. Internet suspension requested.":
                "Chrome could not stop an open tab after the website limit."):
            extension?Protection.Verified($"Reporting · v{version}"):
            pause?Protection.Missing("Chrome stopped reporting. Internet suspension requested."):
            rule.Has("chromeRecovery","",now)?Protection.Missing("Temporary internet exception active"):
            browserGap>=10?Protection.Missing("Missing or outdated extension report"):
            Protection.Pending("Waiting for an extension report");
        return new(restart,lockSession,pause,appState,chromeState);
    }

    public static Protection BrowserStatus(string state,ChildOptions options,bool enforce)
    {
        if(state is "conflict" or "error" or "retained")return Status(state,true);
        var controls=new List<string>();
        if(options.Websites)controls.Add("Chrome and Edge sites");
        if(options.BlockIncognito)controls.Add("Chrome Incognito");
        if(options.BlockGuest)controls.Add("Chrome Guest");
        if(controls.Count==0)return Protection.Off();
        if(state=="pending")return Status(state,true);
        if(!enforce || state=="preview")return Protection.Pending("Preview only");
        // The raw web field describes URL filtering. Chrome privacy rules can
        // be written even when both URL lists are explicitly off.
        return state=="written" || (state=="off" && !options.Websites)
            ? Protection.Applied(string.Join(" · ",controls)+". Verify in the browser.")
            : Protection.Missing("Check Windows browser policy.");
    }

    public static Protection Status(string state,bool enabled)=>state switch
    {
        "conflict" or "error" or "retained" => Protection.Missing("Policy needs review · "+state),
        _ when !enabled => Protection.Off(),
        "written"=>Protection.Applied("Windows policy written. Verify effective behavior."),
        "allowed"=>Protection.Applied("Storage rule released"),
        "pending"=>Protection.Pending("Waiting for the Windows profile"),
        "preview"=>Protection.Pending("Preview only"),
        _=>Protection.Missing("No current confirmation")
    };
}

public sealed class DayCutoff
{
    private DateOnly? day;
    private bool hadTime;
    public bool Reached(bool enforce,bool unlocked,Rule rule,Decision decision,DateOnly today)
    {
        bool active=enforce && unlocked && rule.Controls.CanAsk("time") && rule.Controls.AutoRequest;
        bool send=active && day==today && hadTime && decision.Reason=="limit";
        hadTime=active && decision.Reason=="available" && decision.Remaining>0;
        day=today;
        return send;
    }
}
