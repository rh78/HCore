using System.Threading;
using System.Threading.Tasks;
using HCore.Identity.Models;

namespace HCore.Identity.Providers
{
    /// <summary>
    /// Dynamic client registration (RFC 7591) for MCP clients such as Claude. A registered client is a copy of the host's
    /// MCP client, limited to the redirect URIs it asked for, so registration is only available where that client exists.
    /// </summary>
    public interface IDynamicClientRegistrationProvider
    {
        Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Also deletes the registered clients that have not received a token for a while, since every new MCP connection
        /// registers a client of its own.
        /// </summary>
        Task<ClientRegistrationResult> RegisterAsync(ClientRegistrationRequestModel request, CancellationToken cancellationToken = default);

        /// <summary>
        /// Records that a registered client received a token, which keeps it from being deleted. Other clients are ignored.
        /// </summary>
        Task MarkUsedAsync(string clientId, CancellationToken cancellationToken = default);
    }
}
