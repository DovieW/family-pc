using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.Versioning;
using Microsoft.AspNetCore.DataProtection;

namespace FamilyPC;

// No keys in the parent API service, web root, backup archives or Git.
// Administrators + SYSTEM share a machine-bound Windows Data Protection key ring.
internal sealed class LocalVault(string directory,IDataProtectionProvider provider)
{
    internal string PathOf(string file) => Path.Combine(directory,file);
    internal IDataProtector Purpose(string purpose)=>provider.CreateProtector("FamilyPC.v1."+purpose);

    [SupportedOSPlatform("windows")]
    internal static LocalVault Open(Files files)
    {
        var folder=new DirectoryInfo(files.PathOf("private"));
        var permissions=new DirectorySecurity();
        permissions.SetAccessRuleProtection(true,false);
        foreach(var id in new[]{WellKnownSidType.LocalSystemSid,WellKnownSidType.BuiltinAdministratorsSid})
            permissions.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(id,null),FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        if(!folder.Exists)folder.Create(permissions);
        folder.Refresh();
        Guard.That(!folder.Attributes.HasFlag(FileAttributes.ReparsePoint),"Use local private storage.");
        if(!folder.GetAccessControl().AreAccessRulesProtected)folder.SetAccessControl(permissions);
        var keys=folder.CreateSubdirectory("keys");
        return new(folder.FullName,DataProtectionProvider.Create(keys,
            b=>b.SetApplicationName("FamilyPC").ProtectKeysWithDpapi(protectToLocalMachine:true)));
    }

    public static void WriteAtomic(string path,ReadOnlySpan<byte> data,bool replace)
    {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(data);
                stream.Flush(true);
            }
            File.Move(tmp,path,replace);
        }
        finally{File.Delete(tmp);}
    }
}
