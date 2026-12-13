using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameDataCollection.Controllers
{
    /// <summary>
    /// The site's front door (aliyagaming.com/). Visitors see the login page first;
    /// anyone already logged in goes straight to where login would have sent them.
    /// This attribute route wins over the default conventional route for "/".
    /// </summary>
    public class HomeController : Controller
    {
        [HttpGet("/")]
        [AllowAnonymous]
        public IActionResult Index()
        {
            if (User.Identity?.IsAuthenticated == true)
                return User.IsInRole("Admin") ? Redirect("/Admin/Index") : Redirect("/Chat/Index");

            return Redirect("/Account/Login");
        }
    }
}
