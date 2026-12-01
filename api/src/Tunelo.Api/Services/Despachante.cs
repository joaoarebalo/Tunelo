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

    /// <summary>Teto de tempo por trabalho: nenhum envio prende a fila do ponto por mais que isso.</summary>
    private static readonly TimeSpan TempoMaximoPorTrabalho = TimeSpan.FromMinutes(2);

    /// <summary>Trabalho em "Processando" sem atualização há mais que isso é considerado preso.</summary>
    private static readonly TimeSpan PresoApos = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Reserva o ponto (uma única conexão com a impressora por vez). Usado pelo
    /// monitor para não testar a impressora enquanto o despachante envia, e vice-versa.
    /// </summary>
    public bool TentarReservar(Guid pontoId) => _pontosEmAndamento.TryAdd(pontoId, 0);
    public void Liberar(Guid pontoId) => _pontosEmAndamento.TryRemove(pontoId, out _);

    /// <summary>Acorda o despachante (chamado quando um trabalho novo entra na fila).</summary>
    public void Acordar()
    {
        if (_sinal.CurrentCount == 0) _sinal.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // Na subida, tudo que ficou em "Processando" foi interrompido pelo reinício
        await RecuperarPresosAsync(TimeSpan.Zero, "Serviço reiniciado durante o envio", ct);

        var ultimaVarredura = DateTime.UtcNow;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await DistribuirAsync(ct);

                // Varredura periódica: nenhum trabalho fica preso em "Processando" para sempre
                if (DateTime.UtcNow - ultimaVarredura > TimeSpan.FromMinutes(1))
                {
                    ultimaVarredura = DateTime.UtcNow;
                    await RecuperarPresosAsync(PresoApos, $"Preso em processamento por mais de {PresoApos.TotalMinutes:0} min", ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Erro no laço do despachante");
            }

            await _sinal.WaitAsync(TimeSpan.FromSeconds(1), ct).ContinueWith(_ => { }, CancellationToken.None);
        }
    }

    /// <summary>
    /// Trabalhos parados em "Processando" (reinício no meio do envio ou falha inesperada)
    /// viram INCERTO: não dá pra saber se imprimiram, então não são reenviados sozinhos.
    /// </summary>
    private async Task RecuperarPresosAsync(TimeSpan paradoHa, string motivo, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
        var limite = DateTime.UtcNow - paradoHa;
        var presos = await db.Impressoes
            .Where(i => i.Status == StatusImpressao.Processando && i.AtualizadoEm <= limite)
            .ToListAsync(ct);
        var recuperados = 0;
        foreach (var i in presos)
        {
            if (paradoHa > TimeSpan.Zero && _pontosEmAndamento.ContainsKey(i.PontoId)) continue; // ainda em andamento
            i.Status = StatusImpressao.Incerto;
            i.Erro = motivo;
            i.AtualizadoEm = DateTime.UtcNow;
            db.Registrar(TiposEvento.Impressao, $"{motivo}: marcado como INCERTO", "aviso", i.PontoId, i.Id);
            recuperados++;
        }
        if (recuperados > 0) await db.SaveChangesAsync(ct);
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

        // Teto global por trabalho, além dos timeouts de cada fase: nenhum envio trava a fila do ponto
        ResultadoEnvio r;
        using (var limite = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limite.CancelAfter(TempoMaximoPorTrabalho);
            try
            {
                r = await impressora.ImprimirAsync(ponto.TunnelIp, ponto.Porta, job.Zpl, job.Copias, limite.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Falha fora do previsto: não deixa o trabalho preso em "Processando"
                var motivo = ex is OperationCanceledException
                    ? $"Tempo limite de {TempoMaximoPorTrabalho.TotalMinutes:0} min excedido"
                    : $"Erro inesperado: {ex.Message}";
                log.LogError(ex, "Falha inesperada no envio da impressão {Id}", job.Id);
                Finalizar(db, job, StatusImpressao.Incerto, motivo, "aviso",
                    $"Resultado incerto em '{ponto.Nome}': {motivo}. Confira e reenvie se necessário.");
                await db.SaveChangesAsync(CancellationToken.None);
                return true;
            }
        }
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

        // Já falou com a impressora: grava o resultado mesmo se o serviço estiver parando
        await db.SaveChangesAsync(CancellationToken.None);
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
