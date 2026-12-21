using System.IO.Compression;
using System.IO.Pipes;
using System.Net;
using System.Text.Json;
using FamilyPC;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

internal static class ChromeFixture
{
    // Run only on demand with a synthetic device, a private test pipe and
    // temporary history. Never add these test routes to the shipped service.
    public static async Task Run(string archive)
    {
        var temp = Directory.CreateTempSubdirectory("family-popup-");
        try
        {
            var files = new Files(temp.FullName);
            Demo.Create(files);
            var device = files.LoadDevice();
            var child = device.Children.Single(c=>c.Id=="mia");
            await using var app = Dashboard.Create(device,files,IPAddress.Loopback,5085,true);
            using (var zip=ZipFile.OpenRead(archive))
            {
                foreach(var file in new[]{"manifest.json","popup.html","popup.css","popup.js","domain.js","activity.js","icon32.png","icon48.png","hill.svg",
                    "budget.js","reporter.js","limit.html","limit.css","limit.js"})
                {
                    using var memory=new MemoryStream();
                    using var content=zip.GetEntry(file)!.Open();
                    content.CopyTo(memory);
                    string type=Path.GetExtension(file) switch {
                      ".json"=>"application/json", ".js"=>"text/javascript", ".css"=>"text/css", ".png"=>"image/png", ".svg"=>"image/svg+xml", _=>"text/html" };
                    var bytes=memory.ToArray();
                    app.MapGet("/popup/"+file,()=>Results.Bytes(bytes,type));
                }
            }
            app.MapGet("/test-templates",()=>Results.Json(Demo.Examples(),Files.Json));
            var activity=new BrowserActivity();
            app.MapPost("/test-native",async (HttpRequest req)=>{
                if(req.Headers.Origin!="http://127.0.0.1:5085" || req.ContentType!="application/octet-stream")
                    return Results.BadRequest();
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var token=timeout.Token;
                var command=await ChromeHost.Read(req.Body,token);
                string address="family-pc-test-"+Guid.NewGuid().ToString("N");
                await using var worker=new NamedPipeServerStream(address,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
                await using var host=new NamedPipeClientStream(".",address,PipeDirection.InOut,PipeOptions.Asynchronous);
                await Task.WhenAll(worker.WaitForConnectionAsync(token),host.ConnectAsync(token));
                var exchange=ChromeHost.Exchange(host,command,token);
                var wire=new byte[command.Length+2];
                await worker.ReadExactlyAsync(wire,token);
                if(wire[0]!=(byte)'@'||wire[^1]!=10)throw new InvalidDataException();
                var now=new DemoTime().GetUtcNow();
                var policy=files.LoadPolicy(device);
                files.History.RecordAnswers(policy);
                var rule=policy.Rules[child.Id];
                var day=DateOnly.FromDateTime(now.Date);
                var ledger=files.History.Ledger(day,files.LoadUsage());
                BudgetSnapshot? snapshot=null;
                var profile=req.Query.ContainsKey("profile");
                var exercise=profile || req.Query.ContainsKey("budget");
                if(exercise && !profile)
                {
                    rule=rule with {Options=rule.Controls with{WebHistory=true},SiteLimits=new(){{"film.example",1}}};
                    var stopped=rule.ExhaustedDomains(new Dictionary<string,int>{{"film.example",60}});
                    rule=rule.ApplyBudgets(now,stopped);
                    snapshot=new(TabBudget.For(rule,stopped,true,true)!,now,DateOnly.FromDateTime(now.Date));
                }
                var evaluation=BudgetEngine.Evaluate(policy,child.Id,now,device.Zone(),ledger,id=>files.History.Totals(id,day,ledger));
                if(!exercise || profile)rule=evaluation.Effective;
                if(profile && TabBudget.For(rule,evaluation.Exhausted,true,true,true) is {} budget)
                    snapshot=new(budget,now,day,true);
                var answer=ChromeRequests.Handle(wire.AsSpan(1,wire.Length-2),files.History,child,exercise,
                    rule,evaluation.Decision,now,activity,true,device.Zone(),()=>files.LoadPolicy(device),snapshot,exercise && !profile?null:evaluation);
                var response=JsonSerializer.SerializeToUtf8Bytes(answer,ChromeRequests.Json);
                await worker.WriteAsync(response,token);
                await worker.WriteAsync("\n"u8.ToArray(),token);
                using var output=new MemoryStream();
                await ChromeHost.Write(output,await exchange,token);
                Console.WriteLine(JsonSerializer.Serialize(new{request=ChromeRequests.Parse(command),
                    answer.Remaining,answer.Feedback,requests=answer.Requests.Select(r=>new{r.Kind,r.Target,r.Status}),
                    list=BrowserLists.From(rule)}));
                return Results.Bytes(output.ToArray(),"application/octet-stream");
            });
            await app.RunAsync();
        }
        finally { temp.Delete(true); }
    }
}
