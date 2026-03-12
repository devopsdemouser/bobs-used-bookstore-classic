using Microsoft.AspNetCore.Owin;

using Microsoft.AspNetCore.Builder;

namespace Bookstore.Web
{
    public class Startup
    {
        public void Configuration(IApplicationBuilder app)
        {
            // LoggingSetup.ConfigureLogging(); // Removed – not implemented in this project

            // ConfigurationSetup.ConfigureConfiguration();

            // DependencyInjectionSetup.ConfigureDependencyInjection(app);

            // AuthenticationConfig.ConfigureAuthentication(app);
        }
    }
}
