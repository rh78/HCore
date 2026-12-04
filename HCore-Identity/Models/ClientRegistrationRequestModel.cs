using Newtonsoft.Json;

namespace HCore.Identity.Models
{
    /// <summary>
    /// The client metadata of a dynamic client registration request (RFC 7591). Fields the server does not honour are not bound.
    /// </summary>
    public class ClientRegistrationRequestModel
    {
        [JsonProperty("redirect_uris")]
        public string[] RedirectUris { get; set; }

        [JsonProperty("client_name")]
        public string ClientName { get; set; }

        [JsonProperty("grant_types")]
        public string[] GrantTypes { get; set; }

        [JsonProperty("response_types")]
        public string[] ResponseTypes { get; set; }
    }
}
