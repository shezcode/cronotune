using Microsoft.Extensions.DependencyInjection;

namespace Cronotune.Tools.Commands;

// The database-backed services seed and verify use, built only when one of them runs.
internal static class Catalogue
{
    public static ServiceProvider Build(Func<ServiceProvider> catalogue)
    {
        try
        {
            return catalogue();
        }
        catch (InvalidOperationException failure)
        {
            throw new SeederException($"{failure.Message} Set ConnectionStrings__Default to the catalogue database.");
        }
    }
}
