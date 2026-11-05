namespace SlicerCleaner
{
    public static class Ownership
    {
        public static bool CanRemove(string path, RootTarget root) { return OwnedCleanupPolicy.CanRemove(path, root); }
        public static bool CanEnterDirectory(string path, RootTarget root) { return OwnedCleanupPolicy.CanEnter(path, root); }
    }
}
