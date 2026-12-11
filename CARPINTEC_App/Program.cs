using CARPINTEC_App.Data;
using CARPINTEC_App.Filters;
using CARPINTEC_App.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// =========================
// Servicios MVC y Filtro Global Anti-Caché / Sesión
// =========================
builder.Services.AddScoped<NoCacheAndSessionFilter>();
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.AddService<NoCacheAndSessionFilter>();
});

// =========================
// Base de datos
// =========================
string connectionString =
    builder.Configuration.GetConnectionString("ConexionSQL")!;

builder.Services.AddDbContext<CarpintecContext>(options =>
    options.UseSqlServer(connectionString));

// =========================
// Registrar servicios
// =========================
builder.Services.AddSingleton<SecurityGuardService>();
builder.Services.AddScoped<TokenService>();

// Servicio del Chatbot Administrativo (ERP y Base de Datos)
builder.Services.AddScoped<ChatbotService>();

// Servicio del Chatbot Público (Visitantes de la Página Web)
builder.Services.AddScoped<ChatbotPublicoService>();
// =========================
// Configuración JWT
// =========================
var jwtConfig = builder.Configuration.GetSection("Jwt");

var clave = Encoding.UTF8.GetBytes(
    jwtConfig["ClaveSecreta"]!
);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme =
        JwtBearerDefaults.AuthenticationScheme;

    options.DefaultChallengeScheme =
        JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,

        ValidIssuer = jwtConfig["Emisor"],
        ValidAudience = jwtConfig["Audiencia"],

        IssuerSigningKey =
            new SymmetricSecurityKey(clave),

        ClockSkew = TimeSpan.Zero
    };

    // =========================
    // Obtener JWT desde Cookie
    // =========================
    options.Events = new JwtBearerEvents
    {
        // Obtener el JWT desde la cookie
        OnMessageReceived = context =>
        {
            context.Token =
                context.Request.Cookies["tokenJwt"];

            return Task.CompletedTask;
        },

        // Validar que el token no haya sido revocado al cerrar sesión y la sesión siga activa
        OnTokenValidated = context =>
        {
            var guard = context.HttpContext.RequestServices.GetRequiredService<SecurityGuardService>();
            var jti = context.Principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
            if (guard.IsTokenRevoked(jti))
            {
                context.Fail("Token revocado al cerrar sesión.");
                return Task.CompletedTask;
            }

            int? idUsuarioSession = context.HttpContext.Session.GetInt32("IdUsuario");
            if (!idUsuarioSession.HasValue || idUsuarioSession.Value <= 0)
            {
                context.Fail("La sesión ha finalizado.");
            }

            return Task.CompletedTask;
        },

        // Si no hay JWT válido, regresar al Login (o 401 si es petición AJAX)
        OnChallenge = context =>
        {
            context.HandleResponse();

            context.Response.Cookies.Delete("tokenJwt", new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                Secure = false,
                SameSite = SameSiteMode.Strict
            });
            context.Response.Cookies.Delete(".AspNetCore.Session", new CookieOptions
            {
                Path = "/"
            });
            context.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate, max-age=0";
            context.Response.Headers["Pragma"] = "no-cache";
            context.Response.Headers["Expires"] = "-1";

            bool isAjax = context.Request.Headers["X-Requested-With"] == "XMLHttpRequest" ||
                          context.Request.Headers.Accept.ToString().Contains("application/json");

            if (isAjax)
            {
                context.Response.StatusCode = 401;
                context.Response.ContentType = "application/json";
                return context.Response.WriteAsync("{\"success\":false,\"mensaje\":\"Sesión finalizada o no autorizada. Por favor inicia sesión.\"}");
            }

            context.Response.Redirect("/Login");

            return Task.CompletedTask;
        }
    };
});

// =========================
// Autorización
// =========================
builder.Services.AddAuthorization();

// =========================
// Sesión
// =========================
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);

    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// =========================
// Construir aplicación
// =========================
var app = builder.Build();

// =========================
// Inicialización de imágenes de catálogo (Escritorios y Muebles)
// =========================
try
{
    var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
    var imagesDir = Path.Combine(webRoot, "images");
    if (Directory.Exists(imagesDir))
    {
        var destEscritorio = Path.Combine(imagesDir, "escritorio.jpeg");
        var destMesac = Path.Combine(imagesDir, "mesac.jpeg");
        var brainImage = @"C:\Users\danav\.gemini\antigravity-ide\brain\991df03f-c337-43fe-9ea4-3b5076d53547\escritorio_madera_1792171003144.jpg";

        if (File.Exists(brainImage))
        {
            File.Copy(brainImage, destEscritorio, true);
            File.Copy(brainImage, destMesac, true);
        }
        else if (!File.Exists(destEscritorio))
        {
            using var http = new System.Net.Http.HttpClient();
            var imgBytes = http.GetByteArrayAsync("https://images.unsplash.com/photo-1518455027359-f3f8164ba6bd?w=800").GetAwaiter().GetResult();
            File.WriteAllBytes(destEscritorio, imgBytes);
            File.WriteAllBytes(destMesac, imgBytes);
        }
    }
}
catch
{
    // Manejo silencioso si ocurre contingencia en arranque
}

// =========================
// Inicialización segura de esquema para vacaciones
// =========================
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CarpintecContext>();
    db.Database.ExecuteSqlRaw(@"
        IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('Empleado') AND name = 'FechaInicioVacaciones')
        BEGIN
            ALTER TABLE Empleado ADD FechaInicioVacaciones DATE NULL;
        END
        IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('Empleado') AND name = 'FechaFinVacaciones')
        BEGIN
            ALTER TABLE Empleado ADD FechaFinVacaciones DATE NULL;
        END
        IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('Empleado') AND name = 'FechaInicioEstado')
        BEGIN
            ALTER TABLE Empleado ADD FechaInicioEstado DATE NULL;
        END
        IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('Empleado') AND name = 'FechaFinEstado')
        BEGIN
            ALTER TABLE Empleado ADD FechaFinEstado DATE NULL;
        END
        IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('Empleado') AND name = 'IdUsuario')
        BEGIN
            ALTER TABLE Empleado ADD IdUsuario INT NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Empleado_Usuario')
            BEGIN
                ALTER TABLE Empleado ADD CONSTRAINT FK_Empleado_Usuario FOREIGN KEY (IdUsuario) REFERENCES Usuario(IdUsuario);
            END
        END
        IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'MensajeContacto')
        BEGIN
            CREATE TABLE MensajeContacto (
                IdMensajeContacto INT IDENTITY(1,1) PRIMARY KEY,
                Nombre NVARCHAR(100) NOT NULL,
                Correo NVARCHAR(100) NOT NULL,
                Asunto NVARCHAR(150) NOT NULL,
                Mensaje NVARCHAR(1000) NOT NULL,
                Estado NVARCHAR(30) NOT NULL DEFAULT 'Nuevo',
                FechaEnvio DATETIME NOT NULL DEFAULT GETDATE()
            );
        END
    ");
}
catch
{
    // Se ignora si la base de datos aún no está inicializada o se ejecuta offline
}

// =========================
// Pipeline HTTP
// =========================
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseRouting();

// =========================
// Sesión
// =========================
app.UseSession();

// =========================
// Autenticación JWT
// =========================
app.UseAuthentication();

// =========================
// Autorización
// =========================
app.UseAuthorization();

// =========================
// Rutas
// =========================
app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();