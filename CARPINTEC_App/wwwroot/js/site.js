/* ============================================================================
 * Archivo modificado: wwwroot/js/site.js
 * Cambio responsive realizado:
 *   - Control global del menú hamburguesa del Sidebar en pantallas pequeñas
 *     (abrir/cerrar drawer, cierre con backdrop, botón X, tecla Escape y al
 *     seleccionar una ruta en móviles/tablets).
 *   - Envoltorio automático (.carpintec-table-wrap) para tablas sin contenedor
 *     scroll horizontal en vistas que heredan _Layout.cshtml.
 * Por qué fue necesario:
 *   - Permitir navegación fluida en celulares y tablets sin desbordar tablas.
 * Confirmación:
 *   - No altera ninguna lógica de negocio, peticiones HTTP ni controladores.
 * ============================================================================ */

(function () {
    document.addEventListener('DOMContentLoaded', function () {
        var sidebar = document.getElementById('sidebarCarpintec');
        var backdrop = document.getElementById('sidebarBackdrop');
        var btnToggle = document.getElementById('btnSidebarToggle');
        var btnClose = document.getElementById('btnSidebarClose');

        function openSidebar() {
            if (!sidebar) return;
            sidebar.classList.add('open');
            if (backdrop) backdrop.classList.add('active');
            if (btnToggle) btnToggle.setAttribute('aria-expanded', 'true');
            document.body.style.overflow = 'hidden';
        }

        function closeSidebar() {
            if (!sidebar) return;
            sidebar.classList.remove('open');
            if (backdrop) backdrop.classList.remove('active');
            if (btnToggle) btnToggle.setAttribute('aria-expanded', 'false');
            document.body.style.overflow = '';
        }

        if (btnToggle) {
            btnToggle.addEventListener('click', function () {
                if (sidebar && sidebar.classList.contains('open')) {
                    closeSidebar();
                } else {
                    openSidebar();
                }
            });
        }

        if (btnClose) {
            btnClose.addEventListener('click', closeSidebar);
        }

        if (backdrop) {
            backdrop.addEventListener('click', closeSidebar);
        }

        if (sidebar) {
            sidebar.querySelectorAll('a.nav-link, a.btn').forEach(function (link) {
                link.addEventListener('click', function () {
                    if (window.innerWidth < 992) {
                        closeSidebar();
                    }
                });
            });
        }

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && sidebar && sidebar.classList.contains('open')) {
                closeSidebar();
            }
        });

        window.addEventListener('resize', function () {
            if (window.innerWidth >= 992 && sidebar && sidebar.classList.contains('open')) {
                closeSidebar();
            }
        });

        // Asegura que toda tabla dentro del contenido principal tenga scroll horizontal táctil si lo requiere
        var contentArea = document.querySelector('.carpintec-content');
        if (contentArea) {
            contentArea.querySelectorAll('table').forEach(function (table) {
                var parent = table.parentElement;
                if (parent && !parent.classList.contains('table-responsive') && !parent.classList.contains('overflow-x-auto') && !parent.classList.contains('carpintec-table-wrap')) {
                    var wrapper = document.createElement('div');
                    wrapper.className = 'carpintec-table-wrap';
                    parent.insertBefore(wrapper, table);
                    wrapper.appendChild(table);
                }
            });
        }
    });
})();
