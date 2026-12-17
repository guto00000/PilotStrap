using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media.Imaging;
using PilotStrap.Core.Configuration;
using PilotStrap.Core.Models;
using PilotStrap.Core.UI;

namespace PilotStrap.FreeStyle.Play;

/// <summary>
/// Atalho (.lnk) que abre um jogo pelo FreeStyle. Guarda o caminho do .exe, então para de funcionar se o .exe mudar de pasta.
/// </summary>
public static class GameShortcut
{
    private const int MaxIconBytes = 4 * 1024 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>Cria o atalho do jogo em <paramref name="folder"/> e devolve o caminho dele. Sem internet, usa o ícone do PilotStrap.</summary>
    public static async Task<string> CreateAsync(IsolatedEnvironment env, RecentGame game, string exePath, string folder)
    {
        if (!long.TryParse(game.PlaceId, out var placeId) || placeId <= 0)
        {
            throw new InvalidOperationException("esse jogo não tem um número válido.");
        }

        var icon = await SaveIconAsync(env, game, placeId) ?? exePath;
        var arguments = RecentGameCard.BuildLaunchUri(placeId.ToString());
        var path = PickPath(folder, FileName(game.Name, placeId), arguments);
        Write(path, exePath, arguments, icon, $"Abrir {game.Name} pelo PilotStrap");
        return path;
    }

    /// <summary>Nome do jogo sem o que o Windows não aceita em nome de arquivo.</summary>
    public static string FileName(string? gameName, long placeId)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string((gameName ?? "").Where(c => !invalid.Contains(c)).Take(80).ToArray()).Trim(' ', '.');
        return (clean.Length == 0 ? $"Jogo {placeId}" : clean) + " - Roblox";
    }

    /// <summary>Troca o atalho antigo do mesmo jogo; se o nome for de outro arquivo, usa "(2)", "(3)"...</summary>
    private static string PickPath(string folder, string name, string arguments)
    {
        for (var i = 1; ; i++)
        {
            var path = Path.Combine(folder, i == 1 ? $"{name}.lnk" : $"{name} ({i}).lnk");
            if (!File.Exists(path) || ReadArguments(path) == arguments)
            {
                return path;
            }
        }
    }

    private static async Task<string?> SaveIconAsync(IsolatedEnvironment env, RecentGame game, long placeId)
    {
        if (!Uri.TryCreate(game.IconUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is null or > MaxIconBytes)
            {
                return null;
            }

            var ico = ToIcon(await response.Content.ReadAsByteArrayAsync());
            var path = Path.Combine(env.RootDirectory, "Shortcuts", $"{placeId}.ico");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, ico);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
                                       or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }

    /// <summary>Imagem → .ico de 256 px (um PNG dentro do cabeçalho de ícone, aceito desde o Windows Vista).</summary>
    public static byte[] ToIcon(byte[] image)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = new MemoryStream(image);
        bitmap.DecodePixelWidth = bitmap.DecodePixelHeight = 256;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var png = new MemoryStream();
        encoder.Save(png);

        using var ico = new MemoryStream();
        using var writer = new BinaryWriter(ico);
        writer.Write([0, 0, 1, 0, 1, 0]);             // cabeçalho: ícone, 1 imagem
        writer.Write([0, 0, 0, 0, 1, 0, 32, 0]);      // 256x256 (0 = 256), 32 bits
        writer.Write((int)png.Length);
        writer.Write(22);                             // onde o PNG começa
        writer.Write(png.ToArray());
        return ico.ToArray();
    }

    private static void Write(string path, string exePath, string arguments, string iconPath, string description)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(exePath);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(Path.GetDirectoryName(exePath) ?? "");
            link.SetIconLocation(iconPath, 0);
            link.SetDescription(description.Length > 200 ? description[..200] : description);
            ((IPersistFile)link).Save(path, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>Argumentos de um atalho existente; null se não der para ler.</summary>
    public static string? ReadArguments(string path)
    {
        var link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var text = new StringBuilder(1024);
            link.GetArguments(text, text.Capacity);
            return text.ToString();
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // A ordem dos métodos é a da interface do Windows; não mudar.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
