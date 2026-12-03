using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace SlicerCleaner
{
    internal enum ModelGroup { Other, PossibleRecovery, ProjectOrBackup, BundledResource }

    internal static class ModelSorting
    {
        private sealed class ResourceProof
        {
            internal long Length;
            internal string Hash;
        }

        private static readonly Lazy<Dictionary<string, ResourceProof>> References =
            new Lazy<Dictionary<string, ResourceProof>>(LoadReferences);

        private static readonly HashSet<string> RecoveryFolders = new HashSet<string>(
            new[] { "autosave", "autosaves", "backup", "backups", "recovery", "recovered" },
            StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, ResourceProof> LoadReferences()
        {
            var references = new Dictionary<string, ResourceProof>(StringComparer.OrdinalIgnoreCase);
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SlicerCleaner.BundledModels.tsv"))
            {
                if (stream == null) return references;
                using (var reader = new StreamReader(stream))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        string[] fields = line.Split('\t');
                        long length;
                        if (fields.Length != 4 || !Int64.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out length) ||
                            length < 0 || Convert.FromBase64String(fields[3]).Length != 32)
                            throw new InvalidDataException("Invalid bundled resource reference.");
                        string path = fields[1].Replace('/', '\\');
                        if (fields[1].IndexOf('\\') >= 0 || fields[1].Split('/').Any(part => part.Length == 0) ||
                            !String.Equals(PathRules.Normalize(@"C:\Bundle\" + path), @"C:\Bundle\" + path, StringComparison.Ordinal))
                            throw new InvalidDataException("Invalid bundled resource path.");
                        references.Add(fields[0] + "|" + path, new ResourceProof { Length = length, Hash = fields[3] });
                    }
                }
            }
            return references;
        }

        private static string RelativePath(PlanItem item)
        {
            return item.Root.SingleFile ? Path.GetFileName(item.Path) : item.Path.Substring(item.Root.Path.Length).TrimStart('\\');
        }

        private static ResourceProof Reference(PlanItem item)
        {
            if (item.Root.SingleFile || (item.Root.Kind != RootKind.Installation && item.Root.Kind != RootKind.ManagedPayload))
                return null;
            ResourceProof proof;
            References.Value.TryGetValue(item.Root.Product.Id + "|" + RelativePath(item), out proof);
            return proof;
        }

        private static bool Matches(ResourceProof proof, FileStamp stamp)
        {
            return proof != null && stamp != null && !stamp.Directory && stamp.Links == 1 &&
                stamp.Length == proof.Length && String.Equals(stamp.Hash, proof.Hash, StringComparison.Ordinal);
        }

        private static ModelGroup FromLocation(PlanItem item)
        {
            string[] parts = RelativePath(item).Split('\\');
            if (parts.Take(parts.Length - 1).Any(RecoveryFolders.Contains) ||
                parts.Last().Split('.').Skip(1).Any(token =>
                    token.Equals("bak", StringComparison.OrdinalIgnoreCase) ||
                    token.Equals("tmp", StringComparison.OrdinalIgnoreCase) ||
                    token.Equals("autosave", StringComparison.OrdinalIgnoreCase)))
                return ModelGroup.PossibleRecovery;
            return ModelGroup.ProjectOrBackup;
        }

        internal static ModelGroup ForArchive(PlanItem item, FileStamp stamp)
        {
            return Matches(Reference(item), stamp) ? ModelGroup.BundledResource : FromLocation(item);
        }

        internal static void ClassifyReview(CleanupPlan plan, CancellationToken token)
        {
            foreach (PlanItem item in plan.Items)
            {
                token.ThrowIfCancellationRequested();
                if (item.Remove || !ModelArchive.IsModel(item)) continue;
                item.ModelGroup = FromLocation(item);
                if (!item.Root.Complete) continue;
                ResourceProof proof = Reference(item);
                if (proof == null) continue;
                try
                {
                    plan.Scope.AssertPath(item.Path);
                    FileStamp metadata = plan.Scope.Storage.Snapshot(item.Path, false);
                    if (metadata.Links == 1 && metadata.Length == proof.Length &&
                        Matches(proof, ModelArchive.Fingerprint(plan.Scope, item.Path, token)))
                        item.ModelGroup = ModelGroup.BundledResource;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (Win32Exception) { }
            }
        }

        internal static int ReviewOrder(PlanItem item)
        {
            switch (item.ModelGroup)
            {
                case ModelGroup.PossibleRecovery: return 0;
                case ModelGroup.ProjectOrBackup: return 1;
                case ModelGroup.BundledResource: return 3;
                default: return 2;
            }
        }

        internal static string Label(ModelGroup group)
        {
            switch (group)
            {
                case ModelGroup.PossibleRecovery: return "Possible recovery";
                case ModelGroup.ProjectOrBackup: return "Projects and backups";
                case ModelGroup.BundledResource: return "Slicer resources";
                default: return "";
            }
        }

        internal static string ReviewSummary(CleanupPlan plan)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int projects = 0, recovery = 0, bundled = 0;
            foreach (PlanItem item in plan.Items)
            {
                if (!item.Root.Enabled || item.ModelGroup == ModelGroup.Other || !seen.Add(item.Path)) continue;
                switch (item.ModelGroup)
                {
                    case ModelGroup.PossibleRecovery: recovery++; break;
                    case ModelGroup.ProjectOrBackup: projects++; break;
                    case ModelGroup.BundledResource: bundled++; break;
                }
            }
            return (projects + recovery) + " projects / backups (" + recovery + " possible recovery)\r\n" +
                bundled + " confirmed slicer resources";
        }

        internal static string ArchiveSummary(CleanupResult result)
        {
            return (result.SavedModelFiles - result.SavedBundledFiles) + " project / backup file(s) secured (" +
                result.SavedRecoveryFiles + " possible recovery)\r\n" +
                result.SavedBundledFiles + " confirmed slicer resource(s) saved separately\r\n";
        }
    }
}
