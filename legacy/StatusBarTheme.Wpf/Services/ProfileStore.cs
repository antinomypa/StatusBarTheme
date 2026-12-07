using System.IO;
using System.Text;
using StatusBarTheme.Models;

namespace StatusBarTheme.Services;

public sealed class ProfileStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public ProfileStore(string directoryPath)
    {
        DirectoryPath = directoryPath;
        Directory.CreateDirectory(DirectoryPath);
    }

    public string DirectoryPath { get; }

    public IReadOnlyList<Profile> LoadAll()
    {
        var profiles = new List<Profile>();

        foreach (var path in Directory
                     .GetFiles(DirectoryPath, "*.json")
                     .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
        {
            try
            {
                profiles.Add(Profile.Load(path));
            }
            catch (Exception ex)
            {
                Log.Error($"Skipping invalid profile '{path}'", ex);
            }
        }

        return profiles;
    }

    public int SeedFromDirectory(string seedDirectory)
    {
        if (!Directory.Exists(seedDirectory))
        {
            return 0;
        }

        var copied = 0;
        foreach (var source in Directory.GetFiles(seedDirectory, "*.json"))
        {
            var target = Path.Combine(DirectoryPath, Path.GetFileName(source));
            if (File.Exists(target))
            {
                continue;
            }

            try
            {
                File.Copy(source, target);
                copied++;
            }
            catch (Exception ex)
            {
                Log.Error($"Failed to seed profile '{source}'", ex);
            }
        }

        return copied;
    }

    public Profile Create(string desiredName, string? templateJson = null)
    {
        var path = GetUniquePath(desiredName);
        var json = templateJson ?? ProfileDocument.CreateTemplateJson();
        File.WriteAllText(path, json, Utf8NoBom);
        return Profile.Load(path);
    }

    public Profile Duplicate(Profile source, string desiredName)
    {
        var path = GetUniquePath(desiredName);
        File.Copy(source.FilePath, path);
        return Profile.Load(path);
    }

    public Profile Import(string sourcePath, string desiredName)
    {
        var raw = File.ReadAllText(sourcePath);
        ProfileDocument.Parse(raw);

        var path = GetUniquePath(desiredName);
        File.WriteAllText(path, raw, Utf8NoBom);
        return Profile.Load(path);
    }

    public string GetUniquePath(string desiredName)
    {
        var clean = SanitizeName(desiredName);
        var candidate = Path.Combine(DirectoryPath, clean + ".json");

        var suffix = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(DirectoryPath, $"{clean} ({suffix++}).json");
        }

        return candidate;
    }

    public void Save(Profile profile)
    {
        File.WriteAllText(profile.FilePath, profile.RawJson, Utf8NoBom);
    }

    public void Rename(Profile profile, string desiredName)
    {
        var clean = SanitizeName(desiredName);
        var target = Path.Combine(DirectoryPath, clean + ".json");

        if (string.Equals(
                Path.GetFullPath(target),
                Path.GetFullPath(profile.FilePath),
                StringComparison.OrdinalIgnoreCase))
        {
            profile.Name = clean;
            return;
        }

        if (File.Exists(target))
        {
            target = GetUniquePath(clean);
        }

        File.Move(profile.FilePath, target);
        profile.FilePath = target;
        profile.Name = Path.GetFileNameWithoutExtension(target);
    }

    public void Delete(Profile profile)
    {
        if (File.Exists(profile.FilePath))
        {
            File.Delete(profile.FilePath);
        }
    }

    public static string SanitizeName(string desiredName)
    {
        var value = (desiredName ?? string.Empty).Trim();
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(value.Length);

        foreach (var c in value)
        {
            builder.Append(invalid.Contains(c) ? '_' : c);
        }

        var clean = builder.ToString().Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(clean) ? "配置档" : clean;
    }
}
