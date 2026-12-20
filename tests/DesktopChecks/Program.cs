using System.Diagnostics;
using System.Runtime.InteropServices;
using FamilyCompanion;
using FamilyPC;

internal static class Screens
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint kind);
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var dir = Directory.CreateTempSubdirectory();
        Directory.CreateDirectory("screens");
        try
        {
            var files = new Files(dir.FullName);
            Demo.Create(files);
            var usage = files.LoadUsage() with { Updated = DateTimeOffset.UtcNow };
            files.History.Save(usage, [],DateOnly.FromDateTime(DateTime.UtcNow));
            using var parent = new AdminPanel(files);
            using var kids = new ChildPanel();
            var view = new ChildView("Noah",false,"available",3150,"08:00","19:30","approved",
                ["typing.com","math.example"],["games.example"],new(){["mspaint"]=30},true,[],files.History.Requests("noah"),90);
            parent.Show();
            kids.Show();
            kids.Display(view);
            Application.DoEvents();
            static void Render(Form form, string label)
            {
                using var bitmap = new Bitmap(form.Width,form.Height);
                form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));
                bitmap.Save("screens/"+label+".png",System.Drawing.Imaging.ImageFormat.Png);
            }
            Render(parent,"parent");
            Render(kids,"child");
            using var proc = Process.GetCurrentProcess();
            long before = GC.GetTotalMemory(true);
            uint gdi = GetGuiResources(proc.Handle,0);
            for (int i=0;i<1000;i++)
            {
                kids.Display(view with { Remaining=3150-i });
                if(i%50==0) Application.DoEvents();
            }
            long after = GC.GetTotalMemory(true);
            uint final = GetGuiResources(proc.Handle,0);
            Console.WriteLine($"1,000 updates. Managed bytes {before} to {after}. GDI objects {gdi} to {final}.");
            if (final > gdi+30 || after > before+4_000_000) throw new Exception("Unexpected UI resource growth");
            Console.WriteLine("PASS synthetic native dashboard render and refresh");
        }
        finally { dir.Delete(true); }
    }
}
