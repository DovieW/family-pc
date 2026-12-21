using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
namespace FamilyPC;

public record MessageInput(string Body);
public record ReportQuery(DateOnly From,DateOnly To,long? Before=null,string? Search=null);

public static class Dashboard
{
    public static WebApplication Create(Device device, Files files, IPAddress address, int port, bool demo)
    {
        var phones = new Pairings(files, TimeProvider.System);
        var alerts=new Alerts(files,device,phones,demo);
        static string Current(HttpContext ctx)=>(string?)ctx.Items["phone"]??"";
        var control = new Control(device, files, demo ? new DemoTime() : TimeProvider.System, demo);
        var live = LiveView.Create(device, files, demo);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [], EnvironmentName = "Production",
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });
        builder.Services.AddWindowsService(o => o.ServiceName = "FamilyPC");
        builder.Services.ConfigureHttpJsonOptions(o => FamilySettings.RequireCompleteOptions(o.SerializerOptions));
        builder.Services.AddHostedService(_ => live);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddFixedWindowLimiter("pair", l =>
            {
                l.PermitLimit = 8;
                l.Window = TimeSpan.FromMinutes(1);
                l.QueueLimit = 0;
                l.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
            });
        });
        var certificates=demo?null:new DashboardCertificate(files,device.Host);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 8192;
            if (demo) k.Listen(IPAddress.Loopback, port);
            else
            {
                k.Listen(address,port,endpoint=>endpoint.UseHttps(tls=>
                    tls.ServerCertificateSelector=(_,_)=>certificates!.Select(DateTimeOffset.UtcNow)));
            }
        });
        var app = builder.Build();
        if(certificates!=null)app.Lifetime.ApplicationStopped.Register(certificates.Dispose);
        string origin = demo ? $"http://127.0.0.1:{port}" : $"https://{device.Host}:{port}";
        const string CookieName = "__Host-family-pc";
        long lastActivity = 0;
        app.Use(async (ctx, next) =>
        {
            var req = ctx.Request;
            var res = ctx.Response;
            res.Headers.CacheControl = "no-store";
            res.Headers.XContentTypeOptions = "nosniff";
            res.Headers.ContentSecurityPolicy = "default-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'; worker-src 'self'; img-src 'self' blob:";
            res.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            res.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
            res.Headers["X-Frame-Options"] = "DENY";
            res.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), display-capture=()";
            res.Headers["Referrer-Policy"] = "no-referrer";
            if (!string.Equals(req.Scheme + "://" + req.Host.Value, origin, StringComparison.OrdinalIgnoreCase))
            {
                res.StatusCode = 400;
                return;
            }
            if (!req.Path.StartsWithSegments("/api")) { await next(); return; }
            if(!demo && files.Activating)
            {
                res.StatusCode=503;
                res.Headers.RetryAfter="5";
                return;
            }
            if (req.Headers["Sec-Fetch-Site"] == "cross-site" || req.Headers["X-Family-PC"] != "1" || (req.Method != "GET" &&
                (!req.HasJsonContentType() || req.Headers.Origin != origin)))
            {
                res.StatusCode = 403;
                return;
            }
            if (!demo && !req.Path.Equals("/api/pair"))
            {
                var phone = phones.Find(req.Cookies[CookieName]);
                if (phone is null) { res.StatusCode = 401; return; }
                ctx.Items["phone"] = phone.Id;
                var parent=phones.Name(phone);
                if(parent==null && !req.Path.Equals("/api/phones/"+phone.Id+"/revoke"))
                {
                    res.StatusCode=403;
                    await res.WriteAsJsonAsync(new {error="Ask the Windows administrator to assign this phone to a parent."});
                    return;
                }
                var now=DateTime.UtcNow.Ticks;
                if (now - Interlocked.Read(ref lastActivity) > 10*TimeSpan.TicksPerSecond)
                {
                    Interlocked.Exchange(ref lastActivity, now);
                    // Coalesce activity marks. Never store the phone ID, page or image.
                    try { Files.Write(files.PathOf("control/last-view.txt"),true); }
                    catch (IOException) { Interlocked.Exchange(ref lastActivity,0); }
                }
            }
            if((req.Path.StartsWithSegments("/api/children") || req.Path.StartsWithSegments("/api/simulate")) &&
                ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is {IsReadOnly:false} size)
                size.MaxRequestBodySize=1024*1024;
            try { await next(); }
            catch (StalePolicyException) { res.StatusCode = 409; }
            catch (Exception e) when (e is InvalidDataException or FormatException or ArgumentException)
            {
                res.StatusCode = 400;
                await res.WriteAsJsonAsync(new { error = e is InvalidDataException ? e.Message : "Check your entry." });
            }
        });
        WebShell.Map(app);
        app.UseRouting();
        app.UseRateLimiter();
        live.Map(app,device);
        app.MapGet("/api/history/{id}", (string id, DateOnly date) => control.HistoryFor(id, date));
        app.MapPost("/api/report/{id}", (string id, ReportQuery query) =>
        {
            Guard.That(device.Children.Any(c=>c.Id==id),"Unknown child.");
            return files.History.Report(id,query.From,query.To,query.Before,query.Search);
        });
        app.MapGet("/api/health-events",(long? before)=>files.History.Timeline("",device.Zone(),before:before));
        app.MapGet("/api/events/{id}", (string id, DateOnly? from,DateOnly? to,long? before,string? search,bool? requests,bool? programs) =>
        {
            Guard.That(device.Children.Any(c=>c.Id==id),"Unknown child.");
            return files.History.Timeline(id,device.Zone(),from,to,before,search,requests??false,programsOnly:programs??false);
        });
        app.MapGet("/api/restrictions/{id}",(string id,long? before)=>
        {
            Guard.That(files.LoadPolicy(device).Plan.For(id).Features.Reasons,"Restriction explanations are off.");
            return files.History.Timeline(id,device.Zone(),before:before,size:20,blockedOnly:true);
        });
        app.MapGet("/api/program-notice/{id:long}",(long id)=>files.History.ProgramEvent(device,id) is {} item?
            Results.Ok(item):Results.NotFound(new{error="This program change is no longer available."}));
        app.MapGet("/api/weekly-notice/{id:long}",(long id)=>
            files.History.WeeklyEvent(device,id) is {} item && files.LoadPolicy(device).Plan.For(item.Child).Features.Digest?
                Results.Ok(new {item.Child,item.End}):Results.NotFound(new{error="This weekly digest is unavailable."}));
        app.MapGet("/api/programs/{id}", (string id) => ProgramReport.For(files,device,id));
        app.MapGet("/api/family/{id}",(string id)=>control.Detail(id));
        app.MapPost("/api/simulate/{id}",(string id,Scenario input)=>control.Simulate(id,input));
        static IResult Failure(EditReply result)=>Results.Json(new {error=result.Error},statusCode:result.Status);
        app.MapPost("/api/message/{id}",async (string id,MessageInput input,HttpContext ctx)=>
        {
            if(demo)control.Message(id,input.Body,"Demo parent");
            else
            {
                var response=await ParentWriter.Send(files,new(Current(ctx),id,null,input.Body),ctx.RequestAborted);
                if(response.Status!=200)return Failure(response);
            }
            return Results.Ok(control.Detail(id));
        });
        app.MapGet("/api/revisions",(long? before)=>files.History.Edits(before));
        app.MapGet("/api/revisions/{key:long}",(long key)=>files.History.ReviewEdit(key,files.LoadPolicy(device)).Preview);
        app.MapGet("/api/spans/{id}",(string id,DateOnly day,long? before)=>
        {
            Guard.That(files.LoadPolicy(device).Plan.For(id).Features.Timeline,"Activity timeline is off.");
            return files.History.Spans(id,day,before);
        });
        app.MapGet("/api/digest/{id}",(string id,DateOnly end)=>
        {
            Guard.That(files.LoadPolicy(device).Plan.For(id).Features.Digest,"Weekly digest is off.");
            return files.History.Digest(id,end,device.Zone());
        });
        app.MapGet("/api/home", () => control.Dashboard());
        app.MapGet("/api/options", () => new { child = OptionsCatalog.Child, computer = OptionsCatalog.Computer });
        app.MapPost("/api/children/{id}", async (string id, Change input,HttpContext ctx) =>
        {
            if(!demo)
            {
                var response=await ParentWriter.Send(files,new(Current(ctx),id,input,null),ctx.RequestAborted);
                if(response.Status!=200)return Failure(response);
            }
            else
            {
                control.Apply(id,input,"Demo parent");
                var rules=files.LoadPolicy(device);
                files.History.RecordAnswers(rules);
                files.History.ObservePermissions(rules,new DemoTime().GetUtcNow());
            }
            if (input is {Action: "pause", Paused: true} or {Action: "shareMode"}) live.Pause(id);
            return Results.Ok(control.Dashboard());
        });
        app.MapPost("/api/pair", (PairRequest request, HttpContext ctx) =>
        {
            if (demo || request.Code is null || phones.Redeem(request.Code) is not { } key) return Results.Unauthorized();
            ctx.Response.Cookies.Append(CookieName, key, new CookieOptions
            {
                Secure = true, HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromDays(90)
            });
            return Results.NoContent();
        }).RequireRateLimiting("pair");
        app.MapGet("/api/alerts",(HttpContext ctx)=>alerts.Status(Current(ctx)));
        app.MapPost("/api/alerts",(AlertChoice input,HttpContext ctx)=>
        {
            alerts.Save(Current(ctx),input,DateTimeOffset.UtcNow);
            return alerts.Status(Current(ctx));
        });
        app.MapPost("/api/alerts/test",(HttpContext ctx)=>
        {
            alerts.Test(Current(ctx));
            return Results.NoContent();
        });
        app.MapGet("/api/phones", (HttpContext ctx) => phones.List((string?)ctx.Items["phone"] ?? ""));
        app.MapPost("/api/phones/{id}/revoke", (string id, HttpContext ctx) =>
        {
            if (!demo && id!=Current(ctx))return Results.StatusCode(403);
            phones.Revoke(id);
            alerts.Remove(id);
            live.Stop(id);
            if (id == (string?)ctx.Items["phone"]) ctx.Response.Cookies.Delete(CookieName, new CookieOptions { Secure = true, Path = "/" });
            return Results.NoContent();
        });
        return app;
    }
}
