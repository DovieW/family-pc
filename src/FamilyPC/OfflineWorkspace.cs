using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;

namespace FamilyPC;

// Read-only evidence from an already restricted Windows account. The ordinary
// Family PC AppLocker baseline permits arbitrary Windows and Program Files
// applications and is deliberately insufficient. Never alter it at cutoff.
public sealed record OfflineWorkspace(string Sid,string[] Paths,DateTimeOffset Checked)
{
    // A single wildcard deny must cover the whole collection for this exact
    // child. Additional allow rules cannot defeat an explicit AppLocker deny.
    internal static OfflineWorkspace? Inspect(string xml,string sid,string[] reviewed,DateTimeOffset checkedAt,string[]? support=null)
    {
        if(reviewed.Length==0 || xml.Length>4*1024*1024)return null;
        using var source=new StringReader(xml);
        using var reader=XmlReader.Create(source,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null});
        var root=XDocument.Load(reader).Root;
        if(root?.Name!="AppLockerPolicy" || (string?)root.Attribute("Version")!="1")return null;
        IEnumerable<XElement> Denies(string kind,string name)
        {
            var group=root.Elements("RuleCollection").SingleOrDefault(e=>(string?)e.Attribute("Type")==kind);
            if((string?)group?.Attribute("EnforcementMode")!="Enabled")return [];
            return group!.Elements(name).Where(r=>(string?)r.Attribute("UserOrGroupSid")==sid &&
                (string?)r.Attribute("Action")=="Deny" && r.Elements("Conditions").Count()==1);
        }
        static bool AllFiles(XElement r)=>r.Element("Conditions")!.Elements().ToArray() is [var path] &&
            path.Name=="FilePathCondition" && (string?)path.Attribute("Path")=="*";
        static bool AllPackages(XElement r)
        {
            var condition=r.Element("Conditions")!.Elements().SingleOrDefault();
            var range=condition?.Element("BinaryVersionRange");
            return condition?.Name=="FilePublisherCondition" && !r.Elements("Exceptions").Any() &&
                (string?)condition.Attribute("PublisherName")=="*" && (string?)condition.Attribute("ProductName")=="*" &&
                (string?)condition.Attribute("BinaryName")=="*" && (string?)range?.Attribute("LowSection")=="0.0.0.0" &&
                (string?)range?.Attribute("HighSection")=="*";
        }
        foreach(var type in new[]{"Script","Msi"})
            if(!Denies(type,"FilePathRule").Any(r=>AllFiles(r) && !r.Elements("Exceptions").Any()))return null;
        if(!Denies("Appx","FilePublisherRule").Any(AllPackages))return null;
        foreach(var rule in Denies("Exe","FilePathRule").Where(AllFiles))
        {
            var exceptions=rule.Elements("Exceptions").Elements().ToArray();
            if(exceptions.Length==0 || exceptions.Any(e=>e.Name!="FilePathCondition"))continue;
            var paths=exceptions.Select(e=>(string?)e.Attribute("Path")??"").ToArray();
            if(!paths.All(p=>reviewed.Contains(p,StringComparer.OrdinalIgnoreCase) ||
                support?.Contains(p,StringComparer.OrdinalIgnoreCase)==true))continue;
            var apps=paths.Intersect(reviewed,StringComparer.OrdinalIgnoreCase).ToArray();
            if(apps.Length>0)return new(sid,apps,checkedAt);
        }
        return null;
    }

    internal static string[] Infrastructure(string windows,string companion)=>
        [companion,windows+@"\explorer.exe",windows+@"\System32\ctfmon.exe",windows+@"\System32\userinit.exe",
         windows+@"\System32\sihost.exe",windows+@"\System32\RuntimeBroker.exe",windows+@"\System32\taskhostw.exe"];

    internal bool Covers(string sid,DateTimeOffset now,string app,IEnumerable<string> running,
        string windows,string companion)
    {
        if(Sid!=sid || (now-Checked).TotalSeconds is <0 or >40)return false;
        var allowed=Paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool present=false;
        var infrastructure=Infrastructure(windows,companion).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var file in running)
        {
            if(infrastructure.Contains(file))continue;
            if(!allowed.Contains(file))return false;
            if(ProgramCatalog.Name(file)==app)present=true;
        }
        return present;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessEntry
    {
        public int Session,Id;
        public IntPtr Name,User;
    }
    [DllImport("wtsapi32.dll",SetLastError=true)]
    private static extern bool WTSEnumerateProcessesW(IntPtr server,int reserved,int version,out IntPtr buffer,out int count);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(IntPtr data);

    // New launches are covered by the effective policy. Check processes that
    // predate it too. A missing image or an unreadable child process fails shut.
    [SupportedOSPlatform("windows")]
    internal bool Active(ConsoleSession session,string app,DateTimeOffset now)
    {
        try
        {
            if(Sid!=session.Sid || !Paths.All(ProgramCatalog.Present))return false;
            if(!WTSEnumerateProcessesW(IntPtr.Zero,0,1,out var buffer,out var count))return false;
            List<string> paths=[];
            try
            {
                var stride=Marshal.SizeOf<ProcessEntry>();
                for(int i=0;i<count;i++)
                {
                    var row=Marshal.PtrToStructure<ProcessEntry>(buffer+i*stride);
                    if(row.Session!=session.Id)continue;
                    if(row.User==IntPtr.Zero)return false;
                    if(new SecurityIdentifier(row.User).Value!=Sid)continue;
                    using var process=Process.GetProcessById(row.Id);
                    if(process.SessionId!=session.Id || process.MainModule?.FileName is not {} file)return false;
                    paths.Add(file);
                }
            }
            finally{WTSFreeMemory(buffer);}
            return Covers(session.Sid,now,app,paths,Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Path.Combine(AppContext.BaseDirectory,"FamilyCompanion.exe"));
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception
            or IOException or UnauthorizedAccessException){return false;}
    }
}
