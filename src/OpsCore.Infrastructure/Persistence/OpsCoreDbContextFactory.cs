using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OpsCore.Infrastructure.Persistence;

public sealed class OpsCoreDbContextFactory : IDesignTimeDbContextFactory<OpsCoreDbContext>
{
    public OpsCoreDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<OpsCoreDbContext>();
        var connectionString = Environment.GetEnvironmentVariable("OPSCORE_SQLSERVER_CONNECTION")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=OpsCoreDb;Trusted_Connection=True;TrustServerCertificate=True;";

        optionsBuilder.UseSqlServer(connectionString, sql =>
        {
            sql.MigrationsAssembly(typeof(OpsCoreDbContext).Assembly.FullName);
            sql.EnableRetryOnFailure(3);
        });

        return new OpsCoreDbContext(optionsBuilder.Options);
    }
}
