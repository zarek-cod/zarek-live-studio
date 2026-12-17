using Zarek.Live.Core;

namespace Zarek.Live.Desktop;

internal static class Labels
{
    public static string State(LiveState state) => state switch
    {
        LiveState.Disconnected => "Desconectado",
        LiveState.Connecting => "Conectando",
        LiveState.Connected => "Conectado",
        LiveState.Offline => "Fuera de LIVE",
        LiveState.Reconnecting => "Reconectando",
        LiveState.Ended => "LIVE finalizado",
        _ => "Error de conexión"
    };

    public static string Fault(FaultCode code) => code switch
    {
        FaultCode.InvalidAccount => "Cuenta no encontrada o no visible",
        FaultCode.Offline => "La cuenta está fuera de LIVE",
        FaultCode.Network => "Conexión de red interrumpida",
        FaultCode.Provider => "Respuesta inesperada del proveedor",
        FaultCode.Access => "Acceso restringido por el proveedor",
        FaultCode.RateLimit => "Límite de solicitudes. Espera antes de conectar.",
        FaultCode.ProcessExited => "Proceso Node cerrado o no disponible",
        FaultCode.Timeout => "Tiempo de espera agotado",
        FaultCode.Protocol => "Mensaje IPC incompatible",
        FaultCode.Dns => "No se pudo resolver el nombre del servidor",
        FaultCode.Tls => "No se pudo establecer una conexión cifrada",
        FaultCode.WebSocket => "Falló la conexión WebSocket",
        FaultCode.Http => "El servicio devolvió un error HTTP",
        FaultCode.Unavailable => "Servicio temporalmente indisponible",
        FaultCode.Incompatible => "El conector recibió una respuesta incompatible",
        FaultCode.Dependency => "Dependencia del conector ausente o incompatible",
        FaultCode.Internal => "Error interno del conector",
        FaultCode.Restricted => "LIVE privado o restringido",
        _ => "El conector encontró un error desconocido"
    };

    public static string Stage(ConnectionStage stage) => stage switch
    {
        ConnectionStage.ValidateUser => "Validación del usuario",
        ConnectionStage.ResolveProfile => "Resolución del perfil",
        ConnectionStage.CheckLive => "Comprobación del estado LIVE",
        ConnectionStage.ResolveRoom => "Resolución de la sala",
        ConnectionStage.PrepareConnection => "Preparación de la conexión",
        ConnectionStage.WebSocket => "Negociación WebSocket",
        ConnectionStage.FirstMessage => "Recepción del primer mensaje",
        ConnectionStage.NormalizeEvents => "Normalización de eventos",
        ConnectionStage.Established => "Conexión establecida",
        _ => "En espera"
    };

    public static string Type(EventType type) => type switch
    {
        EventType.Comment => "Comentario",
        EventType.Gift => "Regalo",
        EventType.Join => "Entrada",
        EventType.Follow => "Seguidor",
        EventType.Share => "Compartido",
        EventType.Like => "Like",
        EventType.Viewers => "Espectadores",
        EventType.LiveStart => "Inicio del LIVE",
        EventType.LiveEnd => "Fin del LIVE",
        EventType.Connection => "Conexión",
        _ => "Error"
    };

    public static EventRow Row(LiveEvent live)
    {
        var user = live.User?.Name ?? live.User?.Handle ?? "—";
        if (live.User?.Role is { } role)
            user += role switch
            {
                "moderator" => " · moderador",
                "subscriber" => " · suscriptor",
                "gifter" => " · donante",
                "follower" => " · seguidor",
                _ => ""
            };
        var content = live.Payload switch
        {
            CommentPayload comment => comment.Text + (comment.Truncated ? "…" : ""),
            GiftPayload gift => $"{gift.Quantity:N0} × {gift.Name ?? gift.GiftId ?? "Regalo"}",
            LikePayload like => $"{like.Count:N0} likes",
            ViewersPayload viewers => $"{viewers.Count:N0} espectadores",
            StatePayload state => State(state.State),
            ErrorPayload error => Fault(error.Code),
            EndPayload { Reason: "suspended" } => "Sesión suspendida por TikTok",
            EndPayload => "Sesión finalizada",
            _ => Type(live.Type)
        };
        var status = live.Payload switch
        {
            GiftPayload { Final: false } => "En racha",
            GiftPayload { Streak: true } => "Racha final",
            StatePayload state => State(state.State),
            ErrorPayload => "Error",
            EndPayload => "Finalizado",
            _ => "Recibido"
        };
        return new(live.At.ToLocalTime().ToString("HH:mm:ss"), Type(live.Type), user, content, status,
            live.Origin == Origin.Real ? "Real" : "Simulado", live.Type);
    }
}
