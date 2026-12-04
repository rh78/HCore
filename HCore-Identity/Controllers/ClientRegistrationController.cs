using System.Threading;
using System.Threading.Tasks;
using HCore.Identity.Models;
using HCore.Identity.Providers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace HCore.Identity.Controllers
{
    /// <summary>
    /// Dynamic client registration (RFC 7591), which MCP clients such as Claude use to obtain a client ID per connection.
    /// </summary>
    [ApiController]
    public class ClientRegistrationController : Controller
    {
        private readonly IDynamicClientRegistrationProvider _dynamicClientRegistrationProvider;

        public ClientRegistrationController(IDynamicClientRegistrationProvider dynamicClientRegistrationProvider)
        {
            _dynamicClientRegistrationProvider = dynamicClientRegistrationProvider;
        }

        [HttpPost("/connect/" + IdentityCoreConstants.ClientRegistrationEndpointName)]
        [Consumes("application/json")]
        [Produces("application/json")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> RegisterAsync([FromBody] ClientRegistrationRequestModel request, CancellationToken cancellationToken = default)
        {
            if (!await _dynamicClientRegistrationProvider.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
            {
                return NotFound();
            }

            var result = await _dynamicClientRegistrationProvider.RegisterAsync(request, cancellationToken).ConfigureAwait(false);

            if (result.Error != null)
            {
                return BadRequest(result.Error);
            }

            return StatusCode(StatusCodes.Status201Created, result.Response);
        }
    }
}
