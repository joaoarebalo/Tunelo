namespace Tunelo.Api;

/// <summary>Configurações do Tunelo (seção "Tunelo" / variáveis Tunelo__*).</summary>
public sealed class TuneloOptions
{
    /// <summary>Duração da sessão de login do painel.</summary>
    public int SessaoDias { get; set; } = 7;

    /// <summary>Segredo usado pelos scripts da VPN para avisar a API (obrigatório).</summary>
    public string InternalSecret { get; set; } = "";

    /// <summary>Endereço público da VPS (IP ou domínio), mostrado nas instruções do roteador.</summary>
    public string PublicHost { get; set; } = "";

    /// <summary>Arquivo de credenciais lido pelo pppd (volume compartilhado com a VPN).</summary>
    public string ChapSecretsPath { get; set; } = "/data/chap-secrets";

    /// <summary>Pasta onde a VPN registra as sessões ativas (uma por interface pppN).</summary>
    public string SessionsPath { get; set; } = "/data/sessions";

    /// <summary>Prefixo da rede do túnel. O servidor é .1; os pontos recebem IPs fixos do pool.</summary>
    public string TunnelPrefix { get; set; } = "10.100.0.";
    public int PoolStart { get; set; } = 11;
    public int PoolEnd { get; set; } = 249;

    /// <summary>Porta RAW da impressora (redirecionada pelo roteador do ponto).</summary>
    public int PrinterPort { get; set; } = 9100;

    /// <summary>Consulta o estado da impressora (~HS, Zebra/ZPL) antes de imprimir.</summary>
    public bool HostStatusEnabled { get; set; } = true;

    public int ConnectTimeoutSeconds { get; set; } = 5;
    /// <summary>Tentativas de envio antes de marcar FALHA (as esperas com o túnel offline não contam).</summary>
    public int MaxTentativas { get; set; } = 3;

    /// <summary>Porta interna da "ponte" até o painel web dos roteadores.</summary>
    public int PontePorta { get; set; } = 8081;

    /// <summary>Porta pública (no host) em que a ponte fica acessível. Usada para montar o link no painel.</summary>
    public int PontePortaPublica { get; set; } = 8881;

    /// <summary>Trabalhos pendentes há mais que isso são marcados como FALHA (expirado).</summary>
    public int ExpiraEmHoras { get; set; } = 24;
}
