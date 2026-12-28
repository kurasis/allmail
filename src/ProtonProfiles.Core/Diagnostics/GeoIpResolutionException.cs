namespace ProtonProfiles.Core.Diagnostics;

// Closed categories only: no IP addresses, paths, coordinates or timezone names.
public enum GeoIpResolutionReason
{
    NoPublicAddress,
    MissingIpv6Database,
    TimeZoneNotFound,
    AmbiguousCoordinates,
    ConflictingAddressFamilies,
}

public sealed record GeoIpResolutionFailure(
    GeoIpResolutionReason Reason,
    bool HasIpv4,
    bool HasIpv6,
    bool IsLegacyDatabase);

public static class GeoIpResolutionMessages
{
    public static string Describe(GeoIpResolutionReason reason) => reason switch
    {
        GeoIpResolutionReason.NoPublicAddress =>
            "Не удалось получить публичный IP выхода через сеть профиля.",
        GeoIpResolutionReason.MissingIpv6Database =>
            "Для IPv6 выхода установите GeoIPCityv6.dat.gz вместе с IPv4-базой. IPv6 нельзя игнорировать в режиме Авто.",
        GeoIpResolutionReason.TimeZoneNotFound =>
            "Локальная GeoIP-база не нашла часовой пояс IP выхода. Обновите базу или выберите пояс вручную.",
        GeoIpResolutionReason.AmbiguousCoordinates =>
            "Координаты Legacy-базы не определяют однозначный часовой пояс. Обновите базу или выберите пояс вручную.",
        GeoIpResolutionReason.ConflictingAddressFamilies =>
            "IPv4 и IPv6 выхода относятся к разным часовым поясам. Проверьте прокси или выберите пояс вручную.",
        _ =>
            "Не удалось определить часовой пояс по локальной GeoIP-базе. Обновите базу или выберите пояс вручную.",
    };
}

public sealed class GeoIpResolutionException(GeoIpResolutionFailure failure)
    : IOException(GeoIpResolutionMessages.Describe(failure.Reason))
{
    public GeoIpResolutionFailure Failure { get; } = failure;
}
