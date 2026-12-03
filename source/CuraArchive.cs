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
        private static readonly string[] CuraProducts = { "cura", "creality-slicer", "bcn3d-stratos", "lulzbot-cura", "qidi-print" };
        private static readonly string[] CuraAreas = { "quality_changes", "quality", "user", "machine_instances", "extruders", "definition_changes", "definitions", "materials", "variants", "intent", "profiles" };

        private static IEnumerable<PlanItem> CuraFiles(CleanupPlan plan)
        {
            return plan.Items.Where(i => {
                if (!i.Root.Enabled || i.Root.Kind != RootKind.Data || i.IsDirectory) return false;
                string root = IniRoot(plan,i.Path);
                if (root == null) return false;
                string[] parts = Relative(i.Path,root);
                string file = parts.Last().ToLowerInvariant();
                if (file.EndsWith(".curaprofile") || file.EndsWith(".fdm_material") || file.EndsWith(".xml.fdm_material") ||
                    file == "current_profile.ini" || file == "preferences.ini") return true;
                return parts.Take(parts.Length-1).Any(x => CuraAreas.Contains(x,StringComparer.OrdinalIgnoreCase)) &&
                    (file.EndsWith(".cfg") || file.EndsWith(".json") || file.EndsWith(".ini"));
            }).GroupBy(i => i.Path,StringComparer.OrdinalIgnoreCase).Select(g => g.First());
        }

        private sealed class CuraPart
        {
            internal string Group, Position, Id, Name, Definition;
            internal byte[] Bytes;
        }

        private static CuraPart ParseCura(string path, byte[] bytes)
        {
            if (!Path.GetFileName(Path.GetDirectoryName(path)).Equals("quality_changes",StringComparison.OrdinalIgnoreCase) ||
                !path.EndsWith(".inst.cfg",StringComparison.OrdinalIgnoreCase)) return null;
            string text;
            try { text = new UTF8Encoding(false,true).GetString(bytes).TrimStart('\ufeff'); }
            catch (DecoderFallbackException) { return null; }
            var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string section = "";
            bool values = false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.ToLowerInvariant();
                    if (section == "[values]") values = true;
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq < 1 || (section != "[general]" && section != "[metadata]")) continue;
                string key = section + line.Substring(0,eq).Trim();
                if (fields.ContainsKey(key)) return null;
                fields.Add(key,line.Substring(eq+1).Trim());
            }
            Func<string,string> get = k => fields.ContainsKey(k) ? fields[k] : "";
            string name = get("[general]name"), definition = get("[general]definition"), quality = get("[metadata]quality_type");
            string position = get("[metadata]position");
            int n;
            if (!values || name.Length == 0 || definition.Length == 0 || quality.Length == 0 ||
                get("[metadata]type") != "quality_changes" || !Int32.TryParse(get("[general]version"),out n)) return null;
            if (position.Length != 0)
            {
                if (!Int32.TryParse(position,out n) || n < 0) return null;
                position = n.ToString();
            }
            string file = Path.GetFileName(path);
            string id = Uri.UnescapeDataString(file.Substring(0,file.Length-9));
            if (String.IsNullOrWhiteSpace(id) || id == "." || id == ".." || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            return new CuraPart { Name=name, Definition=definition, Position=position, Id=id, Bytes=bytes,
                Group=String.Join("\n",Path.GetDirectoryName(path),definition,name,quality,get("[metadata]intent_category"),get("[metadata]setting_version"),get("[general]version")) };
        }

        private Dictionary<string,byte[]> BuildCura(CancellationToken token)
        {
            var output = new Dictionary<string,byte[]>();
            var originals = new List<KeyValuePair<string,byte[]>>();
            var parts = new List<CuraPart>();
            var notes = new StringBuilder("Use the same slicer and matching printer. In Profiles, import one individual .curaprofile at a time if supported. Check all settings before printing. Fork compatibility is unverified.\r\nOriginals.zip is a private recovery archive, not an import bundle. It may include connection details. Keep it private. It contains recognized files in reviewed locations, including available supporting settings. Factory dependencies are not embedded.\r\n");
            int total = 0, number = 0;
            foreach (PlanItem item in CuraFiles(Plan))
            {
                token.ThrowIfCancellationRequested();
                byte[] bytes = Read(item,token,true);
                total += bytes.Length;
                if (total > TotalLimit || originals.Count >= 2000) throw new IOException("Cura backup exceeds the safety limit.");
                string path = String.Join("/",Relative(item.Path,Plan.Scope.RoamingData));
                originals.Add(Entry(path,bytes));
                CuraPart part = ParseCura(item.Path,bytes);
                if (part != null) parts.Add(part);
                else notes.AppendLine("Original only: " + path);
            }
            foreach (var group in parts.GroupBy(p=>p.Group))
            {
                var items = group.OrderBy(p=>p.Position.Length).ThenBy(p=>p.Position).ToList();
                string label = items[0].Name + " (" + items[0].Definition + ") " + group.Key.Split('\n')[0];
                if (items[0].Position != "" || items.Select(p=>p.Position).Distinct().Count()!=items.Count ||
                    items.Select(p=>p.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=items.Count)
                {
                    notes.AppendLine("Originals only, missing global settings or ambiguous parts: " + label);
                    continue;
                }
                string file = "Individual/" + (++number).ToString("000") + ".curaprofile";
                output.Add(file,Zip(items.Select(p=>Entry(p.Id,p.Bytes))));
                notes.AppendLine(file + " " + label);
            }
            output.Add("Originals.zip",Zip(originals));
            output.Add("Read me.txt",Encoding.UTF8.GetBytes(notes.ToString()));
            return output;
        }
    }
}
