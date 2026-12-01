using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;

namespace Tunelo.Api.Services;

/// <summary>
/// Processa a fila de impressão.
/// - Paralelo entre pontos, sequencial dentro de cada ponto (a impressora não
///   aceita duas conexões ao mesmo tempo).
/// - Túnel offline: o trabalho espera sem gastar tentativa.
/// - Falha antes de enviar: retenta com espera exponencial.
/// - Falha durante o envio: INCERTO (não retenta sozinho para não duplicar).
/// </summary>
public sealed class Despachante(
    IServiceScopeFactory scopes,
    Impressora impressora,
    IOptions<TuneloOptions> options,
    ILogger<Despachante> log) : BackgroundService
{
    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10),
    ];

    private readonly ConcurrentDictionary<Guid, byte> _pontosEmAndamento = new();
    private readonly SemaphoreSlim _sinal = new(0);

    /// <summary>Pontos com impressão em andamento (o monitor evita conectar neles).</summary>
    public bool Ocupado(Guid pontoId) => _pontosEmAndamento.ContainsKey(pontoId);

    /// <summary>Acorda o despachante (chamado quando um trabalho novo entra na fila).</summary>
    public void Acordar()
    {
        if (_sinal.CurrentCount == 0) _sinal.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await RecuperarInterrompidosAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await DistribuirAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Erro no laço do despachante");
            }

            await _sinal.WaitAsync(TimeSpan.FromSeconds(1), ct).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    /// <summary>Se a API caiu no meio de um envio, não dá pra saber se imprimiu.</summary>
    private async Task RecuperarInterrompidosAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
        var presos = await db.Impressoes.Where(i => i.Status == StatusImpressao.Processando).ToListAsync(ct);
        foreach (var i in presos)
        {
            i.Status = StatusImpressao.Incerto;
            i.Erro = "Serviço reiniciado durante o envio";
            i.AtualizadoEm = DateTime.UtcNow;
            db.Registrar(TiposEvento.Impressao, "Envio interrompido por reinício do serviço: marcado como INCERTO",
                "aviso", i.PontoId, i.Id);
        }
        if (presos.Count > 0) await db.SaveChangesAsync(ct);
    }

    private async Task DistribuirAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
        var agora = DateTime.UtcNow;

        var pontosComFila = await db.Impressoes.AsNoTracking()
            .Where(i => i.Status == StatusImpressao.Pendente && i.ProximaTentativaEm <= agora)
            .Select(i => i.PontoId)
            .Distinct()
            .ToListAsync(ct);

        foreach (var pontoId in pontosComFila)
        {
            if (!_pontosEmAndamento.TryAdd(pontoId, 0)) continue;
            _ = Task.Run(async () =>
            {
                try { await ProcessarPontoAsync(pontoId, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogError(ex, "Erro processando o ponto {PontoId}", pontoId);
                }
                finally { _pontosEmAndamento.TryRemove(pontoId, out _); }
            }, ct);
        }
    }

    /// <summary>Esvazia a fila de um ponto, um trabalho por vez, em ordem de chegada.</summary>
    private async Task ProcessarPontoAsync(Guid pontoId, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
            var agora = DateTime.UtcNow;

            var job = await db.Impressoes.Include(i => i.Ponto)
                .Where(i => i.PontoId == pontoId && i.Status == StatusImpressao.Pendente && i.ProximaTentativaEm <= agora)
                .OrderBy(i => i.CriadoEm)
                .FirstOrDefaultAsync(ct);
            if (job is null) return;

            var continuar = await ProcessarAsync(db, job, ct);
            if (!continuar) return; // túnel caiu: os próximos também esperariam
        }
    }

    /// <returns>false quando não adianta seguir com a fila deste ponto agora.</returns>
    private async Task<bool> ProcessarAsync(TuneloDb db, Impressao job, CancellationToken ct)
    {
        var opt = options.Value;
        var ponto = job.Ponto!;
        var agora = DateTime.UtcNow;

        if (ponto.Revogado)
        {
            Finalizar(db, job, StatusImpressao.Falha, "Ponto revogado", "erro");
            await db.SaveChangesAsync(ct);
            return true;
        }

        if (agora - job.CriadoEm > TimeSpan.FromHours(opt.ExpiraEmHoras))
        {
            Finalizar(db, job, StatusImpressao.Falha, $"Expirado: pendente há mais de {opt.ExpiraEmHoras}h", "erro");
            await db.SaveChangesAsync(ct);
            return true;
        }

        // Túnel offline: espera sem gastar tentativa
        if (!ponto.Online)
        {
            if (job.Erro != "Túnel do ponto offline")
                db.Registrar(TiposEvento.Impressao, $"Aguardando o túnel de '{ponto.Nome}' voltar", "aviso", ponto.Id, job.Id);
            job.Erro = "Túnel do ponto offline";
            job.ProximaTentativaEm = agora.AddSeconds(15);
            job.AtualizadoEm = agora;
            await db.SaveChangesAsync(ct);
            return false;
        }

        job.Status = StatusImpressao.Processando;
        job.Tentativas++;
        job.AtualizadoEm = agora;
        await db.SaveChangesAsync(ct);

        var r = await impressora.ImprimirAsync(ponto.TunnelIp, ponto.Porta, job.Zpl, job.Copias, ct);
        AtualizarEstadoImpressora(db, ponto, r.Estado);

        switch (r.Fase)
        {
            case FaseEnvio.Ok:
                Finalizar(db, job, StatusImpressao.Sucesso, null, "info",
                    $"Impresso em '{ponto.Nome}' ({job.Copias} cópia(s), tentativa {job.Tentativas})");
                break;

            case FaseEnvio.Envio:
                Finalizar(db, job, StatusImpressao.Incerto, r.Mensagem, "aviso",
                    $"Resultado incerto em '{ponto.Nome}': {r.Mensagem}. Confira e reenvie se necessário.");
                break;

            default: // Conexao ou EstadoImpressora: nada foi enviado, retentar é seguro
                if (job.Tentativas >= opt.MaxTentativas)
                {
                    Finalizar(db, job, StatusImpressao.Falha, r.Mensagem, "erro",
                        $"Falhou após {job.Tentativas} tentativas em '{ponto.Nome}': {r.Mensagem}");
                }
                else
                {
                    var espera = Backoff[Math.Min(job.Tentativas - 1, Backoff.Length - 1)];
                    job.Status = StatusImpressao.Pendente;
                    job.Erro = r.Mensagem;
                    job.ProximaTentativaEm = DateTime.UtcNow + espera;
                    job.AtualizadoEm = DateTime.UtcNow;
                    db.Registrar(TiposEvento.Impressao,
                        $"Tentativa {job.Tentativas} falhou em '{ponto.Nome}': {r.Mensagem}. Nova tentativa em {espera.TotalSeconds:0}s",
                        "aviso", ponto.Id, job.Id);
                }
                break;
        }

        await db.SaveChangesAsync(ct);
        return r.Fase != FaseEnvio.Conexao;
    }

    private static void Finalizar(TuneloDb db, Impressao job, StatusImpressao status, string? erro, string nivel, string? msg = null)
    {
        job.Status = status;
        job.Erro = erro;
        job.AtualizadoEm = DateTime.UtcNow;
        if (status is StatusImpressao.Sucesso or StatusImpressao.Falha) job.ConcluidaEm = DateTime.UtcNow;
        db.Registrar(TiposEvento.Impressao, msg ?? $"{status}: {erro}", nivel, job.PontoId, job.Id);
    }

    internal static void AtualizarEstadoImpressora(TuneloDb db, Ponto ponto, StatusImpressora estado)
    {
        if (estado == StatusImpressora.Desconhecido) return;
        if (ponto.StatusImpressora != estado)
        {
            var nivel = estado == StatusImpressora.Ok ? "info" : "aviso";
            db.Registrar(TiposEvento.Impressora, $"Impressora de '{ponto.Nome}': {ponto.StatusImpressora} → {estado}", nivel, ponto.Id);
        }
        ponto.StatusImpressora = estado;
        ponto.StatusImpressoraEm = DateTime.UtcNow;
    }
}
