using FluentAssertions;
using HCore.Identity.Internal;
using Xunit;

namespace HCore.Test.Identity
{
    /// <summary>
    /// The stored URIs are taken from the clients in production, so the accepted cases are the sign-ins that must keep working.
    /// </summary>
    public class RedirectUriMatcherTests
    {
        private const string Rejected = RedirectUriMatcher.RejectedOutcome;
        private const string WouldFailStrict = RedirectUriMatcher.WouldFailStrictOutcome;

        [Theory]
        [InlineData("https://customer.smint.io/signin-oidc", "https://WILDCARD.smint.io/signin-oidc", null)]
        [InlineData("https://customer.smint.io/", "https://WILDCARD.smint.io/", null)]
        [InlineData("https://mediahub.clariant.com/", "https://mediahub.clariant.com/", null)]
        [InlineData("http://127.0.0.1:7587/", "http://127.0.0.1:7587", null)]
        [InlineData("http://demo-smintio.adint.de:4401/bin/smint/callback", "http://demo-smintio.adint.de", WouldFailStrict)]
        [InlineData("https://dm-assets.dm-drogeriemarkt.com/oauth/callback", "https://dm-assets.dm-drogeriemarkt.com", WouldFailStrict)]
        [InlineData("http://ci.cyangate.com:812/otmm/callback", "http://ci.cyangate.com:812/otmm/", WouldFailStrict)]
        [InlineData("https://customer.smint.io/signout-callback-oidc", "https://WILDCARD.smint.io/", WouldFailStrict)]
        [InlineData("https://customer.smint.io/signin-oidc?state=1", "https://WILDCARD.smint.io/signin-oidc", WouldFailStrict)]
        [InlineData("https://customer.smint.io/Signin-Oidc", "https://WILDCARD.smint.io/signin-oidc", WouldFailStrict)]
        public void Decide_ShouldAccept_TheUrisOfTheExistingClients(string requestedUri, string allowedUri, string expectedOutcome)
        {
            var decision = RedirectUriMatcher.Decide(requestedUri, [allowedUri], strict: false);

            decision.Should().Be(new RedirectUriDecision(true, expectedOutcome));
        }

        [Theory]
        [InlineData("http://127.0.0.1:7587@evil.example/x", "http://127.0.0.1:7587")]
        [InlineData("http://demo-smintio.adint.de.evil.example/x", "http://demo-smintio.adint.de")]
        [InlineData("https://dm-assets.dm-drogeriemarkt.com@evil.example/cb", "https://dm-assets.dm-drogeriemarkt.com")]
        [InlineData("https://klett.brix.ch.evil.example/", "https://klett.brix.ch")]
        [InlineData("https://dm-assets.dm-drogeriemarkt.comevil.example/", "https://dm-assets.dm-drogeriemarkt.com")]
        public void Decide_ShouldReject_AnUriThatLeavesTheStoredHost(string requestedUri, string allowedUri)
        {
            var decision = RedirectUriMatcher.Decide(requestedUri, [allowedUri], strict: false);

            decision.Should().Be(new RedirectUriDecision(false, Rejected));
        }

        [Theory]
        [InlineData("https://evil.example/signin-oidc", "https://WILDCARD.smint.io/signin-oidc")]
        [InlineData("https://customer.smint.io.evil.example/signin-oidc", "https://WILDCARD.smint.io/signin-oidc")]
        public void Decide_ShouldReject_AsNotAllowed_AnUriThatNeverMatched(string requestedUri, string allowedUri)
        {
            var decision = RedirectUriMatcher.Decide(requestedUri, [allowedUri], strict: false);

            decision.Should().Be(new RedirectUriDecision(false, RedirectUriMatcher.NotAllowedOutcome));
        }

        [Theory]
        [InlineData("https://claude.ai/api/mcp/auth_callback", "https://claude.ai/api/mcp/auth_callback")]
        [InlineData("https://chatgpt.com/connector/oauth/abc-123", "https://chatgpt.com/connector/oauth/WILDCARD")]
        [InlineData("http://localhost:51234/callback", "http://localhost:0/callback")]
        [InlineData("http://127.0.0.1:33418/", "http://127.0.0.1:33418")]
        [InlineData("cursor://anysphere.cursor-mcp/oauth/callback", "cursor://anysphere.cursor-mcp/oauth/callback")]
        public void Decide_ShouldAccept_AnExactUri_ForAStrictClient(string requestedUri, string allowedUri)
        {
            var decision = RedirectUriMatcher.Decide(requestedUri, [allowedUri], strict: true);

            decision.Should().Be(new RedirectUriDecision(true, null));
        }

        [Theory]
        [InlineData("https://claude.ai/api/mcp/auth_callback/evil", "https://claude.ai/api/mcp/auth_callback")]
        [InlineData("https://claude.ai/api/mcp/auth_callback-evil", "https://claude.ai/api/mcp/auth_callback")]
        [InlineData("https://chatgpt.com/connector/oauth/abc/evil", "https://chatgpt.com/connector/oauth/WILDCARD")]
        [InlineData("https://claude.ai/api/mcp/auth_callback?next=https://evil.example", "https://claude.ai/api/mcp/auth_callback")]
        [InlineData("https://claude.ai/API/MCP/AUTH_CALLBACK", "https://claude.ai/api/mcp/auth_callback")]
        public void Decide_ShouldReject_AnythingButAnExactUri_ForAStrictClient(string requestedUri, string allowedUri)
        {
            var decision = RedirectUriMatcher.Decide(requestedUri, [allowedUri], strict: true);

            decision.Should().Be(new RedirectUriDecision(false, Rejected));
        }

        [Fact]
        public void FindAcceptingUris_ShouldReturn_OnlyTheEntriesThatAcceptTheUriOnTheirOwn()
        {
            string[] allowedUris =
            [
                "https://claude.ai/api/mcp/auth_callback",
                "http://localhost:0/",
                "http://localhost:0/callback",
                "https://chatgpt.com/connector/oauth/WILDCARD"
            ];

            RedirectUriMatcher.FindAcceptingUris("http://localhost:51234/callback", allowedUris, strict: true)
                .Should().BeEquivalentTo(["http://localhost:0/", "http://localhost:0/callback"]);
        }

        [Fact]
        public void Decide_ShouldAccept_AnyLoopbackPath_ForAStrictClient()
        {
            var decision = RedirectUriMatcher.Decide("http://localhost:51234/oauth2callback", ["http://localhost:0/"], strict: true);

            decision.Should().Be(new RedirectUriDecision(true, WouldFailStrict));
        }
    }
}
