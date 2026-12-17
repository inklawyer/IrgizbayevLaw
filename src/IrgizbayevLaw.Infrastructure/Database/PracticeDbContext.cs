using IrgizbayevLaw.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace IrgizbayevLaw.Infrastructure.Database;

public sealed class PracticeDbContext(DbContextOptions<PracticeDbContext> options) : DbContext(options)
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientContact> ClientContacts => Set<ClientContact>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<LegalCase> Cases => Set<LegalCase>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<FinancialTerm> FinancialTerms => Set<FinancialTerm>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<Distribution> Distributions => Set<Distribution>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<TransferAllocation> TransferAllocations => Set<TransferAllocation>();
    public DbSet<PaymentReversal> PaymentReversals => Set<PaymentReversal>();
    public DbSet<TransferReversal> TransferReversals => Set<TransferReversal>();
    public DbSet<Deadline> Deadlines => Set<Deadline>();
    public DbSet<DeadlineLink> DeadlineLinks => Set<DeadlineLink>();
    public DbSet<DeadlineHistory> DeadlineHistory => Set<DeadlineHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Client>(entity =>
        {
            entity.ToTable("Clients");
            entity.HasKey(x => x.ClientId);
            entity.Property(x => x.ClientId).HasColumnName("ClientId");
            entity.Property(x => x.FullName).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Iin).HasMaxLength(12);
            entity.Property(x => x.BirthDate).HasColumnName("BirthDate");
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();
            entity.HasIndex(x => x.Iin);
            entity.HasIndex(x => x.FullName);
            entity.HasMany(x => x.Contacts).WithOne(x => x.Client)
                .HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ClientContact>(entity =>
        {
            entity.ToTable("ClientContacts");
            entity.HasKey(x => x.ContactId);
            entity.Property(x => x.ContactType).IsRequired();
            entity.Property(x => x.ContactValue).IsRequired();
        });

        modelBuilder.Entity<Contract>(entity =>
        {
            entity.ToTable("Contracts");
            entity.HasKey(x => x.ContractId);
            entity.Property(x => x.SignedBy).IsRequired();
            entity.Property(x => x.Status).IsRequired();
            entity.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => x.ClientId);
        });

        modelBuilder.Entity<LegalCase>(entity =>
        {
            entity.ToTable("Cases");
            entity.HasKey(x => x.CaseId);
            entity.Property(x => x.CaseNumber).IsRequired();
            entity.Property(x => x.CategoryCode).IsRequired();
            entity.Property(x => x.Title).IsRequired();
            entity.Property(x => x.ContractStatus).IsRequired();
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();
            entity.HasIndex(x => x.CaseNumber).IsUnique();
            entity.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Assignment>(entity =>
        {
            entity.ToTable("Assignments");
            entity.HasKey(x => x.AssignmentId);
            entity.Property(x => x.AssignmentNumber).IsRequired();
            entity.Property(x => x.Title).IsRequired();
            entity.Property(x => x.ContractStatus).IsRequired();
            entity.Property(x => x.CreatedAt).IsRequired();
            entity.Property(x => x.UpdatedAt).IsRequired();
            entity.HasIndex(x => x.AssignmentNumber).IsUnique();
            entity.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FinancialTerm>(e =>
        {
            e.ToTable("FinancialTerms"); e.HasKey(x => x.FinancialTermsId);
            e.Property(x => x.FinancialTermsId).HasColumnName("FinancialTermsId");
            e.Property(x => x.ValidFrom).IsRequired(); e.Property(x => x.ContractParty).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => new { x.CaseId, x.ValidFrom });
            e.HasIndex(x => new { x.AssignmentId, x.ValidFrom });
        });
        modelBuilder.Entity<Payment>(e =>
        {
            e.ToTable("Payments"); e.HasKey(x => x.PaymentId);
            e.Property(x => x.PaymentDate).IsRequired(); e.Property(x => x.ReceivedBy).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasMany(x => x.Allocations).WithOne().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<PaymentAllocation>(e =>
        {
            e.ToTable("PaymentAllocations"); e.HasKey(x => x.AllocationId);
            e.Property(x => x.AllocatedAt).IsRequired();
            e.HasOne(x => x.Distribution).WithOne().HasForeignKey<Distribution>(x => x.AllocationId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Distribution>(e =>
        {
            e.ToTable("Distributions"); e.HasKey(x => x.DistributionId);
            e.Property(x => x.ContractPartySnapshot).IsRequired(); e.Property(x => x.TermsDateSnapshot).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
        });
        modelBuilder.Entity<Transfer>(e =>
        {
            e.ToTable("Transfers"); e.HasKey(x => x.TransferId);
            e.Property(x => x.TransferDate).IsRequired(); e.Property(x => x.FromParty).IsRequired();
            e.Property(x => x.ToParty).IsRequired(); e.Property(x => x.CreatedAt).IsRequired();
            e.HasMany(x => x.Allocations).WithOne().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<TransferAllocation>(e =>
        {
            e.ToTable("TransferAllocations"); e.HasKey(x => x.TransferAllocationId);
            e.Property(x => x.CreatedAt).IsRequired();
        });
        modelBuilder.Entity<PaymentReversal>(e =>
        {
            e.ToTable("PaymentReversals"); e.HasKey(x => x.PaymentReversalId);
            e.HasIndex(x => x.PaymentId).IsUnique();
            e.Property(x => x.ReversalDate).IsRequired(); e.Property(x => x.Reason).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
        });
        modelBuilder.Entity<TransferReversal>(e =>
        {
            e.ToTable("TransferReversals"); e.HasKey(x => x.TransferReversalId);
            e.HasIndex(x => x.TransferId).IsUnique();
            e.Property(x => x.ReversalDate).IsRequired(); e.Property(x => x.Reason).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
        });
        modelBuilder.Entity<Deadline>(e =>
        {
            e.ToTable("Deadlines"); e.HasKey(x => x.DeadlineId);
            e.Property(x => x.Title).IsRequired(); e.Property(x => x.DueDate).IsRequired();
            e.Property(x => x.Status).IsRequired(); e.Property(x => x.CreatedAt).IsRequired();
            e.HasMany(x => x.Links).WithOne().HasForeignKey(x => x.DeadlineId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DueDate, x.Status });
        });
        modelBuilder.Entity<DeadlineLink>(e =>
        {
            e.ToTable("DeadlineLinks"); e.HasKey(x => x.DeadlineLinkId);
        });
        modelBuilder.Entity<DeadlineHistory>(e =>
        {
            e.ToTable("DeadlineHistory"); e.HasKey(x => x.HistoryId);
            e.Property(x => x.NewDueDate).IsRequired(); e.Property(x => x.ChangeDate).IsRequired();
        });
    }
}
