using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api;
using Tunelo.Api.Data;
using Tunelo.Api.Endpoints;
using Tunelo.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<TuneloOptions>(builder.Configuration.GetSection("Tunelo"));
builder.Services.AddDbContext<TuneloDb>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Tunelo")
                ?? throw new InvalidOperationException("Defina ConnectionStrings__Tunelo")));

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddSingleton<PrimeiroAcesso>();
builder.Services.AddSingleton<AcessoRoteador>();
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<ChapSecrets>();
builder.Services.AddSingleton<Impressora>();
builder.Services.AddSingleton<Despachante>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Despachante>());
builder.Services.AddHostedService<MonitorPontos>();

// A API fica atrás do Caddy: usa o IP real do cliente (X-Forwarded-For)
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// Limita tentativas de login/primeiro acesso: 10 por minuto por IP
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AuthApi.PoliticaLimite, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

// Em desenvolvimento o painel roda no Vite (porta 5173)
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

var opt = app.Services.GetRequiredService<IOptions<TuneloOptions>>().Value;
if (opt.InternalSecret.Length < 16)
    throw new InvalidOperationException("Tunelo__InternalSecret precisa ter pelo menos 16 caracteres (INTERNAL_SECRET no .env)");

await PrepararBancoAsync(app);

// Porta da ponte: tudo que chega nela vai para o painel web do roteador (ver PonteRoteador)
app.MapWhen(ctx => ctx.Connection.LocalPort == opt.PontePorta, ponte => ponte.Run(PonteRoteador.Atender));

app.UseForwardedHeaders();
app.UseRateLimiter();
if (app.Environment.IsDevelopment()) app.UseCors();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", servico = "tunelo" }));
AuthApi.Map(app);
ImpressoesApi.Map(app);
AdminApi.Map(app);
InternoApi.Map(app);

app.Run();

// Cria o banco (aguardando o Postgres subir), gera o chap-secrets inicial e,
// se ainda não houver administrador, o código de primeiro acesso.
static async Task PrepararBancoAsync(WebApplication app)
{
    var log = app.Services.GetRequiredService<ILogger<Program>>();
    for (var tentativa = 1; ; tentativa++)
    {
        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
            await db.Database.EnsureCreatedAsync();
            await scope.ServiceProvider.GetRequiredService<ChapSecrets>().SincronizarAsync(db);
            db.Registrar(TiposEvento.Sistema, "Serviço iniciado");
            await db.SaveChangesAsync();

            if (!await db.Usuarios.AnyAsync())
                app.Services.GetRequiredService<PrimeiroAcesso>().Gerar();
            return;
        }
        catch (Exception ex) when (tentativa < 30)
        {
            log.LogWarning("Banco indisponível ({Erro}). Nova tentativa em 2s...", ex.Message);
            await Task.Delay(2000);
        }
    }
}
