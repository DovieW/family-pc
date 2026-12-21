using FamilyPC;

internal static class ServiceChecks
{
    private sealed class Loop(Func<CancellationToken,Task> run) : ServiceLoop
    {
        internal Exception? Failure;
        protected override Task RunLoop(CancellationToken token)=>run(token);
        protected override void OnFailure(Exception error)=>Failure=error;
        internal Task Execute(CancellationToken token)=>ExecuteAsync(token);
    }

    internal static async Task Run(Action<bool,string> check)
    {
        const string admin="S-1-5-21-1-2-3-5555";
        check(AdminAccount.Issue(admin,admin,0x0200,true)==null &&
            AdminAccount.Issue(admin,admin,0x0200,false)?.Contains("Administrators")==true &&
            AdminAccount.Issue(admin,admin,0x0202,true)?.Contains("disabled")==true &&
            AdminAccount.Issue(admin,admin,0x0210,true)?.Contains("locked out")==true &&
            AdminAccount.Issue(admin,admin+"1",0x0200,true)?.Contains("matches")==true,
            "health distinguishes active local admin, demotion, disabled, locked and replaced account");
        if(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")=="github-hosted")
        {
            using var current=System.Security.Principal.WindowsIdentity.GetCurrent();
            check(current.User!=null && AdminAccount.Check(current.User.Value)==null,
                "Windows can validate the hosted runner administrator via local read-only APIs");
        }
        using var shutdown=new CancellationTokenSource();
        using var running=new Loop(t=>Task.Delay(Timeout.Infinite,t));
        var work=running.Execute(shutdown.Token);
        shutdown.Cancel();
        await work;
        check(running.Failure==null,"intentional service shutdown stays clean");
        using var stopped=new Loop(_=>Task.CompletedTask);
        await stopped.Execute(shutdown.Token);
        check(stopped.Failure==null,"orderly service stop does not request recovery");
        async Task ExpectFailure(Func<CancellationToken,Task> run,Type expected,string detail)
        {
            using var probe=new Loop(run);
            Exception? reason=null;
            try { await probe.Execute(default); } catch (Exception error) { reason=error; }
            check(reason?.GetType()==expected && reason==probe.Failure,detail);
        }
        await ExpectFailure(_=>Task.CompletedTask,typeof(InvalidOperationException),"a permanent service loop cannot silently finish");
        await ExpectFailure(_=>Task.FromException(new IOException()),typeof(IOException),"unexpected I/O errors trigger service recovery");
        await ExpectFailure(_=>Task.FromCanceled(new CancellationToken(true)),typeof(TaskCanceledException),
            "an internal cancellation is distinct from a service stop");
    }
}
