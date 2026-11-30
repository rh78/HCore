using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using HCore.Amqp.Messenger;
using HCore.Web.Json;
using HCore.Web.Middleware;
using HCore.Web.Providers;
using HCore.Web.Providers.Impl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;

namespace HCore.Web.Startup
{
    public abstract class Startup
    {
        private bool _useHttps;
        private int _port;

        public static bool IsShuttingDown = false;

        private IServiceProvider _serviceProvider;

        public Startup(IConfiguration configuration, IWebHostEnvironment hostingEnvironment)
        {
            Configuration = configuration;
            HostingEnvironment = hostingEnvironment;

            UseSpa = Configuration.GetValue<bool>("WebServer:UseSpa");
        }

        public IConfiguration Configuration { get; }
        public IWebHostEnvironment HostingEnvironment { get; set; }

        public bool UseSpa { get; private set; }

        protected virtual void ConfigureCoreServices(IServiceCollection services)
        {

        }

        protected virtual void ConfigureCore(IApplicationBuilder app)
        {

        }

        protected virtual void ConfigureCoreIdentity(IApplicationBuilder app)
        {

        }

        protected virtual void ConfigureCoreRoutes(IEndpointRouteBuilder routes)
        {

        }

        public void ConfigureServices(IServiceCollection services)
        {
            ConfigureLogging(services);
            ConfigureHttpContextAccessor(services);
            ConfigureLocalization(services);
            ConfigureUrlHelper(services);
            ConfigureWebServer(services);
            ConfigureStaticFiles(services);
            ConfigureCookiePolicy(services);
            ConfigureMvc(services);

            ConfigureGenericServices(services);

            ConfigureCoreServices(services);            
        }

        private void ConfigureLogging(IServiceCollection services)
        {
            bool useSegment = Configuration.GetValue<bool>("WebServer:UseSegment");

            if (useSegment)
            {
                services.AddSegment(Configuration);
            }
        }

        protected virtual void ConfigureHttpContextAccessor(IServiceCollection services)
        {
            services.AddHttpContextAccessor();
        }

        protected virtual void ConfigureLocalization(IServiceCollection services)
        {
            var englishCultureInfo = CultureInfo.GetCultureInfo("en");

            CultureInfo[] supportedCultures = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
                .Where(cultureInfo => !string.IsNullOrEmpty(cultureInfo.Name))
                .ToArray();

            services.Configure<RequestLocalizationOptions>(options =>
            {
                options.DefaultRequestCulture = new RequestCulture(englishCultureInfo);

                options.SupportedCultures = supportedCultures;
                options.SupportedUICultures = supportedCultures;
            });

            services.AddLocalization(options =>
            {
                options.ResourcesPath = "Resources";
            });

            services.AddCoreTranslations();
        }

        protected virtual void ConfigureUrlHelper(IServiceCollection services)
        {
            services.AddScoped(serviceProvider =>
            {
                var httpContext = serviceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext;

                var routeData = httpContext.GetRouteData();

                var endpoint = httpContext.GetEndpoint();

                // MVC and Razor Pages endpoints carry their action descriptor, which ActionContextAccessor used to hand out

                var actionDescriptor = endpoint?.Metadata.GetMetadata<ActionDescriptor>() ?? new ActionDescriptor();

                var actionContext = new ActionContext(httpContext, routeData, actionDescriptor);

                var urlHelperFactory = serviceProvider.GetRequiredService<IUrlHelperFactory>();

                return urlHelperFactory.GetUrlHelper(actionContext);
            });
        }

        protected virtual void ConfigureWebServer(IServiceCollection services)
        {
            bool useWeb = Configuration.GetValue<bool>("UseWeb");

            if (useWeb)
            {
                // configure cookie policies

                services.Configure<CookiePolicyOptions>(options =>
                {
                    // This lambda determines whether user consent for non-essential cookies is needed for a given request.

                    options.CheckConsentNeeded = context => true;
                    options.MinimumSameSitePolicy = Microsoft.AspNetCore.Http.SameSiteMode.None;
                });
            }

            _useHttps = Configuration.GetValue<bool>("WebServer:UseHttps");
            _port = Configuration.GetValue<int>("WebServer:WebPort");

            if (_useHttps)
            {
                services.AddAntiforgery(options =>
                {
                    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax;
                    options.SuppressXFrameOptionsHeader = true;
                });

                services.AddHsts(options =>
                {
                    options.Preload = true;
                    options.IncludeSubDomains = true;
                    options.MaxAge = TimeSpan.FromDays(180);
                });

                var redirectHttpToHttpsTargetWebPort = Configuration.GetValue<int?>("WebServer:RedirectHttpToHttpsTargetWebPort");

                if (redirectHttpToHttpsTargetWebPort.HasValue)
                {
                    services.AddHttpsRedirection(options =>
                    {
                        options.RedirectStatusCode = StatusCodes.Status307TemporaryRedirect;
                        options.HttpsPort = redirectHttpToHttpsTargetWebPort.Value;
                    });
                }
            }

            services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
            });
        }

        protected virtual void ConfigureStaticFiles(IServiceCollection services)
        {
            if (UseSpa)
            {
                services.AddSingleton<IHtmlIncludesDetectorProvider, HtmlIncludesTemplateDetectorProviderImpl>();

                bool staticFiles = Configuration.GetValue<bool>("Spa:StaticFiles");

                if (staticFiles)
                {
                    services.AddSpaStaticFiles(configuration =>
                    {
                        configuration.RootPath = Configuration.GetValue<string>("Spa:RootPath");
                    });
                }
            }            
        }

        private void ConfigureCookiePolicy(IServiceCollection services)
        {
            services.ConfigureNonBreakingSameSiteCookies();
        }

        protected virtual void ConfigureMvc(IServiceCollection services)
        {
            services.AddControllersWithViews()
                .AddNewtonsoftJson(options =>
                {
                    options.SerializerSettings.NullValueHandling = Newtonsoft.Json.NullValueHandling.Include;
                    options.SerializerSettings.ContractResolver = IgnoreOutboundNullValuesContractResolver.Instance;
                });

            services.AddRazorPages()
                .AddNewtonsoftJson(options =>
                {
                    options.SerializerSettings.NullValueHandling = Newtonsoft.Json.NullValueHandling.Include;
                    options.SerializerSettings.ContractResolver = IgnoreOutboundNullValuesContractResolver.Instance;
                });
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            _serviceProvider = app.ApplicationServices;

            ConfigureOpenRequestCounting(app, env);

            ConfigureExceptionHandling(app, env);

            ConfigureCore(app);

            ConfigureLogging(app, env);
            ConfigureLocalization(app, env);
            ConfigureHttps(app, env);
            ConfigureResponseCompression(app, env);
            ConfigureStaticFiles(app, env);
            ConfigureCsp(app, env);
            ConfigureRequestLocalization(app, env);                

            ConfigureMvc(app, env);

            if (UseSpa)
            {
                // Enforce creating the detector, as it will load all files initially, so errors will be visible right
                // at the startup.
                app.ApplicationServices.GetService<IHtmlIncludesDetectorProvider>();
            }

            var applicationLifecycle = app.ApplicationServices.GetRequiredService<IHostApplicationLifetime>();

            applicationLifecycle.ApplicationStopping.Register(OnShutdown);
            applicationLifecycle.ApplicationStopped.Register(OnShutdownCompleted);
        }

        protected virtual void ConfigureLogging(IApplicationBuilder app, IWebHostEnvironment env)
        {
            bool useSegment = Configuration.GetValue<bool>("WebServer:UseSegment");

            if (useSegment)
            {
                app.UseSegment();
            }
        }

        protected virtual void ConfigureLocalization(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseCoreTranslations();
        }

        public virtual void ConfigureHttps(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (_useHttps)
            {
                if (!env.IsDevelopment())
                    app.UseHsts();

                var useCustomHttpsRedirection = Configuration.GetValue<bool>("WebServer:UseCustomHttpsRedirection");

                if (!useCustomHttpsRedirection)
                {
                    app.UseHttpsRedirection();
                }
            }
        }

        protected virtual void ConfigureResponseCompression(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseResponseCompression();
        }

        protected virtual void ConfigureStaticFiles(IApplicationBuilder app, IWebHostEnvironment env)
        {
            var provider = new FileExtensionContentTypeProvider();

            provider.Mappings[".yaml"] = "application/x-yaml";

            var staticFileOptions = new StaticFileOptions
            {
                OnPrepareResponse = PrepareStaticFileResponse,
                ContentTypeProvider = provider
            };
            
            app.UseStaticFiles(staticFileOptions);

            if (UseSpa)
            {
                bool staticFiles = Configuration.GetValue<bool>("Spa:StaticFiles");

                if (staticFiles)
                {
                    app.UseSpaStaticFiles(staticFileOptions);
                }
            }
        }

        protected virtual void PrepareStaticFileResponse(StaticFileResponseContext context)
        {
            var cacheControlHeaderValue = new CacheControlHeaderValue()
            {
                Public = true,
                MaxAge = TimeSpan.FromDays(365)
            };

            context.Context.Response.GetTypedHeaders().CacheControl = cacheControlHeaderValue;
        }

        protected virtual void ConfigureCsp(IApplicationBuilder app, IWebHostEnvironment env)
        {
            bool useCsp = Configuration.GetValue<bool>("WebServer:UseCsp");

            if (useCsp)
            {
                app.UseMiddleware<CspHandlingMiddleware>();
            }
        }

        protected virtual void ConfigureRequestLocalization(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseRequestLocalization();
        }

        protected virtual void ConfigureOpenRequestCounting(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseMiddleware<OpenRequestsMiddleware>();
        }

        protected virtual void ConfigureExceptionHandling(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseMiddleware<UnhandledExceptionHandlingMiddleware>();
        }

        protected virtual void ConfigureMvc(IApplicationBuilder app, IWebHostEnvironment env)
        {
            app.UseRouting();
            app.UseCookiePolicy();

            ConfigureCoreIdentity(app);

            app.UseAuthentication();
            app.UseAuthorization();

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
                endpoints.MapRazorPages();

                ConfigureCoreRoutes(endpoints);
            });            
        }

        protected virtual void ConfigureGenericServices(IServiceCollection services)
        {
            services.AddScoped<IUrlProvider, UrlProviderImpl>();
            services.AddScoped<INonHttpContextUrlProvider, NonHttpContextUrlProviderImpl>();
            services.AddScoped<INowProvider, NowProviderImpl>();
            services.AddSingleton<IDownloadProcessingProxyUrlProvider, DownloadProcessingProxyUrlProviderImpl>();

            if (UseSpa)
            {
                services.AddScoped((serviceProvider) =>
                {
                    var detector = serviceProvider.GetRequiredService<IHtmlIncludesDetectorProvider>();
                    var contextAccessor = serviceProvider.GetRequiredService<IHttpContextAccessor>();
                    return detector.HtmlIncludesProviderForRequest(contextAccessor?.HttpContext);
                });
            }
        }

        private void OnShutdown()
        {
            Console.WriteLine("Preparing shutdown...");

            // make sure we block shutdown processes

            var task = Task.Run(() => OnShutdownInternalAsync());

            // now block shutdown as long as possible

#pragma warning disable VSTHRD002 // Avoid problematic synchronous waits
            task.Wait();
#pragma warning restore VSTHRD002 // Avoid problematic synchronous waits

            Console.WriteLine("Shutdown preparation completed successfully");
        }

        private async Task OnShutdownInternalAsync()
        {
            try
            {
                // set health check shutting down flag
                // from this point on this VM will get out of LB rotation, thus receive no new HTTP connections

                Console.WriteLine("Erroring health check service...");

                IsShuttingDown = true;

                Console.WriteLine("Health check service errored successfully, machine will be out of LB rotation in max. 30 secs");

                // make sure AMQP does not start to process new things anymore

                Console.WriteLine("Shutting down receivers, and waiting for LB rotation end (60 secs)...");

                IAMQPMessenger amqpMessenger = null;

                var preShutdownTasks = new List<Task>();

                if (_serviceProvider != null)
                {
                    amqpMessenger = _serviceProvider.GetService<IAMQPMessenger>();
                }

                if (amqpMessenger != null)
                { 
                    var shutdownReceiverTask = amqpMessenger.ShutdownReceiversAsync();
                    preShutdownTasks.Add(shutdownReceiverTask);
                }

                // make sure LB recognizes that we are shutting down

                var waitForLbTask = Task.Delay(60000);

                preShutdownTasks.Add(waitForLbTask);

                // we wait at least 60 secs here

                await Task.WhenAll(preShutdownTasks);

                Console.WriteLine("Receivers shut down successfully, machine is now out of LB rotation");
            }
            catch (Exception)
            {
                // ignore all shutdown faults
            }
        }

        private void OnShutdownCompleted()
        {
            Console.WriteLine("Completing shutdown...");

            // make sure we block shutdown processes

            var task = Task.Run(() => OnShutdownCompletedInternalAsync());

            // now block shutdown as long as possible

#pragma warning disable VSTHRD002 // Avoid problematic synchronous waits
            task.Wait();
#pragma warning restore VSTHRD002 // Avoid problematic synchronous waits

            Console.WriteLine("Shutdown completed successfully");
        }

        private async Task OnShutdownCompletedInternalAsync()
        {
            try
            {
                IAMQPMessenger amqpMessenger = null;

                if (_serviceProvider != null)
                {
                    amqpMessenger = _serviceProvider.GetService<IAMQPMessenger>();
                }

                // now wait until all requests are processed

                Console.WriteLine("Waiting until all AMQP tasks are being completed, and no open requests are left...");

                var waitForTaskCompletionTasks = new List<Task>();

                if (amqpMessenger != null)
                {
                    var waitForTaskCompletionTask = amqpMessenger.WaitForTaskCompletionAsync();
                    waitForTaskCompletionTasks.Add(waitForTaskCompletionTask);
                }

                var waitForOpenRequestsTask = WaitForOpenRequestsAsync();
                waitForTaskCompletionTasks.Add(waitForOpenRequestsTask);

                if (waitForTaskCompletionTasks.Any())
                {
                    await Task.WhenAll(waitForTaskCompletionTasks);
                }

                Console.WriteLine("AMQP tasks are completed successfully, no open requests are left");

                // now finalize

                Console.WriteLine("Shutting down AMQP senders...");

                var shutdownTasks = new List<Task>();

                if (amqpMessenger != null)
                {
                    var shutdownTask = amqpMessenger.ShutdownAsync();
                    shutdownTasks.Add(shutdownTask);
                }

                if (shutdownTasks.Any())
                {
                    await Task.WhenAll(shutdownTasks);
                }

                Console.WriteLine("AMQP senders shut down successfully");
            }
            catch (Exception)
            {
                // ignore all shutdown faults
            }
        }

        private async Task WaitForOpenRequestsAsync()
        {
            var count = 0;

            // wait for a maximum of 60 secs to finally shut down

            while (OpenRequestsMiddleware.OpenRequests > 0 && count < 60)
            {
                Console.WriteLine($"Still {OpenRequestsMiddleware.OpenRequests} requests open");

                await Task.Delay(1000).ConfigureAwait(false);

                count++;
            }
        }
    }
}
