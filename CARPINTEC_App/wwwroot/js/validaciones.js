// ============================================================================
// CARPINTEC - Validaciones de Formularios, Bloqueo de Números y Seguridad
// ============================================================================
(function () {
    'use strict';

    // Regex Unicode compatible con navegadores modernos (letras, acentos, ñ, espacio, guión y apóstrofe)
    const REGEX_SOLO_LETRAS = /^[\p{L}\s'\-]+$/u;
    const REGEX_NO_LETRAS_GLOBAL = /[^\p{L}\s'\-]/gu;
    const REGEX_DIGITO = /\d/;
    const REGEX_EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
    const REGEX_TELEFONO = /^[\d\s\-\+\(\)]{7,20}$/;
    const REGEX_CONTRASENA_FUERTE = /^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[@$!%*?&.#_-])[A-Za-z\d@$!%*?&.#_-]{8,}$/;

    window.CarpintecValidacion = {
        esNombreValido: function (val) {
            if (!val) return false;
            const clean = val.trim();
            return clean.length >= 2 && clean.length <= 100 && !REGEX_DIGITO.test(clean) && REGEX_SOLO_LETRAS.test(clean);
        },
        esCorreoValido: function (val) {
            if (!val) return false;
            return REGEX_EMAIL.test(val.trim());
        },
        esTelefonoValido: function (val, obligatorio) {
            if (!val || !val.trim()) return !obligatorio;
            const digits = val.replace(/\D/g, '');
            return digits.length >= 7 && digits.length <= 15 && REGEX_TELEFONO.test(val.trim());
        },
        esDocumentoValido: function (val, obligatorio) {
            if (!val || !val.trim()) return !obligatorio;
            return /^\d{5,15}$/.test(val.trim());
        },
        esContrasenaFuerte: function (val) {
            return !!val && REGEX_CONTRASENA_FUERTE.test(val);
        },
        limpiarSinNumeros: function (val) {
            return (val || '').replace(/\d+/g, '').replace(REGEX_NO_LETRAS_GLOBAL, '');
        }
    };

    // 1. Bloquear caché Back/Forward (bfcache) en páginas privadas autenticadas
    window.addEventListener('pageshow', function (event) {
        const ruta = (window.location.pathname || '').toLowerCase();
        const esPublica = ruta === '/' || ruta === '/home' || ruta.startsWith('/home/') ||
                          ruta.startsWith('/login') || ruta.startsWith('/registro') || ruta.startsWith('/recuperar');
        if (event.persisted && !esPublica) {
            window.location.reload();
        }
    });

    // 2. Identificar si un input corresponde a Nombre o Apellido de persona (excluyendo empresa o producto)
    function esCampoNombrePersona(el) {
        if (!el || el.tagName !== 'INPUT') return false;
        const type = (el.getAttribute('type') || 'text').toLowerCase();
        if (type !== 'text' && type !== '') return false;
        if (el.getAttribute('data-solo-letras') === 'true') return true;
        if (el.getAttribute('data-solo-letras') === 'false') return false;

        const attr = ((el.getAttribute('name') || '') + ' ' + (el.id || '')).toLowerCase();
        if (!attr) return false;

        // Excluir explícitamente empresa, producto, usuario-login u otros
        if (attr.includes('empresa') || attr.includes('producto') || attr.includes('username') || attr.includes('role-select')) {
            return false;
        }

        return /\b(nombre|apellido|nombrecliente|client-name|modal-client-name|txtcliente|card-titular|card-titular-micot|contacto-nombre)\b/.test(attr) ||
               /^(editnombre|editapellido|editarnombre|editarapellido|vernombre|verapellido)$/i.test((el.id || '').trim());
    }

    function mostrarAvisoCampo(el, mensaje) {
        if (!el || !el.parentElement) return;
        let feedback = el.parentElement.querySelector('.carpintec-field-hint');
        if (!feedback) {
            feedback = document.createElement('small');
            feedback.className = 'carpintec-field-hint';
            feedback.style.cssText = 'display:block;color:#b91c1c;font-size:11px;font-weight:600;margin-top:3px;';
            el.insertAdjacentElement('afterend', feedback);
        }
        feedback.textContent = mensaje;
        clearTimeout(el._hintTimer);
        el._hintTimer = setTimeout(() => {
            if (feedback && feedback.textContent === mensaje) {
                feedback.textContent = '';
            }
        }, 2800);
    }

    function limpiarAvisoCampo(el) {
        if (!el || !el.parentElement) return;
        const feedback = el.parentElement.querySelector('.carpintec-field-hint');
        if (feedback) feedback.textContent = '';
    }

    function protegerCampoSoloLetras(el) {
        if (!el || el._soloLetrasBound) return;
        el._soloLetrasBound = true;

        el.setAttribute('pattern', '[A-Za-zÁÉÍÓÚáéíóúÑñÜü\'\\-\\s]{2,100}');
        el.setAttribute('title', 'Solo se permiten letras y espacios. No ingrese números.');

        // Evitar teclas numéricas al presionar
        el.addEventListener('keydown', function (e) {
            if (e.ctrlKey || e.metaKey || e.altKey) return;
            if (e.key && e.key.length === 1 && REGEX_DIGITO.test(e.key)) {
                e.preventDefault();
                mostrarAvisoCampo(el, 'No se permiten números en este campo.');
            }
        });

        // Limpiar cualquier número pegado o ingresado por autocompletado/móvil
        el.addEventListener('input', function () {
            const original = el.value;
            const limpio = original.replace(/\d+/g, '').replace(REGEX_NO_LETRAS_GLOBAL, '');
            if (original !== limpio) {
                const pos = el.selectionStart;
                el.value = limpio;
                if (typeof pos === 'number') {
                    const diff = original.length - limpio.length;
                    el.setSelectionRange(Math.max(0, pos - diff), Math.max(0, pos - diff));
                }
                mostrarAvisoCampo(el, 'Se eliminaron números o caracteres no válidos. Ingresa solo letras.');
            } else {
                limpiarAvisoCampo(el);
            }
            el.setCustomValidity('');
        });

        el.addEventListener('blur', function () {
            const val = el.value.trim();
            if (val && !window.CarpintecValidacion.esNombreValido(val)) {
                el.setCustomValidity('Ingrese solo letras (mínimo 2 caracteres, sin números).');
                mostrarAvisoCampo(el, 'Debe contener al menos 2 letras y ningún número.');
            } else {
                el.setCustomValidity('');
            }
        });
    }

    function inicializarProtecciones(root) {
        const container = root || document;
        container.querySelectorAll('input').forEach(function (input) {
            if (esCampoNombrePersona(input)) {
                protegerCampoSoloLetras(input);
            }
        });

        // Protección básica anti doble envío en formularios tradicionales
        container.querySelectorAll('form').forEach(function (form) {
            if (form._doubleSubmitBound) return;
            form._doubleSubmitBound = true;

            form.addEventListener('submit', function (e) {
                // Validar campos de nombre/apellido dentro del form antes de enviar
                const nameInputs = form.querySelectorAll('input');
                for (const inp of nameInputs) {
                    if (esCampoNombrePersona(inp) && inp.offsetParent !== null && !inp.disabled) {
                        const v = (inp.value || '').trim();
                        if ((inp.hasAttribute('required') && !v) || (v && !window.CarpintecValidacion.esNombreValido(v))) {
                            inp.setCustomValidity('Ingrese un nombre/apellido válido (solo letras, sin números).');
                            inp.reportValidity();
                            e.preventDefault();
                            return;
                        }
                        inp.setCustomValidity('');
                    }
                }

                // Evitar doble submit en formularios POST tradicionales (no AJAX manuales)
                const method = (form.getAttribute('method') || 'get').toLowerCase();
                if (method === 'post' && !form.hasAttribute('onsubmit') && !form.dataset.allowMultiSubmit) {
                    if (form.dataset.submitting === 'true') {
                        e.preventDefault();
                        return;
                    }
                    if (typeof form.checkValidity === 'function' && !form.checkValidity()) {
                        return;
                    }
                    form.dataset.submitting = 'true';
                    const submitBtns = form.querySelectorAll('button[type="submit"], input[type="submit"]');
                    submitBtns.forEach(function (btn) {
                        btn.dataset.originalText = btn.innerHTML || btn.value;
                        btn.disabled = true;
                        btn.style.opacity = '0.7';
                    });
                    // Seguridad: restaurar si la navegación fuera cancelada
                    setTimeout(function () {
                        form.dataset.submitting = 'false';
                        submitBtns.forEach(function (btn) {
                            btn.disabled = false;
                            btn.style.opacity = '';
                        });
                    }, 8000);
                }
            });
        });
    }

    document.addEventListener('DOMContentLoaded', function () {
        inicializarProtecciones(document);
    });

    window.inicializarValidacionesCarpintec = inicializarProtecciones;
})();
