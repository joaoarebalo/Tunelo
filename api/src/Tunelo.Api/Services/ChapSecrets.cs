using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tunelo.Api.Data;

namespace Tunelo.Api.Services;

/// <summary>
/// Gera o arquivo chap-secrets lido pelo pppd a partir do banco.
/// O pppd relê o arquivo a cada autenticação, então não é preciso reiniciar a VPN:
/// ponto criado passa a conectar na hora; ponto revogado deixa de conectar (e o
/// guard da VPN derruba a sessão que estiver ativa).
/// </summary>
public sealed class ChapSecrets(IOptions<TuneloOptions> options, ILogger<ChapSecrets> log)
{
    private static readonly SemaphoreSlim Lock = new(1, 1);

    public async Task SincronizarAsync(TuneloDb db, CancellationToken ct = default)
    {
        var pontos = await db.Pontos.AsNoTracking()
            .Where(p => !p.Revogado)
            .OrderBy(p => p.TunnelIp)
            .Select(p => new { p.Usuario, p.Senha, p.TunnelIp })
            .ToListAsync(ct);

        var linhas = new List<string>
        {
            "# Gerado automaticamente pelo Tunelo. NÃO EDITE: alterações são sobrescritas.",
            "# usuario  servidor  senha  ip-fixo",
        };
        linhas.AddRange(pontos.Select(p => $"\"{p.Usuario}\" * \"{p.Senha}\" {p.TunnelIp}"));

        var destino = options.Value.ChapSecretsPath;
        await Lock.WaitAsync(ct);
        try
        {
            var pasta = Path.GetDirectoryName(destino);
            if (!string.IsNullOrEmpty(pasta)) Directory.CreateDirectory(pasta);

            // Escrita atômica: grava num temporário e renomeia por cima.
            var tmp = destino + ".tmp";
            await File.WriteAllTextAsync(tmp, string.Join('\n', linhas) + "\n", ct);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmp, destino, overwrite: true);
            log.LogInformation("chap-secrets atualizado com {Total} ponto(s) ativo(s)", pontos.Count);
        }
        finally
        {
            Lock.Release();
        }
    }
}
