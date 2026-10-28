using System.Text.Json;
using ProtonProfiles.Core.Diagnostics;

namespace ProtonProfiles.Core.Tests;

public sealed class StartupNetworkObservationTests
{
    [Theory]
    [InlineData("https://api.ipify.org/?format=json", true)]
    [InlineData("https://API.IPIFY.ORG:443/?format=json", true)]
    [InlineData("https://api.ipify.org/?format=JSON", false)]
    [InlineData("https://api.ipify.org:444/?format=json", false)]
    [InlineData("https://api.ipify.org/private?format=json", false)]
    [InlineData("https://api.ipify.org.attacker.invalid/?format=json", false)]
    public void Default_empty_path_is_canonicalized_without_matching_other_destinations(string url, bool expected)
    {
        var observation = new StartupNetworkObservation("https://api.ipify.org?format=json", "https://api6.ipify.org?format=json");
        observation.Observe("Network.requestWillBeSent", JsonSerializer.Serialize(new { requestId = "private-id", request = new { url } }));
        observation.Observe("Network.loadingFailed", """{"requestId":"private-id","errorText":"net::ERR_TUNNEL_CONNECTION_FAILED"}""");
        Assert.Equal(expected, observation[0].RequestObserved);
        Assert.Equal(expected ? GeoIpNetworkError.TunnelConnectionFailed : GeoIpNetworkError.None, observation[0].NetworkError);
        Assert.False(observation[1].RequestObserved);
    }

    [Fact]
    public void Blocked_cors_response_keeps_native_http_status_and_reset_discards_old_ids()
    {
        var observation = new StartupNetworkObservation("https://api6.ipify.org?format=json");
        observation.Observe("Network.requestWillBeSent", """{"requestId":"private-id","request":{"url":"https://api6.ipify.org/?format=json"}}""");
        observation.Observe("Network.responseReceivedExtraInfo", """{"requestId":"private-id","statusCode":403,"headers":{"private-token":"secret"}}""");
        observation.Observe("Network.loadingFailed", """{"requestId":"private-id","errorText":"net::ERR_FAILED","corsErrorStatus":{"corsError":"MissingAllowOriginHeader"}}""");
        Assert.Equal(new(true, 403, GeoIpNetworkError.Unknown, true), observation[0]);
        var json = JsonSerializer.Serialize(observation[0]);
        foreach (var value in new[] { "private", "secret", "api6.ipify", "MissingAllowOriginHeader" }) Assert.DoesNotContain(value, json);
        observation.Reset();
        observation.Observe("Network.loadingFailed", """{"requestId":"private-id","errorText":"net::ERR_TUNNEL_CONNECTION_FAILED"}""");
        Assert.Equal(new(false, null, GeoIpNetworkError.None, false), observation[0]);
        foreach (var malformed in new[] { "[]", "null", "{", "{}", "{\"requestId\":42}" }) observation.Observe("Network.loadingFailed", malformed);
        Assert.False(observation[0].RequestObserved);
    }
}
