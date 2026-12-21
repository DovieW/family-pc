using System.Net;
using FamilyPC;

var action = args.FirstOrDefault();
if (action?.StartsWith("chrome-extension://", StringComparison.Ordinal) == true)
    return await ChromeHost.MainAsync(args);
if (args is ["confirm-access",var method,var name])
{
    if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
    return SupportConfirmation.Run(method,name);
}
if (action=="backup")
{
    if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
    return LocalCare.Command(args);
}
if (action is "export-settings" or "check-settings" or "apply-settings")
    return SettingsCommand.Run(args, Console.Out, Console.Error);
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
if (args is ["restore-internet",var computer])
{
    if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
    Guard.That(computer.Equals(Environment.MachineName,StringComparison.OrdinalIgnoreCase),"Computer name differs.");
    var store=new Files(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"FamilyPC"));
    var catalog=ProgramCatalog.Read(store);
    (catalog with {Network=false}).Save(store);
    InternetRules.Replace([]);
    File.Delete(store.PathOf("internet-managed.json"));
    Console.WriteLine("Removed Family PC network filters. Local network authorization is off.");
    return 0;
}
if (action is not ("demo" or "showcase" or "validate" or "certificate" or "pair" or "serve" or "worker" or "care" or "quiet" or "health"))
{
    Console.Error.WriteLine("FamilyPC demo [port] | confirm-access ssh|codex <computer> | export-settings|check-settings|apply-settings <store> <file> [expected-revision [review]] | validate|certificate|pair|serve|worker|care|health|quiet <store> | release-key <directory> <owner/repo> | sign <directory> <archive>");
    return 2;
}
var demo = action is "demo" or "showcase";
if (!demo && (args.Length != 2 || !Path.IsPathFullyQualified(args[1])))
    throw new ArgumentException("Supply the absolute store path.");
var scratch = demo ? Directory.CreateTempSubdirectory("family-pc-") : null;
var files = new Files(scratch?.FullName ?? args[1]);
if (demo) Demo.Create(files,action=="showcase");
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
if(action=="worker" && OperatingSystem.IsWindows() && File.Exists(files.PathOf("private/restore.json")))
    new Backups(files,LocalVault.Open(files)).Resume();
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
    host.Services.AddSingleton(LocalVault.Open(files));
    host.Services.AddSingleton<CompanionLink>();
    host.Services.AddHostedService(sp => OperatingSystem.IsWindows() ? sp.GetRequiredService<CompanionLink>() : throw new PlatformNotSupportedException());
    host.Services.AddSingleton<AccessEngine>();
    host.Services.AddHostedService(sp=>OperatingSystem.IsWindows()?sp.GetRequiredService<AccessEngine>():throw new PlatformNotSupportedException());
    host.Services.AddHostedService<ParentWriter>();
    host.Services.AddHostedService<Worker>();
    host.Services.AddHostedService<LocalCare>();
    host.Services.AddHostedService<AlertWorker>();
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
