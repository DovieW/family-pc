using System.Net;
using FamilyPC;

var action = args.FirstOrDefault();
if (action?.StartsWith("chrome-extension://", StringComparison.Ordinal) == true)
    return await ChromeHost.MainAsync(args);
if (action is "export-settings" or "check-settings" or "apply-settings")
{
    if (args.Length != (action == "apply-settings" ? 4 : 3))
        throw new ArgumentException("Supply the store, settings file and (to apply) the expected policy revision.");
    var store = new Files(Path.GetFullPath(args[1]));
    var computer = store.LoadDevice();
    var policy = store.LoadPolicy(computer);
    string file = Path.GetFullPath(args[2]);
    if (action == "export-settings")
    {
        using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        System.Text.Json.JsonSerializer.Serialize(output, FamilySettings.From(policy), Files.Json);
    }
    else
    {
        var settings = Files.Read<FamilySettings>(file);
        _ = settings.Merge(policy, computer);
        if (action == "apply-settings")
        {
            int expected = int.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture);
            new FamilyPC.Control(computer, store, TimeProvider.System, false).Import(settings, expected);
        }
    }
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new {
        action, revision = store.LoadPolicy(computer).Revision, profiles = computer.Children.Length }));
    return 0;
}
if (args is ["release-key",var folder,var repository])
{
    ReleaseInfo.NewKey(Path.GetFullPath(folder),repository);
    Console.WriteLine("Keep signing.pem on the publishing computer. Only updates.json goes to the PC.");
    return 0;
}
if (args is ["sign", var key, var archive])
{
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(ReleaseInfo.Sign(Path.GetFullPath(key),Path.GetFullPath(archive))));
    return 0;
}
if (action is not ("demo" or "validate" or "certificate" or "pair" or "serve" or "worker" or "care" or "quiet" or "health"))
{
    Console.Error.WriteLine("FamilyPC demo [port] | export-settings|check-settings|apply-settings <store> <file> [expected-revision] | validate|certificate|pair|serve|worker|care|health|quiet <store> | release-key <directory> <owner/repo> | sign <directory> <archive>");
    return 2;
}
var demo = action == "demo";
if (!demo && (args.Length != 2 || !Path.IsPathFullyQualified(args[1])))
    throw new ArgumentException("Supply the absolute store path.");
var scratch = demo ? Directory.CreateTempSubdirectory("family-pc-") : null;
var files = new Files(scratch?.FullName ?? args[1]);
if (demo) Demo.Create(files);
if (action == "care")
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    var supervisor = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory, Args = [] });
    supervisor.Services.AddWindowsService(o => o.ServiceName = "FamilyPCMaintenance");
    supervisor.Services.AddSingleton(files);
    supervisor.Services.AddHostedService<Maintenance>();
    await supervisor.Build().RunAsync();
    return 0;
}
if (action == "health")
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(Health.Inspect(files)));
    return 0;
}
var device = files.LoadDevice();
_ = files.LoadPolicy(device);
if (action == "quiet")
{
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
    var config=Files.Read<UpdateSettings>(files.PathOf("updates.json"));
    config.Validate();
    return files.LoadPolicy(device).Checks.AutomaticUpdates && config.InWindow(TimeZoneInfo.ConvertTime(DateTimeOffset.Now,device.Zone()).Hour) && !WindowsIdle.Busy(files,config) ? 0 : 75;
}
if (action == "validate")
{
    if (File.Exists(files.PathOf("checks.json"))) Files.Read<CheckSettings>(files.PathOf("checks.json")).Validate(device);
    if (File.Exists(files.PathOf("updates.json"))) Files.Read<UpdateSettings>(files.PathOf("updates.json")).Validate();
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
    host.Services.AddHostedService<RefreshSupervisor>();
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
