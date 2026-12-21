using FamilyPC;

internal static class WorkspaceChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const string sid="S-1-5-21-1-2-3-1001";
        const string reader=@"C:\Program Files\Reading\Reader.exe";
        const string companion=@"C:\Program Files\FamilyPC\Versions\test\FamilyCompanion.exe";
        const string extra=@"C:\Program Files\Play\Game.exe";
        const string windows=@"C:\Windows";
        const string desktop=windows+@"\explorer.exe";
        var now=DateTimeOffset.Parse("2026-12-21T15:20:00Z");
        string FileCollection(string type,string exceptions="")=>$"""
            <RuleCollection Type="{type}" EnforcementMode="Enabled">
                <FilePathRule UserOrGroupSid="{sid}" Action="Deny">
                    <Conditions><FilePathCondition Path="*"/></Conditions>{exceptions}
                </FilePathRule>
            </RuleCollection>
            """;
        string policy=$"""
            <AppLockerPolicy Version="1">
            {FileCollection("Exe",$"<Exceptions><FilePathCondition Path=\"{reader}\"/><FilePathCondition Path=\"{companion}\"/></Exceptions>")}
            {FileCollection("Msi")}
            {FileCollection("Script")}
            <RuleCollection Type="Appx" EnforcementMode="Enabled">
                <FilePublisherRule Action="Deny" UserOrGroupSid="{sid}">
                  <Conditions><FilePublisherCondition PublisherName="*" ProductName="*" BinaryName="*">
                    <BinaryVersionRange LowSection="0.0.0.0" HighSection="*"/>
                  </FilePublisherCondition></Conditions>
                </FilePublisherRule>
            </RuleCollection>
            </AppLockerPolicy>
            """;
        OfflineWorkspace? Verify(string data)=>OfflineWorkspace.Inspect(data,sid,[reader],now,
            OfflineWorkspace.Infrastructure(windows,companion));
        var proof=Verify(policy);
        check(proof?.Paths is [reader],"only the exact administrator-reviewed offline exception qualifies");
        foreach(string changed in new[]{policy.Replace(reader,extra),policy.Replace(companion,@"%WINDIR%\*"),
            policy.Replace(sid,sid+"1"),policy.Replace("Enabled","AuditOnly"),policy.Replace("Deny","Allow"),
            policy.Replace("Appx","Unknown"),policy.Replace("Msi","Unknown"),policy.Replace("Script","Unknown"),
            policy.Replace("ProductName=\"*\"","ProductName=\"JustOne\""),policy.Replace("HighSection=\"*\"","HighSection=\"2.0.0.0\""),
            policy.Replace("Path=\"*\"","Path=\"*.exe\"")})
            check(Verify(changed)==null,"partial or unrelated Windows restrictions never extend time");
        bool Covered(DateTimeOffset when,string who,string app,params string[] active)=>
            proof!.Covers(who,when,app,active,windows,companion);
        check(Covered(now,sid,"reader",desktop,reader,companion),"offline desktop covers the exact approved program");
        check(!Covered(now,sid,"reader",reader,extra) && !Covered(now,sid,"reader",desktop,companion) &&
            !Covered(now,sid+"1","reader",reader) && !Covered(now,sid,"game",reader) &&
            !Covered(now.AddSeconds(41),sid,"reader",reader) && !Covered(now.AddSeconds(-1),sid,"reader",reader),
            "unknown processes, changed accounts, stale and future receipts close offline access");

        var plan=Demo.Examples();
        var child=plan.For("mia");
        plan.Children["mia"]=child with {Categories=[..child.Categories,new("reading","Books",10,["reader","firefox"],[],true)]};
        var rule=new Rule(new(1,"08:00","20:00"),new(1,"08:00","20:00"),[],
            Options:new(ProgramControl:true,InternetControl:true),InternetApps:[]);
        var store=new Policy(1,new(){{"mia",rule},{"noah",rule}},Family:plan);
        var ledger=new DayLedger(DateOnly.FromDateTime(now.Date));
        ledger.Set("mia","physical","",60);
        Evaluation Eval(Rule active)=>BudgetEngine.Evaluate(store with {Rules=new(store.Rules){["mia"]=active}},
            "mia",now,TimeZoneInfo.Utc,ledger,_=>new([],[]),"reader");
        var normal=Eval(rule);
        check(normal.Decision.Reason=="limit" && normal.Offline("reader",true) is
            {Decision.Reason:"available",Decision.Remaining:0,View.ExemptOnly:true,View.Allowed:true},
            "verified offline reading can continue with zero ordinary seconds");
        check(normal.Offline("reader",false)==normal && normal.Offline("firefox",true)==normal &&
            normal.Offline("chrome",true)==normal && normal.Offline("blocks",true)==normal,
            "ordinary limits remain without proof and browsers never count as offline apps");
        foreach(var changed in new[]{rule with {Paused=true},rule with {Apps=new(){{"reader",0}}},
            rule with {School=new(1,"18:00","21:00")},rule with {Options=new()},rule with {InternetApps=["reader"]}})
            check(Eval(changed).OfflineCandidates().Length==0 || !Eval(changed).OfflineCandidates().Contains("reader"),
                "a pause, schedule, app limit or missing offline protections takes precedence");
        ledger.Set("mia","category","reading",600);
        check(Eval(rule).Offline("reader",true).Decision.Reason=="limit","the exempt category still has its own limit");
    }
}
