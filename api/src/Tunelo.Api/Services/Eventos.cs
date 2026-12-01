using Tunelo.Api.Data;

namespace Tunelo.Api.Services;

public static class TiposEvento
{
    public const string VpnConectou = "VPN_CONECTOU";
    public const string VpnCaiu = "VPN_CAIU";
    public const string PontoCriado = "PONTO_CRIADO";
    public const string PontoRevogado = "PONTO_REVOGADO";
    public const string PontoReativado = "PONTO_REATIVADO";
    public const string Impressao = "IMPRESSAO";
    public const string Impressora = "IMPRESSORA";
    public const string Token = "TOKEN";
    public const string Sistema = "SISTEMA";
}

public static class EventosExtensions
{
    /// <summary>Adiciona um evento à trilha de auditoria (salvo no próximo SaveChanges).</summary>
    public static void Registrar(this TuneloDb db, string tipo, string mensagem,
        string nivel = "info", Guid? pontoId = null, Guid? impressaoId = null)
    {
        db.Eventos.Add(new Evento
        {
            Tipo = tipo,
            Mensagem = mensagem,
            Nivel = nivel,
            PontoId = pontoId,
            ImpressaoId = impressaoId,
        });
    }
}
