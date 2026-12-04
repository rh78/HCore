using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HCore.Identity.Internal
{
    internal enum RedirectUriMatch
    {
        None,

        /// <summary>
        /// Matched only as a plain text prefix: the request extends the host or carries a user info, so it may point to another host.
        /// </summary>
        LegacyPrefix,

        /// <summary>
        /// Matched with a path or a port after the stored URI.
        /// </summary>
        Boundary,

        Exact
    }

    internal readonly record struct RedirectUriDecision(bool Accepted, string Outcome);

    /// <summary>
    /// Matches a requested redirect URI against the stored ones. A stored URI may contain WILDCARD, which matches letters,
    /// digits and dashes, and port 0, which matches any port.
    /// </summary>
    internal static class RedirectUriMatcher
    {
        /// <summary>
        /// Matches none of the stored URIs. Recorded so that a legitimate URI can be added to the client.
        /// </summary>
        internal const string NotAllowedOutcome = "not_allowed";

        /// <summary>
        /// Refused although the previous prefix matching accepted it: an attack, or a client this matching breaks.
        /// </summary>
        internal const string RejectedOutcome = "rejected";

        internal const string WouldFailStrictOutcome = "would_fail_strict";

        private const string WildcardPlaceholder = "WILDCARD";
        private const string WildcardPattern = @"[a-zA-Z0-9\-]*";
        private const string AnyPortPlaceholder = ":0/";
        private const string AnyPortPattern = ":[0-9]{1,5}/";

        // after a stored URI that does not end with a slash only a path, a port or the end may follow, never more of a host
        private const string BoundaryPattern = "(?=$|[/:])";

        private static readonly string[] LoopbackHosts = ["localhost", "127.0.0.1", "[::1]"];

        /// <summary>
        /// A strict client needs an exact match, except on loopback, where a code can only reach the user's own machine.
        /// The outcome names every refused URI and every accepted one that a strict check would refuse, and is null otherwise.
        /// </summary>
        internal static RedirectUriDecision Decide(string requestedUri, IEnumerable<string> allowedUris, bool strict)
        {
            var uri = new Uri(requestedUri);

            var match = Match(uri, allowedUris);

            var requiresExactMatch = strict && !IsLoopback(uri);

            var accepted = requiresExactMatch ? match == RedirectUriMatch.Exact : match >= RedirectUriMatch.Boundary;

            if (!accepted)
            {
                return new RedirectUriDecision(false, match == RedirectUriMatch.None ? NotAllowedOutcome : RejectedOutcome);
            }

            return new RedirectUriDecision(true, match == RedirectUriMatch.Exact ? null : WouldFailStrictOutcome);
        }

        /// <summary>
        /// The stored URIs that each accept the requested one on their own, with their wildcards and ports kept.
        /// </summary>
        internal static IReadOnlyList<string> FindAcceptingUris(string requestedUri, IEnumerable<string> allowedUris, bool strict)
        {
            return allowedUris
                .Where(allowedUri => Decide(requestedUri, [allowedUri], strict).Accepted)
                .ToList();
        }

        internal static RedirectUriMatch Match(Uri uri, IEnumerable<string> allowedUris)
        {
            var requestedUri = uri.GetLeftPart(UriPartial.Path);
            var hasUserInfo = !string.IsNullOrEmpty(uri.UserInfo);

            // an exact match is a match of the whole URI, so a query or a fragment rules it out
            var mayMatchExactly = string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

            return allowedUris
                .Select(allowedUri => MatchOne(requestedUri, allowedUri, hasUserInfo, mayMatchExactly))
                .DefaultIfEmpty(RedirectUriMatch.None)
                .Max();
        }

        private static RedirectUriMatch MatchOne(string requestedUri, string allowedUri, bool hasUserInfo, bool mayMatchExactly)
        {
            if (string.IsNullOrEmpty(allowedUri))
            {
                return RedirectUriMatch.None;
            }

            var pattern = "^" + ToPattern(allowedUri);

            if (!IsMatch(requestedUri, pattern))
            {
                return RedirectUriMatch.None;
            }

            if (hasUserInfo ||
                (!allowedUri.EndsWith('/') && !IsMatch(requestedUri, pattern + BoundaryPattern)))
            {
                return RedirectUriMatch.LegacyPrefix;
            }

            // a stored URI without a path stands for its root path
            var exactPattern = pattern + (HasPath(allowedUri) ? "$" : "/?$");

            // Uri has already lowercased scheme and host, so only the path case can differ here
            return mayMatchExactly && Regex.IsMatch(requestedUri, exactPattern) ? RedirectUriMatch.Exact : RedirectUriMatch.Boundary;
        }

        private static string ToPattern(string allowedUri)
        {
            return Regex.Escape(allowedUri)
                .Replace(WildcardPlaceholder, WildcardPattern)
                .Replace(AnyPortPlaceholder, AnyPortPattern);
        }

        private static bool IsMatch(string requestedUri, string pattern)
        {
            return Regex.IsMatch(requestedUri, pattern, RegexOptions.IgnoreCase);
        }

        private static bool HasPath(string allowedUri)
        {
            var schemeSeparatorIndex = allowedUri.IndexOf("://", StringComparison.Ordinal);

            var authorityStartIndex = schemeSeparatorIndex < 0 ? 0 : schemeSeparatorIndex + 3;

            return allowedUri.IndexOf('/', authorityStartIndex) >= 0;
        }

        private static bool IsLoopback(Uri uri)
        {
            return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                LoopbackHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);
        }
    }
}
