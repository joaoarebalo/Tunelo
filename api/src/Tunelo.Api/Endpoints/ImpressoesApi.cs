using Microsoft.EntityFrameworkCore;
using Tunelo.Api.Data;
using Tunelo.Api.Services;

namespace Tunelo.Api.Endpoints;

/// <summary>API pública: usada pelos sistemas (ERP, WMS...) para mandar imprimir.</summary>
public static class ImpressoesApi
{
    private const int TamanhoMaximoZpl = 5 * 1024 * 1024;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/v1").ExigirToken();

        g.MapPost("/impressoes", Criar);

        g.MapGet("/impressoes/{id:guid}", async (Guid id, TuneloDb db) =>
        {
            var i = await db.Impressoes.Include(x => x.Ponto).FirstOrDefaultAsync(x => x.Id == id);
            return i is null ? Results.NotFound() : Results.Ok(ImpressaoDto.De(i));
        });

        g.MapGet("/pontos", async (TuneloDb db) =>
            await db.Pontos.Where(p => !p.Revogado).OrderBy(p => p.Nome)
                .Select(p => new { p.Id, p.Nome, p.Online, p.StatusImpressora })
                .ToListAsync());
    }

    private static async Task<IResult> Criar(NovaImpressaoRequest req, TuneloDb db, Despachante despachante, HttpContext http)
    {
        if (string.IsNullOrWhiteSpace(req.Zpl))
            return Results.BadRequest(new { erro = "zpl é obrigatório" });
        if (req.Zpl.Length > TamanhoMaximoZpl)
            return Results.BadRequest(new { erro = "zpl maior que 5 MB" });
        var copias = req.Copias ?? 1;
        if (copias is < 1 or > 999)
            return Results.BadRequest(new { erro = "copias deve estar entre 1 e 999" });

        // Idempotência: a mesma chave devolve o mesmo trabalho, sem imprimir de novo
        if (!string.IsNullOrWhiteSpace(req.IdempotencyKey))
        {
            var existente = await db.Impressoes.Include(i => i.Ponto)
                .FirstOrDefaultAsync(i => i.IdempotencyKey == req.IdempotencyKey);
            if (existente is not null) return Results.Ok(ImpressaoDto.De(existente));
        }

        Ponto? ponto = null;
        if (req.PontoId is { } pid)
            ponto = await db.Pontos.FindAsync(pid);
        else if (!string.IsNullOrWhiteSpace(req.Ponto))
        {
            var nome = req.Ponto.Trim().ToLower();
            ponto = await db.Pontos.FirstOrDefaultAsync(p => p.Nome.ToLower() == nome || p.Usuario == nome);
        }
        if (ponto is null) return Results.NotFound(new { erro = "ponto não encontrado (informe pontoId ou ponto)" });
        if (ponto.Revogado) return Results.Conflict(new { erro = "ponto revogado" });

        var job = new Impressao
        {
            PontoId = ponto.Id,
            Ponto = ponto,
            Zpl = req.Zpl,
            Copias = copias,
            IdempotencyKey = string.IsNullOrWhiteSpace(req.IdempotencyKey) ? null : req.IdempotencyKey,
            Origem = http.Items[Seguranca.ItemOrigem] as string,
        };
        db.Impressoes.Add(job);
        db.Registrar(TiposEvento.Impressao, $"Recebida para '{ponto.Nome}' ({copias} cópia(s)) via {job.Origem}",
            "info", ponto.Id, job.Id);
        await db.SaveChangesAsync();

        despachante.Acordar();
        return Results.Accepted($"/api/v1/impressoes/{job.Id}", ImpressaoDto.De(job));
    }
}
