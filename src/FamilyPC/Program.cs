using System.Net;
using FamilyPC;

var action = args.FirstOrDefault();
if (action is not ("demo" or "validate" or "certificate" or "pair" or "serve" or "worker"))
{
    Console.Error.WriteLine("FamilyPC demo [port] | validate <store> | certificate <store> | pair <store> | serve <store> | worker <store>");
    return 2;
}
var demo = action == "demo";
if (!demo && (args.Length != 2 || !Path.IsPathFullyQualified(args[1])))
    throw new ArgumentException("Supply the absolute store path.");
var scratch = demo ? Directory.CreateTempSubdirectory("family-pc-") : null;
var files = new Files(scratch?.FullName ?? args[1]);
if (demo) Demo.Create(files);
var device = files.LoadDevice();
_ = files.LoadPolicy(device);
if (action == "validate")
{
    Console.WriteLine("{\"valid\":true}");
    return 0;
}
var phones = new Pairings(files, TimeProvider.System);
if (action == "certificate")
{
    LocalCertificate.Create(files, device.Host);
    return 0;
}
if (action == "pair")
{
    Console.WriteLine($"One use within ten minutes: {phones.Issue()}");
    return 0;
}
if (action == "worker")
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        ContentRootPath = AppContext.BaseDirectory, Args = []
    });
    host.Services.AddWindowsService(o => o.ServiceName = "FamilyPCWorker");
    host.Services.AddSingleton(files);
    host.Services.AddSingleton(device);
    host.Services.AddSingleton<CompanionLink>();
    host.Services.AddHostedService(sp => OperatingSystem.IsWindows() ? sp.GetRequiredService<CompanionLink>() : throw new PlatformNotSupportedException());
    host.Services.AddHostedService<Worker>();
    await host.Build().RunAsync();
    return 0;
}

var port = demo ? (args.Length == 2 ? int.Parse(args[1]) : 5077) : 8443;
var app = Dashboard.Create(device, files, IPAddress.Parse(device.Address), port, demo);
if (demo)
{
    Console.WriteLine("Local demo only. " + $"http://127.0.0.1:{port}");
    app.Lifetime.ApplicationStopped.Register(() => scratch!.Delete(true));
}
await app.RunAsync();
return 0;
