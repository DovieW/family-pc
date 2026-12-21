using System.Text.Json;
using FamilyPC;

// Compare the fast countdown with an independent reference that buys one
// second at a time. The full exercise runs outside the mutation loop.
internal static class SharedClocks
{
    private const int Seed=20261221;
    private const int Examples=4096;

    private sealed class Member(string id, int limit, int spent, bool shares, int reserve, int used)
    {
        public readonly string Id=id;
        public readonly int Daily=limit;
        public readonly bool Shares=shares;
        public readonly int Reserved=reserve;
        public int Regular=spent;
        public int FromPool=used;
        public int PersonalLeft=>Math.Max(0,Daily-Regular);
    }

    private static int Reference(Member[] people,bool personal,bool extra,int seconds,int capacity,int jointRemaining)
    {
        if(!personal)return Math.Max(0,Math.Min(seconds,jointRemaining));
        var members=people.Where(m=>m.Shares).ToArray();
        for(int t=0;t<seconds;t++)
        {
            if(people.Any(m=>m.PersonalLeft==0 && !(m.Shares && extra)))return t;
            if(members.Length>0)
            {
                int available=Math.Max(0,capacity-people.Sum(m=>m.FromPool));
                if(extra)
                {
                    if(members.Count(m=>m.PersonalLeft==0)>available)return t;
                }
                else
                {
                    if(available<members.Length)return t;
                    int reserved=members.Sum(m=>Math.Max(0,m.Reserved-m.FromPool));
                    int flexible=Math.Max(0,available-reserved);
                    if(members.Count(m=>m.FromPool>=m.Reserved)>flexible)return t;
                }
            }
            foreach(var m in people)
            {
                bool overflow=m.Shares && extra && m.PersonalLeft==0;
                if(!overflow)m.Regular++;
                if(overflow || m.Shares && !extra)m.FromPool++;
            }
        }
        return seconds;
    }

    public static void Run()
    {
        var random=new Random(Seed);
        var date=new DateOnly(2027,2,8);
        var start=new DateTimeOffset(2027,2,8,13,0,0,TimeSpan.Zero);
        int total=0,positive=0,endedEarly=0;
        for(int trial=0;trial<Examples;trial++)
        {
            int n=trial%7==0?7+(trial/7)%6:random.Next(2,7);
            bool personal=trial%5!=0;
            bool extra=trial%2==0;
            int ceiling=random.Next(1,901);
            int poolMinutes=random.Next(1,21),unreserved=poolMinutes;
            int jointMinutes=random.Next(1,31),jointUsed=random.Next(0,jointMinutes*60+45);
            var ledger=new DayLedger(date);
            var people=new Member[n];
            Dictionary<string,Rule> rules=[];
            Dictionary<string,ChildPlan> plans=[];
            for(int i=0;i<n;i++)
            {
                var id="member-"+i;
                int minutes=random.Next(1,16);
                int spent=random.Next(0,minutes*60+15);
                int balance=random.Next(0,1+poolMinutes*60/n);
                bool shares=random.Next(4)!=0;
                bool limited=random.Next(5)!=0;
                int reserve=extra?0:random.Next(0,unreserved+1);
                unreserved-=reserve;
                people[i]=new(id,limited?minutes*60:int.MaxValue,spent,shares,reserve*60,balance);
                var day=new Plan(minutes,"07:00","21:00");
                rules[id]=new(day,day,[],Options:new(DailyLimit:limited));
                plans[id]=new(new(Budgets:true,Shared:shares,Together:true),[],[],[new("art","Art",-1,["paint"],[])]);
                int physical=random.Next(0,1201);
                ledger.Set(id,"physical","",physical);
                ledger.Set(id,"offset","",spent-physical);
                ledger.Set(id,"pool","regular",balance);
            }
            string host=people[0].Id;
            ledger.Set(host,"pool","movie",jointUsed);
            var group=new Joint("show","movie",host,people.Select(m=>m.Id).ToArray(),personal,start,start.AddSeconds(ceiling));
            var pools=new SharedPool[]{
                new("regular","Regular",extra?"extra":"cap",poolMinutes,people.ToDictionary(m=>m.Id,m=>m.Reserved/60)),
                new("movie","Movie","together",jointMinutes,people.ToDictionary(m=>m.Id,_=>0))};
            var policy=new Policy(1,rules,Family:new(plans,pools),Live:FamilyLive.Empty with {Joint=group});
            policy.Validate(new("Desk","192.168.1.20","192.168.1.20","UTC",false,
                people.Select((m,index)=>new Child(m.Id,m.Id,"S-1-5-21-1-2-3-"+(1001+index))).ToArray()));
            Evaluation At(int elapsed)=>BudgetEngine.Evaluate(policy,host,start.AddSeconds(elapsed),TimeZoneInfo.Utc,
                ledger,_=>new([],[]),"paint");
            void Verify(bool pass,string issue)
            {
                if(!pass)throw new InvalidDataException($"Shared clock seed {Seed}, example {trial}, {issue}");
            }
            int expected=Reference(people,personal,extra,ceiling,poolMinutes*60,jointMinutes*60-jointUsed);
            var preview=At(0);
            Verify(preview.Decision.Remaining==expected && preview.EndJoint==(expected==0),
                $"expected {expected}s, preview said {preview.Decision.Remaining}s");
            // Use varying real worker intervals and stop just before the cutoff
            // so that the last available second is exercised independently.
            for(int elapsed=0;elapsed<expected;)
            {
                int count=Math.Min(random.Next(1,16),Math.Max(1,expected-elapsed-1));
                if(elapsed==expected-1)Verify(At(elapsed).Decision.Remaining==1,"lost the last second");
                ledger.Allocate(new(host,date,13,"paint",count),ledger.Get(host,"physical"),policy,
                    start.AddSeconds(elapsed),TimeZoneInfo.Utc);
                elapsed+=count;
            }
            Verify(At(expected).EndJoint,"did not stop at the cutoff");
            Verify(ledger.Get(host,"pool","movie")==jointUsed+(personal?0:expected),"joint charge");
            foreach(var m in people)
            {
                Verify(ledger.Regular(m.Id,ledger.Get(m.Id,"physical"))==m.Regular,"personal charge");
                Verify(ledger.Get(m.Id,"pool","regular")==m.FromPool,"shared charge");
                Verify(ledger.Get(m.Id,"category","art")==expected,"category charge");
                Verify(ledger.Get(m.Id,m.Id==host?"hosted":"together","movie")==expected,"participation time");
            }
            total+=expected;
            if(expected>0)positive++;
            if(expected<ceiling)endedEarly++;
        }
        Console.WriteLine(JsonSerializer.Serialize(new{passed=true,seed=Seed,examples=Examples,positive,endedEarly,seconds=total}));
    }
}
