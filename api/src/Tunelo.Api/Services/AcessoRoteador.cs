using System.Collections.Concurrent;

namespace Tunelo.Api.Services;

/// <summary>
/// Sessões de acesso remoto ao painel web dos roteadores, pela "ponte" do Tunelo.
///
/// Fluxo: o admin (logado no painel) pede acesso a um ponto → recebe um link de
/// uso único (válido por 2 min) → ao abrir, o link vira uma sessão guardada num
/// cookie HttpOnly → enquanto a sessão estiver ativa (30 min sem uso a encerram),
/// tudo o que chega na porta da ponte é repassado para http://IP-do-túnel:porta.
/// Fica tudo em memória: reiniciar a API encerra as pontes abertas.
/// </summary>
public sealed class AcessoRoteador
{
    public sealed record Destino(Guid PontoId, string PontoNome, string Ip, int Porta, string AbertoPor);

    private sealed class Sessao(Destino destino)
    {
        public Destino Destino { get; } = destino;
        public DateTime UltimoUso { get; set; } = DateTime.UtcNow;
    }

    private static readonly TimeSpan ValidadeLink = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Inatividade = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, (Destino Destino, DateTime Expira)> _links = new();
    private readonly ConcurrentDictionary<string, Sessao> _sessoes = new();

    /// <summary>Gera o link de uso único para abrir a ponte.</summary>
    public string CriarLink(Destino destino)
    {
        Limpar();
        var token = Seguranca.NovoToken("rt_");
        _links[token] = (destino, DateTime.UtcNow + ValidadeLink);
        return token;
    }

    /// <summary>Troca o link (uso único) por uma sessão. Devolve null se inválido ou vencido.</summary>
    public (string SessaoId, Destino Destino)? Abrir(string? token)
    {
        if (token is null || !_links.TryRemove(token, out var link) || link.Expira < DateTime.UtcNow) return null;
        var id = Seguranca.NovoToken("rs_");
        _sessoes[id] = new Sessao(link.Destino);
        return (id, link.Destino);
    }

    /// <summary>Destino da sessão (renova o prazo de inatividade a cada uso).</summary>
    public Destino? Obter(string? sessaoId)
    {
        if (sessaoId is null || !_sessoes.TryGetValue(sessaoId, out var s)) return null;
        if (DateTime.UtcNow - s.UltimoUso > Inatividade)
        {
            _sessoes.TryRemove(sessaoId, out _);
            return null;
        }
        s.UltimoUso = DateTime.UtcNow;
        return s.Destino;
    }

    public void Encerrar(string? sessaoId)
    {
        if (sessaoId is not null) _sessoes.TryRemove(sessaoId, out _);
    }

    private void Limpar()
    {
        var agora = DateTime.UtcNow;
        foreach (var (k, v) in _links) if (v.Expira < agora) _links.TryRemove(k, out _);
        foreach (var (k, v) in _sessoes) if (agora - v.UltimoUso > Inatividade) _sessoes.TryRemove(k, out _);
    }
}
