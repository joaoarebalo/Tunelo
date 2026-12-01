using Tunelo.Api.Data;

namespace Tunelo.Api.Endpoints;

public sealed record NovaImpressaoRequest(Guid? PontoId, string? Ponto, string Zpl, int? Copias, string? IdempotencyKey);

public sealed record ImpressaoDto(
    Guid Id, Guid PontoId, string? PontoNome, StatusImpressao Status, int Copias, int Tentativas,
    string? Erro, string? Origem, DateTime CriadoEm, DateTime AtualizadoEm, DateTime? ConcluidaEm,
    DateTime ProximaTentativaEm)
{
    public static ImpressaoDto De(Impressao i) => new(
        i.Id, i.PontoId, i.Ponto?.Nome, i.Status, i.Copias, i.Tentativas, i.Erro, i.Origem,
        i.CriadoEm, i.AtualizadoEm, i.ConcluidaEm, i.ProximaTentativaEm);
}

public sealed record PontoDto(
    Guid Id, string Nome, string Usuario, string TunnelIp, int Porta, bool Revogado, bool Online,
    string? Interface, DateTime CriadoEm, DateTime? UltimaConexaoEm, DateTime? UltimaQuedaEm,
    StatusImpressora StatusImpressora, DateTime? StatusImpressoraEm)
{
    public static PontoDto De(Ponto p) => new(
        p.Id, p.Nome, p.Usuario, p.TunnelIp, p.Porta, p.Revogado, p.Online, p.Interface, p.CriadoEm,
        p.UltimaConexaoEm, p.UltimaQuedaEm, p.StatusImpressora, p.StatusImpressoraEm);
}

public sealed record NovoPontoRequest(string Nome);

/// <summary>Dados para configurar o roteador do ponto (mostrados no painel).</summary>
public sealed record CredenciaisDto(
    Guid PontoId, string Nome, string Servidor, string Usuario, string Senha, string TunnelIp,
    int Porta, IReadOnlyList<string> Instrucoes);

public sealed record VpnEventoRequest(string Tipo, string Usuario, string? Interface, string? Ip);

public sealed record NovoTokenRequest(string Nome);

public sealed record TokenDto(Guid Id, string Nome, string Prefixo, DateTime CriadoEm, DateTime? RevogadoEm, DateTime? UltimoUsoEm)
{
    public static TokenDto De(ApiToken t) => new(t.Id, t.Nome, t.Prefixo, t.CriadoEm, t.RevogadoEm, t.UltimoUsoEm);
}

public sealed record TokenCriadoDto(Guid Id, string Nome, string Token);

public sealed record ResumoDto(
    int PontosAtivos, int PontosOnline, int PontosRevogados,
    int Impressoes24h, int Sucesso24h, int Falhas24h, int Incertos, int Pendentes);
