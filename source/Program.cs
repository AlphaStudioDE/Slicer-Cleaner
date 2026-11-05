using System;
using System.Reflection;
using System.Security.Principal;
using System.Windows.Forms;
[assembly: AssemblyTitle("Slicer Cleaner")]
[assembly: AssemblyDescription("Reviewed multi-product slicer removal with protected model/project formats")]
[assembly: AssemblyProduct("Slicer Cleaner")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Damian Brokowski (AlphaStudioDE)")]
[assembly: AssemblyMetadata("License", "LicenseRef-Slicer-Cleaner-Attribution-1.0")]
namespace SlicerCleaner
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
#if TESTER_BUILD
            if (args.Length != 0) { MessageBox.Show("The memory-only simulator accepts no paths, discovery or elevation options.", "Slicer Cleaner Simulator"); return 2; }
            Application.Run(new MainForm(new Simulation(true))); return 0;
#else
            try {
                WindowsStartup.AssertAdministrator();WindowsWorkerImage.Capture();
                if(args.Length==2&&args[0]=="--resume-cleanup"){Guid id;if(!Guid.TryParseExact(args[1],"N",out id))throw new ArgumentException("Invalid continuation ID.");return WindowsDeferredRuntime.Run(args[1]);}
                if(args.Length!=0)throw new ArgumentException("Only interactive cleanup or a protected authorized continuation is supported.");
            }catch(Exception ex){MessageBox.Show(ex.Message,"Slicer Cleaner — startup blocked");return 3;}
            Application.Run(new MainForm(null)); return 0;
#endif
        }
    }
}
