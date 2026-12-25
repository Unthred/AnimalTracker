using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Primitives;

namespace AnimalTracker.Services;

/// <summary>Decides whose word is taken about who is calling, and whether over https.</summary>
public static class ProxyHeaders
{
    public const string SettingName = "AnimalTracker:ProxyAddress";

    /// <param name="proxyAddress">
    /// The address that the proxy's requests come from. Without it only a proxy on this machine is believed, and links that
    /// the app makes behind another one begin with http.
    /// </param>
    public static ForwardedHeadersOptions OptionsFor(string? proxyAddress)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
        };
        if (string.IsNullOrWhiteSpace(proxyAddress))
            return options;

        if (!IPAddress.TryParse(proxyAddress, out var proxy))
            throw new InvalidOperationException($"{SettingName} must be an IP address.");

        // Both lists begin with this machine.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(proxy);
        return options;
    }

    /// <summary>
    /// Puts the "proto" of the standard Forwarded header, which HAProxy sends, into X-Forwarded-Proto, the only one that ASP.NET reads.
    /// ASP.NET then decides as usual whether the caller is believed.
    /// </summary>
    public static void CopyForwardedProto(IHeaderDictionary headers)
    {
        if (ForwardedProto(headers["Forwarded"]) is { } proto)
            headers["X-Forwarded-Proto"] = proto;
    }

    // Each proxy adds its part at the end, so only the last part is from ours. A caller can have sent the others.
    private static string? ForwardedProto(StringValues forwarded) =>
        forwarded.LastOrDefault()?
            .Split(',')[^1]
            .Split(';', StringSplitOptions.TrimEntries)
            .Where(pair => pair.StartsWith("proto=", StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair["proto=".Length..].Trim('"'))
            .FirstOrDefault();
}
