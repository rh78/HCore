using System.Linq;
using FluentAssertions;
using HCore.Identity.Internal;
using HCore.Identity.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using Xunit;

namespace HCore.Test.Identity
{
    public class DynamicClientRegistrationServiceCollectionTests
    {
        [Fact]
        public void AddDynamicClientRegistration_ShouldAddItsHandlersOnce_NextToAServerSetUpWithTwoAddServerCalls()
        {
            var services = new ServiceCollection();

            // the same shape as ConfigureIdentityServer, which configures the server in two AddServer calls
            services.AddOpenIddict().AddServer(options => options.AllowAuthorizationCodeFlow());
            services.AddOpenIddict().AddServer(options => options.SetTokenEndpointUris("connect/token"));

            services.AddDynamicClientRegistration();

            var serverOptions = ApplyConfigureSteps(services);

            serverOptions.Handlers.Count(descriptor => descriptor.ServiceDescriptor.ServiceType == typeof(ClientRegistrationMetadataHandler)).Should().Be(1);
            serverOptions.Handlers.Count(descriptor => descriptor.ServiceDescriptor.ServiceType == typeof(DynamicClientLastUsedHandler)).Should().Be(1);

            serverOptions.GrantTypes.Should().Contain(OpenIddict.Abstractions.OpenIddictConstants.GrantTypes.AuthorizationCode);
            serverOptions.TokenEndpointUris.Should().ContainSingle();

            services.Count(descriptor => descriptor.ServiceType == typeof(IRedirectUriCheckRecorder)).Should().Be(1);
            services.Count(descriptor => descriptor.ServiceType == typeof(IDynamicClientRegistrationProvider)).Should().Be(1);
        }

        /// <summary>
        /// Applies the configure steps only, because resolving the options would also validate a complete server setup.
        /// </summary>
        private static OpenIddictServerOptions ApplyConfigureSteps(IServiceCollection services)
        {
            using var serviceProvider = services.BuildServiceProvider();

            var serverOptions = new OpenIddictServerOptions();

            foreach (var configureStep in serviceProvider.GetServices<IConfigureOptions<OpenIddictServerOptions>>())
            {
                configureStep.Configure(serverOptions);
            }

            return serverOptions;
        }
    }
}
