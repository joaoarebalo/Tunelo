namespace Tunelo.Api.Data;

public enum StatusImpressao { Pendente, Processando, Sucesso, Falha, Incerto }

public enum StatusImpressora { Desconhecido, Ok, SemPapel, Pausada, CabecaAberta, Inacessivel }

/// <summary>Um ponto de impressão: um roteador dedicado + uma impressora.</summary>
public sealed class Ponto
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Nome { get; set; }

    /// <summary>Usuário L2TP do roteador.</summary>
    public required string Usuario { get; set; }

    /// <summary>Senha L2TP. Fica em texto puro porque o CHAP exige (mesmo nível de confiança do chap-secrets).</summary>
    public required string Senha { get; set; }

    /// <summary>IP fixo do roteador dentro do túnel (ex.: 10.100.0.11).</summary>
    public required string TunnelIp { get; set; }

    public int Porta { get; set; } = 9100;
    public bool Revogado { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;

    public bool Online { get; set; }
    public string? Interface { get; set; }
    public DateTime? UltimaConexaoEm { get; set; }
    public DateTime? UltimaQuedaEm { get; set; }

    public StatusImpressora StatusImpressora { get; set; } = StatusImpressora.Desconhecido;
    public DateTime? StatusImpressoraEm { get; set; }
}

/// <summary>Um trabalho de impressão na fila.</summary>
public sealed class Impressao
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PontoId { get; set; }
    public Ponto? Ponto { get; set; }

    public required string Zpl { get; set; }
    public int Copias { get; set; } = 1;

    public StatusImpressao Status { get; set; } = StatusImpressao.Pendente;
    public int Tentativas { get; set; }
    public string? Erro { get; set; }

    /// <summary>Chave enviada pelo sistema de origem para evitar impressão duplicada.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Nome do token que criou o trabalho (ou "painel").</summary>
    public string? Origem { get; set; }

    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime AtualizadoEm { get; set; } = DateTime.UtcNow;
    public DateTime ProximaTentativaEm { get; set; } = DateTime.UtcNow;
    public DateTime? ConcluidaEm { get; set; }
}

/// <summary>Trilha de auditoria: conexões da VPN, impressões, cadastro e revogação.</summary>
public sealed class Evento
{
    public long Id { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public required string Tipo { get; set; }
    public string Nivel { get; set; } = "info";
    public required string Mensagem { get; set; }
    public Guid? PontoId { get; set; }
    public Guid? ImpressaoId { get; set; }
}

/// <summary>Administrador do painel. O primeiro é criado na tela de primeiro acesso.</summary>
public sealed class Usuario
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Nome { get; set; }
    public required string Login { get; set; }
    public required string SenhaHash { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime? UltimoLoginEm { get; set; }
}

/// <summary>Sessão de login do painel (o token fica só com o navegador; aqui vai o hash).</summary>
public sealed class Sessao
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public required string TokenHash { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime ExpiraEm { get; set; }
}

/// <summary>Token de acesso dos sistemas que mandam imprimir (ERP, WMS...).</summary>
public sealed class ApiToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Nome { get; set; }
    public required string Prefixo { get; set; }
    public required string Hash { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime? RevogadoEm { get; set; }
    public DateTime? UltimoUsoEm { get; set; }
}
