namespace FamilyPC;

// History and snapshots live on the same volume. Leave space for SQLite and
// normal PC use. Never delete live rows or the last good copy to make room.
internal static class HistorySpace
{
    private const long MiB=1024L*1024;
    private const long Reserve=512*MiB;
    internal static long Available(string path)=>new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;
    internal static long Size(string path)=>File.Exists(path)?new FileInfo(path).Length:0;
    private static long Required(long bytes,int copies)=>checked(Reserve+64*MiB+bytes*copies);

    internal static string Status(long available,long bytes,bool automatic)
    {
        var summary=$"{available/(1024d*MiB):0.0} GiB free · history {bytes/(double)MiB:0.#} MiB";
        if(automatic && available<Required(bytes,2))return "Check · Free space for local backups · "+summary;
        return available<2*1024*MiB?"Check · Low space for permanent history · "+summary:summary;
    }

    internal static void Ensure(long available,long bytes,int copies)
    {
        Guard.That(available>=Required(bytes,copies),"Free space on the history drive before copying or restoring a backup.");
    }
}
