using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
namespace SlicerCleaner
{
    public sealed class ExecutableIdentity
    {
        public string ProductName, Description, CompanyName;
        public bool PortableExecutable;
        public ExecutableIdentity Clone() { return (ExecutableIdentity)MemberwiseClone(); }
    }
    public static class ProductIdentity
    {
        private static string Words(string value) { return Regex.Replace(value ?? "", @"[^\p{L}\p{N}]", "").ToLowerInvariant(); }
        public static bool PublisherMatches(Product product, string publisher)
        { string actual = Regex.Replace(publisher ?? "", @"[^\p{L}\p{N}]+", " ").Trim().ToLowerInvariant(); return actual.Length > 2 && product.Publishers.Any(v => Regex.IsMatch(actual, @"(?:^| )" + Regex.Escape(Regex.Replace(v, @"[^\p{L}\p{N}]+", " ").Trim().ToLowerInvariant()) + @"(?: |$)")); }
        public static bool Matches(Product product, ExecutableIdentity identity)
        {
            if (identity == null || !identity.PortableExecutable || !PublisherMatches(product, identity.CompanyName)) return false;
            return product.Matches(identity.ProductName) || product.Matches(identity.Description) ||
                product.Aliases.Any(alias => Words(alias).Length > 3 && (Words(identity.ProductName) == Words(alias) || Words(identity.Description) == Words(alias)));
        }
        public static string[] FindMainFiles(Product product, string directory, ExecutionScope scope)
        {
            scope.AssertTarget(directory);
            if (!scope.Storage.Exists(directory, true)) return new string[0];
            if (!product.RequireMetadataProof)
                return product.Executables.Select(exe => Path.Combine(directory, exe)).Where(p => scope.Storage.Exists(p, false)).ToArray();
            List<string> result = new List<string>(); int count = 0;
            List<string> candidates = scope.Storage.Entries(directory).ToList();
            foreach (string folder in new[] { "bin", "bin64", "bin32", "x64", "x86" }) {
                string sub = Path.Combine(directory, folder);
                if (scope.Storage.Exists(sub, true)) { scope.Storage.AssertNoLinks(sub); candidates.AddRange(scope.Storage.Entries(sub)); }
            }
            foreach (string candidate in candidates)
            {
                if (++count > 2000) throw new IOException("Application identity entry limit reached.");
                if (Regex.IsMatch(Path.GetFileName(candidate), @"^(?:uninstall|unins\d)", RegexOptions.IgnoreCase)) continue;
                if (!Path.GetExtension(candidate).Equals(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                FileAttributes attrs = scope.Storage.Attributes(candidate);
                if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) continue;
                if (Matches(product, scope.Storage.ReadExecutableIdentity(candidate))) result.Add(candidate);
            }
            foreach (string file in result) scope.TrackExecutable(Path.GetFileName(file));
            return result.ToArray();
        }
    }
    internal static class WindowsExecutableIdentity
    {
        public static ExecutableIdentity Read(string path)
        {
            RuntimeIsolation.RequireProductionAccess(); PathRules.AssertNoLinks(path);
            using (IDisposable lease = new NativeFiles.DirectoryChainLease(Path.GetDirectoryName(path)))
            using (SafeFileStream stream = new SafeFileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z') return null;
                FileStamp before = NativeFiles.Snapshot(path, false);
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(WindowsPath.IO(path));
                if (!before.SameFile(NativeFiles.Snapshot(path, false))) throw new IOException("Executable changed while reading identity.");
                return new ExecutableIdentity { PortableExecutable = true, ProductName = info.ProductName, Description = info.FileDescription, CompanyName = info.CompanyName };
            }
        }
    }
}
