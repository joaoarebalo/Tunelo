using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;

namespace Tunelo.Api.Services;

/// <summary>
/// Mantém o estado dos pontos atualizado:
/// - a cada 15s confere as sessões ativas da VPN (arquivos em /data/sessions),
///   corrigindo o "online" mesmo que algum aviso do ip-up/ip-down se perca;
/// - a cada 60s testa a impressora dos pontos online (conexão + ~HS).
/// </summary>
public sealed class MonitorPontos(
    IServiceScopeFactory scopes,
    Impressora impressora,
    Despachante despachante,
    IOptions<TuneloOptions> options,
    ILogger<MonitorPontos> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var ciclo = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ReconciliarSessoesAsync(ct);
                if (ciclo % 4 == 0) await VerificarImpressorasAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Erro no monitor");
            }
            ciclo++;
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
    }

    private async Task ReconciliarSessoesAsync(CancellationToken ct)
    {
        var pasta = options.Value.SessionsPath;
        if (!Directory.Exists(pasta)) return; // rodando fora do Docker

        // Cada arquivo: "<usuario> <pid> <ip>", nome do arquivo = interface (ppp0...)
        var sessoes = new Dictionary<string, string>();
        foreach (var arq in Directory.GetFiles(pasta))
        {
            try
            {
                var partes = (await File.ReadAllTextAsync(arq, ct)).Trim().Split(' ');
                if (partes.Length >= 1 && partes[0].Length > 0) sessoes[partes[0]] = Path.GetFileName(arq);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("Não consegui ler a sessão {Arquivo}: {Erro}", arq, ex.Message);
            }
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
        var pontos = await db.Pontos.ToListAsync(ct);
        var mudou = false;
        foreach (var p in pontos)
        {
            var online = sessoes.TryGetValue(p.Usuario, out var iface);
            if (online && p.Online && p.Interface != iface)
            {
                p.Interface = iface; // reconectou em outra interface
                mudou = true;
            }
            if (online == p.Online) continue;
            mudou = true;
            p.Online = online;
            p.Interface = online ? iface : null;
            if (online)
            {
                p.UltimaConexaoEm = DateTime.UtcNow;
                db.Registrar(TiposEvento.VpnConectou, $"'{p.Nome}' conectado ({p.TunnelIp}) [reconciliação]", "info", p.Id);
            }
            else
            {
                p.UltimaQuedaEm = DateTime.UtcNow;
                db.Registrar(TiposEvento.VpnCaiu, $"'{p.Nome}' desconectado [reconciliação]", "aviso", p.Id);
            }
        }
        if (mudou) await db.SaveChangesAsync(ct);
    }

    private async Task VerificarImpressorasAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TuneloDb>();
        var pontos = await db.Pontos.Where(p => p.Online && !p.Revogado).ToListAsync(ct);

        foreach (var p in pontos)
        {
            // Reserva o ponto: nunca abre uma segunda conexão com a impressora durante um envio
            if (!despachante.TentarReservar(p.Id)) continue;
            try
            {
                var estado = await impressora.VerificarAsync(p.TunnelIp, p.Porta, ct);
                Despachante.AtualizarEstadoImpressora(db, p, estado);
            }
            finally
            {
                despachante.Liberar(p.Id);
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
