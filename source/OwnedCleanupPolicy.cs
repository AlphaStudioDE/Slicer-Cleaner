using System;
using System.IO;
using System.Linq;
namespace SlicerCleaner
{
    public static class OwnedCleanupPolicy
    {
        public static string KeepReason(string path, RootTarget root, bool directory)
        {
            if (root.Product == null || !root.Product.CanClean || !PathRules.Within(path, root.Path)) throw new IOException("File is outside an approved product root.");
            if (directory || root.Kind == RootKind.Shortcut) return null;

            string name = new string(Path.GetFileName(path).Where(c => Char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray());
            return Preservation.KeepFilenameReason(name);
        }
        public static bool CanRemove(string path, RootTarget root)
        {
            if (root.Product == null || !root.Product.CanClean || !PathRules.Within(path, root.Path)) return false;
            if(root.Kind==RootKind.ManagedPayload)return false;
            if (root.Kind == RootKind.Shortcut) return root.SingleFile && PathRules.Same(path, root.Path) && Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase);
            return (root.SingleFile || !PathRules.Same(path, root.Path)) && KeepReason(path, root, false) == null;
        }
        public static bool CanEnter(string path, RootTarget root)
        { return root.Product != null && root.Product.CanClean && PathRules.Within(path, root.Path); }
    }
}
