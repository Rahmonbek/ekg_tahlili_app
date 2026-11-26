using System.Net;

namespace EkgAnalyzerApi.Helpers;

/// <summary>
/// Mijoz IP manzili. Server nginx ortida: ulanish 127.0.0.1 dan kelsa
/// `X-Forwarded-For` ning OXIRGI qiymati olinadi (uni nginx qo'shadi;
/// boshidagilarni mijoz o'zi yozishi mumkin). Boshqa holatda — ulanish manzili.
/// </summary>
public static class ClientIp
{
    public static IPAddress? Resolve(HttpContext context)
    {
        var remote = context.Connection.RemoteIpAddress;
        if (remote == null || !IPAddress.IsLoopback(remote)) return remote;

        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        if (string.IsNullOrWhiteSpace(forwarded)) return remote;

        var last = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return IPAddress.TryParse(last, out var parsed) ? parsed : remote;
    }
}
