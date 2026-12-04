using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Threading.Tasks;
using HCore.Identity;
using HCore.Identity.Attributes;
using HCore.Identity.Database.SqlServer;
using HCore.Identity.Database.SqlServer.Models.Impl;
using HCore.Identity.Internal;
using HCore.Identity.Providers;
using HCore.Identity.Providers.Impl;
using HCore.Identity.Requirements;
using HCore.Identity.Security;
using HCore.Identity.Services;
using HCore.Identity.Services.Impl;
using HCore.Identity.Stores;
using HCore.Tenants;
using HCore.Translations.Providers;
using HCore.Web.Exceptions;
using HCore.Web.Helpers;
using IdentityModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using reCAPTCHA.AspNetCore;
using Sustainsys.Saml2;
using Sustainsys.Saml2.AspNetCore2;
using Sustainsys.Saml2.Metadata;
using Sustainsys.Saml2.Saml2P;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;
using static OpenIddict.Server.OpenIddictServerHandlers.Protection;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class IdentityServiceCollectionExtensions
    {
        private const string TriggerAcrValuesGetParameterKey = "AcrTrigger";

        public static IServiceCollection AddCoreIdentity<TStartup>(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddSingleton<SecurityHeadersAttribute>();

            services.AddSingleton<IStringLocalizerProvider, MessagesStringLocalizerProviderImpl>();

            var migrationsAssembly = typeof(TStartup).GetTypeInfo().Assembly.GetName().Name;

            bool useIdentity = configuration.GetValue<bool>("Identity:UseIdentity");
            bool useTenants = configuration.GetValue<bool>("Identity:UseTenants");

            TenantsBuilder tenantsBuilder = null;

            if (useTenants)
            {
                tenantsBuilder = services.AddTenants<TStartup>(configuration);
            }

            if (useIdentity)
            {
                ConfigureSqlServer<TStartup>(services, configuration);
                ConfigureDataProtection(services, configuration);

                ConfigureAspNetIdentity(services, tenantsBuilder, configuration);

                ConfigureIdentityServer(services, tenantsBuilder, migrationsAssembly, configuration);
            }

            bool useJwt = configuration.GetValue<bool>("Identity:UseJwt");

            if (useJwt)
            {
                // will also configure external authentication services

                ConfigureJwtAuthentication(services, tenantsBuilder, configuration);
            }
            else
            {
                ConfigureExternalAuthenticationServices(services, tenantsBuilder, configuration);
            }

            // see https://github.com/IdentityServer/IdentityServer4.Samples/blob/release/Quickstarts/Combined_AspNetIdentity_and_EntityFrameworkStorage/src/IdentityServerWithAspIdAndEF/Startup.cs#L84

            services.Configure<IISOptions>(iis =>
            {
                iis.AuthenticationDisplayName = "Windows";
                iis.AutomaticAuthentication = false;
            });

            if (useIdentity)
            {
                services.AddSingleton<IEmailSender, HCore.Identity.EmailSender.Impl.EmailSenderImpl>();

                services.AddSingleton<HCore.Identity.Providers.IConfigurationProvider, ConfigurationProviderImpl>();

                services.AddScoped<IAccessTokenProvider, AccessTokenProviderImpl>();
                services.AddScoped<IIdentityServices, IdentityServicesImpl>();                

                services.AddScoped<INonRandomPasswordHasher, NonRandomPasswordHasherImpl>();
            }

            if (useIdentity || useJwt)
            {
                services.AddScoped<IAuthServices, AuthServicesImpl>();
            }

            bool useRecaptcha = configuration.GetValue<bool>("Identity:UseRecaptcha");

            if (useRecaptcha)
            {
                services.Configure<RecaptchaSettings>(configuration.GetSection("Identity:Recaptcha"));

                services.AddTransient<IRecaptchaService, RecaptchaService>();
            }

            return services;
        }

        private static void ConfigureSqlServer<TStartup>(IServiceCollection services, IConfiguration configuration)
        {
            services.AddSqlDatabase<TStartup, SqlServerIdentityDbContext>("Identity", configuration);

            // lightweight one for default UI implementations
            services.AddSqlDatabase<TStartup, IdentityDbContext>("Identity", configuration);
        }

        private static void ConfigureDataProtection(IServiceCollection services, IConfiguration configuration)
        {
            string applicationName = configuration[$"Identity:Application:Name"];
            if (string.IsNullOrEmpty(applicationName))
                throw new Exception("Identity application name is empty");

            services.AddDataProtection()
                .PersistKeysToSqlDatabase()
                .SetApplicationName(applicationName);
        }

        private static void ConfigureJwtAuthentication(IServiceCollection services, TenantsBuilder tenantsBuilder, IConfiguration configuration)
        {
            var authenticationBuilder = services.AddAuthentication();
            
            JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();

            string[] requiredScopesSplit = null;

            string requiredScopes = configuration["Identity:Jwt:RequiredScopes"];
            if (!string.IsNullOrEmpty(requiredScopes))
            {
                requiredScopesSplit = requiredScopes.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

                if (requiredScopesSplit.Length == 0)
                    requiredScopesSplit = null;
            }

            if (tenantsBuilder == null)
            {
                string defaultClientAuthority = configuration[$"Identity:DefaultClient:Authority"];
                if (string.IsNullOrEmpty(defaultClientAuthority))
                    throw new Exception("Identity default client authority string is empty");

                string defaultClientAudience = configuration[$"Identity:DefaultClient:Audience"];
                if (string.IsNullOrEmpty(defaultClientAudience))
                    throw new Exception("Identity default client audience string is empty");

                authenticationBuilder.AddJwtBearer(IdentityCoreConstants.JwtScheme, jwt =>
                {                       
                    jwt.RequireHttpsMetadata = true;

                    jwt.Authority = defaultClientAuthority;
                    jwt.Audience = defaultClientAudience;

                    jwt.TokenValidationParameters = new TokenValidationParameters()
                    {
                        ClockSkew = TimeSpan.FromMinutes(5),                           
                        RequireSignedTokens = true,
                        RequireExpirationTime = true,
                        ValidateLifetime = true,
                        // audience validation will be done via scope, as recommended in 
                        // https://github.com/IdentityServer/IdentityServer4/issues/127
                        ValidateAudience = false,
                        ValidateIssuer = true,
                        ValidIssuer = defaultClientAuthority
                    };
                });

                services.AddAuthorization(options =>
                {
                    options.AddPolicy(IdentityCoreConstants.JwtPolicy, policy =>
                    {
                        policy.AuthenticationSchemes.Add(IdentityCoreConstants.JwtScheme);
                        
                        if (requiredScopesSplit != null)
                        {
                            policy.RequireAssertion(handler =>
                            {
                                return CheckScopes(handler.User, requiredScopesSplit);
                            });
                        }

                        policy.RequireAuthenticatedUser();
                    });
                });
            } else
            {
                authenticationBuilder.AddJwtBearer(IdentityCoreConstants.JwtScheme, jwt =>
                {
                    jwt.RequireHttpsMetadata = true;                                                
                });

                tenantsBuilder.WithPerTenantOptions<JwtBearerOptions>((jwt, tenantInfo, name) =>
                {
                    jwt.Authority = tenantInfo.DeveloperAuthority;
                    jwt.Audience = tenantInfo.DeveloperAudience;

                    var tokenValidationParameters = new TokenValidationParameters()
                    {
                        ClockSkew = TimeSpan.FromMinutes(5),
                        RequireSignedTokens = true,
                        RequireExpirationTime = true,
                        ValidateLifetime = true,
                        // audience validation will be done via scope, as recommended in 
                        // https://github.com/IdentityServer/IdentityServer4/issues/127
                        ValidateAudience = false,
                        ValidateIssuer = true,
                        ValidIssuer = tenantInfo.DeveloperAuthority
                    };

                    var developerCertificate = tenantInfo.GetDeveloperCertificate();

                    if (developerCertificate != null)
                    {
                        // if we cannot resolve it from some discovery endpoint

                        tokenValidationParameters.IssuerSigningKey = new X509SecurityKey(developerCertificate);
                    }

                    jwt.TokenValidationParameters = tokenValidationParameters;
                });

                ConfigureExternalAuthenticationServices(authenticationBuilder, tenantsBuilder, configuration);

                services.AddAuthorization(options =>
                {
                    options.AddPolicy(IdentityCoreConstants.JwtPolicy, policy =>
                    {
                        policy.AuthenticationSchemes.Add(IdentityCoreConstants.JwtScheme);

                        policy.Requirements.Add(new ClientDeveloperUuidRequirement());

                        if (requiredScopesSplit != null)
                        {
                            policy.RequireAssertion(handler =>
                            {
                                return CheckScopes(handler.User, requiredScopesSplit);
                            });
                        }

                        policy.RequireAuthenticatedUser();
                    });
                });

                services.AddSingleton<IAuthorizationHandler, ClientDeveloperUuidRequirementHandler>();                    
            }             
        }

        private static void ConfigureExternalAuthenticationServices(IServiceCollection services, TenantsBuilder tenantsBuilder, IConfiguration configuration)
        {
            var authenticationBuilder = services.AddAuthentication();

            if (tenantsBuilder != null)
            {
                ConfigureExternalAuthenticationServices(authenticationBuilder, tenantsBuilder, configuration);
            }
        }

        private static void ConfigureExternalAuthenticationServices(AuthenticationBuilder authenticationBuilder, TenantsBuilder tenantsBuilder, IConfiguration configuration)
        {
            if (tenantsBuilder != null)
            {
                authenticationBuilder.AddOpenIdConnect(IdentityCoreConstants.ExternalOidcScheme, openIdConnect =>
                {
                    // will be configured dynamically

                    openIdConnect.ClientId = "N/A";
                    openIdConnect.Authority = "https://nowhere.nowhere";
                });

                tenantsBuilder.WithPerTenantOptions<OpenIdConnectOptions>((openIdConnect, tenantInfo, name) =>
                {
                    if (string.Equals(tenantInfo.ExternalAuthenticationMethod, TenantConstants.ExternalAuthenticationMethodOidc))
                    {
                        var oidcClientId = tenantInfo.OidcClientId;
                        var oidcUsePkce = tenantInfo.OidcUsePkce;
                        var oidcClientSecret = tenantInfo.OidcClientSecret;
                        var oidcEndpointUrl = tenantInfo.OidcEndpointUrl;
                        var oidcScopes = tenantInfo.OidcScopes;
                        var oidcAcrValues = tenantInfo.OidcAcrValues;
                        var oidcAcrValuesAppendix = tenantInfo.OidcAcrValuesAppendix;
                        var oidcTriggerAcrValuesAppendixByUrlParameter = tenantInfo.OidcTriggerAcrValuesAppendixByUrlParameter;
                        var oidcQueryUserInfoEndpoint = tenantInfo.OidcQueryUserInfoEndpoint;
                        var oidcAdditionalParameters = tenantInfo.OidcAdditionalParameters;
                        var oidcUseStateRedirect = tenantInfo.OidcUseStateRedirect;
                        var oidcStateRedirectNoProfile = tenantInfo.OidcStateRedirectNoProfile;
                        var oidcOverridePostLogoutRedirectUrl = tenantInfo.OidcOverridePostLogoutRedirectUrl;

                        openIdConnect.SignInScheme = IdentityConstants.ExternalScheme;
                        openIdConnect.SignOutScheme = IdentityConstants.ExternalScheme;

                        openIdConnect.Authority = oidcEndpointUrl;

                        openIdConnect.ClientId = oidcClientId;

                        // .net 9 first posts the login parameters to the idp server to server (pushed authorization requests) when the idp offers it,
                        // keep the .net 8 flow with all parameters in the browser redirect, an idp client not enabled for it would refuse the login

                        openIdConnect.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;

                        if (!oidcUsePkce)
                        {
                            openIdConnect.UsePkce = false;

                            openIdConnect.ClientSecret = oidcClientSecret;
                        }
                        else
                        {
                            openIdConnect.UsePkce = true;
                        }

                        if (oidcUsePkce)
                        {
                            if (oidcQueryUserInfoEndpoint)
                            {
                                openIdConnect.ResponseType = OpenIdConnectResponseType.Code;

                                // nonce is required for hybrid and implicit flows
                                // we use non of those, so we do not have to enforce it

                                openIdConnect.ProtocolValidator.RequireNonce = false;
                            }
                            else
                            {
                                // we have to get ID token from token endpoint

                                openIdConnect.ResponseType = OpenIdConnectResponseType.CodeIdToken;
                            }
                        }
                        else
                        {
                            if (oidcQueryUserInfoEndpoint)
                            {
                                openIdConnect.ResponseType = OpenIdConnectResponseType.Code;

                                // nonce is required for hybrid and implicit flows
                                // we use non of those, so we do not have to enforce it

                                openIdConnect.ProtocolValidator.RequireNonce = false;
                            }
                            else
                            {
                                // we have to get ID token from token endpoint

                                openIdConnect.ResponseType = OpenIdConnectResponseType.CodeIdToken;
                            }
                        }

                        openIdConnect.SaveTokens = true;

                        openIdConnect.Events = new OpenIdConnectEvents();

                        if (!string.IsNullOrEmpty(oidcAcrValues) || (oidcAdditionalParameters != null && oidcAdditionalParameters.Any()))
                        {
                            openIdConnect.Events.OnRedirectToIdentityProvider = (context) =>
                            {
                                if (!string.IsNullOrEmpty(oidcAcrValues))
                                {
                                    context.ProtocolMessage.SetParameter("acr_values", AdjustAcrValues(oidcAcrValues, oidcAcrValuesAppendix, oidcTriggerAcrValuesAppendixByUrlParameter, context.Request));
                                }

                                if (oidcAdditionalParameters != null && oidcAdditionalParameters.Any())
                                {
                                    foreach (var oidcAdditionalParameterKeyValuePair in oidcAdditionalParameters)
                                    {
                                        context.ProtocolMessage.SetParameter(oidcAdditionalParameterKeyValuePair.Key, oidcAdditionalParameterKeyValuePair.Value);
                                    }
                                }

                                return Task.CompletedTask;
                            };
                        }

                        openIdConnect.Events.OnRedirectToIdentityProviderForSignOut = context =>
                        {
                            if (!string.IsNullOrEmpty(oidcOverridePostLogoutRedirectUrl))
                            {
                                context.ProtocolMessage.PostLogoutRedirectUri = oidcOverridePostLogoutRedirectUrl;
                            }

                            if (context.HttpContext.Items.ContainsKey(IdentityCoreConstants.HttpContextItemsIdTokenHint))
                            {
                                context.ProtocolMessage.IdTokenHint = (string)context.HttpContext.Items[IdentityCoreConstants.HttpContextItemsIdTokenHint];
                            }

                            return Task.CompletedTask;
                        };

                        if (oidcQueryUserInfoEndpoint)
                        {
                            // make sure we get user group membership information

                            openIdConnect.GetClaimsFromUserInfoEndpoint = true;
                        }

                        var scopes = new HashSet<string>();

                        scopes.Add("openid");

                        if (!oidcUseStateRedirect || !oidcStateRedirectNoProfile)
                        {
                            scopes.Add("profile");
                        }

                        if (oidcScopes != null)
                        {
                            foreach (var oidcScope in oidcScopes)
                            {
                                scopes.Add(oidcScope);
                            }
                        }
                        else
                        {
                            scopes.Add("email");
                            scopes.Add("phone");
                        }

                        openIdConnect.Scope.Clear();

                        foreach (var scope in scopes)
                        {
                            openIdConnect.Scope.Add(scope);
                        }

                        openIdConnect.Events.OnTokenValidated = (context) =>
                        {
                            var issuer = context.SecurityToken?.Issuer;

                            var identity = context.Principal.Identity as ClaimsIdentity;

                            if (string.IsNullOrEmpty(issuer))
                            {
                                Console.WriteLine($"Didnt find issuer. Original message: {JsonConvert.SerializeObject(context.SecurityToken)}");

                                return Task.CompletedTask;
                            }

                            if (identity != null && !string.IsNullOrEmpty(issuer))
                            {
                                Claim issuerClaim;

                                while ((issuerClaim = identity.Claims.FirstOrDefault(claim => string.Equals(claim.Type, "issuer"))) != null)
                                {
                                    identity.RemoveClaim(issuerClaim);
                                }

                                identity.AddClaim(new Claim("issuer", issuer));
                            }

                            return Task.CompletedTask;
                        };
                    }
                });

                authenticationBuilder.AddSaml2(IdentityCoreConstants.ExternalSamlScheme, saml =>
                {
                    // will be configured dynamically
                });

                CryptoConfig.AddAlgorithm(typeof(RSAPKCS1SHA1SignatureDescription), SignedXml.XmlDsigRSASHA1Url);

                tenantsBuilder.WithPerTenantOptions<Saml2Options>((saml, tenantInfo, name) =>
                {
                    if (string.Equals(tenantInfo.ExternalAuthenticationMethod, TenantConstants.ExternalAuthenticationMethodSaml))
                    {
                        var samlEntityId = tenantInfo.SamlEntityId;

                        saml.SPOptions.EntityId = new EntityId(samlEntityId);
                        
                        saml.SPOptions.ReturnUrl = new Uri($"{tenantInfo.WebUrl}Account/Login?ReturnUrl=%2F&handler=ExternalCallback");

                        if (tenantInfo.SamlAllowWeakSigningAlgorithm)
                        {
                            // OK this is less secure, but sometimes we're having trouble
                            // e.g. with SSO Circle that still uses SHA1

                            saml.SPOptions.MinIncomingSigningAlgorithm = SignedXml.XmlDsigRSASHA1Url;
                        }

                        var samlCertificate = tenantInfo.GetSamlCertificate();

                        if (samlCertificate != null)
                        {
                            saml.SPOptions.ServiceCertificates.Add(new ServiceCertificate()
                            {
                                Certificate = samlCertificate,
                                Use = CertificateUse.Signing
                            });
                        }

                        var samlPeerEntityId = tenantInfo.SamlPeerEntityId;

                        var samlPeerIdpMetadataLocation = tenantInfo.SamlPeerIdpMetadataLocation;

                        if (!string.IsNullOrEmpty(samlPeerIdpMetadataLocation))
                        {
                            // the provider has configuration data available online

                            saml.IdentityProviders.Add(
                                new IdentityProvider(new EntityId(samlPeerEntityId), saml.SPOptions)
                                {
                                    MetadataLocation = samlPeerIdpMetadataLocation,
                                    LoadMetadata = true,
                                    AllowUnsolicitedAuthnResponse = true
                                }
                            );
                        }
                        else
                        {
                            // we need to get the configuration data from our DB
                            var samlPeerIdpMetadata = tenantInfo.SamlPeerIdpMetadata;

                            var metadata = Saml2MetadataLoader.LoadIdp(samlPeerIdpMetadata, saml.SPOptions.Compatibility.UnpackEntitiesDescriptorInIdentityProviderMetadata);

                            var identityProvider = new IdentityProvider(new EntityId(samlPeerEntityId), saml.SPOptions)
                            {
                                AllowUnsolicitedAuthnResponse = true
                            };

                            identityProvider.ReadMetadata(metadata);

                            saml.IdentityProviders.Add(identityProvider);
                        }

                        saml.SignInScheme = IdentityConstants.ExternalScheme;
                        saml.SignOutScheme = IdentityConstants.ExternalScheme;

                        saml.Notifications.AcsCommandResultCreated = (commandResult, response) =>
                        {
                            if (response.Status == Saml2StatusCode.Success)
                            {
                                var identity = commandResult.Principal.Identity as ClaimsIdentity;

                                if (identity != null)
                                {
                                    Claim issuerClaim;

                                    while ((issuerClaim = identity.Claims.FirstOrDefault(claim => string.Equals(claim.Type, "issuer"))) != null) {
                                        identity.RemoveClaim(issuerClaim);
                                    }

                                    identity.AddClaim(new Claim("issuer", response.Issuer.Id));
                                }
                            }
                        };
                    }
                });
            }
        }

        private static string AdjustAcrValues(string oidcAcrValues, string oidcAcrValuesAppendix, bool oidcTriggerAcrValuesAppendixByUrlParameter, HttpRequest request)
        {
            if (string.IsNullOrEmpty(oidcAcrValuesAppendix))
                return oidcAcrValues;

            if (oidcTriggerAcrValuesAppendixByUrlParameter)
            {
                if (!request.Query.ContainsKey(TriggerAcrValuesGetParameterKey))
                    return oidcAcrValues;
            }

            return $"{oidcAcrValues}{oidcAcrValuesAppendix}";
        }

        private static bool CheckScopes(ClaimsPrincipal user, string[] requiredScopes)
        {
            foreach (var requiredScope in requiredScopes)
            {
                if (user.FindFirst(claim => claim.Type == JwtClaimTypes.Scope && claim.Value == requiredScope) == null)
                    return false;
            }

            return true;
        }

        private static void ConfigureAspNetIdentity(IServiceCollection services, TenantsBuilder tenantsBuilder, IConfiguration configuration)
        {
            // now, on second priority, comes the identity which we tweaked

            bool requireEmailConfirmed = configuration.GetValue<bool>("Identity:FeatureSet:RequireEmailConfirmed");

            var identityBuilder = services.AddIdentity<UserModel, IdentityRole>(options =>
            {
                options.SignIn.RequireConfirmedEmail = requireEmailConfirmed;
            });

            IdentityModelEventSource.ShowPII = true;
            
            identityBuilder.AddEntityFrameworkStores<SqlServerIdentityDbContext>();

            identityBuilder.Services.AddSingleton<ISecurityStampCacheProvider, SecurityStampCacheProviderImpl>();

            var userStoreDescriptor = new ServiceDescriptor(typeof(IUserStore<UserModel>), typeof(CacheableUserStore), ServiceLifetime.Transient);
            identityBuilder.Services.Replace(userStoreDescriptor);

            var securityStampValidatorDescriptor = new ServiceDescriptor(typeof(ISecurityStampValidator), typeof(CacheableSecurityStampValidator), ServiceLifetime.Scoped);
            identityBuilder.Services.Replace(securityStampValidatorDescriptor);

            identityBuilder.AddDefaultTokenProviders();

            if (tenantsBuilder == null)
            {
                string authCookieDomain = configuration[$"Identity:AuthCookie:Domain"];
                if (string.IsNullOrEmpty(authCookieDomain))
                    throw new Exception("Identity auth cookie domain is empty");

                services.ConfigureApplicationCookie(options =>
                {
                    options.Cookie.Domain = authCookieDomain;
                    options.Cookie.Name = "HCore.Identity.session";
                    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SameSite = SameSiteMode.Lax;
                });
            } else
            {
                tenantsBuilder.WithPerTenantOptions<CookieAuthenticationOptions>((options, tenantInfo, name) =>
                {
                    if (tenantInfo.DeveloperUuid == 11 || tenantInfo.DeveloperUuid == 12)
                    {
                        // no scoped cookies for developers that have dedicated domain

                        options.Cookie.Domain = tenantInfo.DeveloperAuthCookieDomain;
                        options.Cookie.Name = $"{tenantInfo.DeveloperUuid}.HCore.Identity.session";
                    }
                    else
                    {
                        // scoped cookie for developers with shared domain

                        options.Cookie.Name = $"{tenantInfo.DeveloperUuid}.{tenantInfo.TenantUuid}.HCore.Identity.Session";
                    }

                    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SameSite = SameSiteMode.Lax;
                });
            }

            services.Configure<IdentityOptions>(options =>
            {
                options.User.RequireUniqueEmail = true;

                // add ':' for our external user names
                options.User.AllowedUserNameCharacters = IdentityServicesImpl.AllowedUserNameCharacters;

                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Password.RequireUppercase = true;
                options.Password.RequiredLength = 10;
            });
        }

        private static void ConfigureIdentityServer(IServiceCollection services, TenantsBuilder tenantsBuilder, string migrationsAssembly, IConfiguration configuration)
        {
            var openIddictBuilder = services.AddOpenIddict()
                .AddCore(options =>
                {
                    options
                        .UseEntityFrameworkCore()
                        .UseDbContext<SqlServerIdentityDbContext>();
                })
                .AddServer(options =>
                {
                    // solution from here https://stackoverflow.com/questions/72204254/scopes-output-in-token

                    options.AddEventHandler<GenerateTokenContext>(handler =>
                    {
                        handler.UseSingletonHandler<ScopesAsArrayHandler>();

                        // make sure this is executed before weird stuff is done with the scopes

                        handler.SetOrder(int.MinValue);
                    });

                    options.AddEventHandler<GenerateTokenContext>(handler =>
                    {
                        handler.UseSingletonHandler<AccessTokenIssuerHandler>();

                        handler.SetOrder(GenerateIdentityModelToken.Descriptor.Order - 1);
                    });

                    options.AddEventHandler<HandleConfigurationRequestContext>(handler =>
                    {
                        handler.UseSingletonHandler<ClientRegistrationMetadataHandler>();

                        // runs after OpenIddict has attached the token endpoint and the client authentication methods
                        handler.SetOrder(OpenIddict.Server.OpenIddictServerHandlers.Discovery.AttachAdditionalMetadata.Descriptor.Order + 1_000);
                    });

                    options.AddEventHandler<ProcessSignInContext>(handler =>
                    {
                        handler.UseSingletonHandler<DynamicClientLastUsedHandler>();
                    });
                });

            var openIddictApplicationManagerDescriptor = new ServiceDescriptor(typeof(OpenIddict.Core.OpenIddictApplicationManager<>), typeof(HCore.Identity.Internal.OpenIddictApplicationManager<>), ServiceLifetime.Scoped);
            services.Replace(openIddictApplicationManagerDescriptor);

            // see http://amilspage.com/signing-certificates-idsv4/

            var signingCertificate = GetSigningKeyCertificate(configuration);

            openIddictBuilder.AddServer(options =>
            {
                /*if (tenantsBuilder != null)
                {
                    string defaultClientAuthority = configuration[$"Identity:DefaultClient:Authority"];
                    if (string.IsNullOrEmpty(defaultClientAuthority))
                        throw new Exception("Identity default client authority string is empty");

                    options.SetIssuer(defaultClientAuthority);
                }*/

                options.SetJsonWebKeySetEndpointUris(".well-known/openid-configuration/jwks");
                options.SetAuthorizationEndpointUris("connect/authorize");
                options.SetTokenEndpointUris("connect/token");
                options.SetUserInfoEndpointUris("connect/userinfo");
                // options.SetEndSessionEndpointUris("connect/endsession");
                // options.SetIntrospectionEndpointUris("connect/introspect");

                options.AllowAuthorizationCodeFlow();
                options.AllowClientCredentialsFlow();
                options.AllowRefreshTokenFlow();
                // options.AllowImplicitFlow();
                // options.AllowPasswordFlow();
                // options.AllowHybridFlow();

                options.SetIdentityTokenLifetime(TimeSpan.FromMinutes(5));
                options.SetAccessTokenLifetime(TimeSpan.FromHours(1));
                options.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(5));
                // sliding expiration is enabled by default
                options.SetRefreshTokenLifetime(TimeSpan.FromDays(15));

                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough();

                var apiResources = new List<string>();

                configuration.GetSection("Identity:ApiResources")?.Bind(apiResources);

                options.RegisterScopes([Scopes.OpenId, Scopes.Profile, Scopes.Email, Scopes.Phone, Scopes.OfflineAccess]);

                if (apiResources != null && apiResources.Any())
                {
                    var apiResourcesArray = apiResources.ToArray();

                    options.RegisterScopes(apiResourcesArray);
                }

                options.RegisterClaims([Claims.GivenName, Claims.FamilyName, Claims.Name, Claims.EmailVerified, Claims.Email, Claims.PhoneNumber, Claims.PhoneNumberVerified]);

                options.AddSigningCertificate(signingCertificate);
                options.AddEncryptionCertificate(signingCertificate);

                options.DisableAccessTokenEncryption();

                options.DisableTokenStorage();

                options.DisableResourceValidation();

                options.IgnoreResourcePermissions();

                options.AddEventHandler<ProcessErrorContext>(builder =>
                {
                    builder.UseInlineHandler(context =>
                    {
                        if (context != null && context.Error != null)
                        {
                            var requestPath = context.RequestUri?.AbsolutePath;

                            if (string.Equals(requestPath, "/connect/authorize"))
                            {
                                throw new RequestFailedApiException(context.Error, context.ErrorDescription);
                            }
                        }

                        return default;
                    });
                });
            });

            // identityServerBuilder.AddRedirectUriValidator<WildcardRedirectUriValidatorImpl>();

            services.AddSingleton<IOpenIddictContextProvider, OpenIddictContextProviderImpl>();

            services.AddScoped<IDynamicClientRegistrationProvider, DynamicClientRegistrationProviderImpl>();
            services.AddScoped<IRedirectUriCheckRecorder, RedirectUriCheckRecorderImpl>();
        }

        private static X509Certificate2 GetSigningKeyCertificate(IConfiguration configuration)
        {
            string signingKeyPassword = configuration["Identity:SigningKey:Password"];
            if (string.IsNullOrEmpty(signingKeyPassword))
                throw new Exception("Identity signing password not found");

            string pfx = configuration["Identity:SigningKey:PFX"];
            if (string.IsNullOrEmpty(pfx))
                throw new Exception("Identity signing PFX not found");

            var pfxBytes = Convert.FromBase64String(pfx);

            return CertificateHelpers.LoadCertificate(pfxBytes, signingKeyPassword, X509KeyStorageFlags.EphemeralKeySet);
        }
    }    
}
