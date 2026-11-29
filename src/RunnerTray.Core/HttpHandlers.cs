using System.Net;

namespace RunnerTray;

/// <summary>The network settings of every request RunnerTray makes.</summary>
public static class HttpHandlers
{
    /// <summary>
    /// A handler that uses the Windows proxy settings, and signs in to a proxy that asks for it (NTLM or Kerberos)
    /// as the Windows user. Without these credentials, every request through such a proxy failed with 407.
    /// </summary>
    public static SocketsHttpHandler Create() => new()
    {
        DefaultProxyCredentials = CredentialCache.DefaultCredentials,
    };
}
