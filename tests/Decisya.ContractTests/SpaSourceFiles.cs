using System.Reflection;

namespace Decisya.ContractTests;

/// <summary>
/// #342 G2 D7: locates the repository files the two SPA drift checks read, and refuses a missing or empty
/// one, so a check can never pass because its source is absent (G3 M342-01 d).
/// </summary>
internal static class SpaSourceFiles
{
    private static readonly string RepoRoot =
        FindRepoRootFromAssemblyMetadata() ?? FindRepoRootByWalkingUp(AppContext.BaseDirectory);

    public static string Find(string relativePath) => Path.Combine(RepoRoot, relativePath);

    /// <summary>The file's bytes. Fails (never returns an empty result) when the file is missing or empty.</summary>
    public static byte[] ReadNonEmpty(string fullPath)
    {
        File.Exists(fullPath).Should().BeTrue($"the drift check needs its source file at {fullPath}");
        var bytes = File.ReadAllBytes(fullPath);
        bytes.Should().NotBeEmpty($"the drift check must not pass on an empty source file ({fullPath})");
        return bytes;
    }

    /// <summary>
    /// The <c>Decisya.RepoRoot</c> assembly metadata that Directory.Build.props stamps on every test project (build
    /// output sits outside the repository on the host). Trusted only when <c>decisya.slnx</c> exists there.
    /// </summary>
    private static string? FindRepoRootFromAssemblyMetadata()
    {
        var repoRoot = typeof(SpaSourceFiles).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "Decisya.RepoRoot")
            ?.Value;

        if (string.IsNullOrWhiteSpace(repoRoot))
        {
            return null;
        }

        var directory = new DirectoryInfo(repoRoot);
        return directory.Exists && File.Exists(Path.Combine(directory.FullName, "decisya.slnx"))
            ? directory.FullName
            : null;
    }

    private static string FindRepoRootByWalkingUp(string startDirectory)
    {
        var directory = new DirectoryInfo(startDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "decisya.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException($"Could not locate the repo root (decisya.slnx) above {startDirectory}.");
    }
}
