using System.Threading;
using System.Threading.Tasks;

namespace HCore.Identity.Providers
{
    public interface IRedirectUriCheckRecorder
    {
        /// <summary>
        /// Never throws: a failed write is logged, so recording can never block a sign-in.
        /// </summary>
        Task RecordAsync(string clientId, string redirectUri, string kind, string outcome, CancellationToken cancellationToken = default);
    }
}
