using Microsoft.AspNetCore.Owin;

using Microsoft.AspNetCore.Builder;




namespace Bookstore.Web
{
    public class Startup
    {
        public void Configuration(IApplicationBuilder app)
        {
            app.UseAuthentication();
            app.UseAuthorization();
        }
    }
}
