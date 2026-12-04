using Newtonsoft.Json;

namespace HCore.Identity.Models
{
    public class ClientRegistrationResponseModel
    {
        [JsonProperty("client_id")]
        public string ClientId { get; set; }

        [JsonProperty("client_id_issued_at")]
        public long ClientIdIssuedAt { get; set; }

        [JsonProperty("client_name")]
        public string ClientName { get; set; }

        [JsonProperty("redirect_uris")]
        public string[] RedirectUris { get; set; }

        [JsonProperty("grant_types")]
        public string[] GrantTypes { get; set; }

        [JsonProperty("response_types")]
        public string[] ResponseTypes { get; set; }

        [JsonProperty("token_endpoint_auth_method")]
        public string TokenEndpointAuthMethod { get; set; }
    }
}
