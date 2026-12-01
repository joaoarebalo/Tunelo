using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;

namespace Tunelo.Api.Services;

/// <summary>Em que fase o envio parou. Define a política de retentativa.</summary>
public enum FaseEnvio
{
    /// <summary>Impresso (dados entregues por completo à impressora).</summary>
    Ok,
    /// <summary>Não conectou: nada foi enviado, retentar é seguro.</summary>
    Conexao,
    /// <summary>A impressora respondeu com erro (sem papel, pausada...): nada foi enviado.</summary>
    EstadoImpressora,
    /// <summary>Caiu no meio do envio: não dá pra saber se imprimiu (INCERTO).</summary>
    Envio,
}

public sealed record ResultadoEnvio(FaseEnvio Fase, StatusImpressora Estado, string Mensagem);

/// <summary>
/// Fala com a impressora pela porta RAW (9100) através do túnel:
/// consulta o estado com ~HS (Zebra/ZPL), aplica ^PQ para as cópias e envia
/// tudo em uma única conexão.
/// </summary>
public sealed class Impressora(IOptions<TuneloOptions> options)
{
    private readonly TuneloOptions _opt = options.Value;

    public async Task<ResultadoEnvio> ImprimirAsync(string ip, int porta, string zpl, int copias, CancellationToken ct)
    {
        using var tcp = new TcpClient { NoDelay = true };

        // Fase 1: conexão. Falhar aqui é seguro (nada foi enviado).
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(_opt.ConnectTimeoutSeconds));
            await tcp.ConnectAsync(ip, porta, cts.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // qualquer falha antes de conectar é segura para retentar (nada foi enviado)
            return new(FaseEnvio.Conexao, StatusImpressora.Inacessivel, $"Sem conexão com {ip}:{porta} ({Resumo(ex)})");
        }

        var stream = tcp.GetStream();

        // Fase 2: estado da impressora. Se não responder (simulador ou outra
        // marca), segue sem bloquear a impressão.
        var estado = StatusImpressora.Desconhecido;
        if (_opt.HostStatusEnabled)
        {
            estado = await ConsultarEstadoAsync(stream, ct);
            if (estado is StatusImpressora.SemPapel or StatusImpressora.Pausada or StatusImpressora.CabecaAberta)
                return new(FaseEnvio.EstadoImpressora, estado, $"Impressora com problema: {estado}");
        }

        // Fase 3: envio. Se cair aqui, não sabemos se imprimiu.
        try
        {
            var dados = Encoding.UTF8.GetBytes(AplicarCopias(zpl, copias));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            // Tempo proporcional ao tamanho (etiquetas com imagem são grandes)
            cts.CancelAfter(TimeSpan.FromSeconds(10 + dados.Length / 20_000));
            await stream.WriteAsync(dados, cts.Token);
            await stream.FlushAsync(cts.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            return new(FaseEnvio.Envio, estado, $"Conexão interrompida durante o envio ({Resumo(ex)})");
        }

        return new(FaseEnvio.Ok, estado == StatusImpressora.Desconhecido ? StatusImpressora.Desconhecido : StatusImpressora.Ok, "Impresso");
    }

    /// <summary>Usado pelo monitor: só testa a conexão e o estado, sem imprimir.</summary>
    public async Task<StatusImpressora> VerificarAsync(string ip, int porta, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(_opt.ConnectTimeoutSeconds));
            await tcp.ConnectAsync(ip, porta, cts.Token);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return StatusImpressora.Inacessivel;
        }

        if (!_opt.HostStatusEnabled) return StatusImpressora.Ok;
        var estado = await ConsultarEstadoAsync(tcp.GetStream(), ct);
        return estado == StatusImpressora.Desconhecido ? StatusImpressora.Ok : estado;
    }

    private static async Task<StatusImpressora> ConsultarEstadoAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            await stream.WriteAsync("~HS\r\n"u8.ToArray(), ct);
            var buffer = new byte[512];
            var sb = new StringBuilder();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            // A resposta tem 3 linhas, cada uma entre STX (0x02) e ETX (0x03)
            while (CountEtx(sb) < 2)
            {
                var n = await stream.ReadAsync(buffer, cts.Token);
                if (n == 0) break;
                sb.Append(Encoding.ASCII.GetString(buffer, 0, n));
            }
            return InterpretarHostStatus(sb.ToString());
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return StatusImpressora.Desconhecido;
        }
    }

    private static int CountEtx(StringBuilder sb)
    {
        var c = 0;
        for (var i = 0; i < sb.Length; i++) if (sb[i] == '\x03') c++;
        return c;
    }

    /// <summary>
    /// Interpreta a resposta do ~HS.
    /// Linha 1: aaa,b,c,... (b = sem papel, c = pausada)
    /// Linha 2: mmm,n,o,... (o = cabeça aberta)
    /// </summary>
    public static StatusImpressora InterpretarHostStatus(string resposta)
    {
        var linhas = resposta.Split('\x02', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('\x03')[0].Trim())
            .Where(l => l.Contains(','))
            .ToArray();
        if (linhas.Length < 2) return StatusImpressora.Desconhecido;

        var l1 = linhas[0].Split(',');
        var l2 = linhas[1].Split(',');
        if (l1.Length > 1 && l1[1].Trim() == "1") return StatusImpressora.SemPapel;
        if (l1.Length > 2 && l1[2].Trim() == "1") return StatusImpressora.Pausada;
        if (l2.Length > 2 && l2[2].Trim() == "1") return StatusImpressora.CabecaAberta;
        return StatusImpressora.Ok;
    }

    /// <summary>
    /// Cópias em uma única conexão: insere ^PQn antes do último ^XZ.
    /// Se o ZPL já define ^PQ (ou não é ZPL), repete o conteúdo.
    /// </summary>
    public static string AplicarCopias(string zpl, int copias)
    {
        if (copias <= 1) return zpl;
        var fim = zpl.LastIndexOf("^XZ", StringComparison.OrdinalIgnoreCase);
        if (fim < 0 || zpl.Contains("^PQ", StringComparison.OrdinalIgnoreCase))
            return string.Concat(Enumerable.Repeat(zpl, copias));
        return zpl.Insert(fim, $"^PQ{copias}");
    }

    private static string Resumo(Exception ex) => ex is OperationCanceledException ? "tempo esgotado" : ex.Message;
}
