using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;
using Tunelo.Api.Services;

namespace Tunelo.Api.Endpoints;

public sealed record SetupRequest(string Nome, string Login, string Senha, string Codigo);
public sealed record LoginRequest(string Login, string Senha);
public sealed record TrocarSenhaRequest(string SenhaAtual, string NovaSenha);
public sealed record NovoUsuarioRequest(string Nome, string Login, string Senha);
public sealed record SessaoDto(string Token, DateTime ExpiraEm, UsuarioDto Usuario);
public sealed record UsuarioDto(Guid Id, string Nome, string Login, DateTime CriadoEm, DateTime? UltimoLoginEm)
{
    public static UsuarioDto De(Usuario u) => new(u.Id, u.Nome, u.Login, u.CriadoEm, u.UltimoLoginEm);
}

/// <summary>Primeiro acesso (criação do admin), login, logout e usuários do painel.</summary>
public static class AuthApi
{
    public const string PoliticaLimite = "auth";

    public static void Map(WebApplication app)
    {
        // ---- primeiro acesso ----
        app.MapGet("/api/setup/status", async (TuneloDb db) =>
            Results.Ok(new { precisaSetup = !await db.Usuarios.AnyAsync() }));

        app.MapPost("/api/setup", async (SetupRequest req, TuneloDb db, PrimeiroAcesso primeiro, IOptions<TuneloOptions> opt) =>
        {
            if (await db.Usuarios.AnyAsync())
                return Results.Conflict(new { erro = "o administrador já foi criado" });
            if (!primeiro.Conferir(req.Codigo))
                return Results.BadRequest(new { erro = "código de instalação inválido (veja: docker compose logs api)" });
            if (Validar(req.Nome, req.Login, req.Senha) is { } erro)
                return Results.BadRequest(new { erro });

            var u = new Usuario { Nome = req.Nome.Trim(), Login = req.Login.Trim().ToLowerInvariant(), SenhaHash = Seguranca.HashSenha(req.Senha) };
            db.Usuarios.Add(u);
            db.Registrar(TiposEvento.Sistema, $"Primeiro acesso: administrador '{u.Login}' criado");
            var sessao = await NovaSessao(db, u, opt.Value);
            primeiro.Encerrar();
            return Results.Ok(sessao);
        }).RequireRateLimiting(PoliticaLimite);

        // ---- login ----
        app.MapPost("/api/auth/login", async (LoginRequest req, TuneloDb db, IOptions<TuneloOptions> opt) =>
        {
            var login = req.Login?.Trim().ToLowerInvariant() ?? "";
            var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Login == login);
            if (u is null || !Seguranca.ConferirSenha(req.Senha ?? "", u.SenhaHash))
            {
                db.Registrar(TiposEvento.Sistema, $"Tentativa de login falhou para '{login}'", "aviso");
                await db.SaveChangesAsync();
                return Results.Json(new { erro = "usuário ou senha inválidos" }, statusCode: 401);
            }
            u.UltimoLoginEm = DateTime.UtcNow;
            return Results.Ok(await NovaSessao(db, u, opt.Value));
        }).RequireRateLimiting(PoliticaLimite);

        // ---- área logada ----
        var g = app.MapGroup("/api/auth").ExigirAdmin();

        g.MapGet("/eu", (HttpContext http) => UsuarioDto.De((Usuario)http.Items[Seguranca.ItemUsuario]!));

        g.MapPost("/logout", async (HttpContext http, TuneloDb db) =>
        {
            var token = http.Request.Headers.Authorization.ToString()[7..].Trim();
            var hash = Seguranca.Sha256(token);
            await db.Sessoes.Where(s => s.TokenHash == hash).ExecuteDeleteAsync();
            return Results.NoContent();
        });

        g.MapPost("/senha", async (TrocarSenhaRequest req, HttpContext http, TuneloDb db) =>
        {
            var eu = (Usuario)http.Items[Seguranca.ItemUsuario]!;
            var u = await db.Usuarios.FindAsync(eu.Id);
            if (u is null || !Seguranca.ConferirSenha(req.SenhaAtual, u.SenhaHash))
                return Results.BadRequest(new { erro = "senha atual incorreta" });
            if (req.NovaSenha is null || req.NovaSenha.Length < 10)
                return Results.BadRequest(new { erro = "a nova senha precisa ter pelo menos 10 caracteres" });
            u.SenhaHash = Seguranca.HashSenha(req.NovaSenha);
            // derruba as outras sessões
            var atual = Seguranca.Sha256(http.Request.Headers.Authorization.ToString()[7..].Trim());
            await db.Sessoes.Where(s => s.UsuarioId == u.Id && s.TokenHash != atual).ExecuteDeleteAsync();
            db.Registrar(TiposEvento.Sistema, $"'{u.Login}' trocou a senha");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        g.MapGet("/usuarios", async (TuneloDb db) =>
            (await db.Usuarios.OrderBy(u => u.CriadoEm).ToListAsync()).Select(UsuarioDto.De));

        g.MapPost("/usuarios", async (NovoUsuarioRequest req, HttpContext http, TuneloDb db) =>
        {
            if (Validar(req.Nome, req.Login, req.Senha) is { } erro) return Results.BadRequest(new { erro });
            var login = req.Login.Trim().ToLowerInvariant();
            if (await db.Usuarios.AnyAsync(u => u.Login == login)) return Results.Conflict(new { erro = "login já existe" });
            var u = new Usuario { Nome = req.Nome.Trim(), Login = login, SenhaHash = Seguranca.HashSenha(req.Senha) };
            db.Usuarios.Add(u);
            db.Registrar(TiposEvento.Sistema, $"Administrador '{login}' criado por '{((Usuario)http.Items[Seguranca.ItemUsuario]!).Login}'");
            await db.SaveChangesAsync();
            return Results.Ok(UsuarioDto.De(u));
        });

        g.MapDelete("/usuarios/{id:guid}", async (Guid id, HttpContext http, TuneloDb db) =>
        {
            var eu = (Usuario)http.Items[Seguranca.ItemUsuario]!;
            if (eu.Id == id) return Results.BadRequest(new { erro = "você não pode remover a si mesmo" });
            var u = await db.Usuarios.FindAsync(id);
            if (u is null) return Results.NotFound();
            db.Usuarios.Remove(u);
            db.Registrar(TiposEvento.Sistema, $"Administrador '{u.Login}' removido por '{eu.Login}'", "aviso");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static string? Validar(string? nome, string? login, string? senha)
    {
        if (string.IsNullOrWhiteSpace(nome)) return "nome é obrigatório";
        if (string.IsNullOrWhiteSpace(login) || login.Trim().Length < 3) return "login precisa ter pelo menos 3 caracteres";
        if (senha is null || senha.Length < 10) return "a senha precisa ter pelo menos 10 caracteres";
        return null;
    }

    private static async Task<SessaoDto> NovaSessao(TuneloDb db, Usuario u, TuneloOptions opt)
    {
        var token = Seguranca.NovoToken("ses_");
        var sessao = new Sessao
        {
            UsuarioId = u.Id,
            TokenHash = Seguranca.Sha256(token),
            ExpiraEm = DateTime.UtcNow.AddDays(opt.SessaoDias),
        };
        db.Sessoes.Add(sessao);
        // limpa sessões vencidas de quebra
        await db.Sessoes.Where(s => s.ExpiraEm < DateTime.UtcNow).ExecuteDeleteAsync();
        await db.SaveChangesAsync();
        return new SessaoDto(token, sessao.ExpiraEm, UsuarioDto.De(u));
    }
}
