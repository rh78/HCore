using System;
using System.Linq;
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
        // anyone can trigger a check, so only the latest checks of a client are kept and the table stays small
        private const int MaxChecksPerClient = 10;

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

                await DeleteOlderChecksAsync(redirectUriCheck.ClientId, cancellationToken).ConfigureAwait(false);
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

        private async Task DeleteOlderChecksAsync(string clientId, CancellationToken cancellationToken)
        {
            var oldestKeptId = await _identityDbContext.RedirectUriChecks
                .Where(check => check.ClientId == clientId)
                .OrderByDescending(check => check.Id)
                .Select(check => check.Id)
                .Skip(MaxChecksPerClient - 1)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (oldestKeptId == 0)
            {
                return;
            }

            await _identityDbContext.RedirectUriChecks
                .Where(check => check.ClientId == clientId && check.Id < oldestKeptId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        private static string Truncate(string value, int maxLength)
        {
            return value != null && value.Length > maxLength ? value[..maxLength] : value;
        }
    }
}
