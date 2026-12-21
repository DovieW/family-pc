using System.Diagnostics;
using System.Runtime.InteropServices;
using FamilyCompanion;
using FamilyPC;

internal static class Screens
{
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint kind);
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var dir = Directory.CreateTempSubdirectory();
        Directory.CreateDirectory("screens");
        try
        {
            var files = new Files(dir.FullName);
            Demo.Create(files);
            var usage = files.LoadUsage() with { Updated = DateTimeOffset.UtcNow };
            files.History.Save(usage, [],DateOnly.FromDateTime(DateTime.UtcNow));
            using var parent = new AdminPanel(files);
            using var kids = new ChildPanel(chromeRequests:true);
            kids.SetSharing("signin");
            var view = new ChildView("Noah",false,"available",3150,"08:00","19:30","approved",
                ["typing.com","math.example"],["games.example"],new(){["mspaint"]=30},true,[],files.History.Requests("noah"),90);
            if(args is ["--soak-minutes",var duration])
            {
                SessionExercise.Run(files,view,int.Parse(duration,System.Globalization.CultureInfo.InvariantCulture));
                return;
            }
            if(args.Length!=0)throw new ArgumentException("Use --soak-minutes 1 to 1440.");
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
            foreach(bool computer in new[]{false,true})
            {
                using var options=new OptionsEditor("Noah",new(IdleLockMinutes:12,WebHistory:true,FullHistory:true,
                    ProgramControl:true,InternetControl:true,BlockGuest:true),new(),computer);
                options.Show();
                Application.DoEvents();
                Render(options,computer?"pc-options":"child-options");
                options.Size=options.MinimumSize;
                Application.DoEvents();
                Render(options,computer?"pc-options-small":"child-options-small");
            }
            ControlsChecks.Run(view,files);
            ViewsChecks.Run(files,Render);
            Render(parent,"parent");
            Render(kids,"child");
            using var visit=new CancellationTokenSource();
            if (kids.ShareReady || kids.BeginVisit(visit)!=null) throw new Exception("Sign-in did not require a local choice.");
            kids.SetSharing("off");
            if (kids.BeginVisit(visit)!=null) throw new Exception("Sharing disabled.");
            kids.SetSharing("ask");
            using var prompt = kids.BeginVisit(visit) ?? throw new Exception("No sharing prompt");
            Application.DoEvents();
            if (prompt.Permit!=null) throw new Exception("Prompt granted permission by itself.");
            Render(prompt,"prompt");
            prompt.Close();
            if (!visit.IsCancellationRequested) throw new Exception("Declining did not cancel the visit.");
            using var sample = new Bitmap(1440,900);
            using (var graphics = Graphics.FromImage(sample)) graphics.Clear(Color.Teal);
            using (var encoder = new ReadingFrames())
            {
                for (byte q=1;q<=3;q++)
                {
                    var bytes = encoder.Encode(sample,q);
                    using var input = new MemoryStream(bytes.ToArray());
                    using var decoded = new Bitmap(input);
                    if (decoded.Width != new[]{800,1280,1440}[q-1]) throw new Exception("Image size");
                }
            }
            Console.WriteLine("PASS sharing defaults, decline and three synthetic screen qualities");
            using var proc = Process.GetCurrentProcess();
            long encoderBefore = GC.GetTotalMemory(true);
            uint handlesBefore = GetGuiResources(proc.Handle,0);
            var watch = Stopwatch.StartNew();
            for (int session=0;session<10;session++)
            {
                using var repeated = new ReadingFrames();
                for (int frame=0;frame<30;frame++)
                {
                    var bytes=repeated.Encode(sample,(byte)(frame/10+1));
                    if (bytes.Length is < 4 or > Sharing.MaxBytes || bytes.Span[0]!=255 || bytes.Span[^1]!=217)
                        throw new Exception("Unexpected encoded frame");
                }
            }
            long encoderAfter = GC.GetTotalMemory(true);
            uint handlesAfter = GetGuiResources(proc.Handle,0);
            Console.WriteLine($"300 synthetic frames in {watch.Elapsed.TotalSeconds:F1}s. Managed bytes {encoderBefore} to {encoderAfter}. GDI objects {handlesBefore} to {handlesAfter}.");
            if (encoderAfter > encoderBefore+4_000_000 || handlesAfter>handlesBefore+15)
                throw new Exception("Unexpected encoder resource growth after closing sessions");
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
            SessionExercise.Run(files,view,0);
        }
        finally { dir.Delete(true); }
    }
}
