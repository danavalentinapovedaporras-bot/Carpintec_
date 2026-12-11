using CARPINTEC_App.Data;
using CARPINTEC_App.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace CARPINTEC_App.Controllers
{
    public class PQRClienteController : Controller
    {
        private readonly CarpintecContext _context;

        public PQRClienteController(CarpintecContext context)
        {
            _context = context;
        }

        // ==========================================
        // Helper: Obtener o sincronizar el cliente actual
        // ==========================================
        private async Task<Cliente?> ObtenerClienteActualAsync()
        {
            int? idUsuario = HttpContext.Session.GetInt32("IdUsuario");
            string? correoSession = HttpContext.Session.GetString("CorreoUsuario");
            string? nombreSession = HttpContext.Session.GetString("NombreUsuario");

            // Si no está en sesión, intentar recuperar de Claims JWT
            if (!idUsuario.HasValue && User.Identity?.IsAuthenticated == true)
            {
                var claimId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                           ?? User.FindFirst("sub")?.Value;
                if (int.TryParse(claimId, out int parsedId))
                {
                    idUsuario = parsedId;
                }
            }

            Usuario? usuario = null;
            if (idUsuario.HasValue)
            {
                usuario = await _context.Usuarios.FirstOrDefaultAsync(u => u.IdUsuario == idUsuario.Value);
            }

            if (usuario == null && User.Identity?.IsAuthenticated == true)
            {
                var claimEmail = User.FindFirst(ClaimTypes.Email)?.Value;
                if (!string.IsNullOrEmpty(claimEmail))
                {
                    usuario = await _context.Usuarios.FirstOrDefaultAsync(u => u.Correo != null && u.Correo.ToLower() == claimEmail.ToLower());
                }
            }

            string correoUsuario = (usuario?.Correo ?? correoSession ?? "").Trim();
            string nombreUsuario = (usuario != null ? $"{usuario.Nombre} {usuario.Apellido}".Trim() : (nombreSession ?? "")).Trim();

            Cliente? cliente = null;

            if (!string.IsNullOrEmpty(correoUsuario))
            {
                cliente = await _context.Clientes.FirstOrDefaultAsync(c => c.Correo != null && c.Correo.ToLower() == correoUsuario.ToLower());
            }

            if (cliente == null && !string.IsNullOrEmpty(nombreUsuario))
            {
                cliente = await _context.Clientes.FirstOrDefaultAsync(c =>
                    (c.Nombre != null && c.Nombre.ToLower() == nombreUsuario.ToLower()) ||
                    (c.Contacto != null && c.Contacto.ToLower() == nombreUsuario.ToLower()) ||
                    ((c.Nombre + " " + (c.Apellido ?? "")).Trim().ToLower() == nombreUsuario.ToLower())
                );
            }

            // Si el usuario existe en sesión pero no tiene registro en Clientes, crearlo automáticamente
            if (cliente == null && usuario != null)
            {
                cliente = new Cliente
                {
                    Nombre = usuario.Nombre ?? "Cliente",
                    Apellido = usuario.Apellido ?? "",
                    Correo = usuario.Correo ?? "",
                    Telefono = "",
                    TipoCliente = "Natural",
                    Contacto = $"{usuario.Nombre} {usuario.Apellido}".Trim(),
                    Estado = "Activo",
                    FechaRegistro = DateTime.Now
                };
                _context.Clientes.Add(cliente);
                await _context.SaveChangesAsync();
            }

            // Fallback de desarrollo: si no se encontró sesión, seleccionar el primer cliente activo
            if (cliente == null)
            {
                cliente = await _context.Clientes.FirstOrDefaultAsync(c => c.Estado == "Activo");
            }

            return cliente;
        }

        // ==========================================
        // GET: /PQRCliente/Index
        // ==========================================
        public async Task<IActionResult> Index()
        {
            try
            {
                var cliente = await ObtenerClienteActualAsync();
                if (cliente == null)
                {
                    return RedirectToAction("Index", "Login");
                }

                // Extraer datos del cliente para la vista y el menú de usuario
                string nombre = cliente.Nombre ?? "Cliente";
                string apellido = cliente.Apellido ?? "";
                string primerNombre = !string.IsNullOrWhiteSpace(nombre)
                    ? nombre.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0]
                    : "Cliente";

                string iniciales = "CL";
                if (!string.IsNullOrWhiteSpace(primerNombre))
                {
                    iniciales = primerNombre.Substring(0, 1).ToUpper();
                    if (!string.IsNullOrWhiteSpace(apellido))
                    {
                        iniciales += apellido.Trim().Substring(0, 1).ToUpper();
                    }
                    else if (primerNombre.Length > 1)
                    {
                        iniciales += primerNombre.Substring(1, 1).ToUpper();
                    }
                }

                ViewBag.PrimerNombre = primerNombre;
                ViewBag.NombreCompleto = $"{nombre} {apellido}".Trim();
                ViewBag.NombreCliente = $"{nombre} {apellido}".Trim();
                ViewBag.CorreoCliente = cliente.Correo ?? "";
                ViewBag.CorreoUsuario = cliente.Correo ?? "";
                ViewBag.TelefonoCliente = cliente.Telefono ?? "";
                ViewBag.Iniciales = iniciales;
                ViewBag.IdCliente = cliente.IdCliente;

                // Consultar todas las PQRs del cliente ordenadas por fecha reciente
                var listaPqr = await _context.Pqrs
                    .Include(p => p.IdClienteNavigation)
                    .Where(p => p.IdCliente == cliente.IdCliente)
                    .OrderByDescending(p => p.FechaRegistro)
                    .ThenByDescending(p => p.IdPqr)
                    .ToListAsync();

                // Estadísticas para las tarjetas resumen
                ViewBag.TotalPqrs = listaPqr.Count;
                ViewBag.Pendientes = listaPqr.Count(p => p.Estado == "Pendiente" || p.Estado == "Abierto");
                ViewBag.EnProceso = listaPqr.Count(p => p.Estado == "En proceso");
                ViewBag.Respondidas = listaPqr.Count(p => p.Estado == "Respondida" || p.Estado == "Resuelta" || p.Estado == "Cerrada");

                // Sugerencias de referencias de pedidos/cotizaciones para el autocompletado
                var cotizaciones = await _context.Cotizaciones
                    .Where(c => c.IdCliente == cliente.IdCliente || (cliente.Correo != null && c.CorreoCliente == cliente.Correo))
                    .OrderByDescending(c => c.FechaRegistro)
                    .Take(6)
                    .Select(c => c.Folio)
                    .ToListAsync();

                var pedidos = await _context.Pedidos
                    .Where(p => p.IdCliente == cliente.IdCliente)
                    .OrderByDescending(p => p.FechaRegistro)
                    .Take(6)
                    .Select(p => p.CodigoPedido)
                    .ToListAsync();

                ViewBag.ReferenciasSugeridas = cotizaciones.Concat(pedidos)
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    .Distinct()
                    .ToList();

                return View(listaPqr);
            }
            catch (Exception ex)
            {
                ViewBag.Error = "Ocurrió un error al cargar tus solicitudes: " + ex.Message;
                return View(new List<Pqr>());
            }
        }

        // ==========================================
        // GET: /PQRCliente/CreatePQR y /PQRCliente/Create (Evitar HTTP 405 si se accede por GET o F5)
        // ==========================================
        [HttpGet]
        public IActionResult CreatePQR()
        {
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public IActionResult Create()
        {
            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // POST: /PQRCliente/CreatePQR
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreatePQR(string? TipoPQR, string? tipo, string? ReferenciaPedido, string? Asunto, string? Descripcion)
        {
            bool esAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
                          Request.Headers.Accept.ToString().Contains("application/json");

            try
            {
                string tipoFinal = !string.IsNullOrWhiteSpace(TipoPQR) ? TipoPQR.Trim() : (!string.IsNullOrWhiteSpace(tipo) ? tipo.Trim() : "Petición");
                string asuntoFinal = (Asunto ?? "").Trim();
                string descripcionFinal = (Descripcion ?? "").Trim();
                string referencia = (ReferenciaPedido ?? "").Trim();

                if (string.IsNullOrWhiteSpace(asuntoFinal) || string.IsNullOrWhiteSpace(descripcionFinal))
                {
                    if (esAjax)
                    {
                        return Json(new { success = false, mensaje = "Por favor completa el asunto y la descripción detallada de tu solicitud." });
                    }
                    TempData["Error"] = "Por favor completa el asunto y la descripción detallada de tu solicitud.";
                    return RedirectToAction(nameof(Index));
                }

                var cliente = await ObtenerClienteActualAsync();
                if (cliente == null)
                {
                    if (esAjax)
                    {
                        return Json(new { success = false, mensaje = "No se pudo identificar tu cuenta de cliente. Por favor inicia sesión." });
                    }
                    TempData["Error"] = "No se pudo identificar tu cuenta de cliente. Por favor inicia sesión.";
                    return RedirectToAction("Index", "Login");
                }

                // Si se suministró referencia de pedido o cotización, incluirla en la descripción
                string descripcionConRef = !string.IsNullOrWhiteSpace(referencia)
                    ? $"[Ref: {referencia}] {descripcionFinal}"
                    : descripcionFinal;

                // Limitar tamaño según las columnas de la tabla PQR (Asunto max 150, Descripcion max 500)
                if (asuntoFinal.Length > 150)
                {
                    asuntoFinal = asuntoFinal.Substring(0, 150);
                }

                if (descripcionConRef.Length > 500)
                {
                    descripcionConRef = descripcionConRef.Substring(0, 500);
                }

                // Generar código de radicado único: PQR-yyyyMMddHHmmss (18 caracteres, cabe en varchar(20))
                string codigo = "PQR-" + DateTime.Now.ToString("yyyyMMddHHmmss");

                var nuevaPqr = new Pqr
                {
                    CodigoPqr = codigo,
                    IdCliente = cliente.IdCliente,
                    Tipo = tipoFinal,
                    Asunto = asuntoFinal,
                    Descripcion = descripcionConRef,
                    Estado = "Pendiente",
                    FechaRegistro = DateOnly.FromDateTime(DateTime.Now),
                    FechaRespuesta = null,
                    Respuesta = null
                };

                _context.Pqrs.Add(nuevaPqr);
                await _context.SaveChangesAsync();

                string mensajeExito = $"¡Tu solicitud fue radicada con éxito con el radicado #{codigo}! Llegó directamente a nuestro equipo de soporte y taller.";

                if (esAjax)
                {
                    return Json(new
                    {
                        success = true,
                        mensaje = mensajeExito,
                        codigo = codigo,
                        idPqr = nuevaPqr.IdPqr,
                        tipo = nuevaPqr.Tipo,
                        asunto = nuevaPqr.Asunto,
                        descripcion = nuevaPqr.Descripcion,
                        fecha = nuevaPqr.FechaRegistro.ToString("dd/MM/yyyy"),
                        estado = nuevaPqr.Estado
                    });
                }

                TempData["Exito"] = mensajeExito;
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                if (esAjax)
                {
                    return Json(new { success = false, mensaje = "Error al enviar la solicitud: " + ex.Message });
                }
                TempData["Error"] = "Error al enviar la solicitud: " + ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        // ==========================================
        // POST: /PQRCliente/Create (Alias)
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(string? TipoPQR, string? tipo, string? ReferenciaPedido, string? Asunto, string? Descripcion)
        {
            return await CreatePQR(TipoPQR, tipo, ReferenciaPedido, Asunto, Descripcion);
        }

        // ==========================================
        // GET: /PQRCliente/ObtenerDetalle (AJAX para Modal)
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> ObtenerDetalle(int id)
        {
            try
            {
                var cliente = await ObtenerClienteActualAsync();
                var pqr = await _context.Pqrs
                    .Include(p => p.IdClienteNavigation)
                    .FirstOrDefaultAsync(p => p.IdPqr == id);

                if (pqr == null)
                {
                    return NotFound(new { success = false, mensaje = "Solicitud no encontrada." });
                }

                // Si está autenticado, validar que la PQR le pertenezca
                if (cliente != null && pqr.IdCliente != cliente.IdCliente)
                {
                    return Forbid();
                }

                return Json(new
                {
                    success = true,
                    id = pqr.IdPqr,
                    codigo = pqr.CodigoPqr,
                    tipo = pqr.Tipo,
                    asunto = pqr.Asunto,
                    descripcion = pqr.Descripcion,
                    estado = pqr.Estado,
                    fechaRegistro = pqr.FechaRegistro.ToString("dd/MM/yyyy"),
                    fechaRespuesta = pqr.FechaRespuesta.HasValue ? pqr.FechaRespuesta.Value.ToString("dd/MM/yyyy") : null,
                    respuesta = pqr.Respuesta,
                    clienteNombre = pqr.IdClienteNavigation != null ? $"{pqr.IdClienteNavigation.Nombre} {pqr.IdClienteNavigation.Apellido}".Trim() : ""
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { success = false, mensaje = ex.Message });
            }
        }
    }
}
