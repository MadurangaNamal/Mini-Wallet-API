using Microsoft.EntityFrameworkCore;
using MiniWallet.API.Models;

namespace MiniWallet.API.Data;

public class MiniWalletDBContext : DbContext
{
    private const string DecimalColumnType = "decimal(18,2)";

    public MiniWalletDBContext(DbContextOptions<MiniWalletDBContext> options)
        : base(options)
    {
    }

    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<WalletTransaction> WalletTransactions => Set<WalletTransaction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Wallet>(entity =>
        {
            entity.ToTable("Wallets");
            entity.HasKey(w => w.Id);

            entity.Property(w => w.Name)
            .HasMaxLength(150)
            .IsRequired();

            entity.Property(w => w.Email)
            .HasMaxLength(254)
            .IsRequired();

            entity.Property(w => w.MobileNumber)
            .HasMaxLength(20)
            .IsRequired();

            entity.Property(w => w.Balance)
            .HasColumnType(DecimalColumnType);

            entity.HasIndex(w => w.Email)
            .IsUnique();

            entity.HasIndex(w => w.MobileNumber)
            .IsUnique();
        });

        modelBuilder.Entity<WalletTransaction>(entity =>
        {
            entity.ToTable("WalletTransactions");
            entity.HasKey(t => t.Id);

            entity.Property(t => t.Amount)
            .HasColumnType(DecimalColumnType);

            entity.Property(t => t.BalanceBefore)
            .HasColumnType(DecimalColumnType);

            entity.Property(t => t.BalanceAfter)
            .HasColumnType(DecimalColumnType);

            entity.Property(t => t.ReferenceId)
            .HasMaxLength(100).IsRequired();

            entity.Property(t => t.Description)
            .HasMaxLength(250);

            entity.HasOne(t => t.Wallet)
                  .WithMany(w => w.Transactions)
                  .HasForeignKey(t => t.WalletId)
                  .OnDelete(DeleteBehavior.Restrict);

            // Idempotency: same ReferenceId can't be applied twice to the same wallet.
            entity.HasIndex(t => new { t.WalletId, t.ReferenceId })
            .IsUnique();

            entity.HasIndex(t => new { t.WalletId, t.CreatedAt });
            entity.HasIndex(t => t.TransferId);
        });

        base.OnModelCreating(modelBuilder);
    }
}
