using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace FamilyPC;

// Check only the configured support account. No password lookup, account
// creation, interactive logon or change to group membership.
internal static class AdminAccount
{
    private const uint Disabled=0x2, Locked=0x10, IncludeIndirect=1;
    internal static string? Issue(string expected,string? actual,uint flags,bool administrator)
    {
        if(actual!=expected)return "Check · Configured account no longer matches this PC";
        if((flags&Disabled)!=0)return "Check · Administrator account disabled";
        if((flags&Locked)!=0)return "Check · Administrator account locked out";
        if(!administrator)return "Check · Designated account is outside local Administrators";
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UserInfo23
    {
        public IntPtr Name,FullName,Comment;
        public uint Flags;
        public IntPtr Sid;
    }

    [DllImport("netapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint NetUserGetInfo(IntPtr local,string name,uint level,out IntPtr result);

    [DllImport("netapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint NetUserGetLocalGroups(IntPtr local,string name,uint level,uint flags,
        out IntPtr data,uint length,out uint count,out uint total);

    [DllImport("netapi32.dll",ExactSpelling=true)]
    private static extern uint NetApiBufferFree(IntPtr data);

    [SupportedOSPlatform("windows")]
    internal static string? Check(string sid)
    {
        var expected=new SecurityIdentifier(sid);
        var qualified=expected.Translate(typeof(NTAccount)).Value;
        var name=qualified[(qualified.LastIndexOf('\\')+1)..];
        var identity=NetUserGetInfo(IntPtr.Zero,name,23,out var user);
        uint flags;
        string actual;
        try
        {
            if(identity!=0 || user==IntPtr.Zero)return "Check · Could not confirm the local administrator";
            var info=Marshal.PtrToStructure<UserInfo23>(user);
            actual=new SecurityIdentifier(info.Sid).Value;
            flags=info.Flags;
        }
        finally{if(user!=IntPtr.Zero)NetApiBufferFree(user);}
        if(Issue(sid,actual,flags,true) is {} issue)return issue;

        var admins=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null).Translate(typeof(NTAccount)).Value;
        var adminName=admins[(admins.LastIndexOf('\\')+1)..];
        uint status=NetUserGetLocalGroups(IntPtr.Zero,name,0,IncludeIndirect,out var groups,uint.MaxValue,out uint count,out _);
        try
        {
            if(status!=0)return "Check · Local administrator membership unavailable";
            bool found=false;
            // LOCALGROUP_USERS_INFO_0 is a single LPWSTR in each row.
            for(int i=0;i<count;i++)
            {
                var group=Marshal.PtrToStringUni(Marshal.ReadIntPtr(groups,checked(i*IntPtr.Size)));
                if(!StringComparer.OrdinalIgnoreCase.Equals(adminName,group))continue;
                found=true;
                break;
            }
            return Issue(sid,actual,flags,found);
        }
        finally{if(groups!=IntPtr.Zero)NetApiBufferFree(groups);}
    }
}
