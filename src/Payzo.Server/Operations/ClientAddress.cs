using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;
using Payzo.Server.Security;
using IPNetwork = System.Net.IPNetwork;

namespace Payzo.Server.Operations;

/// <summary>
/// The internet address that a request comes from. The server sits behind Caddy, which names it in
/// <c>X-Forwarded-For</c>. Only a neighbour on our own network is believed, or anybody could name any address.
/// </summary>
internal static class ClientAddress
{
    /// <summary>What the internet never routes: RFC 1918, 6598, 3927, 4193 and 4291.</summary>
    private static readonly IPNetwork[] PrivateNetworks =
        [.. ((string[])["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "169.254.0.0/16", "fc00::/7", "fe80::/10"]).Select(IPNetwork.Parse)];

    public static void AddClientAddress(this IHostApplicationBuilder builder) =>
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            foreach (var network in PrivateNetworks)
            {
                options.KnownIPNetworks.Add(network);
            }
        });

    /// <summary>The address on the internet, or nothing for a private one, such as a developer's own computer.</summary>
    public static IPAddress? InternetAddress(this HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        address = address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
        return address is null || IPAddress.IsLoopback(address) || PrivateNetworks.Any(network => network.Contains(address)) ? null : address;
    }

    /// <summary>
    /// The part of the internet that the request comes from, as a hash. In Syria many people share one address, so it says
    /// little about a person. There is none for a private address, such as that of a computer's own.
    /// </summary>
    public static string? NetworkOf(this HttpContext context, KeyedHash hash)
    {
        if (context.InternetAddress() is not { } address)
        {
            return null;
        }

        // One customer of an IPv6 provider usually gets a whole network of 56 bits.
        var bytes = address.GetAddressBytes();
        return hash.Of("network", Convert.ToHexString(address.AddressFamily == AddressFamily.InterNetworkV6 ? bytes.AsSpan(0, 7) : bytes));
    }
}
