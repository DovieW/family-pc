using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using FamilyCompanion;
using FamilyPC;

internal static class SessionExercise
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process,uint kind);
    internal static void Run(Files files,ChildView view,int minutes)
    {
        // No real session, screen, service, account or registry policy is used.
        if(minutes is <0 or >24*60)throw new ArgumentOutOfRangeException(nameof(minutes));
        using var process=Process.GetCurrentProcess();
        using var panel=new ChildPanel(true);
        using var parent=new AdminPanel(files);
        panel.Show();
        parent.Show();
        var scratch=new Files(Directory.CreateDirectory(files.PathOf("exercise-family")).FullName);
        Demo.Create(scratch,true);
        var control=new FamilyPC.Control(scratch.LoadDevice(),scratch,new DemoTime(),true);
        var detail=control.Detail("mia");
        var family=new MyFamily(detail.Time,detail.Plan.Features,
            detail.Plan.Profiles.Select(p=>new Choice(p.Id,p.Name)).ToArray(),
            [new("noah","Noah")],detail.Letters,detail.Wishes,ChildPlan.Requests);
        control.Apply("noah",new(1,"pause",Paused:false));
        control.Apply("mia",new(2,"joint",Minutes:30,Members:["noah"],Personal:false));
        var shared=family with {Time=control.Detail("mia").Time,CanAsk=family.CanAsk.Except(["together"]).ToArray()};
        if(shared.Time.Group is not {Personal:false,Remaining:1800})throw new Exception("Missing Together fixture");
        control.Apply("mia",new(3,"endJoint",Key:shared.Time.Session));
        using var source=new Bitmap(1280,800);
        using(var g=Graphics.FromImage(source))g.Clear(Color.Teal);
        var timer=Stopwatch.StartNew();
        var start=process.TotalProcessorTime;
        var runtime=TimeSpan.FromMinutes(minutes);
        int cycle=0;
        long heap=0,committed=0;
        int handles=0;
        uint gdi=0,user=0;
        var nextLog=TimeSpan.Zero;
        void Sample()
        {
            long current=GC.GetTotalMemory(true);
            process.Refresh();
            var graphics=GetGuiResources(process.Handle,0);
            var windows=GetGuiResources(process.Handle,1);
            if(handles==0)
            {
                heap=current;committed=process.PrivateMemorySize64;handles=process.HandleCount;
                gdi=graphics;user=windows;
            }
            Console.WriteLine(JsonSerializer.Serialize(new{elapsedSeconds=timer.Elapsed.TotalSeconds,
                cpuSeconds=(process.TotalProcessorTime-start).TotalSeconds,cycle,managed=current,
                privateBytes=process.PrivateMemorySize64,process.HandleCount,gdi=graphics,user=windows}));
            if(current>heap+12_000_000 || process.PrivateMemorySize64>committed+128_000_000 ||
                process.HandleCount>handles+64 || graphics>gdi+24 || windows>user+24)
                throw new Exception("Growth exceeded the native session limits");
        }
        do
        {
            panel.Display(view with {Family=cycle%40<20?family:shared,Remaining=5400-cycle%5400,Grants=cycle%2==0?
                [new("site","reading.example",DateTimeOffset.UtcNow.AddMinutes(30))]:[]});
            if(cycle%10==0)
            {
                using var encoder=new ReadingFrames();
                if(encoder.Encode(source,(byte)(1+cycle%3)).Length<4)throw new Exception("Empty sample");
            }
            if(cycle%20==0)
            {
                using var form=new OptionsEditor("Sample",new(WebHistory:true),new(),cycle%40==0);
                form.Show();
                Application.DoEvents();
                form.Close();
                using var desk=new FamilyDesk(scratch,"mia");
                desk.Show();
                using var day=new MyDay(family,(_,_,_)=>{});
                day.Show();
                // Exercise all panels before recording the first baseline, then
                // repeatedly construct, switch, and dispose the same controls.
                for(int index=0;index<FamilyDesk.Labels.Length;index++)
                {
                    desk.ShowPage(index);
                    day.SelectPage(index%4);
                    day.UpdateView(index%4==1?shared:family);
                    Application.DoEvents();
                }
                using var sheet=cycle%40==0?desk.EditProfile():desk.Simulator();
                sheet.Show();
                Application.DoEvents();
                sheet.Close();
                day.Close();
                desk.Close();
            }
            Application.DoEvents();
            cycle++;
            if(cycle==41 || cycle>41 && timer.Elapsed>=nextLog)
            {
                Sample();
                nextLog=timer.Elapsed.Add(TimeSpan.FromMinutes(5));
            }
            if(minutes>0 && cycle>41)
            {
                var wait=timer.Elapsed.Add(TimeSpan.FromSeconds(2));
                while(timer.Elapsed<wait && timer.Elapsed<runtime)
                {
                    Thread.Sleep(50);
                    Application.DoEvents();
                }
            }
        }while(minutes==0?cycle<400:timer.Elapsed<runtime);
        Sample();
        Console.WriteLine("PASS native session resource checks");
    }
}
