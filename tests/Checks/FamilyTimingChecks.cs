using FamilyPC;

internal static class FamilyTimingChecks
{
    public static void Run(string root,Action<bool,string> check)
    {
        var files=new Files(Path.Combine(root,"family-timing"));
        Demo.Create(files);
        var device=files.LoadDevice();
        var zone=device.Zone();
        DateTimeOffset now=new(2027,2,8,15,20,0,TimeSpan.Zero);
        var day=DateOnly.FromDateTime(now.Date);
        var example=Demo.Examples();
        var joint=new Joint("show","movie","mia",["mia","noah"],true,now,now.AddHours(1));
        var policy=files.LoadPolicy(device) with {Live=FamilyLive.Empty with {Joint=joint}};
        policy.Rules["mia"]=policy.Rules["mia"] with {Options=new(WebHistory:true)};
        policy.Rules["noah"]=policy.Rules["noah"] with {Paused=false};
        var cap=new SharedPool("test","Test","cap",10,new(){{"mia",0},{"noah",0}});
        var ledger=new DayLedger(day);
        Evaluation Evaluate(SharedPool pool,Policy? current=null,string app="paint")
        {
            var p=(current??policy) with {Family=example with {Pools=[pool,example.Pools[1]]}};
            p.Validate(device);
            return BudgetEngine.Evaluate(p,"mia",now,zone,ledger,_=>new([],[]),app);
        }
        var both=Evaluate(cap);
        check(both.Decision.Remaining==300 && new Warnings().Check(both,now,zone)?.Contains("Together time · 5 min")==true,
            "two children spending the same ten-minute cap have five minutes together");
        check(Evaluate(cap,policy with {Live=policy.Runtime with {Joint=joint with {Personal=false}}}).Decision.Remaining==3600,
            "joint charging leaves the personal pool alone");
        check(Evaluate(cap with {Members=new(){{"mia",8},{"noah",0}}}).Decision.Remaining==120,
            "Together cannot spend another participant's reserved minutes");
        ledger.Set("mia","pool","test",599);
        check(Evaluate(cap) is {EndJoint:true,Decision.Reason:"limit",Decision.Remaining:0,View.Allowed:false},
            "one shared second cannot fund two participants");
        ledger=new(day);
        var reassigned=cap with {Members=new(){{"mia",5},{"noah",5}}};
        var changed=policy with {Rules=new(policy.Rules){["other"]=policy.Rules["mia"]},
            Family=example with {Pools=[reassigned,example.Pools[1]]}};
        changed.Validate(device with {Children=[..device.Children,new("other","Sam","S-1-5-21-1-2-3-1003")]});
        ledger.Set("other","pool","test",540);
        check(BudgetEngine.Evaluate(changed,"mia",now,zone,ledger,_=>new([],[]),"paint").Decision.Remaining==30,
            "new reservations still respect the last minute left after a membership change");
        ledger=new(day);
        var extra=cap with {Mode="extra"};
        ledger.Set("mia","physical","",89*60);
        ledger.Set("noah","physical","",57*60);
        check(Evaluate(extra).Decision.Remaining==420,
            "one and three personal minutes followed by ten shared minutes last seven minutes together");
        var withoutLimit=policy with {Rules=new(policy.Rules){["noah"]=policy.Rules["noah"] with {Options=new(DailyLimit:false)}}};
        check(Evaluate(extra,withoutLimit).Decision.Remaining==660,"an unlimited participant never drains the extra pool");
        var guest=example.For("noah");
        example=example with {Children=new(example.Children){["noah"]=guest with {Features=guest.Features with {Exemptions=false}}}};
        check(Evaluate(cap,app:"winword").Decision.Remaining==60,
            "a participant's own personal cutoff still applies during Together");
        ledger=new(day);
        check(Evaluate(cap,app:"winword").Decision.Remaining==600,
            "an exempt activity for one participant does not double the pool's spending rate");

        var eastern=(device with {TimeZone="Eastern Standard Time"}).Zone();
        var fall=new DateTimeOffset(2026,11,1,5,45,0,TimeSpan.Zero);
        var weekly=example.For("mia") with {Schedule=[new("study","01:30","02:30","Sunday")]};
        check(weekly.Next(fall,eastern)==new Transition(fall.AddMinutes(15),"Everyday") &&
            weekly.Next(fall.AddMinutes(15),eastern)==new Transition(fall.AddMinutes(45),"Homework") &&
            weekly.Next(fall.AddHours(1),eastern)==new Transition(fall.AddMinutes(105),"Everyday"),
            "the autumn clock change interrupts and then repeats a scheduled profile");
        check(new TimeWindow("01:30","02:30").SecondsToClose(fall,eastern)==900 &&
            new TimeWindow("01:30","02:30").SecondsToClose(fall.AddHours(1),eastern)==2700 &&
            new TimeWindow("00:00","02:30").SecondsToClose(fall,eastern)==6300,
            "the Together countdown uses elapsed time across a repeated hour and respects reopening");
        var spring=new DateTimeOffset(2027,3,14,6,45,0,TimeSpan.Zero);
        check(new TimeWindow("01:30","02:30").SecondsToClose(spring,eastern)==900 &&
            new TimeWindow("00:00","03:30").SecondsToClose(spring,eastern)==2700,
            "closing hours and warnings allow for the missing hour in spring");
        var missing=weekly with {Schedule=[new("study","02:15","03:30","Sunday")]};
        check(missing.Next(spring,eastern)==new Transition(spring.AddMinutes(15),"Homework"),
            "a scheduled profile in a missing hour begins at the first real minute");
        var skipped=weekly with {Schedule=[new("study","02:15","02:45","Sunday")]};
        check(skipped.Next(spring.AddDays(-4),eastern)==
            new Transition(new(2027,3,21,6,15,0,TimeSpan.Zero),"Homework"),
            "a wholly skipped Sunday window leaves next Sunday's start visible");

        // A vacation ends on a Monday. The same profile continues until the
        // following Monday at noon. There is no change at the source handoff.
        var monday=new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue),TimeSpan.Zero);
        var repeat=Enum.GetNames<DayOfWeek>().Select(w=>
            new Assignment("trip","00:00",w=="Monday"?"12:00":"24:00",w));
        var trip=new Assignment("trip","00:00","24:00",From:day,To:day.AddDays(14));
        var holiday=weekly with {Schedule=[..repeat,trip]};
        holiday.Validate(policy.Rules["mia"]);
        check(holiday.Next(now,zone)==new Transition(monday.AddDays(21).AddHours(12),"Everyday"),
            "a long vacation exposes the next full weekly cycle including its final weekday");
        var until=now.AddMinutes(20).AddSeconds(7);
        check(holiday.Next(now,zone,new("study",until))==new Transition(until,"Vacation") &&
            holiday.Next(now,zone,new("trip",until))==holiday.Next(now,zone),
            "a one-time profile ends exactly on the timer and does not announce a change to itself");
        var split=weekly with {Schedule=[trip with {End="12:00"},trip with {Start="12:00",To=day.AddDays(28)}]};
        split.Validate(policy.Rules["mia"]);
        check(split.Next(now,zone)==new Transition(monday.AddDays(15),"Everyday"),
            "the first uncovered morning appears when consecutive vacation windows end on different dates");
        var future=weekly with {Schedule=[trip with {From=day.AddDays(10),Start="14:30",End="15:30"}]};
        check(future.Next(now,zone)==new Transition(monday.AddDays(10).AddHours(14.5),"Vacation"),
            "a vacation beyond the current weekly cycle still has an upcoming start");
    }
}
