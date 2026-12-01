using System.Security.Cryptography;

namespace Tunelo.Api.Services;

/// <summary>
/// Código de instalação do primeiro acesso.
/// Enquanto não existe nenhum administrador, a API gera um código aleatório e o
/// escreve no log (docker compose logs api). A tela de primeiro acesso exige esse
/// código, para que ninguém crie o admin antes do dono da VPS, já que o painel
/// fica exposto na internet desde o primeiro "up".
/// </summary>
public sealed class PrimeiroAcesso(ILogger<PrimeiroAcesso> log)
{
    private string? _codigo;

    public void Gerar()
    {
        const string alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var c = RandomNumberGenerator.GetString(alfabeto, 12);
        _codigo = $"{c[..4]}-{c[4..8]}-{c[8..]}";
        log.LogWarning("""

            ==================================================================
              TUNELO - PRIMEIRO ACESSO
              Nenhum administrador cadastrado ainda.
              Abra o painel no navegador e use este código de instalação:

                  {Codigo}

              (o código muda a cada reinício até o admin ser criado)
            ==================================================================
            """, _codigo);
    }

    public bool Conferir(string? codigo) =>
        _codigo is not null && codigo is not null &&
        Tunelo.Api.Seguranca.Igual(codigo.Trim().ToUpperInvariant(), _codigo);

    public void Encerrar() => _codigo = null;
}
