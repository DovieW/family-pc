using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

// Mutation operators are deliberately limited to deterministic family rules.
// SQL is a literal to Roslyn, so also perturb individual query boundaries.
static class Mutations
{
    private static readonly (string File,string From,string To)[] special =
    [
        ("Profiles.cs","manual.Until>now &&","manual.Until>=now &&"),
        ("Profiles.cs","OrderByDescending(w=>w.Vacation)","OrderBy(w=>w.Vacation)"),
        ("Profiles.cs","day>=From && day<=To","day>From && day<To"),
        ("Profiles.cs","Features.Profiles)return null","Features.Schedule)return null"),
        ("Profiles.cs","Plan.Features.Exemptions &&","false &&"),
        ("Profiles.cs","site.Length>length","site.Length<length"),
        ("Profiles.cs","if(from>first)starts.Add(from);",""),
        ("Profiles.cs","starts.Add(to.AddDays(1));",""),
        ("Profiles.cs","zone.SupportsDaylightSavingTime?14:7","7"),
        ("Profiles.cs","if(resumed?.Id!=current.Id)","if(false)"),
        ("Profiles.cs","day==start && day>first","false"),
        ("OfflineWorkspace.cs","EnforcementMode\")!=\"Enabled\"","EnforcementMode\")==\"Enabled\""),
        ("OfflineWorkspace.cs"," || (now-Checked).TotalSeconds is <0 or >40",""),
        ("OfflineWorkspace.cs","if(!allowed.Contains(file))return false;",""),
        ("OfflineWorkspace.cs","support?.Contains(p,StringComparer.OrdinalIgnoreCase)==true","true"),
        ("OfflineWorkspace.cs","return present;","return true;"),
        ("OfflineWorkspace.cs","Sid!=sid || ",""),
        ("OfflineWorkspace.cs","if(!Denies(\"Appx\",\"FilePublisherRule\").Any(AllPackages))return null;",""),
        ("BudgetEngine.cs","!verified || Decision.Reason","Decision.Reason"),
        ("BudgetEngine.cs","!OfflineCandidates().Contains(app)","false"),
        ("BudgetEngine.cs","Effective.Network.Length!=0","false"),
        ("BudgetEngine.cs","foreach(var member in policy.Rules.Keys)","foreach(var member in pool.Members.Keys)"),
        ("BudgetEngine.cs"," || !policy.Rules[member].Controls.Activity",""),
        ("BudgetEngine.cs","joint.Until<=now","joint.Until<now"),
        ("BudgetEngine.cs","flexible-=Math.Max(spent,reserve)","flexible-=spent"),
        ("BudgetEngine.cs","pool.Remaining<=left","pool.Remaining>left"),
        ("BudgetEngine.cs","left+=pool.Remaining","left-=pool.Remaining"),
        ("BudgetEngine.cs","reserve-spent","reserve+spent"),
        ("BudgetEngine.cs","c.Remaining==0","c.Remaining!=0"),
        ("BudgetEngine.cs","web.All(r=>r.StandingAccess","web.Any(r=>r.StandingAccess"),
        ("BudgetEngine.cs","!siteBlocked && !appBlocked","!siteBlocked || !appBlocked"),
        ("BudgetEngine.cs"," || now<stale.Start"," || now>=stale.Start"),
        ("BudgetEngine.cs","if(denied!=null || left==0)","if(left==0)"),
        ("BudgetEngine.cs"," || left==0)",")"),
        ("BudgetEngine.cs","if(joint.Personal && denied==null)","if(denied==null)"),
        ("BudgetEngine.cs","Math.Max(0,unspent)/delays.Length","Math.Max(0,unspent)"),
        ("BudgetEngine.cs","needed<=pool.Flexible","needed<pool.Flexible"),
        ("BudgetEngine.cs","e.View.Pool!.Reserved:e.View.Personal","e.View.Pool!.Reserved:0"),
        ("BudgetEngine.cs","!e.Current.Exempt","e.Current.Exempt"),
        ("BudgetEngine.cs","!e.Current.Rule.Controls.DailyLimit","e.Current.Rule.Controls.DailyLimit"),
        ("Calendar.cs","output.Add(new DateTimeOffset(high,TimeSpan.Zero));",""),
        ("Calendar.cs","if(instant<=now)continue;","if(instant>now)continue;"),
        ("Calendar.cs","return (int)Math.Ceiling((instant-now).TotalSeconds);","return seconds;"),
        ("BudgetEngine.cs","all.Min(Available)","Available(me)"),
        ("BudgetEngine.cs","options.Max(o=>o.InactiveMinutes)","options.Min(o=>o.InactiveMinutes)"),
        ("BudgetEngine.cs","Where(n=>n>0).DefaultIfEmpty().Min()","Where(n=>n>0).DefaultIfEmpty().Max()"),
        ("BudgetEngine.cs","options.Any(o=>o.Accounting==\"unlocked\")","false"),
        ("BudgetEngine.cs","options.Any(o=>o.RequireChrome","options.All(o=>o.RequireChrome"),
        ("BudgetEngine.cs","options.Any(o=>o.RequireCompanion","options.All(o=>o.RequireCompanion"),
        ("BudgetEngine.cs","View.Session==null && View.Pool is not","View.Session==null && View.Pool is"),
        ("Ledger.cs","if(joint!=null)Charge(host,","if(funded)Charge(host,"),
        ("FamilyHistory.cs","day BETWEEN $first AND $last AND kind IN","day > $first AND day < $last AND kind IN"),
        ("FamilyHistory.cs","'hosted','together'","'hosted','pool'"),
        ("Ledger.cs","charge-=n","charge+=n"),
        ("FamilyControl.cs","policy.Plan.For(id).Features.Simulator","true"),
        ("FamilyControl.cs","!effective.Network.Contains(app!)","effective.Network.Contains(app!)"),
        ("FamilyControl.cs","bool blocked=effective.StorageBlocked(at)","bool blocked=false"),
        ("FamilyControl.cs","!internet || app!=null","true"),
        ("LiveView.cs","current.Live?.Joint?.Host==child.Id","false"),
        ("Ledger.cs","charge-(id==host?seconds:0)","charge"),
        ("Ledger.cs","if(funded)Charge","if(!funded)Charge"),
        ("Ledger.cs","charge-resolved.Rule.At","charge+resolved.Rule.At"),
        ("Ledger.cs","if(!data.Detailed)return","if(data.Detailed)return"),
        ("FamilyControl.cs","live.Joint.Until<=now","live.Joint.Until>=now"),
        ("FamilyControl.cs","input.Personal??false","false"),
        ("FamilyHistory.cs","child=$c AND id=$id AND seen","id=$id AND seen"),
        ("FamilyHistory.cs","selected!=null && !selected.Contains(path)","false"),
        ("Warnings.cs","previous>=seconds","previous>seconds"),
        ("Calendar.cs","minute >= Minute(Start)","minute > Minute(Start)"),
        ("Calendar.cs","minute < Minute(End,true)","minute <= Minute(End,true)"),
        ("Calendar.cs","last <= start","last < start"),
        ("Calendar.cs","Controls.Exceptions &&","false &&"),
        ("Calendar.cs","Controls.Weekdays &&","false &&"),
        ("Calendar.cs","current is null","current is not null"),
        ("Calendar.cs","day.Minutes + bonus","day.Minutes - bonus"),
        ("Calendar.cs","left == 0","left != 0"),
        ("Calendar.cs","offset>0 ||","offset>=0 ||"),
        ("Permissions.cs","prior.Until>until","prior.Until<until"),
        ("Permissions.cs","g.Until>now","g.Until>=now"),
        ("Permissions.cs","p=>p.Until>now","p=>p.Until>=now"),
        ("Permissions.cs",">=limit.Value*60L",">limit.Value*60L"),
        ("Permissions.cs","blocked.Remove(permission.Target)","blocked.Add(permission.Target)"),
        ("Permissions.cs","network.Add(permission.Target)","network.Remove(permission.Target)"),
        ("Permissions.cs","idle < TimeSpan","idle <= TimeSpan"),
        ("Permissions.cs","Controls.Accounting==\"playback\" && playing","playing"),
        ("Browsing.cs","AND seq<$before","AND seq<=$before"),
        ("Browsing.cs","instr(lower(title),lower($q))","0"),
        ("Browsing.cs","from.AddDays(-count)","from.AddDays(-count+1)"),
        ("ActivationHealth.cs","policy.Revision!=usage.Revision","false"),
        ("ActivationHealth.cs","or > 35","or >= 35"),
        ("ActivationHealth.cs","if(r.SessionStatus().State==\"unavailable\")","if(false)"),
        ("ActivationHealth.cs","!device.Enforce","device.Enforce"),
        ("ActivationHealth.cs","r.State==\"away\"","true"),
        ("ActivationHealth.cs","options.InternetControl);","false);"),
        ("ActivationHealth.cs","chromeOpen?.Invoke(child.Id)==true","false"),
        ("SessionHealth.cs","!string.IsNullOrWhiteSpace(reading.Warning)","false"),
        ("SessionHealth.cs","previous.Id!=session","false"),
        ("SessionHealth.cs","current!=previous","true"),
        ("Timeline.cs","!overlay && allowed","allowed"),
        ("Timeline.cs","unchanged?\"timer ended\"","false?\"timer ended\""),
        ("Timeline.cs","rule!.DomainLimits.Keys.Any(domain=>Rule.MatchesDomain(key.Target,domain))","false"),
        ("Timeline.cs","permanent?\"made permanent\"","false?\"made permanent\""),
        ("Timeline.cs","kind='product' AND (child=$child OR child='')","kind='product'"),
        ("Timeline.cs","seq<$before","seq<=$before"),
        ("Timeline.cs","at<$to","at<=$to"),
        ("Timeline.cs","until<=now.ToUnixTimeSeconds()","until<now.ToUnixTimeSeconds()"),
        ("Timeline.cs"," AND request_id IS NOT NULL"," AND request_id IS NULL"),
        ("Timeline.cs","!expired && changes.Remove","false && changes.Remove"),
        ("Timeline.cs","replacement>until","replacement<until"),
        ("Control.cs"," && !policy.Plan.For(id).RestrictsStorage",""),
        ("Control.cs","storageBlocked=evaluation.Effective.StorageBlocked","storageBlocked=rule.StorageBlocked"),
        ("Control.cs","return rule with {AllowStorageUntil=null}","return rule with {AllowStorageUntil=null,BlockStorage=true}"),
        ("Timeline.cs","(overlay || expired)","overlay"),
        ("Timeline.cs","policy.Resolve(id,now,zone??TimeZoneInfo.Utc)","policy.Resolve(id,now,TimeZoneInfo.Utc)"),
        ("Timeline.cs","if (rule.AllowStorageUntil is {} at","if (rule.BlockStorage && rule.AllowStorageUntil is {} at"),
        ("Settings.cs","BlockStorage == current.BlockStorage","BlockStorage && current.BlockStorage"),
        ("Control.cs","rule.AllowStorageUntil>=until","rule.AllowStorageUntil<until"),
        ("BrowserActivity.cs","previous.Source!=signal.Source","false"),
        ("BrowserActivity.cs","o.Activity && (o.WebHistory","(o.WebHistory"),
        ("BrowserActivity.cs","o.InternetControl && o.Websites && o.RequireChrome;","false;"),
        ("Recovery.cs","!(o.Requests && o.ChromeRequests)","!o.ChromeRequests"),
        ("BrowserActivity.cs","previous!.Source==signal.Source","true"),
        ("BrowserActivity.cs","previous.Alive(now)))return mode","false))return mode"),
        ("BrowserActivity.cs","!chromeForeground || Focused","true"),
        ("BrowserActivity.cs","&& Day==DateOnly","|| Day==DateOnly"),
        ("BrowserActivity.cs","blocked.Where(Relevant)","blocked.AsEnumerable()"),
        ("BrowserActivity.cs","!enforce || !unlocked","!enforce && !unlocked"),
        ("BrowserActivity.cs","new Version(2,1,0)","new Version(2,0,0)"),
        ("BrowserActivity.cs","<=75","<75"),
        ("BrowserActivity.cs","mode.Level!=\"off\"","true"),
        ("BrowserActivity.cs","active && signal.Focused","signal.Focused"),
        ("Recovery.cs","missing>=120","missing>120"),
        ("Recovery.cs","browserGap>=120","browserGap>120"),
        ("Recovery.cs","!chromeOpen || extension","extension"),
        ("Recovery.cs","attempts<Delays.Length","attempts<=Delays.Length"),
        ("Recovery.cs","rule.Controls.AutoRequest","true"),
        ("Recovery.cs","day==today","day!=today"),
        ("AccessEngine.cs","!limits.Restricted.Contains(name)","true"),
        ("AccessEngine.cs","!(pause && name==\"chrome\")","!pause"),
        ("AccessEngine.cs","or > 90","or >= 90"),
        ("AccessEngine.cs","last.Key==intent.Key","last.Key!=intent.Key"),
        ("InternetRules.cs","expected.ToHashSet().SetEquals(installed)","true"),
        ("Recovery.cs","options.Activity && options.WebHistory ? Domain","options.WebHistory ? Domain"),
        ("Recovery.cs","current.State==\"unavailable\"","current.State!=\"unavailable\""),
        ("History.cs","with {Coverage=null}","with {Coverage=p.Value.Coverage}"),
        ("History.cs","DELETE FROM live_coverage;","SELECT 1;"),
        ("Model.cs","Guard.That(!Activating","Guard.That(true"),
        ("InternetRules.cs","new[]{V4,V6}","new[]{V4}"),
        ("HistorySpace.cs","available<2*1024*MiB","available<=2*1024*MiB"),
        ("HistorySpace.cs","automatic && available","available"),
        ("HistorySpace.cs","available>=Required","available>Required"),
        ("HistorySpace.cs","bytes*copies","bytes"),
        ("Backups.cs","HistorySpace.Size(Database),2","HistorySpace.Size(Database),0"),
        ("AdminAccount.cs","actual!=expected","actual==expected"),
        ("AdminAccount.cs","if(!administrator)","if(administrator)"),
        ("AdminAccount.cs","flags&Disabled","flags&Locked"),
        ("AdminAccount.cs","flags&Locked","flags&Disabled"),
        ("Model.cs","if(!previous.Checks.Notifications && next.Checks.Notifications)","if(false)"),
        ("AlertQueue.cs","device.Children.Any(child=>child.Id==item.Child)","true"),
        ("AlertQueue.cs","Kind:\"product\"","Kind:\"computer\""),
        ("AlertQueue.cs","Kind:\"week\"","Kind:\"product\""),
        ("AlertQueue.cs","WeekStart(sent).AddDays(-1)","WeekStart(sent)"),
        ("AlertQueue.cs","kind NOT IN ('time','category','together','profile')","kind!='time'"),
        ("ProgramHistory.cs","if(!source.Complete ||","if(false ||"),
        ("ProgramHistory.cs","source.Shared?\"\":child","child"),
        ("ProgramHistory.cs","ReviewedApp=product.ReviewedApp","ReviewedApp=old.ReviewedApp"),
        ("ProgramHistory.cs","SET paused=1 WHERE paused=0","SET paused=0 WHERE paused=0"),
        ("Programs.cs","matches.Length==1","matches.Length>=1"),
        ("Programs.cs","or > 12","or >= 12"),
        ("Alerts.cs","existing!=null?existing","false?existing"),
        ("Alerts.cs","!staleTime &&","true &&"),
        ("Alerts.cs","value.Options with {Programs=false,Digest=false}","value.Options"),
        ("Alerts.cs","Optional<string>(DigestFile(id))==value.Id","false"),
        ("Alerts.cs","if(!value.Options.Digest)File.Delete","if(value.Options.Digest)File.Delete"),
        ("Alerts.cs","policy.Plan.For(item.Child).Features.Digest","true"),
        ("Alerts.cs","!Wish.EndsToday(item.Kind)","true"),
        ("Alerts.cs","Digest && item.Kind==\"week\"","item.Kind==\"week\""),
        ("Alerts.cs","attempt.Id==status.Id","false"),
        ("Alerts.cs","Optional<string>(ProgramFile(id))==value.Id","false"),
        ("Alerts.cs","if(!value.Options.Programs)File.Delete","if(value.Options.Programs)File.Delete"),
        ("Alerts.cs","if(next.RetryTag==null)File.Delete","if(false)File.Delete"),
        ("Alerts.cs","when Programs && item.Kind","when true && item.Kind"),
        ("Alerts.cs","item.Kind==\"product\"?\"programs/\"+id","false?\"programs/\"+id"),
        ("Alerts.cs","state.Through<floor","false"),
        ("Alerts.cs","!State(paired.Id,prior).Expired","true"),
        ("Alerts.cs","state.RetryTag==key?state.Attempts+1:1","state.Attempts+1"),
        ("Alerts.cs","state.Retry>now","false"),
        ("Alerts.cs","state.Expired)continue","false)continue"),
        ("Alerts.cs","if(!enabled)","if(false)"),
        ("Alerts.cs","item.At<now.AddHours(-12)","false"),
        ("Alerts.cs","when Requests=>\"New request\"","=>\"New request\""),
        ("ChromePrivacy.cs","current is Disabled","current is 0"),
        ("ChromePrivacy.cs","managed ? Action.Retained : Action.Ignore","Action.Ignore"),
        ("ChromePrivacy.cs","return Action.Apply;","return Action.Ignore;"),
        ("ChromeRequests.cs","w.Kind is \"site\" or \"time\"","w.Kind is \"site\""),
        ("ChromeRequests.cs","w.Updated.AddMinutes(15)","w.Updated.AddMinutes(14)"),
        ("ChromeRequests.cs","0, 900","0, 901"),
        ("ChromeRequests.cs","history.Requests(child.Id, rule.Answers,now,zone)","history.Requests(child.Id,null,now,zone)"),
        ("ChromeHost.cs","origins.GetArrayLength() == 1","origins.GetArrayLength() >= 1"),
        ("ChromeHost.cs","length is < 1 or > ChromeRequests.MaxInput","length < 1"),
        ("ChromeHost.cs","BinaryPrimitives.WriteInt32LittleEndian","BinaryPrimitives.WriteInt32BigEndian"),
        ("Windows.cs","rule.WebMode == \"approved\"","rule.WebMode != \"approved\""),
        ("Windows.cs","[\"*\", ..blocks]","[\"*\"]"),
        ("Windows.cs","\"https://\" + site","site"),
        ("Settings.cs","IdleLockMinutes).Ticks","IdleLockMinutes - 1).Ticks"),
        ("Settings.cs","\"usb\" => AskUsb","\"usb\" => AskInstall"),
        ("Settings.cs","\"remind\" => Reminders","\"remind\" => Requests"),
        ("Settings.cs","ShareMode = ShareMode, Options = Options","ShareMode = ShareMode, Options = current.Options"),
        ("Control.cs","change.Computer : policy.Computer","change.Computer : null"),
        // Reintroduce each verified defect in isolation to check the regression suite.
        ("Meter.cs","unbilled = sample.Unbilled.AddSeconds(elapsed);","unbilled = now;"),
        ("History.cs","day.ToString(\"yyyy-MM-dd\",CultureInfo.InvariantCulture)","day.ToString(\"yyyy-MM-dd\")"),
        ("Control.cs","!rule.BlockStorage && !policy.Plan.For(id).RestrictsStorage ? rule : rule with { AllowStorageUntil=","rule with { BlockStorage=true, AllowStorageUntil="),
        ("Meter.cs","(int)(now - sample.Unbilled).TotalSeconds","(int)Math.Round((now - sample.Unbilled).TotalSeconds)"),
        ("Meter.cs","date.AddDays(-6)","date.AddDays(-5)"),
        ("Meter.cs","date.AddDays(-6)","date.AddDays(-7)"),
        ("Meter.cs","days.Remove(day);",";"),
        ("Meter.cs","sample.Unbilled.AddSeconds(i)","sample.Unbilled.AddSeconds(i - 1)"),
        ("Meter.cs","sample.App,seconds","string.Empty,seconds"),
        ("History.cs","seconds=seconds+excluded.seconds","seconds=excluded.seconds"),
        ("History.cs","ORDER BY day LIMIT","ORDER BY day DESC LIMIT"),
        ("History.cs","AND day=$day","AND day<=$day"),
        ("History.cs","OrderByDescending(kv => kv.Value)","OrderBy(kv => kv.Value)"),
        ("History.cs","transaction.Commit();",";"),
        ("Requests.cs","created<$day","created<=$day"),
        ("Requests.cs","RecordAnswers(cmd,latest());",";"),
        ("Control.cs","!request.IsPastDay(now,zone)","true"),
        ("SupportConfirmation.cs","now-evidence.At>=","now-evidence.At>"),
        ("SupportConfirmation.cs","evidence.StartedUtcTicks!=local.StartedUtcTicks","false"),
        ("SshCheck.cs","row[^4..])!=pid","row[^4..])==pid"),
        ("SshCheck.cs","!IPAddress.IsLoopback(address)","true"),
        ("TailnetCheck.cs","state.Self.KeyExpiry<=now.AddDays(7)","state.Self.KeyExpiry<now.AddDays(7)"),
        ("HealthSampler.cs","if(options==requested)","if(true)"),
        ("Requests.cs","updated <= $now-900","updated < $now-900"),
        ("Requests.cs","kind='time' AND status='pending'","kind='app' AND status='pending'"),
        ("Requests.cs","timeId,\"cutoff\",now","timeId,\"requested\",now"),
        ("Requests.cs","reminders=reminders+1","reminders=reminders"),
        ("Requests.cs","updated=$now","updated=updated"),
        ("Requests.cs","created > $now-3600","created >= $now-3600"),
        ("Requests.cs",") < 8",") <= 8"),
        ("Requests.cs",") < 16",") <= 16"),
        ("Requests.cs","DESC LIMIT 25","DESC LIMIT 24"),
        ("Requests.cs","(status='pending') DESC, updated","(status='pending') ASC, updated"),
        ("Requests.cs","answer?.Status ?? reader.GetString(6)","reader.GetString(6)"),
        ("Requests.cs","answer?.At ?? DateTimeOffset","DateTimeOffset"),
        ("Control.cs",".Take(31)",".Take(32)"),
        ("Requests.cs","Minutes:minutes ?? 15,Duration:duration","Minutes:minutes ?? 14,Duration:duration"),
        ("Control.cs","Enumerable.Range(-6, 7)","Enumerable.Range(-6, 6)"),
        ("Control.cs","apps.Remove(key);",";"),
        ("Model.cs","TrimEnd('.')","TrimEnd()"),
        ("Model.cs","value[..^4]","value"),
        ("Model.cs","value.EndsWith('.')","false"),
        ("Model.cs","value.EndsWith(' ')","false"),
        ("ReleaseFeed.cs","Reset(); return false;","return false;"),
        ("LiveView.cs","s.LastRequest = time.GetTimestamp();",";"),
        ("LiveView.cs","s.Busy = true;",";"),
        ("LiveView.cs","s.Busy = false;",";"),
        ("LiveView.cs","old?.Source.Dispose();",";")
    ];

    private static bool Target(string file, SyntaxNode node)
    {
        var name=node.AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
        return file switch
        {
            "ChromePrivacy.cs"=>name=="Plan",
            // Avoid non-compiling pattern intersections and DateTimeOffset addition.
            "ChromeRequests.cs"=>name=="Handle" && node is not BinaryPatternSyntax &&
                node is not BinaryExpressionSyntax { Right: IdentifierNameSyntax { Identifier.Text: "now" } },
            "Meter.cs" or "History.cs" or "Requests.cs" or "Sharing.cs"=>name!=null,
            "Model.cs"=>node.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text
                is "Plan" or "Rule" or "Policy" or "Guard",
            "Control.cs"=>name is "Apply" or "Dashboard" or "HistoryFor" or "Import",
            "Settings.cs"=>name is "CanAsk" or "LocksAfter" or "Validate" or "Merge" or "Apply",
            "CompanionLink.cs"=>name=="Calculate",
            "ServiceLoop.cs"=>name=="ExecuteAsync",
            "ReleaseFeed.cs"=>name=="Ready",
            "Releases.cs"=>name=="InWindow",
            "LiveView.cs"=>name is "Check" or "Ask" or "Frame" or "Pause" or "Stop",
            _=>false
        };
    }

    private static IEnumerable<PatternSyntax> Alternatives(PatternSyntax pattern)
    {
        if(pattern is BinaryPatternSyntax {OperatorToken.Text:"or"} choice)
            return Alternatives(choice.Left).Concat(Alternatives(choice.Right));
        return [pattern];
    }

    public static IEnumerable<Mutation> For(SyntaxTree tree)
    {
        string file=Path.GetFileName(tree.FilePath);
        foreach(var token in tree.GetRoot().DescendantTokens())
        {
            if (token.Parent is not {} parent || !Target(file,parent)) continue;
            // Optional argument defaults are emitted into the *caller's* binary,
            // which is deliberately not recompiled for each candidate.
            if (parent.Ancestors().OfType<ParameterSyntax>().Any()) continue;
            // Joining disjoint alternatives with "and" often cannot compile.
            // Drop exactly one choice at a time, including a middle option.
            if(token.Text=="or" && parent is BinaryPatternSyntax choice)
            {
                if(choice.Parent is BinaryPatternSyntax {OperatorToken.Text:"or"})continue;
                var options=Alternatives(choice).ToArray();
                for(int i=0;i<options.Length;i++)
                    yield return new(tree,choice.Span,choice.ToString(),
                        string.Join(" or ",options.Where((_,n)=>n!=i)));
                continue;
            }
            if(parent is BinaryExpressionSyntax expression)
            {
                var left=expression.Left;
                var right=expression.Right;
                // Changing a short circuit can leave a pattern variable
                // unassigned. Remove the dependent condition instead.
                if(token.Text is "&&" or "||" && left.DescendantNodesAndSelf().OfType<IsPatternExpressionSyntax>()
                    .Any(e=>e.Pattern.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any()))
                {
                    yield return new(tree,expression.Span,expression.ToString(),left.ToString());
                    continue;
                }
                // Reversing an elapsed interval remains a valid TimeSpan.
                if(token.Text=="-" && left.ToString()=="now" && right.ToString() is
                    "usage.Updated" or "sample.Time" or "sample.Unbilled")
                {
                    yield return new(tree,expression.Span,expression.ToString(),right+" - "+left);
                    continue;
                }
                if(token.Text=="+" && right.ToString() is "FamilySchema" or "RequestTables" or "BrowsingSchema")
                {
                    foreach(var only in new[]{left,right})yield return new(tree,expression.Span,expression.ToString(),only.ToString());
                    continue;
                }
            }
            string? replace=parent switch
            {
                BinaryExpressionSyntax or RelationalPatternSyntax or BinaryPatternSyntax=>token.Text switch
                {
                    ">="=>">",">"=>">=","<="=>"<","<"=>"<=","=="=>"!=", "!="=>"==",
                    "&&"=>"||","||"=>"&&","and"=>"or","or"=>"and",
                    "+" when parent is BinaryExpressionSyntax b && !b.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(l=>l.Token.Value is string)=>"-",
                    "-"=>"+","*"=>"/",_=>null
                },
                PrefixUnaryExpressionSyntax when token.Text=="!"=>"",
                LiteralExpressionSyntax when token.Text=="true"=>"false",
                LiteralExpressionSyntax when token.Text=="false"=>"true",
                IdentifierNameSyntax when parent.Parent is MemberAccessExpressionSyntax m && m.Expression.ToString()=="Math"
                    =>token.Text switch {"Min"=>"Max","Max"=>"Min",_=>null},
                _=>null
            };
            if (replace!=null) yield return new(tree,token.Span,token.Text,replace);
        }
        string source=tree.GetText().ToString();
        foreach(var (target,from,to) in special)
        {
            if (file!=target || from==to) continue;
            int i=source.IndexOf(from,StringComparison.Ordinal);
            if (i<0) throw new InvalidOperationException($"Missing mutation target in {file}. {from}");
            yield return new(tree,new TextSpan(i,from.Length),from,to);
        }
    }
}
