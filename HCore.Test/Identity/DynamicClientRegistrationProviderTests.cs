using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HCore.Identity;
using HCore.Identity.Models;
using HCore.Identity.Providers;
using HCore.Identity.Providers.Impl;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HCore.Test.Identity
{
    public class DynamicClientRegistrationProviderTests
    {
        private const string LastUsedAtProperty = "dcr_last_used_at";
        private const string ClaudeCallbackUri = "https://claude.ai/api/mcp/auth_callback";
        private const string LoopbackPattern = "http://localhost:0/callback";
        private const string ChatGptPattern = "https://chatgpt.com/connector/oauth/WILDCARD";
        private const string ForeignRedirectUri = "https://attacker.example.com/callback";
        private const string FullScopePermission = "scp:smintio.full";

        private static readonly ImmutableArray<string> TemplateRedirectUris = [ClaudeCallbackUri, LoopbackPattern, ChatGptPattern];

        private readonly object _templateApplication;
        private readonly Dictionary<object, string> _clientIds = new();
        private readonly Dictionary<object, ImmutableDictionary<string, JsonElement>> _properties = new();
        private readonly List<object> _applications = new();
        private readonly List<object> _deletedApplications = new();
        private readonly List<OpenIddictApplicationDescriptor> _createdDescriptors = new();
        private readonly List<OpenIddictApplicationDescriptor> _updatedDescriptors = new();

        private readonly Mock<IOpenIddictApplicationManager> _applicationManager = new();
        private readonly Mock<IRedirectUriCheckRecorder> _redirectUriCheckRecorder = new();

        private readonly DynamicClientRegistrationProviderImpl _provider;

        public DynamicClientRegistrationProviderTests()
        {
            _templateApplication = AddApplication(IdentityCoreConstants.McpClientId, lastUsedAt: null);

            _applicationManager
                .Setup(manager => manager.FindByClientIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string clientId, CancellationToken _) => new ValueTask<object>(_clientIds.FirstOrDefault(entry => entry.Value == clientId).Key));

            _applicationManager
                .Setup(manager => manager.GetRedirectUrisAsync(_templateApplication, It.IsAny<CancellationToken>()))
                .Returns(new ValueTask<ImmutableArray<string>>(TemplateRedirectUris));

            // runs the query of the provider on the applications in memory, so its filter is tested as well
            _applicationManager
                .Setup(manager => manager.ListAsync(It.IsAny<Func<IQueryable<object>, IQueryable<OpenIddictEntityFrameworkCoreApplication>>>(), It.IsAny<CancellationToken>()))
                .Returns((Func<IQueryable<object>, IQueryable<OpenIddictEntityFrameworkCoreApplication>> query, CancellationToken _) =>
                    ToAsyncEnumerable(query(_applications.AsQueryable()).ToList()));

            _applicationManager
                .Setup(manager => manager.GetClientIdAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .Returns((object application, CancellationToken _) => new ValueTask<string>(_clientIds[application]));

            _applicationManager
                .Setup(manager => manager.GetPropertiesAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .Returns((object application, CancellationToken _) => new ValueTask<ImmutableDictionary<string, JsonElement>>(_properties[application]));

            _applicationManager
                .Setup(manager => manager.PopulateAsync(It.IsAny<OpenIddictApplicationDescriptor>(), It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .Returns((OpenIddictApplicationDescriptor descriptor, object application, CancellationToken _) =>
                {
                    Populate(descriptor, application);

                    return ValueTask.CompletedTask;
                });

            _applicationManager
                .Setup(manager => manager.CreateAsync(It.IsAny<OpenIddictApplicationDescriptor>(), It.IsAny<CancellationToken>()))
                .Returns((OpenIddictApplicationDescriptor descriptor, CancellationToken _) =>
                {
                    _createdDescriptors.Add(descriptor);

                    return new ValueTask<object>(new object());
                });

            _applicationManager
                .Setup(manager => manager.UpdateAsync(It.IsAny<object>(), It.IsAny<OpenIddictApplicationDescriptor>(), It.IsAny<CancellationToken>()))
                .Returns((object _, OpenIddictApplicationDescriptor descriptor, CancellationToken _) =>
                {
                    _updatedDescriptors.Add(descriptor);

                    return ValueTask.CompletedTask;
                });

            _applicationManager
                .Setup(manager => manager.DeleteAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
                .Returns((object application, CancellationToken _) =>
                {
                    _deletedApplications.Add(application);

                    return ValueTask.CompletedTask;
                });

            _provider = new DynamicClientRegistrationProviderImpl(_applicationManager.Object, _redirectUriCheckRecorder.Object, NullLogger<DynamicClientRegistrationProviderImpl>.Instance);
        }

        [Fact]
        public async Task RegisterAsync_ShouldRefuse_ARedirectUriTheMcpClientDoesNotAllow()
        {
            var result = await _provider.RegisterAsync(CreateRequest(ClaudeCallbackUri, ForeignRedirectUri));

            result.Error.Should().NotBeNull();
            result.Error.Error.Should().Be(ClientRegistrationErrorModel.InvalidRedirectUri);
            _createdDescriptors.Should().BeEmpty();

            _redirectUriCheckRecorder.Verify(recorder => recorder.RecordAsync(IdentityCoreConstants.McpClientId, ForeignRedirectUri, "registration", "not_allowed", It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task RegisterAsync_ShouldNotRecord_AnAllowedRedirectUri()
        {
            await _provider.RegisterAsync(CreateRequest(ClaudeCallbackUri));

            _redirectUriCheckRecorder.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task RegisterAsync_ShouldRefuse_AnUnsupportedGrantType()
        {
            var request = CreateRequest(ClaudeCallbackUri);
            request.GrantTypes = [GrantTypes.ClientCredentials];

            var result = await _provider.RegisterAsync(request);

            result.Error.Should().NotBeNull();
            result.Error.Error.Should().Be(ClientRegistrationErrorModel.InvalidClientMetadata);
            _createdDescriptors.Should().BeEmpty();
        }

        [Fact]
        public async Task RegisterAsync_ShouldCreate_APublicCopyOfTheMcpClient()
        {
            var result = await _provider.RegisterAsync(CreateRequest(ClaudeCallbackUri));

            result.Error.Should().BeNull();
            result.Response.TokenEndpointAuthMethod.Should().Be("none");

            var descriptor = _createdDescriptors.Should().ContainSingle().Subject;

            descriptor.ClientId.Should().StartWith("dcr-").And.Be(result.Response.ClientId);
            descriptor.ClientType.Should().Be(ClientTypes.Public);
            descriptor.ClientSecret.Should().BeNull();
            descriptor.DisplayName.Should().Be("Claude");
            descriptor.Permissions.Should().Contain(FullScopePermission);
            descriptor.Properties.Should().ContainKey(LastUsedAtProperty);
        }

        [Theory]
        [InlineData(ClaudeCallbackUri, ClaudeCallbackUri)]
        [InlineData("http://localhost:51234/callback", LoopbackPattern)]
        [InlineData("https://chatgpt.com/connector/oauth/abc-123", ChatGptPattern)]
        public async Task RegisterAsync_ShouldStore_OnlyTheMcpClientEntryTheRequestedUriMatched(string requestedUri, string expectedStoredUri)
        {
            await _provider.RegisterAsync(CreateRequest(requestedUri));

            var descriptor = _createdDescriptors.Should().ContainSingle().Subject;

            descriptor.RedirectUris.Select(uri => uri.OriginalString).Should().BeEquivalentTo([expectedStoredUri]);
        }

        [Fact]
        public async Task RegisterAsync_ShouldDelete_OnlyDynamicClientsUnusedFor30Days()
        {
            var staleClient = AddApplication("dcr-stale", DateTimeOffset.UtcNow.AddDays(-31));
            AddApplication("dcr-recent", DateTimeOffset.UtcNow.AddDays(-29));
            AddApplication("dcr-without-timestamp", lastUsedAt: null);
            AddApplication("other-client", DateTimeOffset.UtcNow.AddDays(-365));

            await _provider.RegisterAsync(CreateRequest(ClaudeCallbackUri));

            _deletedApplications.Should().ContainSingle().Which.Should().BeSameAs(staleClient);
        }

        [Fact]
        public async Task MarkUsedAsync_ShouldIgnore_TheMcpClient()
        {
            await _provider.MarkUsedAsync(IdentityCoreConstants.McpClientId);

            _updatedDescriptors.Should().BeEmpty();
        }

        [Fact]
        public async Task MarkUsedAsync_ShouldNotWrite_WithinADayOfTheLastWrite()
        {
            AddApplication("dcr-recent", DateTimeOffset.UtcNow.AddHours(-1));

            await _provider.MarkUsedAsync("dcr-recent");

            _updatedDescriptors.Should().BeEmpty();
        }

        [Fact]
        public async Task MarkUsedAsync_ShouldWrite_TheTimestampAfterADay()
        {
            AddApplication("dcr-old", DateTimeOffset.UtcNow.AddDays(-2));

            await _provider.MarkUsedAsync("dcr-old");

            var descriptor = _updatedDescriptors.Should().ContainSingle().Subject;

            descriptor.Properties[LastUsedAtProperty].GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        }

        [Fact]
        public async Task MarkUsedAsync_ShouldNotThrow_WhenTheTimestampCannotBeWritten()
        {
            AddApplication("dcr-old", DateTimeOffset.UtcNow.AddDays(-2));

            _applicationManager
                .Setup(manager => manager.UpdateAsync(It.IsAny<object>(), It.IsAny<OpenIddictApplicationDescriptor>(), It.IsAny<CancellationToken>()))
                .Returns(ValueTask.FromException(new InvalidOperationException("The database is not reachable")));

            var markUsed = () => _provider.MarkUsedAsync("dcr-old");

            await markUsed.Should().NotThrowAsync();
        }

        private static ClientRegistrationRequestModel CreateRequest(params string[] redirectUris)
        {
            return new ClientRegistrationRequestModel
            {
                ClientName = "Claude",
                RedirectUris = redirectUris
            };
        }

        private object AddApplication(string clientId, DateTimeOffset? lastUsedAt)
        {
            var application = new OpenIddictEntityFrameworkCoreApplication { ClientId = clientId };

            var properties = ImmutableDictionary<string, JsonElement>.Empty;

            if (lastUsedAt != null)
            {
                properties = properties.Add(LastUsedAtProperty, JsonSerializer.SerializeToElement(lastUsedAt.Value));
            }

            _applications.Add(application);
            _clientIds[application] = clientId;
            _properties[application] = properties;

            return application;
        }

        private void Populate(OpenIddictApplicationDescriptor descriptor, object application)
        {
            descriptor.ClientId = _clientIds[application];
            descriptor.ClientType = ClientTypes.Public;
            descriptor.ConsentType = ConsentTypes.Implicit;
            descriptor.DisplayName = "Sminted AI MCP (Backend)";
            descriptor.Permissions.Add(FullScopePermission);
            descriptor.RedirectUris.Add(new Uri(ClaudeCallbackUri));
            descriptor.RedirectUris.Add(new Uri(LoopbackPattern));

            foreach (var property in _properties[application])
            {
                descriptor.Properties[property.Key] = property.Value;
            }
        }

        private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(IEnumerable<T> items)
        {
            await Task.Yield();

            foreach (var item in items)
            {
                yield return item;
            }
        }
    }
}
