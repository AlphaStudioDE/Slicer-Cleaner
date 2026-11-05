using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
namespace SlicerCleaner
{
    internal static class ShortcutDiscovery
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
            public uint SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateName;
        }
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW { void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, out FindData data, uint flags); }
        internal static void Add(CleanupPlan plan, CancellationToken token)
        {
            RuntimeIsolation.RequireProductionAccess();
            if (!plan.Roots.Any(r => r.Kind == RootKind.Installation)) return;
            HashSet<string> candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Environment.SpecialFolder special in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            {
                string folder = Environment.GetFolderPath(special);
                if (String.IsNullOrEmpty(folder)) continue;
                try
                {
                    PathRules.AssertNoLinks(folder);
                    if (!SafeDirectory.Exists(folder)) continue;
                    foreach (string link in SafeDirectory.GetFiles(folder, "*.lnk"))
                        if (plan.Product.Matches(Path.GetFileNameWithoutExtension(link))) candidates.Add(link);
                    foreach (string alias in plan.Product.Aliases.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        string menu = Path.Combine(folder, alias); PathRules.AssertNoLinks(menu);
                        if (SafeDirectory.Exists(menu)) foreach (string link in SafeDirectory.GetFiles(menu, "*.lnk")) candidates.Add(link);
                    }
                }
                catch (Exception ex) { plan.Notes.Add("Shortcut folder skipped: " + folder + " | " + ex.Message); }
            }
            foreach (string path in candidates)
            {
                token.ThrowIfCancellationRequested(); object link = null;
                try
                {
                    PathRules.AssertNoLinks(path); string reason;
                    FileStamp before = NativeFiles.SnapshotContent(path, token, out reason); if (reason != null) continue;
                    link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                    ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(path, 0);
                    StringBuilder raw = new StringBuilder(32768); FindData data;
                    ((IShellLinkW)link).GetPath(raw, raw.Capacity, out data, 4);
                    string target = PathRules.Normalize(Environment.ExpandEnvironmentVariables(raw.ToString()));
                    if (!plan.Roots.Any(r => r.VerifiedApplications.Any(file => PathRules.Same(file, target)))) continue;
                    if (!plan.Roots.Any(r => r.Kind == RootKind.Installation && r.VerifiedApplications.Any(file => PathRules.Same(file, target)))) continue;
                    FileStamp after = NativeFiles.SnapshotContent(path, token, out reason);
                    if (reason != null || !before.SameFile(after) || before.Hash != after.Hash) continue;
                    PlanBuilder.AddRoot(plan, path, RootKind.Shortcut, "Stored shortcut target matches an explicitly selected installation");
                    plan.Roots.Last().ShortcutProofHash = after.Hash;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { plan.Notes.Add("Shortcut preserved: " + path + " | " + ex.Message); }
                finally { if (link != null && Marshal.IsComObject(link)) Marshal.FinalReleaseComObject(link); }
            }
        }
    }
}
