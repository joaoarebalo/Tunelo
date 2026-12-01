using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;
using Tunelo.Api.Services;

namespace Tunelo.Api.Endpoints;

/// <summary>API do painel administrativo.</summary>
public static class AdminApi
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/admin").ExigirAdmin();

        g.MapGet("/sessao", () => Results.Ok(new { ok = true }));
        g.MapGet("/resumo", Resumo);

        // ---- pontos ----
        g.MapGet("/pontos", async (TuneloDb db) =>
            (await db.Pontos.OrderBy(p => p.Revogado).ThenBy(p => p.Nome).ToListAsync()).Select(PontoDto.De));
        g.MapPost("/pontos", CriarPonto);
        g.MapGet("/pontos/{id:guid}/credenciais", async (Guid id, TuneloDb db, IOptions<TuneloOptions> opt) =>
            await db.Pontos.FindAsync(id) is { } p ? Results.Ok(Credenciais(p, opt.Value)) : Results.NotFound());
        g.MapPost("/pontos/{id:guid}/revogar", Revogar);
        g.MapPost("/pontos/{id:guid}/reativar", Reativar);
        g.MapPost("/pontos/{id:guid}/teste", Teste);
        PonteRoteador.MapAdmin(g);

        // ---- impressões ----
        g.MapGet("/impressoes", async (TuneloDb db, Guid? pontoId, StatusImpressao? status, int? take) =>
        {
            var q = db.Impressoes.Include(i => i.Ponto).AsQueryable();
            if (pontoId is { } pid) q = q.Where(i => i.PontoId == pid);
            if (status is { } s) q = q.Where(i => i.Status == s);
            var lista = await q.OrderByDescending(i => i.CriadoEm).Take(Math.Clamp(take ?? 100, 1, 500)).ToListAsync();
            return lista.Select(ImpressaoDto.De);
        });
        g.MapPost("/impressoes/{id:guid}/reenviar", Reenviar);

        // ---- eventos (logs) ----
        g.MapGet("/eventos", async (TuneloDb db, Guid? pontoId, string? tipo, int? take) =>
        {
            var q = db.Eventos.AsQueryable();
            if (pontoId is { } pid) q = q.Where(e => e.PontoId == pid);
            if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(e => e.Tipo == tipo);
            return await q.OrderByDescending(e => e.Id).Take(Math.Clamp(take ?? 200, 1, 1000)).ToListAsync();
        });

        // ---- tokens de API ----
        g.MapGet("/tokens", async (TuneloDb db) =>
            (await db.ApiTokens.OrderByDescending(t => t.CriadoEm).ToListAsync()).Select(TokenDto.De));
        g.MapPost("/tokens", async (NovoTokenRequest req, TuneloDb db) =>
        {
            if (string.IsNullOrWhiteSpace(req.Nome)) return Results.BadRequest(new { erro = "nome é obrigatório" });
            var token = Seguranca.NovoToken();
            var t = new ApiToken { Nome = req.Nome.Trim(), Prefixo = token[..10], Hash = Seguranca.Sha256(token) };
            db.ApiTokens.Add(t);
            db.Registrar(TiposEvento.Token, $"Token '{t.Nome}' criado");
            await db.SaveChangesAsync();
            return Results.Ok(new TokenCriadoDto(t.Id, t.Nome, token));
        });
        g.MapDelete("/tokens/{id:guid}", async (Guid id, TuneloDb db) =>
        {
            var t = await db.ApiTokens.FindAsync(id);
            if (t is null) return Results.NotFound();
            t.RevogadoEm ??= DateTime.UtcNow;
            db.Registrar(TiposEvento.Token, $"Token '{t.Nome}' revogado", "aviso");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static async Task<ResumoDto> Resumo(TuneloDb db)
    {
        var desde = DateTime.UtcNow.AddHours(-24);
        var recentes = db.Impressoes.Where(i => i.CriadoEm >= desde);
        return new ResumoDto(
            await db.Pontos.CountAsync(p => !p.Revogado),
            await db.Pontos.CountAsync(p => !p.Revogado && p.Online),
            await db.Pontos.CountAsync(p => p.Revogado),
            await recentes.CountAsync(),
            await recentes.CountAsync(i => i.Status == StatusImpressao.Sucesso),
            await recentes.CountAsync(i => i.Status == StatusImpressao.Falha),
            await db.Impressoes.CountAsync(i => i.Status == StatusImpressao.Incerto),
            await db.Impressoes.CountAsync(i => i.Status == StatusImpressao.Pendente || i.Status == StatusImpressao.Processando));
    }

    private static async Task<IResult> CriarPonto(NovoPontoRequest req, TuneloDb db, ChapSecrets chap, IOptions<TuneloOptions> opt)
    {
        var o = opt.Value;
        var nome = req.Nome?.Trim();
        if (string.IsNullOrWhiteSpace(nome)) return Results.BadRequest(new { erro = "nome é obrigatório" });
        if (await db.Pontos.AnyAsync(p => p.Nome.ToLower() == nome.ToLower()))
            return Results.Conflict(new { erro = "já existe um ponto com esse nome" });

        // IP fixo: primeiro livre do pool (IPs de pontos revogados ficam reservados
        // para que a reativação mantenha o mesmo endereço)
        var usados = (await db.Pontos.Select(p => p.TunnelIp).ToListAsync()).ToHashSet();
        var octeto = Enumerable.Range(o.PoolStart, o.PoolEnd - o.PoolStart + 1)
            .FirstOrDefault(n => !usados.Contains(o.TunnelPrefix + n));
        if (octeto == 0) return Results.Conflict(new { erro = "pool de IPs do túnel esgotado" });

        var ponto = new Ponto
        {
            Nome = nome,
            Usuario = $"{Slug(nome)}-{octeto}",
            Senha = Seguranca.NovaSenha(),
            TunnelIp = o.TunnelPrefix + octeto,
            Porta = o.PrinterPort,
        };
        db.Pontos.Add(ponto);
        db.Registrar(TiposEvento.PontoCriado, $"Ponto '{ponto.Nome}' criado: usuário {ponto.Usuario}, IP {ponto.TunnelIp}", "info", ponto.Id);
        await db.SaveChangesAsync();
        await chap.SincronizarAsync(db);

        return Results.Ok(Credenciais(ponto, o));
    }

    private static async Task<IResult> Revogar(Guid id, TuneloDb db, ChapSecrets chap)
    {
        var p = await db.Pontos.FindAsync(id);
        if (p is null) return Results.NotFound();
        if (!p.Revogado)
        {
            p.Revogado = true;
            db.Registrar(TiposEvento.PontoRevogado, $"Ponto '{p.Nome}' revogado: credenciais removidas e sessão derrubada", "aviso", p.Id);
            await db.SaveChangesAsync();
            await chap.SincronizarAsync(db);
        }
        return Results.Ok(PontoDto.De(p));
    }

    private static async Task<IResult> Reativar(Guid id, TuneloDb db, ChapSecrets chap, IOptions<TuneloOptions> opt)
    {
        var p = await db.Pontos.FindAsync(id);
        if (p is null) return Results.NotFound();
        p.Revogado = false;
        p.Senha = Seguranca.NovaSenha(); // senha nova: a antiga pode ter vazado
        db.Registrar(TiposEvento.PontoReativado, $"Ponto '{p.Nome}' reativado com senha nova", "info", p.Id);
        await db.SaveChangesAsync();
        await chap.SincronizarAsync(db);
        return Results.Ok(Credenciais(p, opt.Value));
    }

    private static async Task<IResult> Teste(Guid id, TuneloDb db, Despachante despachante)
    {
        var p = await db.Pontos.FindAsync(id);
        if (p is null) return Results.NotFound();
        if (p.Revogado) return Results.Conflict(new { erro = "ponto revogado" });

        var agora = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        var zpl = $"^XA^CI28^FO30,30^A0N,45,45^FDTunelo^FS^FO30,90^A0N,30,30^FD{p.Nome}^FS" +
                  $"^FO30,135^A0N,25,25^FDTeste de impressao - {agora}^FS^XZ";
        var job = new Impressao { PontoId = p.Id, Ponto = p, Zpl = zpl, Copias = 1, Origem = "painel (teste)" };
        db.Impressoes.Add(job);
        db.Registrar(TiposEvento.Impressao, $"Etiqueta de teste enviada para '{p.Nome}'", "info", p.Id, job.Id);
        await db.SaveChangesAsync();
        despachante.Acordar();
        return Results.Ok(ImpressaoDto.De(job));
    }

    private static async Task<IResult> Reenviar(Guid id, TuneloDb db, Despachante despachante)
    {
        var i = await db.Impressoes.Include(x => x.Ponto).FirstOrDefaultAsync(x => x.Id == id);
        if (i is null) return Results.NotFound();
        if (i.Status is StatusImpressao.Pendente or StatusImpressao.Processando)
            return Results.Conflict(new { erro = "trabalho ainda está na fila" });

        i.Status = StatusImpressao.Pendente;
        i.Tentativas = 0;
        i.Erro = null;
        i.ConcluidaEm = null;
        i.ProximaTentativaEm = DateTime.UtcNow;
        i.AtualizadoEm = DateTime.UtcNow;
        db.Registrar(TiposEvento.Impressao, $"Reenvio manual para '{i.Ponto?.Nome}'", "info", i.PontoId, i.Id);
        await db.SaveChangesAsync();
        despachante.Acordar();
        return Results.Ok(ImpressaoDto.De(i));
    }

    private static CredenciaisDto Credenciais(Ponto p, TuneloOptions o)
    {
        var servidor = string.IsNullOrWhiteSpace(o.PublicHost) ? "<IP público da VPS>" : o.PublicHost;
        var instrucoes = new List<string>
        {
            "No painel do roteador (TP-Link Archer C20; os nomes dos menus podem variar com o firmware):",
            "1. Rede → Internet (WAN): Tipo de conexão = L2TP.",
            $"2. Usuário = {p.Usuario} | Senha = {p.Senha}.",
            $"3. IP/Domínio do servidor VPN = {servidor}.",
            "4. Endereço secundário = IP dinâmico (a internet do local continua chegando por ele). Modo de conexão = Conectar automaticamente. Salvar.",
            "5. DHCP: endereço inicial e final iguais (ex.: 192.168.0.100 a 192.168.0.100). Assim só a impressora recebe IP.",
            $"6. Encaminhamento (NAT) → Servidor virtual: porta externa {p.Porta}, IP interno 192.168.0.100, porta interna {p.Porta}, protocolo TCP.",
            "7. Ligue a impressora no roteador e confira no painel do Tunelo se o ponto ficou online. Depois use \"Imprimir teste\".",
        };
        return new CredenciaisDto(p.Id, p.Nome, servidor, p.Usuario, p.Senha, p.TunnelIp, p.Porta, instrucoes);
    }

    /// <summary>"Cozinha Central Ltda" → "cozinha-central-ltd" (até 20 caracteres, sem acento).</summary>
    private static string Slug(string texto)
    {
        var sb = new StringBuilder();
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        }
        var slug = string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length > 20) slug = slug[..20].TrimEnd('-');
        return slug.Length == 0 ? "ponto" : slug;
    }
}
