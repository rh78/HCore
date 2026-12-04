using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HCore.Identity.Database.SqlServer.Models.Impl;
using HCore.Identity.Internal;
using HCore.Identity.Models;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HCore.Identity.Providers.Impl
{
    internal class DynamicClientRegistrationProviderImpl : IDynamicClientRegistrationProvider
    {
        private const string ClientIdPrefix = IdentityCoreConstants.DynamicClientIdPrefix;
        private const string LastUsedAtProperty = "dcr_last_used_at";
        private const string PublicClientAuthMethod = "none";
        private const string DefaultClientName = "MCP client";
        private const int MaxClientNameLength = 100;

        // writing the timestamp on every token request would update the client on every access token refresh
        private static readonly TimeSpan LastUsedAtUpdateInterval = TimeSpan.FromDays(1);

        // twice the sliding refresh token lifetime, so only connections that expired anyway lose their client
        private static readonly TimeSpan UnusedClientLifetime = TimeSpan.FromDays(30);

        private static readonly string[] SupportedGrantTypes = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken];
        private static readonly string[] SupportedResponseTypes = [ResponseTypes.Code];

        private readonly IOpenIddictApplicationManager _applicationManager;
        private readonly IRedirectUriCheckRecorder _redirectUriCheckRecorder;
        private readonly ILogger<DynamicClientRegistrationProviderImpl> _logger;

        public DynamicClientRegistrationProviderImpl(IOpenIddictApplicationManager applicationManager, IRedirectUriCheckRecorder redirectUriCheckRecorder, ILogger<DynamicClientRegistrationProviderImpl> logger)
        {
            _applicationManager = applicationManager;
            _redirectUriCheckRecorder = redirectUriCheckRecorder;
            _logger = logger;
        }

        public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
        {
            var templateApplication = await FindTemplateApplicationAsync(cancellationToken).ConfigureAwait(false);

            return templateApplication != null;
        }

        public async Task<ClientRegistrationResult> RegisterAsync(ClientRegistrationRequestModel request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (request.RedirectUris == null || request.RedirectUris.Length == 0)
            {
                return ClientRegistrationResult.Refused(ClientRegistrationErrorModel.InvalidRedirectUri, "At least one redirect URI is required");
            }

            var templateApplication = await FindTemplateApplicationAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("Dynamic client registration is not available without the MCP client");

            var templateRedirectUris = await _applicationManager.GetRedirectUrisAsync(templateApplication, cancellationToken).ConfigureAwait(false);

            var storedRedirectUris = new HashSet<string>(StringComparer.Ordinal);

            foreach (var redirectUri in request.RedirectUris)
            {
                var refusalOutcome = GetRefusalOutcome(templateRedirectUris, redirectUri);

                if (refusalOutcome == null)
                {
                    storedRedirectUris.UnionWith(RedirectUriMatcher.FindAcceptingUris(redirectUri, templateRedirectUris, strict: true));
                }
                else
                {
                    // recorded under the MCP client, whose redirect URIs a new MCP client would need
                    await _redirectUriCheckRecorder.RecordAsync(IdentityCoreConstants.McpClientId, redirectUri, RedirectUriCheckModel.RegistrationKind, refusalOutcome, cancellationToken).ConfigureAwait(false);

                    return ClientRegistrationResult.Refused(ClientRegistrationErrorModel.InvalidRedirectUri, $"The redirect URI {redirectUri} is not allowed");
                }
            }

            var grantTypes = request.GrantTypes is { Length: > 0 } ? request.GrantTypes : [GrantTypes.AuthorizationCode];

            if (grantTypes.Except(SupportedGrantTypes).Any())
            {
                return ClientRegistrationResult.Refused(ClientRegistrationErrorModel.InvalidClientMetadata, "Only the grant types authorization_code and refresh_token are supported");
            }

            var responseTypes = request.ResponseTypes is { Length: > 0 } ? request.ResponseTypes : [ResponseTypes.Code];

            if (responseTypes.Except(SupportedResponseTypes).Any())
            {
                return ClientRegistrationResult.Refused(ClientRegistrationErrorModel.InvalidClientMetadata, "Only the response type code is supported");
            }

            var now = DateTimeOffset.UtcNow;

            await DeleteUnusedClientsAsync(now, cancellationToken).ConfigureAwait(false);

            var clientName = GetClientName(request.ClientName);

            var descriptor = await CreateDescriptorAsync(templateApplication, clientName, storedRedirectUris, now, cancellationToken).ConfigureAwait(false);

            await _applicationManager.CreateAsync(descriptor, cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("Registered the dynamic client {ClientId} ({ClientName})", descriptor.ClientId, clientName);

            return ClientRegistrationResult.Registered(new ClientRegistrationResponseModel
            {
                ClientId = descriptor.ClientId,
                ClientIdIssuedAt = now.ToUnixTimeSeconds(),
                ClientName = clientName,
                RedirectUris = request.RedirectUris,
                GrantTypes = grantTypes,
                ResponseTypes = responseTypes,
                TokenEndpointAuthMethod = PublicClientAuthMethod
            });
        }

        public async Task MarkUsedAsync(string clientId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(clientId) || !clientId.StartsWith(ClientIdPrefix, StringComparison.Ordinal))
            {
                return;
            }

            // this runs on every token request, so a failure here must never cost the client its token
            try
            {
                await WriteLastUsedAtAsync(clientId, cancellationToken).ConfigureAwait(false);
            }
            catch (OpenIddictExceptions.ConcurrencyException)
            {
                // a parallel token request of the same client has just written the timestamp
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Could not record the last use of the dynamic client {ClientId}", clientId);
            }
        }

        private async Task WriteLastUsedAtAsync(string clientId, CancellationToken cancellationToken)
        {
            var application = await _applicationManager.FindByClientIdAsync(clientId, cancellationToken).ConfigureAwait(false);

            if (application == null)
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;

            var properties = await _applicationManager.GetPropertiesAsync(application, cancellationToken).ConfigureAwait(false);

            var lastUsedAt = GetLastUsedAt(properties);

            if (lastUsedAt != null && now - lastUsedAt < LastUsedAtUpdateInterval)
            {
                return;
            }

            var descriptor = new OpenIddictApplicationDescriptor();

            await _applicationManager.PopulateAsync(descriptor, application, cancellationToken).ConfigureAwait(false);

            descriptor.Properties[LastUsedAtProperty] = JsonSerializer.SerializeToElement(now);

            await _applicationManager.UpdateAsync(application, descriptor, cancellationToken).ConfigureAwait(false);
        }

        private Task<object> FindTemplateApplicationAsync(CancellationToken cancellationToken)
        {
            return _applicationManager.FindByClientIdAsync(IdentityCoreConstants.McpClientId, cancellationToken).AsTask();
        }

        /// <summary>
        /// Null for a URI the MCP client of the host accepts, matched the same way as at sign-in, otherwise why it is refused.
        /// </summary>
        private static string GetRefusalOutcome(ImmutableArray<string> templateRedirectUris, string redirectUri)
        {
            if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out _))
            {
                return RedirectUriMatcher.NotAllowedOutcome;
            }

            var decision = RedirectUriMatcher.Decide(redirectUri, templateRedirectUris, strict: true);

            return decision.Accepted ? null : decision.Outcome;
        }

        /// <summary>
        /// A copy of the public MCP client of the host, so a registered client can do nothing the MCP client does not
        /// already allow. Of its redirect URIs only the ones the registration asked for are kept, as stored, so wildcards
        /// and the any-port loopback entries still cover the changing values of the client.
        /// </summary>
        private async Task<OpenIddictApplicationDescriptor> CreateDescriptorAsync(object templateApplication, string clientName, IEnumerable<string> storedRedirectUris, DateTimeOffset now, CancellationToken cancellationToken)
        {
            var descriptor = new OpenIddictApplicationDescriptor();

            await _applicationManager.PopulateAsync(descriptor, templateApplication, cancellationToken).ConfigureAwait(false);

            descriptor.ClientId = ClientIdPrefix + Guid.NewGuid().ToString("N");
            descriptor.ClientSecret = null;
            descriptor.ClientType = ClientTypes.Public;
            descriptor.DisplayName = clientName;
            descriptor.DisplayNames.Clear();

            descriptor.RedirectUris.Clear();

            foreach (var storedRedirectUri in storedRedirectUris)
            {
                descriptor.RedirectUris.Add(new Uri(storedRedirectUri));
            }

            descriptor.Properties.Clear();
            descriptor.Properties[LastUsedAtProperty] = JsonSerializer.SerializeToElement(now);

            return descriptor;
        }

        private async Task DeleteUnusedClientsAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            var unusedApplications = new List<object>();

            // only the dynamic clients are read, and they are collected first, because deleting while they are read would
            // interfere with the open query
            var dynamicApplications = _applicationManager.ListAsync(
                applications => applications
                    .OfType<OpenIddictEntityFrameworkCoreApplication>()
                    .Where(application => application.ClientId.StartsWith(ClientIdPrefix)),
                cancellationToken);

            await foreach (var application in dynamicApplications.ConfigureAwait(false))
            {
                if (await IsUnusedDynamicClientAsync(application, now, cancellationToken).ConfigureAwait(false))
                {
                    unusedApplications.Add(application);
                }
            }

            foreach (var unusedApplication in unusedApplications)
            {
                try
                {
                    await _applicationManager.DeleteAsync(unusedApplication, cancellationToken).ConfigureAwait(false);
                }
                catch (OpenIddictExceptions.ConcurrencyException)
                {
                    // a parallel registration has deleted it already, or a token request has just marked it as used
                }
            }

            if (unusedApplications.Count > 0)
            {
                _logger.LogInformation("Deleted {Count} dynamic clients unused for {Days} days", unusedApplications.Count, UnusedClientLifetime.TotalDays);
            }
        }

        private async Task<bool> IsUnusedDynamicClientAsync(object application, DateTimeOffset now, CancellationToken cancellationToken)
        {
            var clientId = await _applicationManager.GetClientIdAsync(application, cancellationToken).ConfigureAwait(false);

            if (clientId == null || !clientId.StartsWith(ClientIdPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var properties = await _applicationManager.GetPropertiesAsync(application, cancellationToken).ConfigureAwait(false);

            // without the timestamp this is not a client this provider registered, so it is never deleted
            var lastUsedAt = GetLastUsedAt(properties);

            return lastUsedAt != null && now - lastUsedAt > UnusedClientLifetime;
        }

        private static DateTimeOffset? GetLastUsedAt(ImmutableDictionary<string, JsonElement> properties)
        {
            if (properties == null ||
                !properties.TryGetValue(LastUsedAtProperty, out var lastUsedAtElement) ||
                lastUsedAtElement.ValueKind != JsonValueKind.String ||
                !lastUsedAtElement.TryGetDateTimeOffset(out var lastUsedAt))
            {
                return null;
            }

            return lastUsedAt;
        }

        private static string GetClientName(string requestedClientName)
        {
            var clientName = requestedClientName?.Trim();

            if (string.IsNullOrEmpty(clientName))
            {
                return DefaultClientName;
            }

            return clientName.Length > MaxClientNameLength ? clientName[..MaxClientNameLength] : clientName;
        }
    }
}
