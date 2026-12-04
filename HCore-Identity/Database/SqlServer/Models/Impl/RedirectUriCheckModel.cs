using System;
using System.ComponentModel.DataAnnotations;

namespace HCore.Identity.Database.SqlServer.Models.Impl
{
    /// <summary>
    /// A redirect URI check that the previous prefix matching would have decided differently, or that a strict exact
    /// match would refuse. Collected to find out whether every client can move to exact matching; only the latest
    /// checks of each client are kept.
    /// </summary>
    public class RedirectUriCheckModel
    {
        public const int MaxClientIdLength = 100;
        public const int MaxRedirectUriLength = 2000;
        public const int MaxKindLength = 20;
        public const int MaxOutcomeLength = 30;

        [Key]
        public long Id { get; set; }

        [StringLength(MaxClientIdLength)]
        public string ClientId { get; set; }

        [StringLength(MaxRedirectUriLength)]
        public string RedirectUri { get; set; }

        /// <summary>
        /// redirect or post_logout
        /// </summary>
        [StringLength(MaxKindLength)]
        public string Kind { get; set; }

        /// <summary>
        /// rejected or would_fail_strict
        /// </summary>
        [StringLength(MaxOutcomeLength)]
        public string Outcome { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
    }
}
