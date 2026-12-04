using System;
using System.Threading;
using System.Threading.Tasks;
using HCore.Identity.Database.SqlServer;
using HCore.Identity.Database.SqlServer.Models.Impl;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCore.Identity.Providers.Impl
{
    internal class RedirectUriCheckRecorderImpl : IRedirectUriCheckRecorder
    {
        private readonly SqlServerIdentityDbContext _identityDbContext;
        private readonly ILogger<RedirectUriCheckRecorderImpl> _logger;

        public RedirectUriCheckRecorderImpl(SqlServerIdentityDbContext identityDbContext, ILogger<RedirectUriCheckRecorderImpl> logger)
        {
            _identityDbContext = identityDbContext;
            _logger = logger;
        }

        public async Task RecordAsync(string clientId, string redirectUri, string kind, string outcome, CancellationToken cancellationToken = default)
        {
            var redirectUriCheck = new RedirectUriCheckModel
            {
                ClientId = Truncate(clientId, RedirectUriCheckModel.MaxClientIdLength),
                RedirectUri = Truncate(redirectUri, RedirectUriCheckModel.MaxRedirectUriLength),
                Kind = kind,
                Outcome = outcome,
                CreatedAt = DateTimeOffset.UtcNow
            };

            var entry = _identityDbContext.Add(redirectUriCheck);

            try
            {
                await _identityDbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Could not record the {Outcome} redirect URI {RedirectUri} of the client {ClientId}", outcome, redirectUri, clientId);
            }
            finally
            {
                // the context is shared with the OpenIddict stores, so the record must not stay tracked
                entry.State = EntityState.Detached;
            }
        }

        private static string Truncate(string value, int maxLength)
        {
            return value != null && value.Length > maxLength ? value[..maxLength] : value;
        }
    }
}
