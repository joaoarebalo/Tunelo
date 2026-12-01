using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;

namespace Tunelo.Api;

public static class Seguranca
{
    public const string ItemOrigem = "tunelo.origem";
    public const string ItemUsuario = "tunelo.usuario";

    public static string Sha256(string valor) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));

    public static bool Igual(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>Token aleatório: prefixo + 32 bytes (base64url).</summary>
    public static string NovoToken(string prefixo = "tun_") =>
        prefixo + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Senha L2TP só com letras e números (roteadores domésticos e o chap-secrets se dão melhor assim).</summary>
    public static string NovaSenha(int tamanho = 16)
    {
        const string alfabeto = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return RandomNumberGenerator.GetString(alfabeto, tamanho);
    }

    // ---------- senhas do painel (PBKDF2-SHA256) ----------
    private const int Iteracoes = 210_000;

    public static string HashSenha(string senha)
    {
        var sal = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(senha, sal, Iteracoes, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iteracoes}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }

    public static bool ConferirSenha(string senha, string armazenado)
    {
        var p = armazenado.Split('$');
        if (p.Length != 4 || p[0] != "pbkdf2-sha256" || !int.TryParse(p[1], out var iter)) return false;
        var sal = Convert.FromBase64String(p[2]);
        var esperado = Convert.FromBase64String(p[3]);
        var hash = Rfc2898DeriveBytes.Pbkdf2(senha, sal, iter, HashAlgorithmName.SHA256, esperado.Length);
        return CryptographicOperations.FixedTimeEquals(hash, esperado);
    }

    // ---------- filtros de autorização ----------
    private static string? Bearer(HttpContext ctx)
    {
        var h = ctx.Request.Headers.Authorization.ToString();
        return h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : null;
    }

    /// <summary>Procura a sessão de login do painel correspondente ao token.</summary>
    private static async Task<Usuario?> UsuarioDaSessao(HttpContext http, string token)
    {
        if (!token.StartsWith("ses_")) return null;
        var db = http.RequestServices.GetRequiredService<TuneloDb>();
        var hash = Sha256(token);
        var sessao = await db.Sessoes.Include(s => s.Usuario)
            .FirstOrDefaultAsync(s => s.TokenHash == hash && s.ExpiraEm > DateTime.UtcNow);
        return sessao?.Usuario;
    }

    /// <summary>Filtro: só administradores logados no painel.</summary>
    public static RouteGroupBuilder ExigirAdmin(this RouteGroupBuilder g) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var token = Bearer(http);
            var usuario = token is null ? null : await UsuarioDaSessao(http, token);
            if (usuario is null) return Results.Unauthorized();
            http.Items[ItemUsuario] = usuario;
            http.Items[ItemOrigem] = $"painel ({usuario.Login})";
            return await next(ctx);
        });

    /// <summary>Filtro: token de API de um sistema (ou um administrador logado).</summary>
    public static RouteGroupBuilder ExigirToken(this RouteGroupBuilder g) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var token = Bearer(http);
            if (token is null) return Results.Unauthorized();

            if (await UsuarioDaSessao(http, token) is { } usuario)
            {
                http.Items[ItemOrigem] = $"painel ({usuario.Login})";
                return await next(ctx);
            }

            var db = http.RequestServices.GetRequiredService<TuneloDb>();
            var hash = Sha256(token);
            var registro = await db.ApiTokens.FirstOrDefaultAsync(t => t.Hash == hash && t.RevogadoEm == null);
            if (registro is null) return Results.Unauthorized();

            registro.UltimoUsoEm = DateTime.UtcNow;
            await db.SaveChangesAsync();
            http.Items[ItemOrigem] = registro.Nome;
            return await next(ctx);
        });

    /// <summary>Filtro: chamadas internas dos scripts da VPN (mesmo namespace de rede, via 127.0.0.1).</summary>
    public static RouteGroupBuilder ExigirInterno(this RouteGroupBuilder g) =>
        g.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var segredo = http.RequestServices.GetRequiredService<IOptions<TuneloOptions>>().Value.InternalSecret;
            var enviado = http.Request.Headers["X-Tunelo-Internal"].ToString();
            var local = http.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip);
            return local && segredo.Length > 0 && Igual(enviado, segredo) ? await next(ctx) : Results.NotFound();
        });
}
