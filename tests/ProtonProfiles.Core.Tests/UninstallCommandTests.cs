using ProtonProfiles.App.Services;

namespace ProtonProfiles.Core.Tests;

public class UninstallCommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_exact_confirmed_commands_authorize_removal(bool quiet)
    {
        var args = new[] { "--remove-managed-data", "--confirmed" };
        if (quiet) args = [.. args, "--quiet"];
        Assert.True(UninstallCommand.TryParse(args, out var parsedQuiet));
        Assert.Equal(quiet, parsedQuiet);
    }

    [Theory]
    [InlineData("")]
    [InlineData("--quiet")]
    [InlineData("--remove-managed-data")]
    [InlineData("--remove-managed-data --quiet")]
    [InlineData("--confirmed --quiet")]
    [InlineData("--quiet --remove-managed-data --confirmed")]
    [InlineData("--remove-managed-data --confirmed --quiet --quiet")]
    [InlineData("--remove-managed-data --confirmed --other")]
    [InlineData("--REMOVE-MANAGED-DATA --confirmed --quiet")]
    public void Incomplete_reordered_or_extra_arguments_do_not_authorize_removal(string command)
    {
        Assert.False(UninstallCommand.TryParse(command.Split(' ', StringSplitOptions.RemoveEmptyEntries), out var quiet));
        Assert.False(quiet);
    }
}
