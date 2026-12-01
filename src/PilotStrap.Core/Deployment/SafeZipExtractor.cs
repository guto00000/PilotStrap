using System.IO;
using System.IO.Compression;

namespace PilotStrap.Core.Deployment;

public sealed record ZipExtractionResult(int ExtractedFiles, int CreatedDirectories, int SkippedUnsafeEntries);

/// <summary>
/// Extração de .zip à prova de ZipSlip: normaliza prefixos "../", "./", "/" e "\" (usados pelos
/// pacotes do Roblox), bloqueia qualquer caminho que escape do destino, nomes com ':' (drive /
/// Alternate Data Streams) ou caracteres inválidos, e grava cada arquivo via ".part" + move atômico
/// para nunca deixar arquivos pela metade.
/// </summary>
public static class SafeZipExtractor
{
    /// <summary>Limite de segurança contra zip bombs (soma dos tamanhos descompactados declarados).</summary>
    public const long MaxTotalUncompressedBytes = 8L * 1024 * 1024 * 1024;

    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars()
        .Where(c => c != Path.DirectorySeparatorChar && c != Path.AltDirectorySeparatorChar)
        .ToArray();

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

        long declaredTotal = 0;
        foreach (var entry in archive.Entries)
        {
            declaredTotal += Math.Max(0, entry.Length);
        }

        if (declaredTotal > MaxTotalUncompressedBytes)
        {
            throw new InvalidDataException(
                $"Pacote recusado: tamanho descompactado declarado ({declaredTotal} bytes) excede o limite de segurança.");
        }

        foreach (var entry in archive.Entries)
        {
            bool isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\') || string.IsNullOrEmpty(entry.Name);
            var normalized = NormalizeAndStripLeadingRelative(entry.FullName);

            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            if (!IsSafeRelativeName(normalized))
            {
                skippedUnsafe++;
                continue;
            }

            string destinationPath;
            try
            {
                destinationPath = Path.GetFullPath(Path.Combine(fullTargetDir, normalized));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                skippedUnsafe++;
                continue;
            }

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

            var partPath = destinationPath + ".part";
            try
            {
                using (var inStream = entry.Open())
                using (var outStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    inStream.CopyTo(outStream);
                }

                if (File.Exists(destinationPath))
                {
                    File.SetAttributes(destinationPath, FileAttributes.Normal);
                }

                File.Move(partPath, destinationPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(partPath))
                {
                    File.Delete(partPath);
                }
            }

            extractedFiles++;
        }

        return new ZipExtractionResult(extractedFiles, createdDirectories, skippedUnsafe);
    }

    private static bool IsSafeRelativeName(string normalized)
    {
        // ':' permitiria "C:\..." (drive-relative) ou Alternate Data Streams ("arquivo:stream").
        if (normalized.Contains(':'))
        {
            return false;
        }

        foreach (var segment in normalized.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.IndexOfAny(InvalidNameChars) >= 0)
            {
                return false;
            }
        }

        return true;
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
