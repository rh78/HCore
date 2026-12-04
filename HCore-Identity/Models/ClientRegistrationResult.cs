namespace HCore.Identity.Models
{
    /// <summary>
    /// Either the registered client or the reason it was refused.
    /// </summary>
    public class ClientRegistrationResult
    {
        private ClientRegistrationResult(ClientRegistrationResponseModel response, ClientRegistrationErrorModel error)
        {
            Response = response;
            Error = error;
        }

        public ClientRegistrationResponseModel Response { get; }

        public ClientRegistrationErrorModel Error { get; }

        public static ClientRegistrationResult Registered(ClientRegistrationResponseModel response) => new(response, null);

        public static ClientRegistrationResult Refused(string error, string errorDescription) => new(null, new ClientRegistrationErrorModel(error, errorDescription));
    }
}
