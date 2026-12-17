using System.Net;
using System.Net.Http;
using Zarek.Live.Core;

namespace Zarek.Live.Desktop;

internal static class ConnectionCheck
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static async Task<string> RunAsync(IConnectorProvider connector, bool checkNetwork, CancellationToken token)
    {
        var nodeVersion = await CheckLocalAsync(connector, token);
        var local = $"Node {nodeVersion} e IPC local disponibles.";
        if (!checkNetwork)
            return local;

        using var request = new HttpRequestMessage(HttpMethod.Head, "https://www.tiktok.com/");
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var result = response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Límite de solicitudes en el sitio público.",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "El sitio público rechazó el acceso.",
                _ when (int)response.StatusCode >= 500 => "El sitio público informó un error temporal.",
                _ => "El sitio público respondió."
            };
            return $"{local}\nHTTPS de Windows · HTTP {(int)response.StatusCode}. {result}\nLa sala LIVE se comprueba con Conectar.";
        }
        catch (HttpRequestException error)
        {
            var result = error.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "falló la resolución DNS",
                HttpRequestError.SecureConnectionError => "falló la negociación TLS",
                HttpRequestError.ProxyTunnelError => "falló la conexión con el proxy",
                HttpRequestError.ConnectionError => "falló la conexión de red",
                _ => "falló la solicitud"
            };
            return $"{local}\nHTTPS de Windows: {result}.";
        }
    }

    private static async Task<string> CheckLocalAsync(IConnectorProvider connector, CancellationToken token)
    {
        await using var session = await connector.OpenAsync(new(Guid.NewGuid(), Origin.Simulated, "simulacion"), token);
        await foreach (var message in session.ReadAsync(token))
        {
            if (message.Status?.State == LiveState.Connected)
                return session.NodeVersion;
            if (message.Status?.Fault is { } fault)
                throw new ConnectorException(fault);
        }
        throw new ConnectorException(FaultCode.ProcessExited);
    }
}
