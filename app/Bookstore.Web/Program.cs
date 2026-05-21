using Amazon.Rekognition;
using Amazon.S3;
using Amazon.SimpleSystemsManagement;
using Amazon.SimpleSystemsManagement.Model;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using Bookstore.Common;
using Bookstore.Data;
using Bookstore.Data.FileServices;
using Bookstore.Data.ImageResizeService;
using Bookstore.Data.ImageValidationServices;
using Bookstore.Data.Repositories;
using Bookstore.Domain;
using Bookstore.Domain.Addresses;
using Bookstore.Domain.Books;
using Bookstore.Domain.Carts;
using Bookstore.Domain.Customers;
using Bookstore.Domain.Offers;
using Bookstore.Domain.Orders;
using Bookstore.Domain.ReferenceData;
using Bookstore.Web.Helpers;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Web;
using System;
using System.IO;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Bookstore.Web
{
    public class Program
    {
        public static void Main(string[] args)
        {
            // -----------------------------------------------------------------------
            // Logging Setup (migrated from App_Start/LoggingSetup.cs)
            // -----------------------------------------------------------------------
            var nlogConfig = new LoggingConfiguration();
            NLog.Targets.Target loggingTarget;

            var loggingService = System.Environment.GetEnvironmentVariable("Services__LoggingService")
                ?? "local";

            if (loggingService == "aws")
            {
                loggingTarget = new FileTarget("awsfile") { FileName = $"logs/{Constants.AppName}.log" };
            }
            else
            {
                loggingTarget = new DebuggerTarget("debugger");
            }

            nlogConfig.AddTarget(loggingTarget);
            nlogConfig.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Info, loggingTarget));
            LogManager.Configuration = nlogConfig;

            // -----------------------------------------------------------------------
            // Builder setup
            // -----------------------------------------------------------------------
            var builder = WebApplication.CreateBuilder(args);

            // Integrate NLog into ASP.NET Core logging pipeline
            // (replaces OWIN LoggingSetup.ConfigureLogging())
            builder.Logging.ClearProviders();
            builder.Host.UseNLog();

            // -----------------------------------------------------------------------
            // Configuration Setup (migrated from App_Start/ConfigurationSetup.cs)
            // AWS SSM Parameter Store loading when running in AWS mode
            // -----------------------------------------------------------------------
            var configuration = builder.Configuration;

            if (configuration["Services:Database"] == "aws")
            {
                try
                {
                    using var ssmClient = new AmazonSimpleSystemsManagementClient();
                    var rootPath = "/" + Constants.AppName;
                    var request = new GetParameterRequest
                    {
                        Name = $"{rootPath}/Database/ConnectionStrings/BookstoreDatabaseConnection"
                    };
                    var response = ssmClient.GetParameterAsync(request).GetAwaiter().GetResult();
                    // Override the connection string from SSM
                    builder.Configuration["ConnectionStrings:BookstoreDatabaseConnection"] =
                        response.Parameter.Value;
                }
                catch (Exception ex)
                {
                    LogManager.GetCurrentClassLogger().Error(ex,
                        "Failed to load database connection string from AWS SSM Parameter Store.");
                }
            }

            if (configuration["Services:Authentication"] == "aws")
            {
                try
                {
                    using var ssmClient = new AmazonSimpleSystemsManagementClient();
                    var rootPath = "/" + Constants.AppName;
                    var request = new GetParametersByPathRequest
                    {
                        Path = $"{rootPath}/Authentication/",
                        Recursive = true
                    };
                    var response = ssmClient.GetParametersByPathAsync(request).GetAwaiter().GetResult();
                    foreach (var parameter in response.Parameters)
                    {
                        // Map /AppName/Authentication/Cognito/ClientId  ->  Authentication:Cognito:ClientId
                        var key = parameter.Name
                            .Replace($"/{Constants.AppName}/", string.Empty)
                            .Replace("/", ":");
                        builder.Configuration[key] = parameter.Value;
                    }
                }
                catch (Exception ex)
                {
                    LogManager.GetCurrentClassLogger().Error(ex,
                        "Failed to load authentication settings from AWS SSM Parameter Store.");
                }
            }

            if (configuration["Services:FileService"] == "aws")
            {
                try
                {
                    using var ssmClient = new AmazonSimpleSystemsManagementClient();
                    var rootPath = "/" + Constants.AppName;
                    var request = new GetParametersByPathRequest
                    {
                        Path = $"{rootPath}/Files/",
                        Recursive = true
                    };
                    var response = ssmClient.GetParametersByPathAsync(request).GetAwaiter().GetResult();
                    foreach (var parameter in response.Parameters)
                    {
                        var key = parameter.Name
                            .Replace($"/{Constants.AppName}/", string.Empty)
                            .Replace("/", ":");
                        builder.Configuration[key] = parameter.Value;
                    }
                }
                catch (Exception ex)
                {
                    LogManager.GetCurrentClassLogger().Error(ex,
                        "Failed to load file service settings from AWS SSM Parameter Store.");
                }
            }

            // -----------------------------------------------------------------------
            // Use Autofac as the DI container
            // (replaces Autofac.Integration.Mvc DependencyResolver.SetResolver)
            // -----------------------------------------------------------------------
            builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());

            // -----------------------------------------------------------------------
            // Service Registrations
            // -----------------------------------------------------------------------

            // MVC with Views (replaces System.Web.Mvc)
            // Global filter: HandleError is replaced by built-in exception handling.
            // Global filter: Authorize is applied via [Authorize] on controllers / area base.
            builder.Services.AddControllersWithViews(options =>
            {
                // Replaces FilterConfig.RegisterGlobalFilters: add global Authorize filter
                options.Filters.Add(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute));
            });

            // Areas support
            builder.Services.AddMvc().AddRazorOptions(options =>
            {
                options.AreaViewLocationFormats.Add("/Areas/{2}/Views/{1}/{0}.cshtml");
                options.AreaViewLocationFormats.Add("/Areas/{2}/Views/Shared/{0}.cshtml");
            });

            // Authentication (migrated from App_Start/AuthenticationSetup.cs)
            if (configuration["Services:Authentication"] == "aws")
            {
                // Cognito / OpenIdConnect authentication
                builder.Services
                    .AddAuthentication(options =>
                    {
                        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                        options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                    })
                    .AddCookie()
                    .AddOpenIdConnect(options =>
                    {
                        options.ClientId = configuration["Authentication:Cognito:LocalClientId"];
                        options.MetadataAddress = configuration["Authentication:Cognito:MetadataAddress"];
                        options.ResponseType = "code";
                        options.UsePkce = true;
                        options.Scope.Add("openid");
                        options.Scope.Add("profile");
                        options.SaveTokens = true;
                        options.UseTokenLifetime = false;
                        options.TokenValidationParameters = new TokenValidationParameters
                        {
                            NameClaimType = "cognito:username",
                            RoleClaimType = "cognito:groups"
                        };
                        options.Events = new OpenIdConnectEvents
                        {
                            OnRedirectToIdentityProvider = ctx =>
                            {
                                var request = ctx.HttpContext.Request;
                                ctx.ProtocolMessage.RedirectUri =
                                    $"{request.Scheme}://{request.Host}/signin-oidc";
                                return Task.CompletedTask;
                            },
                            OnAuthorizationCodeReceived = ctx =>
                            {
                                var request = ctx.HttpContext.Request;
                                ctx.TokenEndpointRequest!.RedirectUri =
                                    $"{request.Scheme}://{request.Host}/signin-oidc";
                                return Task.CompletedTask;
                            },
                            OnTokenValidated = async ctx =>
                            {
                                var service = ctx.HttpContext.RequestServices
                                    .GetRequiredService<ICustomerService>();

                                var identity = (ClaimsIdentity)ctx.Principal!.Identity!;

                                var dto = new CreateOrUpdateCustomerDto(
                                    identity.FindFirst(ClaimTypes.NameIdentifier)?.Value
                                        ?? identity.FindFirst("sub")?.Value
                                        ?? string.Empty,
                                    identity.Name ?? string.Empty,
                                    identity.FindFirst(c => c.Type.Contains("givenname"))?.Value ?? string.Empty,
                                    identity.FindFirst(c => c.Type.Contains("surname"))?.Value ?? string.Empty);

                                await service.CreateOrUpdateCustomerAsync(dto);
                            }
                        };
                    });
            }
            else
            {
                // Local authentication — cookie-only (middleware registered in pipeline below)
                builder.Services
                    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                    .AddCookie(options =>
                    {
                        options.LoginPath = "/Authentication/Login";
                        options.ExpireTimeSpan = TimeSpan.FromDays(1);
                    });
            }

            // IHttpContextAccessor — needed by helpers / local auth middleware
            builder.Services.AddHttpContextAccessor();

            // -----------------------------------------------------------------------
            // Autofac Container Registrations
            // (migrated from App_Start/DependencyInjectionSetup.cs)
            // -----------------------------------------------------------------------
            builder.Host.ConfigureContainer<ContainerBuilder>(containerBuilder =>
            {
                // Domain services
                containerBuilder.RegisterType<BookService>().As<IBookService>();
                containerBuilder.RegisterType<OrderService>().As<IOrderService>();
                containerBuilder.RegisterType<ReferenceDataService>().As<IReferenceDataService>();
                containerBuilder.RegisterType<OfferService>().As<IOfferService>();
                containerBuilder.RegisterType<CustomerService>().As<ICustomerService>();
                containerBuilder.RegisterType<AddressService>().As<IAddressService>();
                containerBuilder.RegisterType<ShoppingCartService>().As<IShoppingCartService>();
                containerBuilder.RegisterType<ImageResizeService>().As<IImageResizeService>();

                // DbContext — scoped per HTTP request
                var connectionString = configuration.GetConnectionString("BookstoreDatabaseConnection");
                containerBuilder.RegisterType<ApplicationDbContext>()
                    .WithParameter("connectionString", connectionString)
                    .InstancePerLifetimeScope();

                // Repositories
                containerBuilder.RegisterType<CustomerRepository>().As<ICustomerRepository>();
                containerBuilder.RegisterType<AddressRepository>().As<IAddressRepository>();
                containerBuilder.RegisterType<BookRepository>().As<IBookRepository>();
                containerBuilder.RegisterType<OfferRepository>().As<IOfferRepository>();
                containerBuilder.RegisterType<ShoppingCartRepository>().As<IShoppingCartRepository>();
                containerBuilder.RegisterType<OrderRepository>().As<IOrderRepository>();
                containerBuilder.RegisterType<ReferenceDataRepository>().As<IReferenceDataRepository>();

                // Generic paginated list
                containerBuilder.RegisterGeneric(typeof(PaginatedList<>))
                    .As(typeof(IPaginatedList<>))
                    .InstancePerLifetimeScope();

                // File service (local vs. AWS S3)
                if (configuration["Services:FileService"] == "aws")
                {
                    containerBuilder.RegisterType<AmazonS3Client>().As<AmazonS3Client>();
                    containerBuilder.RegisterType<S3FileService>().As<IFileService>();
                }
                else
                {
                    // In ASP.NET Core, static content lives under wwwroot
                    var webRootPath = Path.Combine(
                        AppContext.BaseDirectory, "wwwroot", "Content");
                    containerBuilder.RegisterInstance(new LocalFileService(webRootPath))
                        .As<IFileService>();
                }

                // Image validation service (local vs. AWS Rekognition)
                if (configuration["Services:ImageValidationService"] == "aws")
                {
                    containerBuilder.RegisterType<AmazonRekognitionClient>().As<AmazonRekognitionClient>();
                    containerBuilder.RegisterType<RekognitionImageValidationService>()
                        .As<IImageValidationService>();
                }
                else
                {
                    containerBuilder.RegisterType<LocalImageValidationService>()
                        .As<IImageValidationService>();
                }

                // Local authentication middleware (only when not using Cognito)
                if (configuration["Services:Authentication"] != "aws")
                {
                    containerBuilder.RegisterType<LocalAuthenticationMiddleware>();
                }
            });

            // -----------------------------------------------------------------------
            // Build the application
            // -----------------------------------------------------------------------
            var app = builder.Build();

            // -----------------------------------------------------------------------
            // Middleware Pipeline
            // (replaces OWIN pipeline in Startup.cs + Global.asax Application_Error)
            // -----------------------------------------------------------------------

            // Exception / error handling
            if (app.Environment.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }
            else
            {
                // Replaces Global.asax Application_Error + FilterConfig HandleErrorAttribute
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();

            // Static files (replaces BundleConfig + Content/ & Scripts/ directories)
            // wwwroot/Content and wwwroot/Scripts are served automatically
            app.UseStaticFiles();

            app.UseRouting();

            // Authentication & Authorization middleware
            // (replaces OWIN CookieAuthentication + OpenIdConnect middleware)
            app.UseAuthentication();
            app.UseAuthorization();

            // -----------------------------------------------------------------------
            // Routing (migrated from App_Start/RouteConfig.cs)
            // Convention-based routing: {controller}/{action}/{id?}
            // Area routing for Admin area (replaces AdminAreaRegistration.RegisterArea)
            // -----------------------------------------------------------------------
            app.MapControllerRoute(
                name: "areas",
                pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}"
            );

            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}"
            );

            app.Run();
        }
    }
}
