using System;
using System.Threading.Tasks;
using HCore.Identity.Providers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Server;

namespace HCore.Identity.Internal
{
    /// <summary>
    /// Advertises the dynamic client registration endpoint in the discovery document, on hosts where registration is available.
    /// </summary>
    public class ClientRegistrationMetadataHandler : IOpenIddictServerHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>
    {
        private const string RegistrationEndpointMetadata = "registration_endpoint";

        // registered clients are public clients that authenticate with PKCE only
        private const string PublicClientAuthMethod = "none";

        public ClientRegistrationMetadataHandler(IHttpContextAccessor httpContextAccessor)
        {
            HttpContextAccessor = httpContextAccessor;
        }

        protected IHttpContextAccessor HttpContextAccessor { get; }

        public async ValueTask HandleAsync(OpenIddictServerEvents.HandleConfigurationRequestContext context)
        {
            if (context.TokenEndpoint == null)
            {
                return;
            }

            var dynamicClientRegistrationProvider = HttpContextAccessor.HttpContext.RequestServices.GetRequiredService<IDynamicClientRegistrationProvider>();

            if (!await dynamicClientRegistrationProvider.IsAvailableAsync(context.CancellationToken).ConfigureAwait(false))
            {
                return;
            }

            // the registration endpoint sits next to the token endpoint, so the token endpoint carries the base path of the host
            context.Metadata[RegistrationEndpointMetadata] = new Uri(context.TokenEndpoint, IdentityCoreConstants.ClientRegistrationEndpointName).AbsoluteUri;

            context.TokenEndpointAuthenticationMethods.Add(PublicClientAuthMethod);
        }
    }
}
