using Microsoft.EntityFrameworkCore;

namespace KoopApp.Api.Infrastructure.Persistence;

// Şimdilik varlık yok; Faz 1'de üye/rol varlıkları ile dolacak.
public class KoopAppDbContext(DbContextOptions<KoopAppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Varlık yapılandırmaları ayrı IEntityTypeConfiguration sınıflarında tutulup buradan toplu uygulanır.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(KoopAppDbContext).Assembly);
    }
}
