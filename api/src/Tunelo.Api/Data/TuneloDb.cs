using Microsoft.EntityFrameworkCore;

namespace Tunelo.Api.Data;

public sealed class TuneloDb(DbContextOptions<TuneloDb> options) : DbContext(options)
{
    public DbSet<Ponto> Pontos => Set<Ponto>();
    public DbSet<Impressao> Impressoes => Set<Impressao>();
    public DbSet<Evento> Eventos => Set<Evento>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Sessao> Sessoes => Set<Sessao>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Ponto>(e =>
        {
            e.HasIndex(x => x.Usuario).IsUnique();
            e.HasIndex(x => x.TunnelIp).IsUnique();
            e.Property(x => x.StatusImpressora).HasConversion<string>().HasMaxLength(20);
        });

        b.Entity<Impressao>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.Status, x.ProximaTentativaEm });
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasOne(x => x.Ponto).WithMany().HasForeignKey(x => x.PontoId);
        });

        b.Entity<Evento>(e =>
        {
            e.HasIndex(x => x.CriadoEm);
            e.HasIndex(x => x.PontoId);
        });

        b.Entity<ApiToken>(e => e.HasIndex(x => x.Hash).IsUnique());
        b.Entity<Usuario>(e => e.HasIndex(x => x.Login).IsUnique());
        b.Entity<Sessao>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.Usuario).WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
