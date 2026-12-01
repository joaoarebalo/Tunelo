using Microsoft.EntityFrameworkCore;
using Tunelo.Api.Data;
using Tunelo.Api.Services;

namespace Tunelo.Api.Endpoints;

/// <summary>
/// Chamado pelos scripts ip-up/ip-down da VPN (mesmo namespace de rede, 127.0.0.1)
/// para registrar conexões e quedas na hora em que acontecem.
/// </summary>
public static class InternoApi
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/internal").ExigirInterno();

        g.MapPost("/vpn/eventos", async (VpnEventoRequest req, TuneloDb db, Despachante despachante) =>
        {
            var p = await db.Pontos.FirstOrDefaultAsync(x => x.Usuario == req.Usuario);
            if (p is null)
            {
                db.Registrar(TiposEvento.Sistema, $"Evento de VPN de usuário desconhecido: {req.Usuario} ({req.Tipo})", "aviso");
                await db.SaveChangesAsync();
                return Results.Ok();
            }

            if (req.Tipo == "up")
            {
                p.Online = true;
                p.Interface = req.Interface;
                p.UltimaConexaoEm = DateTime.UtcNow;
                db.Registrar(TiposEvento.VpnConectou, $"'{p.Nome}' conectado ({req.Ip} via {req.Interface})", "info", p.Id);
            }
            else if (p.Online && p.Interface is not null && req.Interface is not null && p.Interface != req.Interface)
            {
                // O roteador reconectou (sessão nova em outra interface) antes de a
                // sessão antiga expirar: a queda da antiga não deixa o ponto offline.
                db.Registrar(TiposEvento.VpnCaiu,
                    $"'{p.Nome}': sessão antiga ({req.Interface}) encerrada; continua conectado via {p.Interface}", "info", p.Id);
            }
            else
            {
                p.Online = false;
                p.Interface = null;
                p.UltimaQuedaEm = DateTime.UtcNow;
                db.Registrar(TiposEvento.VpnCaiu, $"'{p.Nome}' desconectado", "aviso", p.Id);
            }
            await db.SaveChangesAsync();

            // Túnel voltou: libera a fila do ponto na hora
            if (req.Tipo == "up")
            {
                await db.Impressoes
                    .Where(i => i.PontoId == p.Id && i.Status == StatusImpressao.Pendente)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.ProximaTentativaEm, DateTime.UtcNow));
                despachante.Acordar();
            }
            return Results.Ok();
        });
    }
}
