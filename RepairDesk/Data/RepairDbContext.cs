using System.IO;
using Microsoft.EntityFrameworkCore;
using RepairDesk.Domain;

namespace RepairDesk.Data;

public sealed class RepairDbContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<RepairOrder> Orders => Set<RepairOrder>();
    public DbSet<RepairWork> Works => Set<RepairWork>();
    public DbSet<SparePart> SpareParts => Set<SparePart>();
    public DbSet<PartUsage> PartUsages => Set<PartUsage>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<ServiceRate> Rates => Set<ServiceRate>();
    public DbSet<OrderTransition> Transitions => Set<OrderTransition>();
    public DbSet<PlannedWork> PlannedWorks => Set<PlannedWork>();
    public DbSet<CompanyDetails> CompanyProfiles => Set<CompanyDetails>();
    public DbSet<StoredOrderDocument> OrderDocuments => Set<StoredOrderDocument>();

    public void Initialize()
    {
        if (Database.EnsureCreated()) return;

        // Upgrade databases created by the prototype without replacing their orders.
        using var tx = Database.BeginTransaction();
        Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS Employees (Id INTEGER PRIMARY KEY, Login TEXT NOT NULL, Name TEXT NOT NULL, Role INTEGER NOT NULL, PasswordHash TEXT NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Employees_Login ON Employees(Login);
            CREATE TABLE IF NOT EXISTS Rates (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS Transitions (Id INTEGER PRIMARY KEY, RepairOrderId INTEGER NOT NULL REFERENCES Orders(Id) ON DELETE CASCADE,
                "From" INTEGER NULL, "To" INTEGER NOT NULL, ChangedAt TEXT NOT NULL, EmployeeName TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_Transitions_RepairOrderId ON Transitions(RepairOrderId);
            CREATE TABLE IF NOT EXISTS PlannedWorks (Id INTEGER PRIMARY KEY, RepairOrderId INTEGER NOT NULL REFERENCES Orders(Id) ON DELETE CASCADE,
                Description TEXT NOT NULL, Price TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS IX_PlannedWorks_RepairOrderId ON PlannedWorks(RepairOrderId);
            CREATE TABLE IF NOT EXISTS CompanyProfiles (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Address TEXT NOT NULL,
                TaxId TEXT NOT NULL, Registration TEXT NOT NULL, Phone TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS OrderDocuments (Id INTEGER PRIMARY KEY, RepairOrderId INTEGER NOT NULL REFERENCES Orders(Id) ON DELETE CASCADE,
                Kind INTEGER NOT NULL, Content TEXT NOT NULL, IsDraft INTEGER NOT NULL DEFAULT 0);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_OrderDocuments_RepairOrderId_Kind ON OrderDocuments(RepairOrderId, Kind);
            """);
        AddColumn("Orders", "Accessories", "TEXT NOT NULL DEFAULT ''");
        AddColumn("Orders", "Estimate", "TEXT NOT NULL DEFAULT '0.0'");
        AddColumn("Orders", "DiagnosedAt", "TEXT NULL");
        AddColumn("Orders", "DecisionAt", "TEXT NULL");
        AddColumn("Orders", "IssuedAt", "TEXT NULL");
        AddColumn("Orders", "TechnicianId", "INTEGER NULL REFERENCES Employees(Id)");
        AddColumn("Works", "PerformedAt", "TEXT NULL");
        AddColumn("Works", "PerformedBy", "TEXT NOT NULL DEFAULT ''");
        AddColumn("OrderDocuments", "IsDraft", "INTEGER NOT NULL DEFAULT 0");
        Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_Orders_TechnicianId ON Orders(TechnicianId)");
        tx.Commit();

        void AddColumn(string table, string name, string definition)
        {
            // Only the fixed table/column definitions above are used here.
            using var command = Database.GetDbConnection().CreateCommand();
            command.Transaction = Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(tx);
            command.CommandText = $"PRAGMA table_info({table})";
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                    if (reader.GetString(1) == name) return;
            command.CommandText = $"ALTER TABLE {table} ADD COLUMN {name} {definition}";
            command.ExecuteNonQuery();
        }
    }

    public static string DatabasePath
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable("REPAIRDESK_DB_PATH");
            if (!string.IsNullOrWhiteSpace(overridePath)) return Path.GetFullPath(overridePath);
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RepairDesk");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, "repair.db");
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={DatabasePath}");

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<RepairOrder>().Ignore(x => x.Total).Ignore(x => x.Number).Ignore(x => x.StatusName).Ignore(x => x.CustomerName).Ignore(x => x.DeviceName);
        model.Entity<PartUsage>().Ignore(x => x.PartName).Ignore(x => x.Sum);
        model.Entity<SparePart>().Property(x => x.Price).HasConversion<string>();
        model.Entity<RepairWork>().Property(x => x.Price).HasConversion<string>();
        model.Entity<PartUsage>().Property(x => x.UnitPrice).HasConversion<string>();
        model.Entity<SparePart>().HasIndex(x => x.Article).IsUnique();
        model.Entity<Employee>().HasIndex(x => x.Login).IsUnique();
        model.Entity<PlannedWork>().HasOne<RepairOrder>().WithMany().HasForeignKey(x => x.RepairOrderId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<StoredOrderDocument>().HasOne<RepairOrder>().WithMany().HasForeignKey(x => x.RepairOrderId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<StoredOrderDocument>().HasIndex(x => new { x.RepairOrderId, x.Kind }).IsUnique();
        model.Entity<PartUsage>().HasOne(x => x.SparePart).WithMany().OnDelete(DeleteBehavior.Restrict);
    }
}
