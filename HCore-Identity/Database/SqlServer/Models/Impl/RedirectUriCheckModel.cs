using System;
using System.ComponentModel.DataAnnotations;

namespace HCore.Identity.Database.SqlServer.Models.Impl
{
    /// <summary>
    /// A refused redirect URI, or an accepted one that a strict exact match would refuse. Collected to find the URIs a
    /// client still needs and whether every client can move to exact matching; only the latest checks of each client are kept.
    /// </summary>
    public class RedirectUriCheckModel
    {
        public const int MaxClientIdLength = 100;
        public const int MaxRedirectUriLength = 2000;
        public const int MaxKindLength = 20;
        public const int MaxOutcomeLength = 30;

        public const string RedirectKind = "redirect";
        public const string PostLogoutRedirectKind = "post_logout";
        public const string RegistrationKind = "registration";

        [Key]
        public long Id { get; set; }

        [StringLength(MaxClientIdLength)]
        public string ClientId { get; set; }

        [StringLength(MaxRedirectUriLength)]
        public string RedirectUri { get; set; }

        /// <summary>
        /// redirect, post_logout, or registration for a refused dynamic client registration
        /// </summary>
        [StringLength(MaxKindLength)]
        public string Kind { get; set; }

        /// <summary>
        /// not_allowed, rejected or would_fail_strict
        /// </summary>
        [StringLength(MaxOutcomeLength)]
        public string Outcome { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
    }
}
