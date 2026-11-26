using CARPINTEC_App.Data;
using CARPINTEC_App.Models;
using CARPINTEC_App.Filters;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace CARPINTEC_App.Controllers
{
    [Authorize]
    [PermisoCargo("Inventario")]
    public class InventarioController : Controller
    {
        private readonly CarpintecContext _context;

        public InventarioController(CarpintecContext context)
        {
            _context = context;
        }

        // ==========================================
        // GET: /Inventario/Index
        // ==========================================
        public async Task<IActionResult> Index(string? search, string? categoria, int pagina = 1)
        {
            int registrosPorPagina = 8;

            // Obtener todos los productos para mapeo de categorías y autocompletado
            var productos = await _context.Productos.ToListAsync();
            var categoriasDict = productos
                .Where(p => !string.IsNullOrEmpty(p.Categoria))
                .ToDictionary(p => p.IdProducto, p => p.Categoria!);

            var query = _context.VistaInventario.AsQueryable();

            // 1. Filtro por término de búsqueda (nombre, ubicación, ID o unidad)
            if (!string.IsNullOrWhiteSpace(search))
            {
                string s = search.Trim().ToLower();
                query = query.Where(p =>
                    (p.NombreProducto != null && p.NombreProducto.ToLower().Contains(s)) ||
                    (p.Ubicacion != null && p.Ubicacion.ToLower().Contains(s)) ||
                    (p.UnidadMedida != null && p.UnidadMedida.ToLower().Contains(s)) ||
                    p.IdInventario.ToString() == s
                );
            }

            // 2. Filtro por categoría
            if (!string.IsNullOrWhiteSpace(categoria) && !categoria.Equals("Todos", StringComparison.OrdinalIgnoreCase))
            {
                var idsEnCategoria = productos
                    .Where(p => p.Categoria != null && p.Categoria.Equals(categoria, StringComparison.OrdinalIgnoreCase))
                    .Select(p => p.IdProducto)
                    .ToList();

                query = query.Where(i => idsEnCategoria.Contains(i.IdProducto));
            }

            int totalRegistros = await query.CountAsync();
            int totalPaginas = (int)Math.Ceiling((double)totalRegistros / registrosPorPagina);
            if (totalPaginas < 1) totalPaginas = 1;
            if (pagina < 1) pagina = 1;
            if (pagina > totalPaginas) pagina = totalPaginas;

            var listaInventario = await query
                .OrderBy(i => i.NombreProducto)
                .Skip((pagina - 1) * registrosPorPagina)
                .Take(registrosPorPagina)
                .ToListAsync();

            // Productos con stock crítico / bajo (1 a 10 unidades o menor a stock mínimo)
            var productosBajos = await _context.VistaInventario
                .Where(p => p.StockActual <= 10 || (p.StockMinimo > 0 && p.StockActual <= p.StockMinimo))
                .OrderBy(p => p.StockActual)
                .Take(10)
                .ToListAsync();

            ViewBag.ProductosBajos = productosBajos;
            ViewBag.TotalStockBajo = productosBajos.Count;

            // Historial de movimientos reales recientes
            var historialMovimientos = await _context.MovimientosInventario
                .OrderByDescending(m => m.FechaMovimiento)
                .Take(6)
                .ToListAsync();

            ViewBag.HistorialMovimientos = historialMovimientos;

            // Lista completa para el modal de Solicitud de Reposición y Ajustes
            var todosInventario = await _context.VistaInventario
                .OrderBy(i => i.NombreProducto)
                .ToListAsync();

            ViewBag.TodosInventario = todosInventario;
            ViewBag.ProductosLista = productos.OrderBy(p => p.Nombre).ToList();

            // Diccionario de categorías y listado único
            ViewBag.Categorias = categoriasDict;
            ViewBag.CategoriasDisponibles = productos
                .Where(p => !string.IsNullOrWhiteSpace(p.Categoria))
                .Select(p => p.Categoria!)
                .Distinct()
                .OrderBy(c => c)
                .ToList();

            ViewBag.Search = search;
            ViewBag.CategoriaSeleccionada = string.IsNullOrWhiteSpace(categoria) ? "Todos" : categoria;

            // Estadísticas numéricas
            ViewBag.TotalProductos = await _context.VistaInventario.CountAsync();
            ViewBag.ValorInventario = await _context.VistaInventario
                .SumAsync(p => (decimal?)(p.StockActual * p.PrecioCompra)) ?? 0m;

            var fechaLimite = DateTime.Now.AddDays(-30);
            ViewBag.TotalMovimientos = await _context.MovimientosInventario
                .Where(m => m.FechaMovimiento >= fechaLimite)
                .CountAsync();

            // Paginación
            ViewBag.PaginaActual = pagina;
            ViewBag.TotalPaginas = totalPaginas;
            ViewBag.TotalRegistros = totalRegistros;
            ViewBag.RegistrosPorPagina = registrosPorPagina;

            return View(listaInventario);
        }

        // ==========================================
        // GET: /Inventario/Create
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            ViewBag.Productos = await _context.Productos.OrderBy(p => p.Nombre).ToListAsync();
            return View(new Inventario
            {
                StockMinimo = 5,
                StockActual = 10,
                Estado = "Disponible",
                UnidadMedida = "Unidad",
                PrecioCompra = 0,
                Ubicacion = "Bodega Principal"
            });
        }

        // ==========================================
        // POST: /Inventario/Create
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Inventario inventario)
        {
            try
            {
                var prod = await _context.Productos.FindAsync(inventario.IdProducto);
                if (string.IsNullOrEmpty(inventario.NombreProducto) && prod != null)
                {
                    inventario.NombreProducto = prod.Nombre;
                }

                inventario.FechaActualizacion = DateTime.Now;

                // Determinar estado según stock
                if (inventario.StockActual <= 0)
                {
                    inventario.Estado = "Agotado";
                }
                else if (inventario.StockActual <= inventario.StockMinimo)
                {
                    inventario.Estado = "Stock Bajo";
                }
                else
                {
                    inventario.Estado = "Disponible";
                }

                _context.Inventarios.Add(inventario);

                // Registrar movimiento inicial en el historial
                var movimiento = new MovimientoInventario
                {
                    Tipo = "Entrada",
                    NombreProducto = prod?.Nombre ?? inventario.NombreProducto ?? ("Producto #" + inventario.IdProducto),
                    Cantidad = inventario.StockActual,
                    UnidadMedida = inventario.UnidadMedida ?? "Unidades",
                    ReferenciaOProyecto = "Alta de inventario / Registro inicial",
                    FechaMovimiento = DateTime.Now
                };
                _context.MovimientosInventario.Add(movimiento);

                await _context.SaveChangesAsync();

                TempData["Exito"] = $"Material \"{inventario.NombreProducto}\" registrado correctamente en el inventario.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al crear el registro: " + ex.Message;
                ViewBag.Productos = await _context.Productos.OrderBy(p => p.Nombre).ToListAsync();
                return View(inventario);
            }
        }

        // ==========================================
        // GET: /Inventario/Edit/5
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var item = await _context.Inventarios
                .Include(i => i.IdProductoNavigation)
                .FirstOrDefaultAsync(i => i.IdInventario == id);

            if (item == null)
            {
                TempData["Error"] = "El registro de inventario no fue encontrado.";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.Productos = await _context.Productos.OrderBy(p => p.Nombre).ToListAsync();
            return View(item);
        }

        // ==========================================
        // POST: /Inventario/Edit/5
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Inventario inventario)
        {
            if (id != inventario.IdInventario)
            {
                TempData["Error"] = "ID de inventario no coincide.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                var itemExistente = await _context.Inventarios
                    .Include(i => i.IdProductoNavigation)
                    .FirstOrDefaultAsync(i => i.IdInventario == id);

                if (itemExistente == null)
                {
                    TempData["Error"] = "El registro de inventario no fue encontrado.";
                    return RedirectToAction(nameof(Index));
                }

                // Detectar si hubo cambio de stock para registrar el movimiento
                int diferenciaStock = inventario.StockActual - itemExistente.StockActual;
                if (diferenciaStock != 0)
                {
                    var mov = new MovimientoInventario
                    {
                        Tipo = diferenciaStock > 0 ? "Entrada" : "Salida",
                        NombreProducto = itemExistente.NombreProducto ?? itemExistente.IdProductoNavigation?.Nombre ?? ("Material #" + itemExistente.IdInventario),
                        Cantidad = Math.Abs(diferenciaStock),
                        UnidadMedida = inventario.UnidadMedida ?? itemExistente.UnidadMedida ?? "Unidades",
                        ReferenciaOProyecto = diferenciaStock > 0 ? "Ajuste manual (Incremento)" : "Ajuste manual (Deducción)",
                        FechaMovimiento = DateTime.Now
                    };
                    _context.MovimientosInventario.Add(mov);
                }

                itemExistente.StockActual = inventario.StockActual;
                itemExistente.StockMinimo = inventario.StockMinimo;
                itemExistente.UnidadMedida = inventario.UnidadMedida;
                itemExistente.PrecioCompra = inventario.PrecioCompra;
                itemExistente.Ubicacion = inventario.Ubicacion;

                // Actualizar estado dinámicamente si no se forzó uno manual
                if (inventario.StockActual <= 0)
                {
                    itemExistente.Estado = "Agotado";
                }
                else if (inventario.StockActual <= inventario.StockMinimo)
                {
                    itemExistente.Estado = "Stock Bajo";
                }
                else
                {
                    itemExistente.Estado = string.IsNullOrWhiteSpace(inventario.Estado) ? "Disponible" : inventario.Estado;
                }

                itemExistente.FechaActualizacion = DateTime.Now;

                await _context.SaveChangesAsync();

                TempData["Exito"] = $"Registro \"{itemExistente.NombreProducto}\" actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Ocurrió un error al actualizar el registro: " + ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        // ==========================================
        // GET: /Inventario/ObtenerInventario/5 (AJAX para Modal)
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> ObtenerInventario(int id)
        {
            var item = await _context.Inventarios
                .Include(i => i.IdProductoNavigation)
                .FirstOrDefaultAsync(i => i.IdInventario == id);

            if (item == null)
            {
                return NotFound(new { success = false, mensaje = "Material no encontrado." });
            }

            return Json(new
            {
                success = true,
                id = item.IdInventario,
                idProducto = item.IdProducto,
                nombreProducto = item.NombreProducto ?? item.IdProductoNavigation?.Nombre ?? ("Material #" + item.IdInventario),
                stockActual = item.StockActual,
                stockMinimo = item.StockMinimo,
                unidadMedida = item.UnidadMedida,
                precioCompra = item.PrecioCompra,
                ubicacion = item.Ubicacion ?? "Bodega Principal",
                estado = item.Estado,
                categoria = item.IdProductoNavigation?.Categoria ?? "General"
            });
        }

        // ==========================================
        // POST: /Inventario/AjustarStock (Entrada/Salida Rápida)
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AjustarStock(int idInventario, int cantidad, string tipo, string? motivo)
        {
            try
            {
                var item = await _context.Inventarios
                    .Include(i => i.IdProductoNavigation)
                    .FirstOrDefaultAsync(i => i.IdInventario == idInventario);

                if (item == null)
                {
                    TempData["Error"] = "El registro de inventario no fue encontrado.";
                    return RedirectToAction(nameof(Index));
                }

                int cantidadAbs = Math.Abs(cantidad);
                if (cantidadAbs == 0)
                {
                    TempData["Error"] = "La cantidad para ajustar debe ser mayor a 0.";
                    return RedirectToAction(nameof(Index));
                }

                string tipoNormalizado = (tipo ?? "Entrada").Trim();
                if (tipoNormalizado.Equals("Salida", StringComparison.OrdinalIgnoreCase))
                {
                    if (item.StockActual < cantidadAbs)
                    {
                        TempData["Error"] = $"No hay suficiente stock para la salida. Stock disponible: {item.StockActual} {item.UnidadMedida}.";
                        return RedirectToAction(nameof(Index));
                    }
                    item.StockActual -= cantidadAbs;
                }
                else
                {
                    tipoNormalizado = "Entrada";
                    item.StockActual += cantidadAbs;
                }

                // Ajustar estado automáticamente
                if (item.StockActual <= 0)
                {
                    item.Estado = "Agotado";
                }
                else if (item.StockActual <= item.StockMinimo)
                {
                    item.Estado = "Stock Bajo";
                }
                else
                {
                    item.Estado = "Disponible";
                }

                item.FechaActualizacion = DateTime.Now;

                // Registrar en historial de movimientos
                var movimiento = new MovimientoInventario
                {
                    Tipo = tipoNormalizado,
                    NombreProducto = item.NombreProducto ?? item.IdProductoNavigation?.Nombre ?? ("Material #" + item.IdInventario),
                    Cantidad = cantidadAbs,
                    UnidadMedida = item.UnidadMedida,
                    ReferenciaOProyecto = !string.IsNullOrWhiteSpace(motivo) ? motivo.Trim() : (tipoNormalizado == "Entrada" ? "Reabastecimiento de material" : "Consumo en orden de taller"),
                    FechaMovimiento = DateTime.Now
                };

                _context.MovimientosInventario.Add(movimiento);
                await _context.SaveChangesAsync();

                TempData["Exito"] = $"Ajuste ({tipoNormalizado} de {cantidadAbs} {item.UnidadMedida}) aplicado a \"{item.NombreProducto}\". Nuevo stock: {item.StockActual}.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al ajustar stock: " + ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        // ==========================================
        // POST: /Inventario/CrearReposicion
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearReposicion(SolicitudReposicion solicitud)
        {
            try
            {
                solicitud.FechaCreacion = DateTime.Now;
                _context.SolicitudesReposicion.Add(solicitud);

                // Obtener nombre real del producto y unidad
                var prod = await _context.Productos.FindAsync(solicitud.ProductoId);
                var inv = await _context.Inventarios.FirstOrDefaultAsync(i => i.IdProducto == solicitud.ProductoId);

                string nombreReal = prod?.Nombre ?? inv?.NombreProducto ?? ("Producto #" + solicitud.ProductoId);
                string unidad = inv?.UnidadMedida ?? "Unidades";

                // Crear automáticamente el registro en el historial de movimientos
                var movimiento = new MovimientoInventario
                {
                    Tipo = "Entrada",
                    NombreProducto = nombreReal,
                    Cantidad = solicitud.Cantidad,
                    UnidadMedida = unidad,
                    ReferenciaOProyecto = $"Reposición solicitada ({solicitud.Motivo ?? "Stock Bajo"} - {solicitud.Prioridad ?? "Normal"})",
                    FechaMovimiento = DateTime.Now
                };

                _context.MovimientosInventario.Add(movimiento);
                await _context.SaveChangesAsync();

                TempData["Exito"] = $"Solicitud de reposición de {solicitud.Cantidad} {unidad} para \"{nombreReal}\" registrada exitosamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Error al registrar la reposición: " + ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        // ==========================================
        // POST: /Inventario/Delete/5
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                var item = await _context.Inventarios
                    .Include(i => i.IdProductoNavigation)
                    .FirstOrDefaultAsync(i => i.IdInventario == id);

                if (item == null)
                {
                    TempData["Error"] = "El registro de inventario no fue encontrado.";
                    return RedirectToAction(nameof(Index));
                }

                string nombreEliminado = item.NombreProducto ?? item.IdProductoNavigation?.Nombre ?? ("Material #" + item.IdInventario);

                // Registrar movimiento de baja
                if (item.StockActual > 0)
                {
                    var movimiento = new MovimientoInventario
                    {
                        Tipo = "Salida",
                        NombreProducto = nombreEliminado,
                        Cantidad = item.StockActual,
                        UnidadMedida = item.UnidadMedida,
                        ReferenciaOProyecto = "Baja de material / Registro eliminado",
                        FechaMovimiento = DateTime.Now
                    };
                    _context.MovimientosInventario.Add(movimiento);
                }

                _context.Inventarios.Remove(item);
                await _context.SaveChangesAsync();

                TempData["Exito"] = $"Registro \"{nombreEliminado}\" eliminado correctamente del inventario.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                TempData["Error"] = "No se pudo eliminar el registro: " + ex.Message;
                return RedirectToAction(nameof(Index));
            }
        }

        // ==========================================
        // GET: /Inventario/ExportarExcel
        // ==========================================
        [HttpGet]
        public async Task<IActionResult> ExportarExcel()
        {
            var inventario = await _context.VistaInventario
                .OrderBy(i => i.NombreProducto)
                .ToListAsync();

            var productos = await _context.Productos.ToListAsync();
            var catDict = productos
                .Where(p => !string.IsNullOrEmpty(p.Categoria))
                .ToDictionary(p => p.IdProducto, p => p.Categoria!);

            using var workbook = new XLWorkbook();
            var worksheet = workbook.Worksheets.Add("Inventario Carpintec");

            // Encabezado
            worksheet.Cell(1, 1).Value = "REPORTE GENERAL DE INVENTARIO - CARPINTEC";
            worksheet.Range(1, 1, 1, 10).Merge().Style
                .Font.SetBold(true)
                .Font.SetFontSize(14)
                .Font.SetFontColor(XLColor.White)
                .Fill.SetBackgroundColor(XLColor.FromHtml("#442A22"))
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

            worksheet.Cell(2, 1).Value = $"Generado el: {DateTime.Now:dd/MM/yyyy hh:mm tt}";
            worksheet.Range(2, 1, 2, 10).Merge().Style
                .Font.SetItalic(true)
                .Font.SetFontSize(10)
                .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);

            // Columnas
            string[] columnas = { "ID / Ref", "Producto / Material", "Categoría", "Stock Actual", "Stock Mínimo", "Unidad", "Precio Compra", "Valor Total", "Ubicación", "Estado" };
            for (int i = 0; i < columnas.Length; i++)
            {
                var cell = worksheet.Cell(4, i + 1);
                cell.Value = columnas[i];
                cell.Style.Font.SetBold(true)
                    .Font.SetFontColor(XLColor.Black)
                    .Fill.SetBackgroundColor(XLColor.FromHtml("#D2B48C"))
                    .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
            }

            int fila = 5;
            foreach (var item in inventario)
            {
                string categoria = catDict.ContainsKey(item.IdProducto) ? catDict[item.IdProducto] : "General";
                decimal valorTotal = item.StockActual * item.PrecioCompra;

                worksheet.Cell(fila, 1).Value = item.IdInventario;
                worksheet.Cell(fila, 2).Value = item.NombreProducto ?? ("Producto #" + item.IdProducto);
                worksheet.Cell(fila, 3).Value = categoria;
                worksheet.Cell(fila, 4).Value = item.StockActual;
                worksheet.Cell(fila, 5).Value = item.StockMinimo;
                worksheet.Cell(fila, 6).Value = item.UnidadMedida;
                worksheet.Cell(fila, 7).Value = item.PrecioCompra;
                worksheet.Cell(fila, 7).Style.NumberFormat.Format = "$#,##0.00";
                worksheet.Cell(fila, 8).Value = valorTotal;
                worksheet.Cell(fila, 8).Style.NumberFormat.Format = "$#,##0.00";
                worksheet.Cell(fila, 9).Value = item.Ubicacion ?? "Bodega Principal";
                worksheet.Cell(fila, 10).Value = item.Estado;

                fila++;
            }

            worksheet.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            var content = stream.ToArray();

            return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Inventario_Carpintec_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
        }
    }
}
