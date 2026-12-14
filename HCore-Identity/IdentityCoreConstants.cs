namespace HCore.Identity
{
    public class IdentityCoreConstants
    {
        public const string OidcScheme = "oidc";
        public const string JwtScheme = "jwt";

        public const string ExternalOidcScheme = "oidc.external";
        public const string ExternalSamlScheme = "saml.external";

        public const string JwtPolicy = "JwtPolicy";

        public const string McpClientId = "smintio-mcp";

        public const string ClientRegistrationEndpointName = "register";

        public const string DynamicClientIdPrefix = "dcr-";

        /// <summary>
        /// The callbacks of the MCP clients the MCP client application is seeded with. Port 0 matches any port and WILDCARD
        /// any run of letters, digits and dashes. Only a new environment gets this list, so change existing ones in the database.
        /// </summary>
        public static readonly string[] McpClientRedirectUris =
        [
            "https://claude.ai/api/mcp/auth_callback",
            "https://claude.com/api/mcp/auth_callback",

            "https://chatgpt.com/connector_platform_oauth_redirect",
            "https://chatgpt.com/connector/oauth/WILDCARD",

            "https://www.cursor.com/agents/mcp/oauth/callback",
            "cursor://anysphere.cursor-mcp/oauth/callback",

            "https://vscode.dev/redirect",
            "https://insiders.vscode.dev/redirect",
            "http://127.0.0.1:33418",

            "https://app.usepylon.com/api/integrations/custom-mcp/oauth/callback",
            "https://callback.eu.usepylon.com/mcp/oauth-callback",

            "http://localhost:0/",
            "http://127.0.0.1:0/",
            "http://localhost:0/callback",
            "http://127.0.0.1:0/callback",
            "http://localhost:0/oauth/callback",
            "http://127.0.0.1:0/oauth/callback",
            "http://localhost:0/oauth/callback/debug",
            "http://127.0.0.1:0/oauth/callback/debug",
            "http://127.0.0.1:0/mcp/oauth/callback",

            "http://127.0.0.1/",
            "http://127.0.0.1/callback",
            "http://localhost/callback",
            "http://127.0.0.1/mcp/oauth/callback"
        ];

        public const string DeveloperUuidClaim = "developer_uuid";
        public const string DeveloperUuidClientClaim = "client_developer_uuid";
        
        public const string TenantUuidClaim = "tenant_uuid";
        public const string TenantUuidClientClaim = "client_tenant_uuid";

        public const string DeveloperAdminClaim = "developer_admin";
        public const string DeveloperAdminClientClaim = "client_developer_admin";

        public const string OemAdminClaim = "oem_admin";
        public const string OemAdminClientClaim = "client_oem_admin";

        public const string AnonymousUserClaim = "anonymous_user";
        public const string AnonymousUserClientClaim = "client_anonymous_user";

        public const string IdentityChangeTasksAddressSuffix = "IdentityChangeTasks";

        public const string ActionNotify = "notify";

        public const int AccessTokenValidityInSeconds = 3600;

        public const string UuidSeparator = ":";

        public const string HttpContextItemsIdTokenHint = "SmintIo:IdTokenHint";

        public const string AllowIFrameUrlContextKey = "SmintIo:AllowIFrameUrl";

        public const string ClaimsSettings = "claims";
    }
}
