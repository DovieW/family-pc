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
