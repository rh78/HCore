using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HCore.Identity.Providers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Core;
using OpenIddict.EntityFrameworkCore.Models;

namespace HCore.Identity.Internal
{
    public class OpenIddictApplicationManager<TApplication> : OpenIddict.Core.OpenIddictApplicationManager<TApplication> where TApplication : OpenIddictEntityFrameworkCoreApplication
    {
        private const string RedirectUriKind = "redirect";
        private const string PostLogoutRedirectUriKind = "post_logout";

        private readonly IRedirectUriCheckRecorder _redirectUriCheckRecorder;

        public OpenIddictApplicationManager(IOpenIddictApplicationCache<TApplication> cache, ILogger<OpenIddictApplicationManager<TApplication>> logger, IOptionsMonitor<OpenIddictCoreOptions> options, IOpenIddictApplicationStore<TApplication> store, IRedirectUriCheckRecorder redirectUriCheckRecorder)
            : base(cache, logger, options, store)
        {
            _redirectUriCheckRecorder = redirectUriCheckRecorder;
        }

        protected override ValueTask<string> ObfuscateClientSecretAsync(string secret, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrEmpty(secret);

            if (!secret.StartsWith("|"))
            {
                return base.ObfuscateClientSecretAsync(secret, cancellationToken);
            }

            // make a second check - is this really a valid Base64 value

            try
            {
                var base64Secret = secret[1..];

                Convert.FromBase64String(base64Secret);
            }
            catch (Exception)
            {
                // its not Base64, so it is not a legacy secret

                return base.ObfuscateClientSecretAsync(secret, cancellationToken);
            }

            // this is a legacy secret coming from Identity Server

            return new(secret);
        }

        protected override ValueTask<bool> ValidateClientSecretAsync(
            string secret, string comparand, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrEmpty(secret);
            ArgumentException.ThrowIfNullOrEmpty(comparand);

            if (!comparand.StartsWith("|"))
            {
                return base.ValidateClientSecretAsync(secret, comparand, cancellationToken);
            }

            // this is a legacy comparand

            comparand = comparand[1..];

            string base64hash;

            using (var sha = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(secret);
                var hash = sha.ComputeHash(bytes);

                base64hash = Convert.ToBase64String(hash);
            }

            return string.Equals(base64hash, comparand, StringComparison.Ordinal) ? new(true) : new(false);
        }

        public override async ValueTask<bool> ValidateRedirectUriAsync(TApplication application,
            [StringSyntax(StringSyntaxAttribute.Uri)] string uri, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(application);
            ArgumentException.ThrowIfNullOrEmpty(uri);

            var candidates = await Store.GetRedirectUrisAsync(application, cancellationToken).ConfigureAwait(false);

            return await IsAllowedUriAsync(application, uri, candidates, RedirectUriKind, cancellationToken).ConfigureAwait(false);
        }

        public override async ValueTask<bool> ValidatePostLogoutRedirectUriAsync(TApplication application,
            [StringSyntax(StringSyntaxAttribute.Uri)] string uri, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(application);
            ArgumentException.ThrowIfNullOrEmpty(uri);

            var candidates = await Store.GetPostLogoutRedirectUrisAsync(application, cancellationToken).ConfigureAwait(false);

            return await IsAllowedUriAsync(application, uri, candidates, PostLogoutRedirectUriKind, cancellationToken).ConfigureAwait(false);
        }

        private async Task<bool> IsAllowedUriAsync(TApplication application, string uri, ICollection<string> candidates, string kind, CancellationToken cancellationToken)
        {
            var clientId = await Store.GetClientIdAsync(application, cancellationToken).ConfigureAwait(false);

            var decision = RedirectUriMatcher.Decide(uri, candidates, IsStrictClient(clientId));

            if (decision.Outcome != null)
            {
                await _redirectUriCheckRecorder.RecordAsync(clientId, uri, kind, decision.Outcome, cancellationToken).ConfigureAwait(false);
            }

            return decision.Accepted;
        }

        // the MCP clients are new, so they get exact matching right away
        private static bool IsStrictClient(string clientId)
        {
            return string.Equals(clientId, IdentityCoreConstants.McpClientId, StringComparison.Ordinal) ||
                (clientId != null && clientId.StartsWith(IdentityCoreConstants.DynamicClientIdPrefix, StringComparison.Ordinal));
        }
    }
}
