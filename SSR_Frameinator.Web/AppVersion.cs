using System.Reflection;

namespace SSR_Frameinator.Web;

/// <summary>
/// Which build is running, for the UI and the startup log. Comes from the assembly's informational version:
/// "0.3.2+d9d5bc94bb..." in a release image (Dockerfile VERSION/COMMIT), "0.0.0-dev+..." for a local build.
/// </summary>
public static class AppVersion
{
    private static readonly string Informational =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0-dev";

    /// <summary>The full build identity ("0.3.2+d9d5bc94bb..."): changes with every release, even a rebuilt one.</summary>
    public static string Build => Informational;

    /// <summary>"0.3.2", or "dev" for a local build.</summary>
    public static string Version { get; } = VersionPart(Informational);

    /// <summary>Short commit hash ("d9d5bc9"), or null when the build didn't record one.</summary>
    public static string? Commit { get; } = CommitPart(Informational);

    /// <summary>"v0.3.2 (d9d5bc9)", "v0.3.2" or "dev (d9d5bc9)".</summary>
    public static string Display { get; } =
        (Version == "dev" ? "dev" : $"v{Version}") + (Commit is null ? "" : $" ({Commit})");

    private static string VersionPart(string informational)
    {
        var version = informational.Split('+')[0];
        return version.StartsWith("0.0.0-", StringComparison.Ordinal) ? "dev" : version;
    }

    private static string? CommitPart(string informational)
    {
        var plus = informational.IndexOf('+');
        if (plus < 0)
        {
            return null;
        }

        var commit = informational[(plus + 1)..].Trim();
        return commit.Length == 0 ? null : commit[..Math.Min(7, commit.Length)];
    }
}
