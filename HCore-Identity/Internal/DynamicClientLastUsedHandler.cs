using System.Threading.Tasks;
using HCore.Identity.Providers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Server;

namespace HCore.Identity.Internal
{
    /// <summary>
    /// Keeps a dynamically registered client alive while its connection still receives tokens.
    /// </summary>
    public class DynamicClientLastUsedHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
    {
        public DynamicClientLastUsedHandler(IHttpContextAccessor httpContextAccessor)
        {
            HttpContextAccessor = httpContextAccessor;
        }

        protected IHttpContextAccessor HttpContextAccessor { get; }

        public async ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
        {
            if (context.EndpointType != OpenIddictServerEndpointType.Token)
            {
                return;
            }

            var dynamicClientRegistrationProvider = HttpContextAccessor.HttpContext.RequestServices.GetRequiredService<IDynamicClientRegistrationProvider>();

            await dynamicClientRegistrationProvider.MarkUsedAsync(context.Request?.ClientId, context.CancellationToken).ConfigureAwait(false);
        }
    }
}
