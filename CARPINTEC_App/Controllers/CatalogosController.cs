using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CARPINTEC_App.Controllers
{
    [Authorize]
    public class CatalogosController : Controller
    {
        public IActionResult Index()
        {
            return View();
        }
    }
}