using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;

namespace FamilyPC;

public sealed record ProgramNetwork(string Sid,string[] Allowed);
public sealed record InternetRule(string Sid,Guid Layer,string? Path)
{
    public bool Allow=>Path!=null;
    public static readonly Guid V4=new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    public static readonly Guid V6=new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");

    internal static readonly Guid UserId=new("af043a0a-b34d-4f86-979c-c90371af6e66");
    internal static readonly Guid AppId=new("d78e1e87-8644-4ea5-9437-d809ecefc971");

    public static IEnumerable<InternetRule> Plan(ProgramNetwork[] profiles)
    {
        foreach(var p in profiles)
            foreach(var layer in new[]{V4,V6})
            {
                foreach(var path in p.Allowed.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
                    yield return new(p.Sid,layer,path);
                yield return new(p.Sid,layer,null);
            }
    }
}

// Each key is generated at insertion and BFE returns the matching runtime ID.
// A different filter or a stale registration cannot pass a same-count check.
internal sealed record FilterReceipt(Guid Key,ulong Id,Guid Layer,uint Action,uint Conditions,bool Enabled)
{
    internal static bool Matches(IReadOnlyList<FilterReceipt> expected,IReadOnlyList<FilterReceipt> installed) =>
        expected.Count==installed.Count && expected.All(e=>e.Enabled && e.Id!=0) &&
        expected.DistinctBy(e=>e.Key).Count()==expected.Count && expected.ToHashSet().SetEquals(installed);
}

// Windows x64 SDK types from fwpmtypes.h. A soft permit only exempts an
// application from our own default block. Windows Firewall keeps its own vote.
[SupportedOSPlatform("windows")]
internal static class InternetRules
{
    private const string Library="fwpuclnt.dll";
    private const uint Missing=0x80320007, Persistent=1, Disabled=0x20, Permit=0x1002, Block=0x1001;
    private const uint ByteRange=1, AppBlob=12, Descriptor=14;
    private static readonly Guid Group=new("815932c9-9a80-48c5-85b5-d4015075b929");
    private const string Name="Family PC · Child internet access";

    [StructLayout(LayoutKind.Sequential)] private struct Display {public IntPtr Name,Description;}
    [StructLayout(LayoutKind.Sequential)] private struct Blob {public uint Length;public IntPtr Data;}
    [StructLayout(LayoutKind.Sequential)] private struct Value {public uint Type;public IntPtr Data;}
    [StructLayout(LayoutKind.Sequential)] private struct Condition {public Guid Key;public uint Match;public Value Value;}
    [StructLayout(LayoutKind.Sequential)] private struct ActionValue {public uint Type;public Guid Key;}
    [StructLayout(LayoutKind.Sequential)] private struct Sublayer
    {
        public Guid Key;public Display Display;public uint Flags;public IntPtr Provider;public Blob Data;public ushort Weight;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Filter
    {
        public Guid Key;public Display Display;public uint Flags;public IntPtr Provider;public Blob Data;
        public Guid Layer,Group;public Value Weight;public uint Count;public IntPtr Conditions;
        public ActionValue Action;public ulong Context1,Context2;public IntPtr Reserved;public ulong Id;public Value Effective;
    }
    [DllImport(Library)] private static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,IntPtr session,out IntPtr engine);
    [DllImport(Library)] private static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport(Library)] private static extern uint FwpmTransactionBegin0(IntPtr engine,uint flags);
    [DllImport(Library)] private static extern uint FwpmTransactionCommit0(IntPtr engine);
    [DllImport(Library)] private static extern uint FwpmTransactionAbort0(IntPtr engine);
    [DllImport(Library)] private static extern uint FwpmSubLayerGetByKey0(IntPtr engine,in Guid key,out IntPtr sublayer);
    [DllImport(Library)] private static extern uint FwpmSubLayerAdd0(IntPtr engine,in Sublayer sublayer,IntPtr security);
    [DllImport(Library)] private static extern uint FwpmSubLayerDeleteByKey0(IntPtr engine,in Guid key);
    [DllImport(Library)] private static extern uint FwpmFilterAdd0(IntPtr engine,in Filter filter,IntPtr security,out ulong id);
    [DllImport(Library)] private static extern uint FwpmFilterDeleteByKey0(IntPtr engine,in Guid key);
    [DllImport(Library)] private static extern uint FwpmFilterCreateEnumHandle0(IntPtr engine,IntPtr template,out IntPtr cursor);
    [DllImport(Library)] private static extern uint FwpmFilterDestroyEnumHandle0(IntPtr engine,IntPtr cursor);
    [DllImport(Library)] private static extern uint FwpmFilterEnum0(IntPtr engine,IntPtr cursor,uint count,out IntPtr rows,out uint returned);
    [DllImport(Library,CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr appId);
    [DllImport(Library)] private static extern void FwpmFreeMemory0(ref IntPtr memory);

    internal static bool LayoutMatches() => IntPtr.Size==8 && Marshal.SizeOf<Filter>()==200 &&
        Marshal.SizeOf<Condition>()==40 && Marshal.SizeOf<Sublayer>()==72 &&
        Marshal.OffsetOf<Filter>(nameof(Filter.Conditions)).ToInt32()==120 &&
        Marshal.OffsetOf<Filter>(nameof(Filter.Id)).ToInt32()==176;

    private static void Check(uint result)
    {
        if(result!=0)throw new Win32Exception(unchecked((int)result),"Windows internet policy result 0x"+result.ToString("X8"));
    }

    private static List<FilterReceipt> Owned(IntPtr engine,Guid? scope=null)
    {
        var keys=new List<FilterReceipt>();
        Check(FwpmFilterCreateEnumHandle0(engine,IntPtr.Zero,out var cursor));
        try
        {
            while(true)
            {
                Check(FwpmFilterEnum0(engine,cursor,256,out var rows,out var count));
                try
                {
                    for(int i=0;i<count;i++)
                    {
                        var row=Marshal.PtrToStructure<Filter>(Marshal.ReadIntPtr(rows,i*IntPtr.Size));
                        if(row.Group!=(scope??Group))continue;
                        Guard.That(Marshal.PtrToStringUni(row.Display.Name)==Name,"Another policy uses the Family PC sublayer.");
                        keys.Add(new(row.Key,row.Id,row.Layer,row.Action.Type,row.Count,
                            (row.Flags & (Persistent|Disabled))==Persistent));
                    }
                }
                finally {if(rows!=IntPtr.Zero)FwpmFreeMemory0(ref rows);}
                if(count<256)break;
            }
        }
        finally{FwpmFilterDestroyEnumHandle0(engine,cursor);}
        return keys;
    }

    private static FilterReceipt Add(IntPtr engine,InternetRule entry,IntPtr name,Guid scope)
    {
        var descriptor=new RawSecurityDescriptor("O:SYG:SYD:(A;;0x1;;;"+entry.Sid+")");
        var data=new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(data,0);
        var stride=Marshal.SizeOf<Condition>();
        IntPtr user=IntPtr.Zero,blob=IntPtr.Zero,array=IntPtr.Zero,app=IntPtr.Zero;
        try
        {
            user=Marshal.AllocHGlobal(data.Length);
            Marshal.Copy(data,0,user,data.Length);
            blob=Marshal.AllocHGlobal(Marshal.SizeOf<Blob>());
            Marshal.StructureToPtr(new Blob{Data=user,Length=(uint)data.Length},blob,false);
            array=Marshal.AllocHGlobal(stride*2);
            Marshal.StructureToPtr(new Condition{Key=InternetRule.UserId,Value=new Value{Type=Descriptor,Data=blob}},array,false);
            if(entry.Path!=null)
            {
                Check(FwpmGetAppIdFromFileName0(entry.Path,out app));
                Marshal.StructureToPtr(new Condition{Key=InternetRule.AppId,Value=new Value{Type=AppBlob,Data=app}},array+stride,false);
            }
            var filter=new Filter
            {
                Key=Guid.NewGuid(),Group=scope,Layer=entry.Layer,Flags=Persistent,
                Display=new Display{Name=name},Count=entry.Allow?2u:1u,Conditions=array,
                Action=new ActionValue{Type=entry.Allow?Permit:Block},
                Weight=new Value{Type=ByteRange,Data=entry.Allow?15:0}
            };
            Check(FwpmFilterAdd0(engine,filter,IntPtr.Zero,out var id));
            return new(filter.Key,id,filter.Layer,filter.Action.Type,filter.Count,true);
        }
        finally
        {
            if(app!=IntPtr.Zero)FwpmFreeMemory0(ref app);
            Marshal.FreeHGlobal(array);
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(user);
        }
    }

    // API compatibility check. Never select a configured SID or edit the
    // production sublayer. This path has no commit operation.
    internal static void Rehearse()
    {
        Guard.That(LayoutMatches(),"Unsupported Windows network policy layout.");
        string app=Environment.ProcessPath??throw new IOException("No executable.");
        var plan=InternetRule.Plan([new("S-1-5-21-1-2-3-123456789",[app])]).ToArray();
        var scope=Guid.NewGuid();
        Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,IntPtr.Zero,out var engine));
        IntPtr name=IntPtr.Zero;
        try
        {
            name=Marshal.StringToHGlobalUni(Name);
            Check(FwpmTransactionBegin0(engine,0));
            try
            {
                Check(FwpmSubLayerAdd0(engine,new Sublayer{Key=scope,Display=new Display{Name=name},
                    Flags=Persistent,Weight=0x3000},IntPtr.Zero));
                var expected=plan.Select(entry=>Add(engine,entry,name,scope)).ToArray();
                Guard.That(expected.Length==4 && FilterReceipt.Matches(expected,Owned(engine,scope)),
                    "Could not verify the staged Windows network policy.");
            }
            finally { Check(FwpmTransactionAbort0(engine)); }
            var status=FwpmSubLayerGetByKey0(engine,scope,out var layer);
            if(status==0)FwpmFreeMemory0(ref layer);
            Guard.That(status==Missing,"The temporary sublayer should be absent after abort.");
        }
        finally
        {
            Marshal.FreeHGlobal(name);
            FwpmEngineClose0(engine);
        }
    }

    internal static bool Matches(FilterReceipt[] expected)
    {
        Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,IntPtr.Zero,out var engine));
        try{return FilterReceipt.Matches(expected,Owned(engine));}
        finally{FwpmEngineClose0(engine);}
    }

    // The caller supplies validated, enrolled SIDs and locally reviewed paths.
    // Replace in one BFE transaction. Missing executables never result in a
    // broader permit. Remove only our dedicated sublayer on rollback.
    internal static FilterReceipt[] Replace(ProgramNetwork[] profiles)
    {
        Guard.That(LayoutMatches(),"Unsupported Windows network policy layout.");
        var entries=InternetRule.Plan(profiles).ToArray();
        Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,IntPtr.Zero,out var engine));
        IntPtr name=IntPtr.Zero;
        bool opened=false;
        try
        {
            name=Marshal.StringToHGlobalUni(Name);
            Check(FwpmTransactionBegin0(engine,0));
            opened=true;
            var status=FwpmSubLayerGetByKey0(engine,Group,out var existing);
            if(status!=Missing)
            {
                Check(status);
                try
                {
                    var layer=Marshal.PtrToStructure<Sublayer>(existing);
                    Guard.That(Marshal.PtrToStringUni(layer.Display.Name)==Name,"Unrecognized network policy owner.");
                }
                finally{FwpmFreeMemory0(ref existing);}
                foreach(var old in Owned(engine)) Check(FwpmFilterDeleteByKey0(engine,old.Key));
                if(entries.Length==0)Check(FwpmSubLayerDeleteByKey0(engine,Group));
            }
            else if(entries.Length!=0)
                Check(FwpmSubLayerAdd0(engine,new Sublayer{Key=Group,Display=new Display{Name=name},Flags=Persistent,Weight=0x3000},IntPtr.Zero));
            var expected=entries.Select(entry=>Add(engine,entry,name,Group)).ToArray();
            Check(FwpmTransactionCommit0(engine));
            opened=false;
            Guard.That(FilterReceipt.Matches(expected,Owned(engine)),"Windows could not confirm the updated filters.");
            return expected;
        }
        finally
        {
            if(opened)FwpmTransactionAbort0(engine);
            Marshal.FreeHGlobal(name);
            FwpmEngineClose0(engine);
        }
    }
}
