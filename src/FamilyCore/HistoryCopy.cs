using Microsoft.Data.Sqlite;

namespace FamilyPC;

public sealed partial class History
{
    // Use SQLite's own backup API, never a raw copy of a live database.
    public void CopyTo(string destination)
    {
        Guard.That(File.Exists(path) && !File.Exists(destination),"History unavailable or destination already exists.");
        using var source=Open(false);
        using var target=new History(destination).Open(true);
        source.BackupDatabase(target);
    }

    public void CheckIntegrity()
    {
        using var db=Open(false);
        using var cmd=db.CreateCommand();
        cmd.CommandText="PRAGMA integrity_check";
        Guard.That((string?)cmd.ExecuteScalar()=="ok","History integrity check failed.");
        cmd.CommandText="PRAGMA user_version";
        Guard.That(Convert.ToInt32(cmd.ExecuteScalar())==2,"Incompatible history version.");
        cmd.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('live','activity','visits','timeline','requests')";
        Guard.That(Convert.ToInt32(cmd.ExecuteScalar())==5,"Missing history tables.");
        _=Snapshot();
    }
}
