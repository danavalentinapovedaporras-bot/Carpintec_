using CARPINTEC_App.Data;
using CARPINTEC_App.Models;
using CARPINTEC_App.Filters;
using CARPINTEC_App.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;

namespace CARPINTEC_App.Controllers
{
    [Authorize]
    [PermisoCargo("Ventas")]
    public class VentasController : Controller
    {
        private readonly CarpintecContext _context;
        private readonly SecurityGuardService _securityGuard;

        public VentasController(CarpintecContext context, SecurityGuardService securityGuard)
        {
            _context = context;
            _securityGuard = securityGuard;
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Venta venta)
        {
            ModelState.Remove("IdClienteNavigation");
            ModelState.Remove("IdPedidoNavigation");

            venta.NumeroFactura = venta.NumeroFactura?.Trim();
            if (string.IsNullOrWhiteSpace(venta.NumeroFactura))
            {
                TempData["Error"] = "El número de factura es obligatorio.";
                return RedirectToAction(nameof(Index));
            }

            if (venta.Total <= 0)
            {
                TempData["Error"] = "El total de la factura debe ser mayor a cero.";
                return RedirectToAction(nameof(Index));
            }

            bool facturaDuplicada = await _context.Ventas.AnyAsync(v =>
                v.NumeroFactura != null && v.NumeroFactura.ToLower() == venta.NumeroFactura.ToLower());
            if (facturaDuplicada)
            {
                TempData["Error"] = $"Ya existe una factura registrada con el número '{venta.NumeroFactura}'.";
                return RedirectToAction(nameof(Index));
            }

            if (ModelState.IsValid)
            {
                if (string.IsNullOrEmpty(venta.Estado))
                {
                    venta.Estado = "Pendiente";
                }

                _context.Ventas.Add(venta);
                await _context.SaveChangesAsync();
                TempData["Exito"] = $"Factura {venta.NumeroFactura} creada correctamente.";
                return RedirectToAction(nameof(Index));
            }

            TempData["Error"] = "Por favor verifica los datos de la factura.";
            return RedirectToAction(nameof(Index));
        }
        public async Task<IActionResult> Index(string? search, string? estado, int pagina = 1)
        {
            int pageSize = 6;

            var query = _context.Ventas
                .Include(v => v.IdClienteNavigation)
                .Include(v => v.IdPedidoNavigation)
                    .ThenInclude(p => p.DetallePedidos)
                        .ThenInclude(d => d.IdProductoNavigation)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                string s = search.Trim();
                query = query.Where(v =>
                    (v.NumeroFactura != null && v.NumeroFactura.Contains(s)) ||
                    (v.IdClienteNavigation != null && (v.IdClienteNavigation.Nombre.Contains(s) || v.IdClienteNavigation.Apellido.Contains(s) || (v.IdClienteNavigation.NombreEmpresa != null && v.IdClienteNavigation.NombreEmpresa.Contains(s)))) ||
                    (v.MetodoPago != null && v.MetodoPago.Contains(s)) ||
                    (v.Observaciones != null && v.Observaciones.Contains(s)) ||
                    v.IdVenta.ToString().Contains(s) ||
                    v.IdPedido.ToString().Contains(s));
            }

            if (!string.IsNullOrWhiteSpace(estado) && estado != "Estado: Todos" && estado != "Todos")
            {
                query = query.Where(v => v.Estado == estado);
            }

            int totalRegistros = await query.CountAsync();
            int totalPaginas = (int)Math.Ceiling((double)totalRegistros / pageSize);
            if (totalPaginas == 0) totalPaginas = 1;
            if (pagina < 1) pagina = 1;
            if (pagina > totalPaginas) pagina = totalPaginas;

            var ventasPaginadas = await query
                .OrderByDescending(v => v.FechaVenta)
                .Skip((pagina - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            // --- LISTAS PARA LOS SELECTS DEL MODAL ---
            ViewData["IdCliente"] = new SelectList(await _context.Clientes.ToListAsync(), "IdCliente", "Nombre");
            ViewData["IdPedido"] = new SelectList(await _context.Pedidos.ToListAsync(), "IdPedido", "IdPedido");

            // --- CÁLCULOS PARA LAS TARJETAS BENTO ---
            var todasVentas = await _context.Ventas.ToListAsync();

            decimal ventasTotales = todasVentas
                .Where(v => v.Estado != "Anulada")
                .Sum(v => v.Total);
            ViewBag.VentasTotalesMes = ventasTotales.ToString("N2");

            var pendientes = todasVentas.Where(v => v.Estado == "Pendiente").ToList();
            ViewBag.CantidadPendientes = pendientes.Count;
            ViewBag.ValorPendientesFormatted = pendientes.Sum(v => v.Total).ToString("N2");

            decimal totalRecaudado = todasVentas
                .Where(v => v.Estado == "Pagada")
                .Sum(v => v.Total);
            ViewBag.TotalRecaudadoFormatted = totalRecaudado.ToString("N2");

            ViewBag.CantidadProximos = pendientes.Count;
            ViewBag.SiguienteVencimientoFecha = "Al día";

            // Datos de búsqueda y paginación
            ViewBag.Search = search;
            ViewBag.Estado = estado;
            ViewBag.PaginaActual = pagina;
            ViewBag.TotalPaginas = totalPaginas;
            ViewBag.TotalRegistros = totalRegistros;
            ViewBag.RegistroInicio = totalRegistros == 0 ? 0 : (pagina - 1) * pageSize + 1;
            ViewBag.RegistroFin = Math.Min(pagina * pageSize, totalRegistros);

            return View(ventasPaginadas);
        }

        public IActionResult VerFactura(int id)
        {
            var venta = _context.Ventas
                .Include(v => v.IdClienteNavigation)
                .Include(v => v.IdPedidoNavigation)
                    .ThenInclude(p => p.DetallePedidos)
                        .ThenInclude(d => d.IdProductoNavigation)
                .FirstOrDefault(v => v.IdVenta == id);

            if (venta == null)
            {
                return NotFound();
            }

            return View(venta);
        }

        [HttpGet]
        public async Task<IActionResult> CheckoutSimulado(int id)
        {
            // Buscamos la venta usando IdVenta (como está en tu base de datos)
            var venta = await _context.Ventas
                .Include(v => v.IdClienteNavigation)
                .FirstOrDefaultAsync(v => v.IdVenta == id);

            if (venta == null)
            {
                return NotFound();
            }

            if (string.Equals(venta.Estado, "Pagada", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = $"La factura {venta.NumeroFactura ?? "#" + venta.IdVenta} ya fue pagada. No se permite un segundo cobro.";
                return RedirectToAction(nameof(Index));
            }

            if (string.Equals(venta.Estado, "Anulada", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = $"La factura {venta.NumeroFactura ?? "#" + venta.IdVenta} está anulada y no admite pagos.";
                return RedirectToAction(nameof(Index));
            }

            // Preparamos el modelo para enviarlo a la vista con datos del cliente y costo de envío base
            decimal subtotal = venta.Subtotal > 0 ? venta.Subtotal : venta.Total;
            decimal costoEnvio = 35000;
            decimal totalCalculado = subtotal + costoEnvio;

            var model = new PasarelaPagoViewModel
            {
                IdVenta = venta.IdVenta,
                NumeroFactura = venta.NumeroFactura ?? $"FAC-{venta.IdVenta}",
                Subtotal = subtotal,
                CostoEnvio = costoEnvio,
                Total = totalCalculado,
                Ciudad = venta.IdClienteNavigation?.Ciudad ?? "Bogotá D.C.",
                Municipio = "Bogotá",
                Direccion = venta.IdClienteNavigation?.Direccion ?? "",
                HotelEmpresa = venta.IdClienteNavigation?.NombreEmpresa ?? "",
                OperationToken = Guid.NewGuid().ToString("N")
            };

            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ProcesarPagoSimulado(PasarelaPagoViewModel model)
        {
            if (model == null || model.IdVenta <= 0)
                return NotFound();

            string lockKey = "pago-venta-" + model.IdVenta;
            if (!string.IsNullOrWhiteSpace(model.OperationToken) && _securityGuard.TryGetCompletedOperation(model.OperationToken, out _))
            {
                TempData["Error"] = "Este pago ya fue procesado anteriormente.";
                return RedirectToAction(nameof(Index));
            }

            if (!_securityGuard.TryAcquireLock(lockKey, 30))
            {
                TempData["Error"] = "El pago ya se está procesando. Por favor espera un momento.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                await using var tx = await _context.Database.BeginTransactionAsync();

                var venta = await _context.Ventas
                    .Include(v => v.IdClienteNavigation)
                    .Include(v => v.IdPedidoNavigation)
                    .FirstOrDefaultAsync(v => v.IdVenta == model.IdVenta);

                if (venta == null) return NotFound();

                // PROTECCIÓN CRÍTICA: Impedir doble cobro si ya está pagada o anulada
                if (string.Equals(venta.Estado, "Pagada", StringComparison.OrdinalIgnoreCase))
                {
                    TempData["Error"] = $"La factura {venta.NumeroFactura ?? "#" + venta.IdVenta} ya fue pagada previamente. No se realizó ningún cobro repetido.";
                    return RedirectToAction(nameof(Index));
                }
                if (string.Equals(venta.Estado, "Anulada", StringComparison.OrdinalIgnoreCase))
                {
                    TempData["Error"] = $"La factura {venta.NumeroFactura ?? "#" + venta.IdVenta} está anulada y no puede ser pagada.";
                    return RedirectToAction(nameof(Index));
                }

                // Actualizar total con costo de envío si aplica
                if (model.Total > 0)
                {
                    venta.Total = model.Total;
                }

                // Actualizar datos del cliente si se proporcionaron
                if (venta.IdClienteNavigation != null)
                {
                    if (!string.IsNullOrWhiteSpace(model.Direccion)) venta.IdClienteNavigation.Direccion = model.Direccion.Trim();
                    if (!string.IsNullOrWhiteSpace(model.Ciudad)) venta.IdClienteNavigation.Ciudad = model.Ciudad.Trim();
                    if (!string.IsNullOrWhiteSpace(model.HotelEmpresa)) venta.IdClienteNavigation.NombreEmpresa = model.HotelEmpresa.Trim();
                }

                // Guardar detalle de despacho si aún no fue registrado
                if (!string.IsNullOrWhiteSpace(model.Direccion) && venta.IdPedidoNavigation != null &&
                    !(venta.IdPedidoNavigation.Observaciones ?? "").Contains("[Despacho:"))
                {
                    string detalleDespacho = $"[Despacho: {model.Direccion}, {model.Localidad}, {model.Municipio} - {model.Ciudad} (CP: {model.CodigoPostal}). Detalle: {model.Piso ?? "N/A"}. Lugar: {model.HotelEmpresa ?? "Particular"}. Costo Envío: ${model.CostoEnvio:N0}]";
                    venta.IdPedidoNavigation.Observaciones = $"{venta.IdPedidoNavigation.Observaciones} {detalleDespacho}".Trim();
                }

                string metodoElegido = !string.IsNullOrWhiteSpace(model.TipoPagoSeleccionado)
                    ? model.TipoPagoSeleccionado.Trim()
                    : (model.MetodoPago ?? "Tarjeta").Trim();

                // Validamos qué seleccionó el cliente en la pasarela
                if (metodoElegido.Equals("Cuotas", StringComparison.OrdinalIgnoreCase))
                {
                    int cuotas = model.NumeroCuotas is 3 or 6 or 12 ? model.NumeroCuotas.Value : 3;
                    venta.Estado = "Pendiente"; // Queda pendiente para validación del supervisor
                    venta.MetodoPago = $"Crédito a {cuotas} cuotas";
                    TempData["Mensaje"] = $"Plan a {cuotas} cuotas solicitado. Quedó pendiente de validación por el supervisor.";
                }
                else
                {
                    venta.Estado = "Pagada"; // Pago simulado exitoso
                    venta.MetodoPago = metodoElegido switch
                    {
                        "PSE" => $"PSE - {model.BancoPse ?? "Bancolombia"}",
                        "Nequi" => $"Nequi ({model.TelefonoNequi ?? "Celular"})",
                        "Daviplata" => $"Daviplata ({model.TelefonoDaviplata ?? "Celular"})",
                        _ => "Tarjeta (Simulado)"
                    };
                    TempData["Exito"] = $"¡El pago simulado por {venta.Total:C0} con {venta.MetodoPago} se ha procesado con éxito!";

                    if (venta.IdPedidoNavigation != null)
                    {
                        venta.IdPedidoNavigation.Estado = "En Preparación";
                    }
                }

                _context.Update(venta);
                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                _securityGuard.SaveCompletedOperation(model.OperationToken, new { processed = true });

                return RedirectToAction("Index", "Ventas");
            }
            finally
            {
                _securityGuard.ReleaseLock(lockKey);
            }
        }

        [HttpGet]
        public IActionResult DetalleFacturaCard(int id)
        {
            // Buscamos la factura con sus relaciones
            var venta = _context.Ventas
                .Include(v => v.IdClienteNavigation)
                .Include(v => v.IdPedidoNavigation)
                .FirstOrDefault(v => v.IdVenta == id);

            if (venta == null)
            {
                return NotFound();
            }

            // Retorna una "Vista Parcial" con el diseño de la tarjeta
            return PartialView("_DetalleFactura", venta);
        }


    }
}