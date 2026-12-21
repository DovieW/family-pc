using FamilyPC;
using System.Text.Json;

// Fill a paper calendar in quarter-hour cells. Walk it in real elapsed time so
// no search, time-zone boundary or profile-picking logic is shared with Next.
internal static class ProfileClocks
{
    const int Cases=2048,Seed=71209,Days=72;
    static string Clock(int quarter)=>FormattableString.Invariant($"{quarter/4:00}:{quarter%4*15:00}");

    public static void Run()
    {
        var eastern=TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var random=new Random(Seed);
        var hours=new Plan(120,"08:00","17:00");
        var rule=new Rule(hours,hours,[]);
        int changes=0,steps=0,distant=0;
        for(int trial=0;trial<Cases;trial++)
        {
            var zone=trial%3==0?TimeZoneInfo.Utc:eastern;
            var now=new DateTimeOffset(2027,trial%2==0?3:11,1,8,0,0,TimeSpan.Zero).AddMinutes(15*random.Next(60));
            var first=DateOnly.FromDateTime(now.Date);
            var features=new Features(Profiles:trial%53!=0,Schedule:trial%5!=0,Vacation:trial%7!=0);
            var cells=new string?[Days,96];
            var rows=new List<Assignment>();
            string Profile()=>trial%4==0 || random.Next(2)==0?"study":"free";

            // Every range has at most two disjoint pieces. Their vacation
            // dates vary independently and can hide several weekly cycles.
            for(int d=0;d<7;d++)
            {
                int split=random.Next(1,96);
                foreach(var (a,b) in new[]{(0,split),(split,96)})
                {
                    if(random.Next(4)==0)continue;
                    string id=Profile();
                    rows.Add(new(id,Clock(a),Clock(b),first.AddDays(d).DayOfWeek.ToString()));
                    if(features.Schedule)
                        for(int day=d;day<Days;day+=7)
                            for(int q=a;q<b;q++)cells[day,q]=id;
                }
            }
            int noon=random.Next(1,96);
            foreach(var (a,b) in new[]{(0,noon),(noon,96)})
            {
                int start=trial%3==0?random.Next(1,15):random.Next(-7,1);
                int end=random.Next(Math.Max(start,8),48);
                string id=Profile();
                rows.Add(new(id,Clock(a),Clock(b),From:first.AddDays(start),To:first.AddDays(end)));
                if(features.Vacation)
                    for(int day=Math.Max(0,start);day<=end;day++)
                        for(int q=a;q<b;q++)cells[day,q]=id;
            }
            var plan=new ChildPlan(features,[new("study","Study"),new("free","Free")],[..rows],[]);
            plan.Validate(rule);
            Activation? manual=trial%3==1?new(Profile(),now.AddMinutes(15*random.Next(1,90))):null;
            string Name(DateTimeOffset at)
            {
                if(!features.Profiles)return "Everyday";
                var local=TimeZoneInfo.ConvertTime(at,zone);
                var day=DateOnly.FromDateTime(local.Date).DayNumber-first.DayNumber;
                var id=manual?.Until>at?manual.Profile:cells[day,local.Hour*4+local.Minute/15];
                return id switch {"study"=>"Study","free"=>"Free",_=>"Everyday"};
            }
            var current=Name(now);
            Transition? expected=null;
            // No override lasts past day 47. The calendar then repeats weekly.
            for(int tick=1;tick<=96*(Days-2);tick++)
            {
                var at=now.AddMinutes(tick*15);
                steps++;
                var name=Name(at);
                if(name==current)continue;
                expected=new(at,name);
                changes++;
                if(at>now.AddDays(7))distant++;
                break;
            }
            var actual=plan.Next(now,zone,manual);
            if(expected!=actual || plan.Resolve(rule,now,zone,manual).Name!=current)
                throw new Exception($"Profile clock {trial}, seed {Seed}, now {now:u}. Expected {current} then {expected}, got {actual}.");
        }
        Console.WriteLine(JsonSerializer.Serialize(new{passed=true,seed=Seed,calendars=Cases,steps,changes,distant}));
    }
}
