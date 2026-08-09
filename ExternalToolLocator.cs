using System.IO;

namespace STOAzerothStudio;

public static class ExternalToolLocator
{
    public static string ResolveFile(
        string environmentVariable,
        string baseDirectory,
        params string[] relativeSegments)
    {
        string? configured = Environment.GetEnvironmentVariable(environmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            try
            {
                return Path.GetFullPath(configured.Trim().Trim('"'));
            }
            catch
            {
                // Keep the normal local-tool path when the optional override is invalid.
            }
        }

        string[] pathSegments = new[] { baseDirectory }
            .Concat(relativeSegments)
            .ToArray();
        return Path.Combine(pathSegments);
    }
}
