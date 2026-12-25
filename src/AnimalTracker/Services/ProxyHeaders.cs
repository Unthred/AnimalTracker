using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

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
}
