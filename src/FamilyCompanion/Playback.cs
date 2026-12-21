using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FamilyCompanion;

// Windows render-session state only. No recording devices or audio buffers.
// Call on one pool thread so each COM reference is released on its owner thread.
internal static class Playback
{
    [ComImport,Guid("a95664d2-9614-4f35-a746-de8db63617e6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void Skip();
        void GetDefaultAudioEndpoint(int flow,int role,out IEndpoint device);
    }
    [ComImport,Guid("d666063f-1587-4e43-81f1-b948e807363f"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpoint
    {
        void Activate(ref Guid iid,int context,IntPtr parameters,[MarshalAs(UnmanagedType.Interface)]out ISessions sessions);
    }
    [ComImport,Guid("77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        void Skip1();void Skip2();
        void GetSessionEnumerator(out IList list);
    }
    [ComImport,Guid("e2f5bb11-0570-40ca-acdd-3aa01277dee8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IList
    {
        void GetCount(out int count);
        void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)]out object session);
    }
    [ComImport,Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession
    {
        void GetState(out int state);
        void GetDisplayName();void SetDisplayName();void GetIconPath();void SetIconPath();
        void GetGroup();void SetGroup();void Register();void Unregister();
        void SessionId();void InstanceId();
        [PreserveSig] int GetProcessId(out uint id);
    }

    internal static bool Playing(uint foreground)
    {
        if(foreground==0)return false;
        IDevices? devices=null;
        IEndpoint? speaker=null;
        ISessions? sessions=null;
        IList? list=null;
        try
        {
            var type=Type.GetTypeFromCLSID(new Guid("bcde0395-e52f-467c-8e3d-c4579291692e"),true)!;
            devices=(IDevices)Activator.CreateInstance(type)!;
            devices.GetDefaultAudioEndpoint(0,1,out speaker);
            var iid=typeof(ISessions).GUID;
            speaker.Activate(ref iid,23,IntPtr.Zero,out sessions);
            sessions.GetSessionEnumerator(out list);
            list.GetCount(out int count);
            for(int i=0;i<count;i++)
            {
                list.GetSession(i,out var item);
                try
                {
                    if(item is not ISession session || session.GetProcessId(out var id)!=0 || id!=foreground)continue;
                    session.GetState(out int state);
                    if(state==1)return true;
                }
                finally { Marshal.ReleaseComObject(item); }
            }
        }
        catch(Exception e) when(e is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException)
        { /* No reliable playback signal. Fall back to input. */ }
        finally
        {
            if(list!=null)Marshal.ReleaseComObject(list);
            if(sessions!=null)Marshal.ReleaseComObject(sessions);
            if(speaker!=null)Marshal.ReleaseComObject(speaker);
            if(devices!=null)Marshal.ReleaseComObject(devices);
        }
        return false;
    }

    internal static bool ChromeWindow()
    {
        var processes=Process.GetProcessesByName("chrome");
        try
        {
            using var current=Process.GetCurrentProcess();
            int sid=current.SessionId;
            foreach(var p in processes)
            {
                try{if(p.SessionId==sid && p.MainWindowHandle!=IntPtr.Zero)return true;}
                catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            return false;
        }
        finally {foreach(var p in processes)p.Dispose();}
    }
}
