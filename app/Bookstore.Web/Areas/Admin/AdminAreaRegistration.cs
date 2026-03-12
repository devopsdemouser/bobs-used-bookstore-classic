using Microsoft.AspNetCore.Mvc;


namespace Bookstore.Web.Areas.Admin
{
    public class AdminAreaRegistration
    {
        public static string AreaName
        {
            get
            {
                return "Admin";
            }
        }

// Route configuration should be moved to Program.cs using endpoint routing
    }
}
