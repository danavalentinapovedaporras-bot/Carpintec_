using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CARPINTEC_App.Filters
{
    /// <summary>
    /// Filtro global para páginas privadas:
    /// 1. Deshabilita el almacenamiento en caché del navegador (Cache-Control: no-store) para evitar acceder al retroceder tras cerrar sesión.
    /// 2. Garantiza que exista una sesión activa (IdUsuario) además del JWT; si la sesión fue destruida, limpia cookies y redirige a Login.
    /// </summary>
    public class NoCacheAndSessionFilter : IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var endpoint = context.HttpContext.GetEndpoint();
            bool hasAllowAnonymous = endpoint?.Metadata.GetMetadata<IAllowAnonymous>() != null;
            bool hasAuthorize = endpoint?.Metadata.GetMetadata<IAuthorizeData>() != null;

            // Aplicar cabeceras estrictas anti-caché en toda vista/acción protegida
            if (hasAuthorize && !hasAllowAnonymous)
            {
                var headers = context.HttpContext.Response.Headers;
                headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
                headers["Pragma"] = "no-cache";
                headers["Expires"] = "-1";

                int? idUsuario = context.HttpContext.Session.GetInt32("IdUsuario");
                bool estaAutenticado = context.HttpContext.User?.Identity?.IsAuthenticated == true;

                if (!estaAutenticado || !idUsuario.HasValue || idUsuario.Value <= 0)
                {
                    context.HttpContext.Session.Clear();
                    context.HttpContext.Response.Cookies.Delete("tokenJwt", new CookieOptions
                    {
                        Path = "/",
                        HttpOnly = true,
                        Secure = false,
                        SameSite = SameSiteMode.Strict
                    });
                    context.HttpContext.Response.Cookies.Delete(".AspNetCore.Session", new CookieOptions { Path = "/" });

                    bool esAjax = context.HttpContext.Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
                                  context.HttpContext.Request.Headers.Accept.ToString().Contains("application/json");

                    if (esAjax)
                    {
                        context.Result = new UnauthorizedObjectResult(new
                        {
                            success = false,
                            mensaje = "Tu sesión ha finalizado. Por favor inicia sesión nuevamente."
                        });
                    }
                    else
                    {
                        context.Result = new RedirectToActionResult("Index", "Login", null);
                    }
                    return;
                }
            }

            await next();
        }
    }
}
