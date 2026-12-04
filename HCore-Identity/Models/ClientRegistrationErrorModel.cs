using Newtonsoft.Json;

namespace HCore.Identity.Models
{
    public class ClientRegistrationErrorModel
    {
        public const string InvalidRedirectUri = "invalid_redirect_uri";
        public const string InvalidClientMetadata = "invalid_client_metadata";

        public ClientRegistrationErrorModel(string error, string errorDescription)
        {
            Error = error;
            ErrorDescription = errorDescription;
        }

        [JsonProperty("error")]
        public string Error { get; }

        [JsonProperty("error_description")]
        public string ErrorDescription { get; }
    }
}
