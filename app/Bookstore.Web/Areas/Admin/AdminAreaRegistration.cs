using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;


namespace Bookstore.Web.Areas.Admin
{
    public static class AdminAreaRegistration
    {
        public static void RegisterArea(IApplicationBuilder app)
        {
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapAreaControllerRoute(
                    "Admin_default",
                    "Admin_default",
                    "{controller=Home}/{action=Index}/{id?}",
                    new[] { "Bookstore.Web.Areas.Admin.Controllers" });
            });
        }
    }
}
