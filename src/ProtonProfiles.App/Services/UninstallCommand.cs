namespace ProtonProfiles.App.Services;

internal static class UninstallCommand
{
    // Exact, explicit confirmation is required; extra/duplicate flags never authorize deletion.
    public static bool TryParse(string[] args, out bool quiet)
    {
        quiet = args.SequenceEqual(new[] { "--remove-managed-data", "--confirmed", "--quiet" });
        return quiet || args.SequenceEqual(new[] { "--remove-managed-data", "--confirmed" });
    }
}
