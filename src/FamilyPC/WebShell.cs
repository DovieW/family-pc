using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;

namespace FamilyPC;

// Only public UI assets enter the offline cache. Never enumerate a directory that
// might acquire deployment files or credentials. Hold a coherent build in memory.
internal static class WebShell
{
    internal static readonly string[] Assets = [
        "index.html", "manifest.webmanifest", "style.css", "app.js", "activity.js", "pwa.js",
        "permissions.js", "family.js", "reports.js", "alerts.js", "manage.css",
        "icon.svg", "icon.png", "icon-192.png", "apple.png", "maskable.png", "hill.svg", "live.js", "live.css"
    ];

    public static void Map(WebApplication app)
    {
        var types = new FileExtensionContentTypeProvider();
        var hashes = new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach (var name in Assets)
        {
            var bytes = File.ReadAllBytes(Path.Combine(app.Environment.WebRootPath, name));
            string path = name == "index.html" ? "/" : "/" + name;
            string type = Path.GetExtension(name) switch
            {
                ".webmanifest" => "application/manifest+json",
                ".js" => "text/javascript; charset=utf-8",
                _ => types.TryGetContentType(name, out var result) ? result : throw new InvalidDataException(name)
            };
            hashes[path] = Convert.ToHexStringLower(SHA256.HashData(bytes));
            app.MapMethods(path, ["GET", "HEAD"], () => Results.Bytes(bytes, type));
            if (path == "/") app.MapMethods("/index.html", ["GET", "HEAD"], () => Results.Bytes(bytes, type));
        }
        using var source = typeof(WebShell).Assembly.GetManifestResourceStream("FamilyPC.ShellWorker")!;
        using var reader = new StreamReader(source);
        string template = reader.ReadToEnd();
        string list = JsonSerializer.Serialize(hashes);
        string build = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(template + list)));
        string worker = template.Replace("__ASSETS__", list).Replace("__BUILD__", build);
        app.MapMethods("/sw.js", ["GET", "HEAD"], () => Results.Text(worker, "text/javascript; charset=utf-8"));
    }
}
