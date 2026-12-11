using System;
using System.ComponentModel.DataAnnotations;

namespace CARPINTEC_App.Models
{
    public class MensajeContacto
    {
        [Key]
        public int IdMensajeContacto { get; set; }

        [Required]
        [StringLength(100)]
        public string Nombre { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string Correo { get; set; } = string.Empty;

        [Required]
        [StringLength(150)]
        public string Asunto { get; set; } = string.Empty;

        [Required]
        [StringLength(1000)]
        public string Mensaje { get; set; } = string.Empty;

        public string Estado { get; set; } = "Nuevo";

        public DateTime FechaEnvio { get; set; } = DateTime.Now;
    }
}
