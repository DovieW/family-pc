namespace FamilyPC;

// A slow Task Scheduler, device driver or local service must never stall the
// five-second session loop. There is at most one inspection, with no backlog.
internal sealed class HealthSampler(Func<ComputerOptions,bool,Task<Dictionary<string,string>>> inspect)
{
    private Task<Dictionary<string,string>>? running;
    private ComputerOptions? requested,last;
    private DateTimeOffset started,next;
    private bool warned;

    public Dictionary<string,string>? Poll(DateTimeOffset now,ComputerOptions options)
    {
        if(running!=null)
        {
            if(!running.IsCompleted)
            {
                if(warned || now-started<TimeSpan.FromSeconds(20))return null;
                warned=true;
                return new(){{"PC diagnostics","Check · Health checks are taking too long"}};
            }
            var completed=running;
            running=null;
            if(options==requested)
            {
                last=options;
                next=now.AddMinutes(1);
                if(completed.IsCompletedSuccessfully && !warned)
                {
                    var report=completed.Result;
                    report["PC diagnostics"]="Checked "+now.LocalDateTime.ToString("g");
                    return report;
                }
                _=completed.Exception;
                next=now.AddSeconds(5);
                return new(){{"PC diagnostics","Check · Health checks did not finish in time"}};
            }
            // Never display a late report from a disabled check.
            _=completed.Exception;
            last=null;
        }
        if(options==last && now<next && now>=started)return null;
        started=now;
        requested=options;
        warned=false;
        running=inspect(options,last?.Inventory!=true);
        return null;
    }
}
