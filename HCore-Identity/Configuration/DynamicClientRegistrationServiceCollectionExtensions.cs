using HCore.Identity.Internal;
using HCore.Identity.Providers;
using HCore.Identity.Providers.Impl;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class DynamicClientRegistrationServiceCollectionExtensions
    {
        /// <summary>
        /// Registers dynamic client registration and the redirect URI checks. Every host that replaces the OpenIddict
        /// application manager with the HCore one must call it, because that manager records its redirect URI checks.
        /// </summary>
        public static IServiceCollection AddDynamicClientRegistration(this IServiceCollection services)
        {
            services.AddOpenIddict().AddServer(options =>
            {
                options.AddEventHandler<HandleConfigurationRequestContext>(handler =>
                {
                    handler.UseSingletonHandler<ClientRegistrationMetadataHandler>();

                    // runs after OpenIddict has attached the token endpoint and the client authentication methods
                    handler.SetOrder(OpenIddict.Server.OpenIddictServerHandlers.Discovery.AttachAdditionalMetadata.Descriptor.Order + 1_000);
                });

                options.AddEventHandler<ProcessSignInContext>(handler =>
                {
                    handler.UseSingletonHandler<DynamicClientLastUsedHandler>();
                });
            });

            services.AddScoped<IDynamicClientRegistrationProvider, DynamicClientRegistrationProviderImpl>();
            services.AddScoped<IRedirectUriCheckRecorder, RedirectUriCheckRecorderImpl>();

            return services;
        }
    }
}
