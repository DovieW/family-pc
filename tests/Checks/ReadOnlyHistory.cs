using FamilyPC;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

// Linux test runner only. Observe the kernel's close events on our own temporary
// SQLite file, including the access mode. No production test hooks or elevated access.
internal static class ReadOnlyHistory
{
    private const uint CloseWrite=0x08,CloseRead=0x10;
    [DllImport("libc",SetLastError=true)] private static extern int inotify_init1(int flags);
    [DllImport("libc",SetLastError=true)] private static extern int inotify_add_watch(SafeFileHandle fd,string path,uint mask);
    [DllImport("libc",SetLastError=true)] private static extern nint read(SafeFileHandle fd,[Out] byte[] buffer,nuint size);

    public static void Run(string dir, Action<bool,string> check)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64)) return;
        const int NonBlock=0x800,CloseOnExec=0x80000;
        using var watch=new SafeFileHandle(inotify_init1(NonBlock|CloseOnExec),ownsHandle:true);
        var day=new DateOnly(2026,12,21);
        string path=Path.Combine(dir,"readers.db");
        var history=new History(path);
        history.Save(Usage.Empty(),[new("kid",day,12,"paint",5)],day);
        if(watch.IsInvalid || inotify_add_watch(watch,path,CloseWrite|CloseRead)<0)
            throw new IOException("Could not observe test database.");
        void Closed(uint expected,string label)
        {
            // Single file watch. A close event with no filename has a 16-byte header.
            byte[] events=new byte[256];
            var size=read(watch,events,(nuint)events.Length);
            check(size==16 && BitConverter.ToUInt32(events,4)==expected,label);
        }
        history.Save(Usage.Empty(),[],day);
        Closed(CloseWrite,"writer releases SQLite handle after commit");
        _=history.Snapshot();
        Closed(CloseRead,"snapshot closes database read-only");
        _=history.FirstDay("kid",day);
        Closed(CloseRead,"calendar closes database read-only");
        _=history.Day("kid",day);
        Closed(CloseRead,"day report closes database read-only");
        _=history.Requests("kid");
        Closed(CloseRead,"inbox closes database read-only");
    }
}
