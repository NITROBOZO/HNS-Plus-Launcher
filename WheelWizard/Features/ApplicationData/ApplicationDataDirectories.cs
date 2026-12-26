using System.IO.Abstractions;
using WheelWizard.Shared.IO;
using WheelWizard.Shared.Platform;

namespace WheelWizard.ApplicationData;

public sealed class ApplicationDataDirectories
{
    public string DefaultDirectoryPath { get; }
    public string OverrideFilePath { get; }

    public ApplicationDataDirectories(IFileSystem fileSystem, IRuntimeEnvironment environment)
    {
        var sandboxed = environment.IsFlatpakSandboxed(fileSystem);
        var portable = !sandboxed && fileSystem.File.Exists("portable-hnsplus.txt");
        var baseDirectory = portable ? string.Empty : environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        DefaultDirectoryPath = fileSystem.Path.NormalizePath(fileSystem.Path.Combine(baseDirectory, "HNSPlusLauncher"));
        OverrideFilePath = fileSystem.Path.Combine(baseDirectory, "hnsplus-appdata-location");
    }
}
