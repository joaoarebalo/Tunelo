using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;
using Tunelo.Api.Services;
using Yarp.ReverseProxy.Forwarder;

namespace Tunelo.Api.Endpoints;

public sealed record AcessoRoteadorRequest(int? Porta);
public sealed record AcessoRoteadorDto(int PortaPonte, string Caminho, string Destino);

/// <summary>
/// "Ponte" até o painel web do roteador de um ponto, no estilo dos terminais web
/// de provedores de VPS: o navegador fala com a porta da ponte e a API (que está
/// dentro do túnel) repassa tudo para http://IP-do-túnel:porta do roteador.
/// Como a ponte ocupa a raiz de uma porta própria, os caminhos absolutos do
/// painel do roteador (/css, /js...) funcionam sem reescrever HTML.
/// </summary>
public static class PonteRoteador
{
    private const string Cookie = "tunelo_ponte";
    private const string Entrar = "/__tunelo/entrar";
    private const string Sair = "/__tunelo/sair";

    private static readonly HttpMessageInvoker Cliente = new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        ActivityHeadersPropagator = null,
    });

    /// <summary>Rota do painel (admin logado): gera o link de uso único.</summary>
    public static void MapAdmin(RouteGroupBuilder admin)
    {
        admin.MapPost("/pontos/{id:guid}/acesso-roteador", async (Guid id, AcessoRoteadorRequest req, HttpContext http,
            TuneloDb db, AcessoRoteador acessos, IOptions<TuneloOptions> opt) =>
        {
            var p = await db.Pontos.FindAsync(id);
            if (p is null) return Results.NotFound();
            if (p.Revogado) return Results.Conflict(new { erro = "ponto revogado" });
            if (!p.Online) return Results.Conflict(new { erro = "o túnel do ponto está offline" });
            var porta = req.Porta ?? 80;
            if (porta is < 1 or > 65535) return Results.BadRequest(new { erro = "porta inválida" });

            var quem = ((Usuario)http.Items[Seguranca.ItemUsuario]!).Login;
            var token = acessos.CriarLink(new AcessoRoteador.Destino(p.Id, p.Nome, p.TunnelIp, porta, quem));
            db.Registrar(TiposEvento.Sistema, $"Acesso remoto ao roteador de '{p.Nome}' ({p.TunnelIp}:{porta}) aberto por '{quem}'", "info", p.Id);
            await db.SaveChangesAsync();
            return Results.Ok(new AcessoRoteadorDto(opt.Value.PontePortaPublica, $"{Entrar}?t={token}", $"{p.TunnelIp}:{porta}"));
        });
    }

    /// <summary>Atende tudo o que chega na porta da ponte.</summary>
    public static async Task Atender(HttpContext ctx)
    {
        var acessos = ctx.RequestServices.GetRequiredService<AcessoRoteador>();

        if (ctx.Request.Path.Equals(Entrar, StringComparison.OrdinalIgnoreCase))
        {
            var sessao = acessos.Abrir(ctx.Request.Query["t"]);
            if (sessao is null)
            {
                await Pagina(ctx, 403, "Link inválido ou vencido",
                    "Este link de acesso é de uso único e vale por 2 minutos. Volte ao painel do Tunelo e clique em \"Acessar roteador\" de novo.");
                return;
            }
            ctx.Response.Cookies.Append(Cookie, sessao.Value.SessaoId, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = ctx.Request.IsHttps,
                Path = "/",
                MaxAge = AcessoRoteador.Inatividade,
            });
            ctx.Response.Redirect("/");
            return;
        }

        if (ctx.Request.Path.Equals(Sair, StringComparison.OrdinalIgnoreCase))
        {
            acessos.Encerrar(ctx.Request.Cookies[Cookie]);
            ctx.Response.Cookies.Delete(Cookie);
            await Pagina(ctx, 200, "Acesso encerrado", "A ponte até o roteador foi fechada. Pode fechar esta aba.");
            return;
        }

        var destino = acessos.Obter(ctx.Request.Cookies[Cookie]);
        if (destino is null)
        {
            await Pagina(ctx, 401, "Sessão expirada",
                "Abra o acesso de novo pelo painel do Tunelo (Pontos → Acessar roteador). A sessão encerra após 30 minutos sem uso.");
            return;
        }

        var forwarder = ctx.RequestServices.GetRequiredService<IHttpForwarder>();
        var prefixo = $"http://{destino.Ip}:{destino.Porta}/";
        var erro = await forwarder.SendAsync(ctx, prefixo, Cliente,
            new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromSeconds(60) },
            new Transformador(destino, ctx));

        if (erro != ForwarderError.None && !ctx.Response.HasStarted)
            await Pagina(ctx, 502, "Roteador não respondeu",
                $"Não foi possível falar com {destino.Ip}:{destino.Porta} pelo túnel de '{destino.PontoNome}'. Confira se o ponto está online e se o gerenciamento remoto do roteador está nessa porta.");
    }

    /// <summary>
    /// Ajusta os cabeçalhos para o roteador "achar" que está sendo acessado direto:
    /// Host, Origin e Referer passam a apontar para o IP:porta dele (muitos
    /// firmwares, como os da TP-Link, recusam requisições com Referer de outro host).
    /// </summary>
    private sealed class Transformador(AcessoRoteador.Destino destino, HttpContext ctx) : HttpTransformer
    {
        private readonly string _origemRoteador = $"http://{destino.Ip}:{destino.Porta}";
        private readonly string _origemPonte = $"{ctx.Request.Scheme}://{ctx.Request.Host}";

        public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest,
            string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken);
            proxyRequest.Headers.Host = $"{destino.Ip}:{destino.Porta}";

            Reescrever(proxyRequest.Headers, "Origin");
            Reescrever(proxyRequest.Headers, "Referer");

            // Não repassa o cookie da ponte para o roteador
            if (proxyRequest.Headers.TryGetValues("Cookie", out var cookies))
            {
                var filtrado = string.Join("; ", cookies
                    .SelectMany(c => c.Split(';'))
                    .Select(c => c.Trim())
                    .Where(c => c.Length > 0 && !c.StartsWith(Cookie + "=")));
                proxyRequest.Headers.Remove("Cookie");
                if (filtrado.Length > 0) proxyRequest.Headers.TryAddWithoutValidation("Cookie", filtrado);
            }

            // Cabeçalhos que só fazem sentido entre o navegador e a ponte
            proxyRequest.Headers.Remove("X-Forwarded-For");
            proxyRequest.Headers.Remove("X-Forwarded-Proto");
            proxyRequest.Headers.Remove("X-Forwarded-Host");
        }

        public override async ValueTask<bool> TransformResponseAsync(HttpContext httpContext, HttpResponseMessage? proxyResponse,
            CancellationToken cancellationToken)
        {
            var r = await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken);
            // Redirecionamentos absolutos para o IP do roteador viram relativos à ponte
            var location = httpContext.Response.Headers.Location.ToString();
            if (location.StartsWith(_origemRoteador, StringComparison.OrdinalIgnoreCase))
                httpContext.Response.Headers.Location = location[_origemRoteador.Length..] is { Length: > 0 } resto ? resto : "/";
            return r;
        }

        private void Reescrever(System.Net.Http.Headers.HttpRequestHeaders headers, string nome)
        {
            if (!headers.TryGetValues(nome, out var valores)) return;
            var v = valores.First();
            if (!v.StartsWith(_origemPonte, StringComparison.OrdinalIgnoreCase)) return;
            headers.Remove(nome);
            headers.TryAddWithoutValidation(nome, _origemRoteador + v[_origemPonte.Length..]);
        }
    }

    private static async Task Pagina(HttpContext ctx, int status, string titulo, string texto)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        await ctx.Response.WriteAsync($$"""
            <!doctype html><html lang="pt-BR"><meta charset="utf-8"><title>Tunelo · {{WebUtility.HtmlEncode(titulo)}}</title>
            <body style="font-family:Segoe UI,system-ui,sans-serif;background:#23303f;color:#fff;display:grid;place-items:center;min-height:100vh;margin:0">
            <div style="background:#fff;color:#1f2a36;max-width:460px;padding:24px 28px;border-radius:4px">
            <h2 style="margin:0 0 8px">{{WebUtility.HtmlEncode(titulo)}}</h2>
            <p style="color:#6b7785;line-height:1.5">{{WebUtility.HtmlEncode(texto)}}</p>
            </div></body></html>
            """);
    }
}
