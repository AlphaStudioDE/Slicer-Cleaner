namespace SlicerCleaner
{
    public static class ResiduePolicy
    {
        public static bool CanEnter(string path, RootTarget root) { return OwnedCleanupPolicy.CanEnter(path, root); }
        public static bool CanRemove(string path, RootTarget root) { return OwnedCleanupPolicy.CanRemove(path, root); }
    }
}
