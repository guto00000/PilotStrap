using System.IO;
using System.IO.Compression;

namespace PilotStrap.Core.Deployment;

public sealed record ZipExtractionResult(int ExtractedFiles, int CreatedDirectories, int SkippedUnsafeEntries);

public static class SafeZipExtractor
{
    public static ZipExtractionResult ExtractToDirectory(string zipFilePath, string targetDirectory)
    {
        using var stream = new FileStream(zipFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ExtractToDirectory(stream, targetDirectory);
    }

    public static ZipExtractionResult ExtractToDirectory(Stream zipStream, string targetDirectory)
    {
        var fullTargetDir = Path.GetFullPath(targetDirectory);
        if (!fullTargetDir.EndsWith(Path.DirectorySeparatorChar))
        {
            fullTargetDir += Path.DirectorySeparatorChar;
        }

        Directory.CreateDirectory(fullTargetDir);

        int extractedFiles = 0;
        int createdDirectories = 0;
        int skippedUnsafe = 0;

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in archive.Entries)
        {
            bool isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || string.IsNullOrEmpty(entry.Name);
            var normalized = NormalizeAndStripLeadingRelative(entry.FullName);

            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            var destinationPath = Path.GetFullPath(Path.Combine(fullTargetDir, normalized));

            if (!destinationPath.StartsWith(fullTargetDir, StringComparison.OrdinalIgnoreCase))
            {
                skippedUnsafe++;
                continue;
            }

            if (isDirectory)
            {
                Directory.CreateDirectory(destinationPath);
                createdDirectories++;
                continue;
            }

            var parentDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            using var inStream = entry.Open();
            using var outStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
            inStream.CopyTo(outStream);
            extractedFiles++;
        }

        return new ZipExtractionResult(extractedFiles, createdDirectories, skippedUnsafe);
    }

    private static string NormalizeAndStripLeadingRelative(string entryPath)
    {
        var normalized = entryPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var sep = Path.DirectorySeparatorChar;
        var dotPrefix = "." + sep;
        var parentPrefix = ".." + sep;

        while (true)
        {
            if (normalized.StartsWith(sep))
            {
                normalized = normalized[1..];
                continue;
            }

            if (normalized.StartsWith(dotPrefix, StringComparison.Ordinal))
            {
                normalized = normalized[dotPrefix.Length..];
                continue;
            }

            if (normalized.StartsWith(parentPrefix, StringComparison.Ordinal))
            {
                normalized = normalized[parentPrefix.Length..];
                continue;
            }

            if (normalized == "." || normalized == "..")
            {
                return string.Empty;
            }

            break;
        }

        return normalized;
    }
}
