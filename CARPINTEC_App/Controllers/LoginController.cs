using CARPINTEC_App.Data;
using CARPINTEC_App.Models;
using CARPINTEC_App.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;

namespace CARPINTEC_App.Controllers
{
    [AllowAnonymous]
    public class LoginController : Controller
    {
        private readonly CarpintecContext _context;
        private readonly TokenService _tokenService;
        private readonly SecurityGuardService _securityGuard;

        public LoginController(
            CarpintecContext context,
            TokenService tokenService,
            SecurityGuardService securityGuard)
        {
            _context = context;
            _tokenService = tokenService;
            _securityGuard = securityGuard;
        }

        // =========================
        // Mostrar Login
        // =========================
        [HttpGet]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Index()
        {
            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            Response.Headers["Pragma"] = "no-cache";
            Response.Headers["Expires"] = "-1";

            int? idUsuario = HttpContext.Session.GetInt32("IdUsuario");
            string? rol = HttpContext.Session.GetString("Rol");
            if (User.Identity?.IsAuthenticated == true && idUsuario.HasValue && idUsuario.Value > 0 && !string.IsNullOrWhiteSpace(rol))
            {
                return rol.Trim().ToLower() switch
                {
                    "cliente" => RedirectToAction("Index", "DashboardCliente"),
                    "administrador" => RedirectToAction("Index", "Dashboard"),
                    "empleado" => RedirectToAction("Index", "DashboardEmpleado"),
                    _ => View()
                };
            }

            return View();
        }

        // =========================
        // Cerrar sesión completo (destruye sesión, revoca JWT y limpia cookies)
        // =========================
        [AcceptVerbs("GET", "POST")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult CerrarSesion()
        {
            try
            {
                // 1. Revocar token JWT actual para que no pueda reutilizarse aunque quede en caché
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
                // Continuar destruyendo la sesión incluso si el token estaba corrupto
            }

            // 2. Destruir todas las variables de sesión
            HttpContext.Session.Clear();

            // 3. Eliminar cookie JWT y cookie de sesión con las mismas opciones/ruta
            var jwtCookieOptions = new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                Secure = false,
                SameSite = SameSiteMode.Strict
            };
            Response.Cookies.Delete("tokenJwt", jwtCookieOptions);
            Response.Cookies.Delete(".AspNetCore.Session", new CookieOptions { Path = "/" });

            // 4. Evitar almacenamiento en caché tras logout
            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            Response.Headers["Pragma"] = "no-cache";
            Response.Headers["Expires"] = "-1";

            TempData["Success"] = "Has cerrado sesión correctamente.";
            return RedirectToAction("Index", "Login");
        }

        // =========================
        // Iniciar sesión
        // =========================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Ingresar(
            string username,
            string password,
            string rol)
        {
            username = username?.Trim() ?? string.Empty;
            rol = rol?.Trim() ?? string.Empty;

            // =========================
            // Validar campos
            // =========================
            if (string.IsNullOrWhiteSpace(username) ||
                string.IsNullOrWhiteSpace(password) ||
                string.IsNullOrWhiteSpace(rol))
            {
                TempData["Error"] =
                    "Por favor complete todos los campos.";

                return RedirectToAction("Index");
            }

            try
            {
                string usernameLower = username.ToLower();

                // =========================
                // Buscar usuario (priorizar coincidencia exacta por correo)
                // =========================
                var usuario = await _context.Usuarios
                    .Where(u =>
                        (u.Correo != null && u.Correo.ToLower() == usernameLower)
                        ||
                        (u.Nombre != null && u.Nombre.ToLower() == usernameLower)
                    )
                    .OrderByDescending(u => u.Correo != null && u.Correo.ToLower() == usernameLower)
                    .FirstOrDefaultAsync();

                // =========================
                // Usuario inexistente
                // =========================
                if (usuario == null)
                {
                    TempData["Error"] =
                        "Usuario o contraseña incorrectos.";

                    return RedirectToAction("Index");
                }

                // =========================
                // Verificar estado
                // =========================
                if (!string.Equals(
                        usuario.Estado,
                        "Activo",
                        StringComparison.OrdinalIgnoreCase))
                {
                    TempData["Error"] =
                        $"El usuario se encuentra {usuario.Estado?.ToLower() ?? "inactivo"}.";

                    return RedirectToAction("Index");
                }

                // =========================
                // Verificar contraseña
                // =========================

                var hasher = new PasswordHasher<Usuario>();

                bool acceso = false;

                bool contraseñaYaHasheada =
                    !string.IsNullOrEmpty(usuario.Contraseña) &&
                    usuario.Contraseña.StartsWith("AQAAAA");

                if (contraseñaYaHasheada)
                {
                    // =========================
                    // Usuario con contraseña hash
                    // =========================

                    var resultado =
                        hasher.VerifyHashedPassword(
                            usuario,
                            usuario.Contraseña,
                            password
                        );

                    acceso =
                        resultado ==
                        PasswordVerificationResult.Success;
                }
                else
                {
                    // =========================
                    // Usuario antiguo
                    // =========================

                    acceso =
                        usuario.Contraseña == password;

                    // =========================
                    // Migrar contraseña
                    // =========================

                    if (acceso)
                    {
                        usuario.Contraseña =
                            hasher.HashPassword(
                                usuario,
                                password
                            );
                    }
                }

                // =====================================================
                // CONTRASEÑA INCORRECTA
                // =====================================================
                if (!acceso)
                {
                    // =================================================
                    // Comprobar el rol REAL del usuario
                    // =================================================

                    string rolRealUsuario =
                        (usuario.Rol ?? "").Trim();

                    // =================================================
                    // ADMINISTRADOR
                    // NO TIENE LÍMITE DE INTENTOS
                    // =================================================

                    if (rolRealUsuario.Equals(
                            "Administrador",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        TempData["Error"] =
                            "Usuario o contraseña incorrectos.";

                        return RedirectToAction("Index");
                    }

                    // =================================================
                    // CLIENTE Y EMPLEADO
                    // SÍ TIENEN LÍMITE DE 3 INTENTOS
                    // =================================================

                    if (rolRealUsuario.Equals(
                            "Cliente",
                            StringComparison.OrdinalIgnoreCase)
                        ||
                        rolRealUsuario.Equals(
                            "Empleado",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        usuario.IntentosFallidos++;

                        // =========================
                        // Llegó a 3 intentos
                        // =========================
                        if (usuario.IntentosFallidos >= 3)
                        {
                            usuario.Estado = "Bloqueado";

                            await _context.SaveChangesAsync();

                            TempData["Error"] =
                                "Has alcanzado el máximo de 3 intentos. Tu usuario ha sido bloqueado.";

                            return RedirectToAction("Index");
                        }

                        // =========================
                        // Guardar intento fallido
                        // =========================

                        await _context.SaveChangesAsync();

                        int intentosRestantes =
                            3 - usuario.IntentosFallidos;

                        TempData["Error"] =
                            $"Usuario o contraseña incorrectos. Intentos restantes: {intentosRestantes}.";

                        return RedirectToAction("Index");
                    }

                    // =================================================
                    // Si el rol no coincide con los roles conocidos
                    // =================================================

                    TempData["Error"] =
                        "Usuario o contraseña incorrectos.";

                    return RedirectToAction("Index");
                }

                // =====================================================
                // LOGIN CORRECTO
                // =====================================================

                // =================================================
                // Reiniciar contador de intentos
                // =================================================

                // Solo Cliente y Empleado utilizan el contador
                string rolReal =
                    (usuario.Rol ?? "").Trim();

                if (rolReal.Equals(
                        "Cliente",
                        StringComparison.OrdinalIgnoreCase)
                    ||
                    rolReal.Equals(
                        "Empleado",
                        StringComparison.OrdinalIgnoreCase))
                {
                    usuario.IntentosFallidos = 0;
                }

                // =================================================
                // Guardar cambios
                // =================================================

                await _context.SaveChangesAsync();

                // =================================================
                // Convertir rol seleccionado
                // =================================================

                string rolSeleccionado =
                    rol.Trim().ToLower();

                string rolEsperado;

                switch (rolSeleccionado)
                {
                    case "cliente":

                        rolEsperado = "Cliente";

                        break;

                    case "admin":

                        rolEsperado = "Administrador";

                        break;

                    case "empleado":

                        rolEsperado = "Empleado";

                        break;

                    default:

                        TempData["Error"] =
                            "Tipo de usuario no válido.";

                        return RedirectToAction("Index");
                }

                // =================================================
                // Comprobar rol real
                // =================================================

                if (!rolReal.Equals(
                        rolEsperado,
                        StringComparison.OrdinalIgnoreCase))
                {
                    TempData["Error"] =
                        $"Este usuario no tiene permisos de {rolEsperado}.";

                    return RedirectToAction("Index");
                }

                // =================================================
                // Generar JWT
                // =================================================

                string token =
                    _tokenService.GenerarToken(usuario);

                // =================================================
                // Guardar JWT en cookie
                // =================================================

                Response.Cookies.Append(
                    "tokenJwt",
                    token,
                    new CookieOptions
                    {
                        Path = "/",
                        HttpOnly = true,

                        // En desarrollo
                        Secure = false,

                        SameSite =
                            SameSiteMode.Strict,

                        Expires =
                            DateTimeOffset.UtcNow
                                .AddMinutes(60)
                    }
                );

                // =================================================
                // Mantener sesión
                // =================================================

                HttpContext.Session.SetInt32(
                    "IdUsuario",
                    usuario.IdUsuario
                );

                HttpContext.Session.SetString(
                    "NombreUsuario",
                    usuario.Nombre + " " +
                    usuario.Apellido
                );

                HttpContext.Session.SetString(
                    "PrimerNombre",
                    usuario.Nombre ?? ""
                );

                HttpContext.Session.SetString(
                    "Rol",
                    rolReal
                );

                HttpContext.Session.SetString(
                    "CorreoUsuario",
                    usuario.Correo ?? ""
                );

                if (rolReal.Equals("Empleado", StringComparison.OrdinalIgnoreCase))
                {
                    var emp = await _context.Empleados.FirstOrDefaultAsync(e => e.IdUsuario == usuario.IdUsuario);
                    if (emp != null && !string.IsNullOrWhiteSpace(emp.Cargo))
                    {
                        HttpContext.Session.SetString("Cargo", emp.Cargo.Trim());
                    }
                }

                // =================================================
                // Redireccionar según el rol REAL
                // =================================================

                switch (rolReal.ToLower())
                {
                    case "cliente":

                        return RedirectToAction(
                            "Index",
                            "DashboardCliente"
                        );

                    case "administrador":

                        return RedirectToAction(
                            "Index",
                            "Dashboard"
                        );

                    case "empleado":

                        return RedirectToAction(
                            "Index",
                            "DashboardEmpleado"
                        );

                    default:

                        TempData["Error"] =
                            "El rol del usuario no es válido.";

                        Response.Cookies.Delete(
                            "tokenJwt"
                        );

                        return RedirectToAction("Index");
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] =
                    "Error al iniciar sesión: " +
                    ex.Message;

                return RedirectToAction("Index");
            }

        }


    }
}