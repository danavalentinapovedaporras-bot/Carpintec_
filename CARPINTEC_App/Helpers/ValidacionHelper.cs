using System.Net.Mail;
using System.Text.RegularExpressions;

namespace CARPINTEC_App.Helpers
{
    /// <summary>
    /// Utilidades centralizadas de validación de formularios en el servidor.
    /// Garantiza consistencia con las reglas del cliente (sin números en nombres/apellidos, correos, teléfonos y contraseñas).
    /// </summary>
    public static class ValidacionHelper
    {
        // Solo letras Unicode y marcas diacríticas, con espacios entre palabras. PROHÍBE números y símbolos.
        private static readonly Regex RegexSoloLetras = new(@"^[\p{L}\p{M}]+(?: +[\p{L}\p{M}]+)*$", RegexOptions.Compiled);
        private static readonly Regex RegexDigitos = new(@"^\d+$", RegexOptions.Compiled);
        private static readonly Regex RegexContrasenaSegura = new(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[@$!%*?&.#_-])[A-Za-z\d@$!%*?&.#_-]{8,}$", RegexOptions.Compiled);

        public static bool EsNombreOApellidoValido(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return false;
            string limpio = valor.Trim();
            if (limpio.Length < 2 || limpio.Length > 100) return false;
            if (limpio.Any(char.IsDigit)) return false;
            return RegexSoloLetras.IsMatch(limpio);
        }

        public static string LimpiarNombreSinNumeros(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return string.Empty;
            return Regex.Replace(valor.Trim(), @"[^\p{L}\p{M} ]", "");
        }

        public static bool EsCorreoValido(string? correo)
        {
            if (string.IsNullOrWhiteSpace(correo)) return false;
            string limpio = correo.Trim();
            if (limpio.Length > 100) return false;
            try
            {
                var addr = new MailAddress(limpio);
                return addr.Address == limpio && limpio.Contains('.');
            }
            catch
            {
                return false;
            }
        }

        public static bool EsTelefonoValido(string? telefono, bool obligatorio = false)
        {
            if (string.IsNullOrWhiteSpace(telefono)) return !obligatorio;
            string digitos = Regex.Replace(telefono, @"[\s\-\(\)\+]", "");
            return digitos.Length >= 7 && digitos.Length <= 15 && RegexDigitos.IsMatch(digitos);
        }

        public static bool EsDocumentoValido(string? documento, bool obligatorio = false)
        {
            if (string.IsNullOrWhiteSpace(documento)) return !obligatorio;
            string limpio = documento.Trim();
            return limpio.Length >= 5 && limpio.Length <= 15 && RegexDigitos.IsMatch(limpio);
        }

        public static bool EsContrasenaSegura(string? password)
        {
            if (string.IsNullOrWhiteSpace(password)) return false;
            return RegexContrasenaSegura.IsMatch(password);
        }
    }
}
