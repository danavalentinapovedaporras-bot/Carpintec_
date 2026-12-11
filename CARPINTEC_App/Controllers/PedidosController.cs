using CARPINTEC_App.Data;
using CARPINTEC_App.Models;
using CARPINTEC_App.Filters;
using CARPINTEC_App.Services;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;

namespace CARPINTEC_App.Controllers
{
    [Authorize]
    [PermisoCargo("Pedidos")]
    public class PedidosController : Controller
    {
        private readonly CarpintecContext _context;
        private readonly SecurityGuardService _securityGuard;

        public PedidosController(CarpintecContext context, SecurityGuardService securityGuard)
        {
            _context = context;
            _securityGuard = securityGuard;
        }

        // GET: PedidosController (Vista principal)

        public async Task<IActionResult> Index(string estado = "Todas", int page = 1)
        {
            int pageSize = 10;

            // --- 1. MÉTRICAS PARA LAS 4 TARJETAS ---
            ViewBag.TotalActivos = await _context.Pedidos.CountAsync();
            ViewBag.EnProduccionCount = await _context.Pedidos.Where(p => p.Estado == "En Producción").CountAsync();
            ViewBag.PendientesEntregaCount = await _context.Pedidos.Where(p => p.Estado == "Pendiente Entrega").CountAsync();

            decimal valorEnCurso = await _context.Pedidos
                .Where(p => p.Estado != "Entregado" && p.Estado != "Cancelado")
                .SumAsync(p => (decimal?)p.ValorTotal) ?? 0;

            ViewBag.ValorEnCursoFormatted = valorEnCurso.ToString("N2");

            // --- NUEVO: CARGAR LA LISTA DE CLIENTES PARA EL SELECTOR DEL MODAL ---
            // Sincronizar usuarios registrados en la tabla Usuario que aún no existan en Cliente
            var usuariosClientes = await _context.Usuarios
                .Where(u => u.Rol == "Cliente" || u.Rol == null)
                .ToListAsync();

            bool huboNuevos = false;
            foreach (var u in usuariosClientes)
            {
                bool existe = await _context.Clientes.AnyAsync(c =>
                    (!string.IsNullOrEmpty(u.Correo) && c.Correo != null && c.Correo.ToLower() == u.Correo.ToLower()) ||
                    (c.Nombre != null && c.Nombre.ToLower() == u.Nombre.ToLower() && (c.Apellido ?? "").ToLower() == (u.Apellido ?? "").ToLower())
                );

                if (!existe)
                {
                    _context.Clientes.Add(new Cliente
                    {
                        Nombre = u.Nombre,
                        Apellido = u.Apellido,
                        Correo = u.Correo ?? "",
                        Telefono = "",
                        TipoCliente = "Natural",
                        Contacto = $"{u.Nombre} {u.Apellido}".Trim(),
                        Estado = "Activo",
                        FechaRegistro = DateTime.Now
                    });
                    huboNuevos = true;
                }
            }

            if (huboNuevos)
            {
                await _context.SaveChangesAsync();
            }

            ViewBag.ListaClientes = await _context.Clientes.OrderBy(c => c.Nombre).ToListAsync();

            // --- 2. CONSULTA DE LA TABLA CON PAGINACIÓN Y FILTROS ---
            var query = _context.Pedidos.Include(p => p.IdClienteNavigation).AsQueryable();

            if (!string.IsNullOrEmpty(estado) && estado != "Todas")
            {
                query = query.Where(p => p.Estado == estado);
            }

            int totalRegistros = await query.CountAsync();
            // DataTables pagina en el cliente: se envía el listado filtrado completo.
            var registros = await query.ToListAsync();

            ViewBag.EstadoActual = estado;
            ViewBag.PageCurrent = page;
            ViewBag.TotalPages = (int)Math.Ceiling(decimal.Divide(totalRegistros, pageSize));

            return View(registros);
        }

        // POST: PedidosController/GuardarPedido (Procesa el formulario del modal directamente)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GuardarPedido(Pedido pedido)
        {
            ModelState.Remove("IdClienteNavigation");
            ModelState.Remove("IdCotizacionNavigation");
            ModelState.Remove("DetallePedidos");
            ModelState.Remove("ManoObras");
            ModelState.Remove("Venta");

            if (pedido == null || pedido.IdCliente <= 0)
            {
                TempData["Error"] = "Debe seleccionar un cliente válido para registrar el pedido.";
                return RedirectToAction(nameof(Index));
            }

            pedido.CodigoPedido = pedido.CodigoPedido?.Trim() ?? "";
            pedido.Producto = pedido.Producto?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(pedido.CodigoPedido) || string.IsNullOrWhiteSpace(pedido.Producto))
            {
                TempData["Error"] = "El código del pedido y la descripción del producto son obligatorios.";
                return RedirectToAction(nameof(Index));
            }

            if (pedido.ValorTotal <= 0)
            {
                TempData["Error"] = "El valor total del pedido debe ser mayor a cero.";
                return RedirectToAction(nameof(Index));
            }

            if (pedido.FechaEntrega < pedido.FechaSolicitud)
            {
                TempData["Error"] = "La fecha de entrega no puede ser anterior a la fecha de solicitud.";
                return RedirectToAction(nameof(Index));
            }

            string lockKey = "pedido-nuevo-" + pedido.CodigoPedido.ToLower();
            if (!_securityGuard.TryAcquireLock(lockKey, 20))
            {
                TempData["Error"] = "Este pedido ya se está procesando. Por favor espera.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                bool codigoExiste = await _context.Pedidos
                    .AnyAsync(p => p.CodigoPedido.ToLower() == pedido.CodigoPedido.ToLower());

                if (codigoExiste)
                {
                    TempData["Error"] = $"Ya existe un pedido con el código '{pedido.CodigoPedido}'. No se permiten pedidos duplicados.";
                    return RedirectToAction(nameof(Index));
                }

                // Evitar doble registro idéntico reciente del mismo cliente/producto/valor
                DateTime ventana = DateTime.Now.AddSeconds(-30);
                bool pedidoRecienteIdentico = await _context.Pedidos.AnyAsync(p =>
                    p.IdCliente == pedido.IdCliente &&
                    p.Producto == pedido.Producto &&
                    p.ValorTotal == pedido.ValorTotal &&
                    p.FechaRegistro >= ventana);

                if (pedidoRecienteIdentico)
                {
                    TempData["Error"] = "Ya registraste este mismo pedido hace unos segundos.";
                    return RedirectToAction(nameof(Index));
                }

                if (pedido.IdCotizacion == 0)
                {
                    var primeraCot = await _context.Cotizaciones.Select(c => c.IdCotizacion).FirstOrDefaultAsync();
                    pedido.IdCotizacion = primeraCot > 0 ? primeraCot : 1;
                }

                pedido.FechaRegistro = DateTime.Now;
                if (string.IsNullOrWhiteSpace(pedido.Estado)) pedido.Estado = "Pendiente";

                if (ModelState.IsValid)
                {
                    _context.Pedidos.Add(pedido);
                    await _context.SaveChangesAsync();
                    TempData["Exito"] = $"Pedido '{pedido.CodigoPedido}' registrado correctamente.";
                    return RedirectToAction(nameof(Index));
                }

                TempData["Error"] = "Por favor revisa los datos ingresados en el pedido.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                TempData["Error"] = "No se pudo guardar el pedido: " + (ex.InnerException?.Message ?? ex.Message);
                return RedirectToAction(nameof(Index));
            }
            finally
            {
                _securityGuard.ReleaseLock(lockKey);
            }
        }

        // POST: Pedidos/CambiarEstado
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CambiarEstado(int id, string estado)
        {
            var estadosPermitidos = new[] { "Pendiente", "En Diseño", "Diseño", "Corte", "Ensamble", "Pintura", "En Producción", "En Preparación", "Completado", "Listo", "Entregado", "Cancelado" };
            if (string.IsNullOrWhiteSpace(estado) || !estadosPermitidos.Contains(estado.Trim()))
            {
                TempData["Error"] = "El estado seleccionado no es válido.";
                return RedirectToAction(nameof(Index));
            }

            var pedido = await _context.Pedidos.FindAsync(id);
            if (pedido == null)
            {
                TempData["Error"] = "Pedido no encontrado.";
                return RedirectToAction(nameof(Index));
            }

            pedido.Estado = estado.Trim();
            await _context.SaveChangesAsync();
            TempData["Exito"] = $"Estado del pedido {pedido.CodigoPedido} actualizado a '{pedido.Estado}'.";
            return RedirectToAction(nameof(Index));
        }
        // GET: PedidosController/Details/5
        public ActionResult Details(int id)
        {
            return View();
        }

        // GET: PedidosController/Create
        public ActionResult Create()
        {
            return View();
        }

        // GET: PedidosController/Edit/5
        public ActionResult Edit(int id)
        {
            return View();
        }

        // POST: PedidosController/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Edit(int id, IFormCollection collection)
        {
            try
            {
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                return View();
            }
        }

        // GET: PedidosController/Delete/5
        public ActionResult Delete(int id)
        {
            return View();
        }

        // POST: PedidosController/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Delete(int id, IFormCollection collection)
        {
            try
            {
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                return View();
            }
        }

        public IActionResult ExportarExcel()
        {
            var pedidos = _context.Pedidos
                .Include(p => p.IdClienteNavigation)
                .ToList();

            using (var workbook = new XLWorkbook())
            {
                var hoja = workbook.Worksheets.Add("Pedidos");

                // Título
                hoja.Range("A1:F1").Merge();
                hoja.Cell("A1").Value = "REPORTE DE PEDIDOS - CARPINTEC";
                hoja.Cell("A1").Style.Font.Bold = true;
                hoja.Cell("A1").Style.Font.FontSize = 18;
                hoja.Cell("A1").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                // Fecha de exportación
                hoja.Range("A2:F2").Merge();
                hoja.Cell("A2").Value = "Fecha de exportación: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm");
                hoja.Cell("A2").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                hoja.Cell("A2").Style.Font.Italic = true;

                // Encabezados
                hoja.Cell(4, 1).Value = "Código";
                hoja.Cell(4, 2).Value = "Cliente";
                hoja.Cell(4, 3).Value = "Fecha Solicitud";
                hoja.Cell(4, 4).Value = "Fecha Entrega";
                hoja.Cell(4, 5).Value = "Estado";
                hoja.Cell(4, 6).Value = "Valor Total";

                // Estilo de los encabezados
                var encabezado = hoja.Range("A4:F4");
                encabezado.Style.Font.Bold = true;
                encabezado.Style.Font.FontColor = XLColor.White;
                encabezado.Style.Fill.BackgroundColor = XLColor.DarkGreen;
                encabezado.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                int fila = 5;

                foreach (var pedido in pedidos)
                {
                    hoja.Cell(fila, 1).Value = pedido.CodigoPedido;
                    hoja.Cell(fila, 2).Value = (pedido.IdClienteNavigation != null)
                        ? pedido.IdClienteNavigation.Nombre + " " + pedido.IdClienteNavigation.Apellido
                        : "Sin Cliente";
                    hoja.Cell(fila, 3).Value = pedido.FechaSolicitud.ToString("dd/MM/yyyy");
                    hoja.Cell(fila, 4).Value = pedido.FechaEntrega.ToString("dd/MM/yyyy");
                    hoja.Cell(fila, 5).Value = pedido.Estado;
                    hoja.Cell(fila, 6).Value = pedido.ValorTotal;

                    // Formato de moneda
                    hoja.Cell(fila, 6).Style.NumberFormat.Format = "$ #,##0";

                    fila++;
                }

                // Bordes
                var tabla = hoja.Range($"A4:F{fila - 1}");
                tabla.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                tabla.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                hoja.Columns().AdjustToContents();

                using (var stream = new MemoryStream())
                {
                    workbook.SaveAs(stream);

                    return File(
                        stream.ToArray(),
                        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                        "Pedidos.xlsx");
                }
            }
        }
    }
}