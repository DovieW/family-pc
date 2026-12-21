using FamilyPC;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

internal static class ReleaseTests
{
    private sealed class Clock : TimeProvider
    {
        public int Seconds;
        public override long GetTimestamp()=>Seconds;
        public override long TimestampFrequency=>1;
    }
    private sealed class Server(byte[] body,byte[] signature,byte[] payload) : HttpMessageHandler
    {
        internal bool Redirect;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.RequestUri!.Host!="github.com" || request.Method != HttpMethod.Get) throw new Exception("Unexpected feed request");
            if (Redirect) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect) {
                Headers={Location=new Uri("https://other.example/changed")} });
            byte[] data=request.RequestUri.AbsolutePath switch
            {
                "/example/family-pc/releases/latest/download/family-pc-release.json"=>body,
                "/example/family-pc/releases/latest/download/family-pc-release.sig"=>signature,
                "/example/family-pc/releases/download/v1.2.3/FamilyPC-win-x64.zip"=>payload,
                _=>throw new Exception("Wrong release path")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)});
        }
    }
    public static async Task Run(string temp,Action<bool,string> check,bool rulesOnly)
    {
        static bool Refused(Action operation)
        {
            try { operation(); return false; } catch (InvalidDataException) { return true; }
        }
        var settings=new UpdateSettings("example/family-pc","");
        check(settings.InWindow(2) && settings.InWindow(4) && !settings.InWindow(5) && !settings.InWindow(1),"local safe-window boundaries");
        var midnight=settings with { StartHour=22,EndHour=3 };
        check(midnight.InWindow(23) && midnight.InWindow(2) && !midnight.InWindow(12),"cross-midnight window");
        check(midnight.InWindow(22) && !midnight.InWindow(3),"overnight maintenance includes start and excludes end");
        var clock=new Clock();
        var quiet=new QuietTime(clock);
        bool ready=false;
        for(clock.Seconds=0;clock.Seconds<600;clock.Seconds+=20) ready |= quiet.Ready(settings,3,false);
        check(!ready && quiet.Ready(settings,3,false),"full idle interval required");
        check(!quiet.Ready(settings,3,true) && !quiet.Ready(settings,3,false),"foreground sessions reset quiet time");
        clock.Seconds+=700;
        check(!quiet.Ready(settings,3,false),"wake from sleep starts new quiet period");
        check(!quiet.Ready(settings,10,false),"daytime activation deferred");
        var shortWindow=settings with {QuietMinutes=1};
        clock.Seconds=0;
        check(!quiet.Ready(shortWindow,3,false),"first observation starts quiet interval");
        clock.Seconds=45;
        check(!quiet.Ready(shortWindow,3,false),"45 seconds is still inside the observation limit");
        clock.Seconds=60;
        check(quiet.Ready(shortWindow,3,false),"45-second gap keeps the original quiet start");
        if (rulesOnly) return;
        using var key=RSA.Create(3072);
        settings=settings with {PublicKey=key.ExportSubjectPublicKeyInfoPem()};
        settings.Validate();
        check(Refused(()=>(settings with {EndHour=settings.StartHour}).Validate()),"equal maintenance hours are invalid");
        check(Refused(()=>(settings with {Repository="example/../../other"}).Validate()),"fixed GitHub repository syntax");
        byte[] bytes=[1,2,3,4,5];
        var info=new ReleaseInfo(1,"FamilyPC-win-x64",settings.Repository,"1.2.3",bytes.Length,Convert.ToHexString(SHA256.HashData(bytes)));
        var data=JsonSerializer.SerializeToUtf8Bytes(info,Files.Json);
        var sig=key.SignData(data,HashAlgorithmName.SHA256,RSASignaturePadding.Pss);
        check(ReleaseInfo.Verify(settings,data,sig)==info,"publisher signature verified");
        check(Refused(()=>ReleaseInfo.Verify(settings,[..data,32],sig)),"changed release metadata rejected");
        check(Refused(()=>ReleaseInfo.Verify(settings with {Repository="other/team"},data,sig)),"channel bound to repository");
        check(Refused(()=>info.CheckPackage(new MemoryStream([1,2,3,4,6]))),"modified archive rejected");
        check(Refused(()=>ReleaseInfo.Parse("1.2.3-beta")),"stable channel accepts only release versions");
        check(ReleaseInfo.Parse("1.10.0")>ReleaseInfo.Parse("1.9.9"),"numeric version ordering");
        using var server=new Server(data,sig,bytes);
        using var http=new HttpClient(server);
        var feed=new ReleaseFeed(http,settings);
        check(await feed.Latest(default)==info,"feed uses only signed metadata");
        string archive=Path.Combine(temp,"signed.bin");
        await feed.Download(info,archive,default);
        check(File.ReadAllBytes(archive).SequenceEqual(bytes),"pin download to verified version and hash");
        server.Redirect=true;
        try { await feed.Latest(default); throw new Exception("Unexpected redirect followed"); }
        catch(InvalidDataException) { check(true,"third-party release redirect refused"); }
        static void Inspect(string? extra,string? omit=null,string? stale=null,string? malformed=null)
        {
            using var file=new MemoryStream();
            using (var zip=new ZipArchive(file,ZipArchiveMode.Create,true))
            {
                foreach(var name in new[]{"app/FamilyPC.exe","app/FamilyPC.dll","app/FamilyCompanion.exe","app/FamilyCompanion.dll",
                    "app/FamilyCore.dll","app/FamilyPC.runtimeconfig.json","app/FamilyCompanion.runtimeconfig.json",
                    "app/e_sqlite3.dll","app/coreclr.dll","app/hostfxr.dll","app/System.Windows.Forms.dll",
                    "Common.ps1","Release.ps1","Update.ps1","Refresh-Maintenance.ps1","Policy.ps1","Application-Control.ps1","Backup.ps1"}
                    .Concat(WebShell.Assets.Select(asset=>"app/wwwroot/"+asset)))
                    if(name!=omit)zip.CreateEntry(name);
                foreach(var project in new[]{"FamilyPC","FamilyCompanion"})
                {
                    var name="app/"+project+".deps.json";
                    if(name==omit)continue;
                    using var stream=zip.CreateEntry(name).Open();
                    if(project==malformed){stream.Write("broken"u8);continue;}
                    var runtime=".NETCoreApp,Version=v10.0/win-x64";
                    var key=project+"/1.2.3";
                    var core="FamilyCore/1.2.3";
                    var library=new {type="project"};
                    var target=new Dictionary<string,object>
                    {
                        [key]=new {dependencies=new {FamilyCore=project==stale?"0.3.0":"1.2.3"},
                            runtime=new Dictionary<string,object>{{project+".dll",new {}}}},
                        [core]=new {runtime=new Dictionary<string,object>{{"FamilyCore.dll",new {}}}}
                    };
                    JsonSerializer.Serialize(stream,new {
                        runtimeTarget=new {name=runtime},targets=new Dictionary<string,object>{{runtime,target}},
                        libraries=new Dictionary<string,object>{{key,library},{core,library}}
                    });
                }
                if (extra!=null) zip.CreateEntry(extra);
            }
            file.Position=0;
            using var reader=new ZipArchive(file,ZipArchiveMode.Read);
            ReleaseInfo.Inspect(reader,"1.2.3");
        }
        Inspect(null);
        foreach(var project in new[]{"FamilyPC","FamilyCompanion"})
        {
            check(Refused(()=>Inspect(null,stale:project)),"reject a stale dependency version in "+project);
            check(Refused(()=>Inspect(null,malformed:project)),"reject malformed runtime metadata in "+project);
        }
        foreach(var omitted in new[]{"app/wwwroot/live.js","app/wwwroot/alerts.js","Application-Control.ps1","Policy.ps1",
            "app/FamilyCore.dll","app/FamilyCompanion.deps.json","app/FamilyPC.deps.json","app/FamilyPC.runtimeconfig.json",
            "app/FamilyCompanion.runtimeconfig.json","app/e_sqlite3.dll","app/coreclr.dll","app/hostfxr.dll","app/System.Windows.Forms.dll"})
            check(Refused(()=>Inspect(null,omitted)),"incomplete update rejected before activation");
        foreach (var bad in new[]{"app/../escape","app/FamilyPC.EXE","app/control/policy.json","app/household.pfx","app/b:stream","/outside"})
            check(Refused(()=>Inspect(bad)),"archive entry constraints");
    }
}
