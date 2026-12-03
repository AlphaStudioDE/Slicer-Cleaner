using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace SlicerCleaner
{
    internal sealed partial class PresetArchive
    {
        private static readonly Dictionary<string,string[]> OriginalFormats = new Dictionary<string,string[]>
        {
            {"flashprint", new[]{".fcfg",".fprofile"}},
            {"flashdl", new[]{".fss"}},
            {"ideamaker", new[]{".data"}},
            {"kisslicer", new[]{".ini"}},
            {"mattercontrol", new[]{".printer"}},
            {"makerbot-print", new[]{".makerbotprofile"}},
            {"luban", new[]{".def.json"}},
            {"chitubox", new[]{".cfgx",".cfgd"}},
            {"lychee", new[]{".lyp",".lyr"}},
            {"preform", new[]{".fps"}},
            {"kirimoto", new[]{".km"}},
            {"halot", new string[0]},
            {"heygears", new string[0]},
            {"rayware", new string[0]},
            {"nova", new string[0]}
        };

        private static readonly string[] ProfileAreas = {
            "profile","profiles","preset","presets","template","templates","slicingtemplates",
            "printingprofiles","printsettings","print_settings","materials","filaments","resins",
            "printers","machines","quality","parameters","processes","definitions","parameter"
        };

        internal static string BackupNotice(CleanupPlan plan)
        {
            if (!Supported(plan.Product)) return "";
            if (!Relevant(plan)) return "No recognized profile files in the selected locations. Export any custom profiles before cleanup.";
            if (OriginalFormats.ContainsKey(plan.Product.Id))
                return "Recognized files will be copied to Originals.zip on the Desktop for manual recovery. Export any database or cloud profiles separately.";
            return "Recognized user presets will be backed up to the Desktop before cleanup.";
        }

        private static bool LooksLikeOriginal(CleanupPlan plan, PlanItem item)
        {
            if (!item.Root.Enabled || item.IsDirectory) return false;
            string id = plan.Product.Id;
            bool portable = id == "kisslicer" && item.Root.Kind == RootKind.Installation;
            if (!portable && item.Root.Kind != RootKind.Data) return false;
            string[] parts = Relative(item.Path,item.Root.Path);
            string file = parts.Last().ToLowerInvariant();
            if (portable) return parts.Length == 1 && file.EndsWith(".ini",StringComparison.Ordinal);
            string[] folders = parts.Take(parts.Length-1).Select(x=>x.ToLowerInvariant()).ToArray();
            if (folders.Any(x=>x=="cache" || x=="logs" || x=="cookies" || x=="sessions" || x=="indexeddb" || x=="local storage")) return false;
            if (OriginalFormats[id].Any(ext=>file.EndsWith(ext,StringComparison.Ordinal))) return true;
            string extension = Path.GetExtension(file);
            bool named = ProfileAreas.Any(x=>file.StartsWith(x,StringComparison.Ordinal) || folders.Contains(x));
            if (id=="ideamaker" && extension==".bin") return named;
            return named && new[]{".ini",".json",".xml",".cfg",".config",".conf",".yaml",".yml",".toml",".profile",".dat"}.Contains(extension);
        }

        private static IEnumerable<PlanItem> OriginalFiles(CleanupPlan plan)
        {
            return plan.Items.Where(i=>LooksLikeOriginal(plan,i))
                .GroupBy(i=>i.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First());
        }

        private Dictionary<string,byte[]> BuildOriginals(CancellationToken token)
        {
            var files = new List<KeyValuePair<string,byte[]>>();
            var notes = new StringBuilder("Manual recovery for " + Plan.Product.Name + "\r\nKeep this archive private. It may contain device settings. Extract to a separate folder. Use the same slicer and version. Import existing vendor exports individually where supported. Compare other files with fresh settings before restoring selected files with the slicer closed. Avoid replacing your entire configuration.\r\nOnly recognized files in selected locations are included. Database, browser and cloud presets may require a separate vendor export.\r\n");
            int total = 0;
            foreach (var group in OriginalFiles(Plan).GroupBy(i=>i.Root.Path,StringComparer.OrdinalIgnoreCase))
            {
                string prefix = "Location-" + (files.Count+1).ToString("000") + "/";
                notes.AppendLine(prefix + " " + group.Key);
                foreach (PlanItem item in group)
                {
                    token.ThrowIfCancellationRequested();
                    byte[] bytes = Read(item,token,true);
                    total += bytes.Length;
                    if (total > TotalLimit || files.Count >= 2000) throw new IOException("Profile backup exceeds the safety limit.");
                    string path = prefix + String.Join("/",Relative(item.Path,group.Key));
                    files.Add(Entry(path,bytes));
                    notes.AppendLine(path);
                }
            }
            if (files.Count==0) throw new IOException("Review the profile locations again.");
            return new Dictionary<string,byte[]> {
                {"Originals.zip",Zip(files)}, {"Read me.txt",Encoding.UTF8.GetBytes(notes.ToString())}
            };
        }
    }
}
