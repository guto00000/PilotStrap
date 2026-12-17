using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace PilotStrap.FreeStyle;

/// <summary>Erro ao preparar ou abrir o Roblox → o que aconteceu e o que fazer, em português.</summary>
public static class LaunchErrors
{
    private const int VirusInfected = 225;
    private const int VirusDeleted = 226;

    public static string Describe(Exception error)
    {
        for (var ex = error; ex is not null; ex = ex.InnerException)
        {
            var text = ex switch
            {
                _ when SaveErrors.IsFileProblem(ex) => SaveErrors.DescribeLong(ex),
                Win32Exception { NativeErrorCode: VirusInfected or VirusDeleted } =>
                    "O antivírus bloqueou o Roblox. Libere a pasta do PilotStrap em %LOCALAPPDATA% no antivírus e clique em Jogar de novo.",
                FileNotFoundException { FileName: { } file } when file.EndsWith("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase) =>
                    "O RobloxPlayerBeta.exe sumiu: o antivírus pode ter apagado. Libere a pasta do PilotStrap e clique em Jogar de novo.",
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "O Roblox recusou por excesso de pedidos. Espere um minuto e tente de novo.",
                HttpRequestException { StatusCode: >= HttpStatusCode.InternalServerError and var code } =>
                    $"O servidor do Roblox está com problema (erro {(int)code}). Não é o seu PC: tente de novo em alguns minutos.",
                HttpRequestException { StatusCode: { } code } => $"O servidor do Roblox recusou o download (erro {(int)code}). Tente de novo em alguns minutos.",
                HttpRequestException or SocketException => "Sem conexão com o Roblox. Veja a internet e se o firewall ou antivírus bloqueia o PilotStrap, e tente de novo.",
                TimeoutException or TaskCanceledException => "O Roblox demorou demais para responder. Veja a internet e tente de novo.",
                _ => null
            };
            if (text is not null)
            {
                return text;
            }
        }

        return $"Falha ao iniciar: {error.Message}";
    }
}
