using System.IO;
using System.Text.Json;

namespace BBPet;

// Moves data of old versions, which kept it next to the program, into the profile once.
internal static class PortableDataImport
{
    private const string MarkerName = ".portable-import-complete";
    private const string BackupName = "backup-before-portable-import";
    private const string ConfigurationName = "config.json";
    private const string PetsName = "pets";

    public static void Run(string portable, string profile)
    {
        string marker = Path.Combine(profile, MarkerName);
        // Other copies must use the shared profile once a source has been chosen.
        if (File.Exists(marker))
            return;

        string backup = Path.Combine(profile, BackupName);
        ImportPets(Path.Combine(portable, PetsName), Path.Combine(profile, PetsName), backup, profile);
        ImportConfig(Path.Combine(portable, ConfigurationName), Path.Combine(profile, ConfigurationName), backup);
        File.WriteAllText(marker, "");
    }

    private static void ImportConfig(string source, string destination, string backup)
    {
        if (!File.Exists(source))
            return;
        try { ConfigurationStore.ReadValidated(source); }
        catch (JsonException error)
        {
            ConfigurationStore.Log("便携版配置无效，保留同级原文件", error);
            return;
        }

        if (File.Exists(destination))
        {
            Directory.CreateDirectory(backup);
            string previous = Path.Combine(backup, ConfigurationName);
            if (!File.Exists(previous))
                File.Copy(destination, previous);
        }

        string staging = destination + ".portable-import";
        File.Copy(source, staging, overwrite: true);
        File.Move(staging, destination, overwrite: true);
    }

    private static void ImportPets(string source, string destination, string backup, string profile)
    {
        if (!Directory.Exists(source))
            return;

        var folders = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string folder in Directory.EnumerateDirectories(source, "*", folders))
            ImportPet(folder, destination, Path.Combine(backup, PetsName), profile);
    }

    private static void ImportPet(string source, string destination, string backup, string profile)
    {
        string id = Path.GetFileName(source);
        string target = Path.Combine(destination, id);
        string staging = Path.Combine(profile, ".portable-pet-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var files = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (string file in Directory.EnumerateFiles(source, "*", files))
            {
                string copy = Path.Combine(staging, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
            Directory.CreateDirectory(destination);
            if (Directory.Exists(target))
            {
                Directory.CreateDirectory(backup);
                string previous = Path.Combine(backup, id);
                if (Directory.Exists(previous))
                    previous += "-" + Guid.NewGuid().ToString("N");
                Directory.Move(target, previous);
            }
            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }
}
