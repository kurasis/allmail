using System.Net.Sockets;

namespace ProtonProfiles.Core.Diagnostics;

public enum ProxyRelayStage { ClientRequest, Connect, SendRequest, ReadResponse, Authentication, Tunnel, Established }
public sealed record ProxyRelayFailure(ProxyRelayStage Stage, int? HttpStatus = null,
    SocketError? SocketError = null, bool TimedOut = false);
public sealed record ProxyConnectionFailure(int WebErrorStatus, int HttpStatus, bool NavigationSucceeded,
    StartupRequestFailure Network);

public static class ProxyConnectionMessages
{
    public static string Describe(ProxyRelayFailure? observed = null) => observed?.HttpStatus switch
    {
        407 => "Прокси требует авторизацию или отклонил доступ (HTTP 407). Проверьте логин, пароль и лимит трафика у провайдера.",
        { } code => $"Прокси сообщил отказ при подключении (HTTP {code}). Проверьте лимит трафика, доступность и ограничения у провайдера.",
        _ => "Не удалось установить соединение через прокси. Проверьте его доступность, адрес, порт, учётные данные и лимит трафика у провайдера.",
    };
}

public sealed class ProxyConnectionException(ProxyConnectionFailure failure, ProxyRelayFailure? observed = null)
    : InvalidOperationException(ProxyConnectionMessages.Describe(observed))
{
    public ProxyConnectionFailure Failure { get; } = failure;
    public ProxyRelayFailure? ObservedRelayFailure { get; } = observed;
}
