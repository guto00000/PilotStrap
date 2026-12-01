namespace PilotStrap.Core.Deployment;

public sealed record PackageEntry(
    string FileName,
    string Md5Hash,
    long PackedSize,
    long UnpackedSize);

public static class PackageManifest
{
    public static IReadOnlyList<PackageEntry> Parse(string manifestText)
    {
        var lines = manifestText
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var entries = new List<PackageEntry>();
        for (int i = 0; i + 3 < lines.Length; i++)
        {
            if (!lines[i].EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileName = lines[i];
            var md5 = lines[i + 1];
            _ = long.TryParse(lines[i + 2], out var packedSize);
            _ = long.TryParse(lines[i + 3], out var unpackedSize);
            entries.Add(new PackageEntry(fileName, md5, packedSize, unpackedSize));
            i += 3;
        }

        return entries;
    }
}
