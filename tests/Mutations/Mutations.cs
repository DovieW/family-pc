using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

// Mutation operators are deliberately limited to deterministic family rules.
// SQL is a literal to Roslyn, so also perturb individual query boundaries.
static class Mutations
{
    private static readonly (string File,string From,string To)[] special =
    [
        ("ChromePrivacy.cs","current is Disabled","current is 0"),
        ("ChromePrivacy.cs","managed ? Action.Retained : Action.Ignore","Action.Ignore"),
        ("ChromePrivacy.cs","return Action.Apply;","return Action.Ignore;"),
        ("ChromeRequests.cs","w.Kind is \"site\" or \"time\"","w.Kind is \"site\""),
        ("ChromeRequests.cs","w.Updated.AddMinutes(15)","w.Updated.AddMinutes(14)"),
        ("ChromeRequests.cs","0, 900","0, 901"),
        ("ChromeRequests.cs","history.Requests(child.Id, rule.Answers)","history.Requests(child.Id)"),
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
        ("Control.cs","accept && !alreadyAllowed","accept"),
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
        ("Requests.cs","updated <= $now-900","updated < $now-900"),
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
        ("Control.cs","clock.GetUtcNow().AddMinutes(15)","clock.GetUtcNow().AddMinutes(14)"),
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

    public static IEnumerable<Mutation> For(SyntaxTree tree)
    {
        string file=Path.GetFileName(tree.FilePath);
        foreach(var token in tree.GetRoot().DescendantTokens())
        {
            if (token.Parent is not {} parent || !Target(file,parent)) continue;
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
