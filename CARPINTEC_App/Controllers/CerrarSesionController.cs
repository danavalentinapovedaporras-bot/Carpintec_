using CARPINTEC_App.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;

namespace CARPINTEC_App.Controllers
{
    [Authorize]
    public class CerrarSesionController : Controller
    {
        private readonly SecurityGuardService _securityGuard;

        public CerrarSesionController(SecurityGuardService securityGuard)
        {
            _securityGuard = securityGuard;
        }

        // GET: CerrarSesion
        [HttpGet]
        public IActionResult Index()
        {
            string rol = (HttpContext.Session.GetString("Rol") ?? "").Trim().ToLower();
            ViewBag.DashboardUrl = rol switch
            {
                "administrador" => "/Dashboard",
                "empleado" => "/DashboardEmpleado",
                "cliente" => "/DashboardCliente",
                _ => "/Login"
            };
            return View();
        }

        // POST: CerrarSesion/Confirmar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Confirmar()
        {
            try
            {
                string? rawToken = Request.Cookies["tokenJwt"];
                if (!string.IsNullOrWhiteSpace(rawToken))
                {
                    var handler = new JwtSecurityTokenHandler();
                    if (handler.CanReadToken(rawToken))
                    {
                        var jwt = handler.ReadJwtToken(rawToken);
                        string? jti = jwt.Claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.Jti)?.Value;
                        DateTimeOffset exp = jwt.ValidTo != DateTime.MinValue
                            ? new DateTimeOffset(DateTime.SpecifyKind(jwt.ValidTo, DateTimeKind.Utc))
                            : DateTimeOffset.UtcNow.AddHours(2);
                        _securityGuard.RevokeToken(jti, exp);
                    }
                }
            }
            catch
            {
                // Ignorar error de lectura si el token ya expiró
            }

            HttpContext.Session.Clear();
            Response.Cookies.Delete("tokenJwt", new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                Secure = false,
                SameSite = SameSiteMode.Strict
            });
            Response.Cookies.Delete(".AspNetCore.Session", new CookieOptions { Path = "/" });

            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            Response.Headers["Pragma"] = "no-cache";
            Response.Headers["Expires"] = "-1";

            TempData["Success"] = "Has cerrado sesión correctamente.";
            return RedirectToAction("Index", "Login");
        }
    }
}
