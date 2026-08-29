using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MiniWallet.API.Data;
using MiniWallet.API.DTOs.RequestDtos;
using MiniWallet.API.Exceptions;
using MiniWallet.API.Models;
using MiniWallet.API.Services;
using Moq;

namespace MiniWallet.API.Tests;

public class WalletServiceIntegrationTests : IAsyncLifetime
{
    private SqliteConnection _connection;
    private MiniWalletDBContext _dbContext;
    private WalletService _walletService;
    private readonly Mock<ILogger<WalletService>> _mockLogger;
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public WalletServiceIntegrationTests()
    {
        _mockLogger = new Mock<ILogger<WalletService>>();
    }

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<MiniWalletDBContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new MiniWalletDBContext(options);
        await _dbContext.Database.EnsureCreatedAsync();

        _walletService = new WalletService(_dbContext, _mockLogger.Object);
    }

    public async ValueTask DisposeAsync()
    {
        if (_dbContext != null)
        {
            await _dbContext.Database.EnsureDeletedAsync();
            await _dbContext.DisposeAsync();
        }

        if (_connection != null)
        {
            await _connection.CloseAsync();
            await _connection.DisposeAsync();
        }
    }

    #region CreateWalletAsync Tests

    [Fact]
    public async Task CreateWalletAsync_WithValidRequest_ShouldCreateWallet()
    {
        // Arrange
        CreateWalletRequest request = new CreateWalletRequest
        {
            Name = "Maduranga",
            Email = "maduranga@gmail.com",
            MobileNumber = "0771234567",
            InitialBalance = 1000m
        };

        // Act
        var result = await _walletService.CreateWalletAsync(request, CancellationToken);

        // Assert
        Assert.NotNull(result);
        Assert.NotEqual(Guid.Empty, result.WalletId);
        Assert.Equal("Maduranga", result.Name);
        Assert.Equal("maduranga@gmail.com", result.Email);
        Assert.Equal("0771234567", result.MobileNumber);
        Assert.Equal(1000, result.Balance);

        // Verify persisted
        var persisted = await _dbContext.Wallets.FindAsync([result.WalletId], CancellationToken);
        Assert.NotNull(persisted);
        Assert.Equal(1000, persisted.Balance);
    }

    [Fact]
    public async Task CreateWalletAsync_WithDuplicateEmail_ShouldThrowConflictException()
    {
        // Arrange
        CreateWalletRequest request = new CreateWalletRequest
        {
            Name = "Maduranga",
            Email = "maduranga@gmail.com",
            MobileNumber = "0771234567",
            InitialBalance = 1000m
        };

        await _walletService.CreateWalletAsync(request, CancellationToken);

        CreateWalletRequest duplicateRequest = new CreateWalletRequest
        {
            Name = "Maduranga N",
            Email = "maduranga@gmail.com",
            MobileNumber = "0771234578",
            InitialBalance = 15000m
        };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ConflictAppException>(
            () => _walletService.CreateWalletAsync(duplicateRequest, CancellationToken));

        Assert.Contains("already exists", exception.Message);
    }

    [Fact]
    public async Task CreateWalletAsync_WithDuplicateMobileNumber_ShouldThrowConflictException()
    {
        // Arrange
        CreateWalletRequest request = new CreateWalletRequest
        {
            Name = "Maduranga",
            Email = "maduranga@gmail.com",
            MobileNumber = "0771234567",
            InitialBalance = 1000m
        };

        await _walletService.CreateWalletAsync(request, CancellationToken);

        CreateWalletRequest duplicateRequest = new CreateWalletRequest
        {
            Name = "Maduranga N",
            Email = "madurangan@gmail.com",
            MobileNumber = "0771234567",
            InitialBalance = 15000m
        };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ConflictAppException>(
            () => _walletService.CreateWalletAsync(duplicateRequest, CancellationToken));

        Assert.Contains("already exists", exception.Message);
    }

    [Theory]
    [InlineData("  maduranga@gmail.com  ", "maduranga@gmail.com")]
    [InlineData("MADURANGA@GMAIL.COM", "maduranga@gmail.com")]
    [InlineData("Maduranga@Gmail.Com", "maduranga@gmail.com")]
    public async Task CreateWalletAsync_ShouldNormalizeEmailToLowercase(string email, string expected)
    {
        // Arrange
        CreateWalletRequest request = new CreateWalletRequest
        {
            Name = "Maduranga",
            Email = email,
            MobileNumber = "0771234567",
            InitialBalance = 1000m
        };

        // Act
        var result = await _walletService.CreateWalletAsync(request, CancellationToken);

        // Assert
        Assert.Equal(expected, result.Email);
    }

    [Fact]
    public async Task CreateWalletAsync_ShouldNormalizeMobileNumber()
    {
        // Arrange
        CreateWalletRequest request = new CreateWalletRequest
        {
            Name = "Maduranga",
            Email = "maduranga@gmail.com",
            MobileNumber = " 0771234567",
            InitialBalance = 1000m
        };

        // Act
        var result = await _walletService.CreateWalletAsync(request, CancellationToken);

        // Assert
        Assert.Equal("0771234567", result.MobileNumber);
    }

    #endregion

    #region GetBalanceAsync Tests

    [Fact]
    public async Task GetBalanceAsync_WithValidWalletId_ShouldReturnBalance()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);

        // Act
        var walletResponse = await _walletService.GetBalanceAsync(wallet!.Id, CancellationToken);

        // Assert
        Assert.NotNull(wallet);
        Assert.NotNull(walletResponse);
        Assert.Equal(wallet.Id, walletResponse.WalletId);
        Assert.Equal(walletResponse.Balance, wallet.Balance);
    }

    [Fact]
    public async Task GetBalanceAsync_WithInvalidWalletId_ShouldThrowNotFoundException()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<NotFoundException>(
             async () => await _walletService.GetBalanceAsync(Guid.NewGuid(), CancellationToken));

        Assert.Contains("was not found", exception.Message);
    }

    #endregion

    #region CreditAsync Tests

    [Fact]
    public async Task CreditAsync_WithValidRequest_ShouldCreditWalletAndCreateTransaction()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new CreditRequest
        {
            Amount = 500,
            ReferenceId = "credit-001",
            Description = "Deposit"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act
        var creditResponse = await walletService.CreditAsync(wallet!.Id, request, CancellationToken);

        // Assert

        Assert.NotNull(wallet);
        Assert.Equal(5000, creditResponse.BalanceBefore);
        Assert.Equal(5500, creditResponse.BalanceAfter);

        var updatedWallet = await _dbContext.Wallets.FindAsync(new object[] { wallet.Id }, CancellationToken);

        Assert.NotNull(updatedWallet);
        Assert.Equal(5500, updatedWallet.Balance);
    }

    [Fact]
    public async Task CreditAsync_WithZeroAmount_ShouldThrowValidationException()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new CreditRequest
        {
            Amount = 0,
            ReferenceId = "credit-001",
            Description = "Deposit"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act & Assert

        Assert.NotNull(wallet);
        var exception = await Assert.ThrowsAsync<ValidationAppException>(
            async () => await walletService.CreditAsync(wallet.Id, request, CancellationToken));

        Assert.Contains("must be greater than 0", exception.Message);
    }

    [Fact]
    public async Task CreditAsync_WithNegativeAmount_ShouldThrowValidationException()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new CreditRequest
        {
            Amount = -1000,
            ReferenceId = "credit-001",
            Description = "Deposit"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act & Assert

        Assert.NotNull(wallet);
        var exception = await Assert.ThrowsAsync<ValidationAppException>(
            async () => await walletService.CreditAsync(wallet.Id, request, CancellationToken));

        Assert.Contains("must be greater than 0", exception.Message);

    }

    [Fact]
    public async Task CreditAsync_WithDuplicateReference_ShouldThrowConflictException()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new CreditRequest
        {
            Amount = 1000,
            ReferenceId = "credit-001",
            Description = "Deposit"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);
        await walletService.CreditAsync(wallet!.Id, request, CancellationToken);

        var duplicateRequest = new CreditRequest
        {
            Amount = 1000,
            ReferenceId = "credit-001", // same reference ID
            Description = "Deposit"
        };

        // Act & Assert

        Assert.NotNull(wallet);
        var exception = await Assert.ThrowsAsync<ConflictAppException>(
            async () => await walletService.CreditAsync(wallet.Id, duplicateRequest, CancellationToken));

        Assert.Contains("already exists", exception.Message);
    }

    [Fact]
    public async Task CreditAsync_WithInvalidWalletId_ShouldThrowNotFoundException()
    {
        // Arrange
        var request = new CreditRequest
        {
            Amount = 1000,
            ReferenceId = "credit-001",
            Description = "Deposit"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<NotFoundException>(
            async () => await walletService.CreditAsync(Guid.NewGuid(), request, CancellationToken));

        Assert.Contains("was not found", exception.Message);
    }

    #endregion

    #region DebitAsync Tests

    [Fact]
    public async Task DebitAsync_WithValidRequest_ShouldDebitWalletAndCreateTransaction()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new DebitRequest
        {
            Amount = 1500,
            ReferenceId = "debit-001",
            Description = "Bill payment"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act
        var debitResponse = await walletService.DebitAsync(wallet!.Id, request, CancellationToken);

        // Assert
        Assert.Equal(5000, debitResponse.BalanceBefore);
        Assert.Equal(3500, debitResponse.BalanceAfter);

        var updatedWallet = await _dbContext.Wallets.FindAsync(new object[] { wallet.Id }, CancellationToken);

        Assert.NotNull(updatedWallet);
        Assert.Equal(3500, updatedWallet.Balance);
    }

    [Fact]
    public async Task DebitAsync_WithInsufficientBalance_ShouldThrowInsufficientBalanceException()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new DebitRequest
        {
            Amount = 7500,
            ReferenceId = "debit-001",
            Description = "Car service payment"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act & Assert

        Assert.NotNull(wallet);
        var exception = await Assert.ThrowsAsync<InsufficientBalanceException>(
            async () => await walletService.DebitAsync(wallet.Id, request, CancellationToken));

        Assert.Contains("Insufficient balance", exception.Message);
    }

    [Fact]
    public async Task DebitAsync_WithExactBalance_ShouldDebitSuccessfully()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new DebitRequest
        {
            Amount = 5000,
            ReferenceId = "debit-001",
            Description = "Bill payment"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act
        var debitResponse = await walletService.DebitAsync(wallet!.Id, request, CancellationToken);

        // Assert
        Assert.Equal(5000, debitResponse.BalanceBefore);
        Assert.Equal(0, debitResponse.BalanceAfter);

        var updatedWallet = await _dbContext.Wallets.FindAsync(new object[] { wallet.Id }, CancellationToken);

        Assert.NotNull(updatedWallet);
        Assert.Equal(0, updatedWallet.Balance);
    }

    [Fact]
    public async Task DebitAsync_WithExactBalance_ShouldNotThrowAnyException()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new DebitRequest
        {
            Amount = 5000,
            ReferenceId = "debit-001",
            Description = "Bill payment"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act & Assert

        Assert.NotNull(wallet);

        var exception = await Record.ExceptionAsync(() => walletService.DebitAsync(wallet.Id, request, CancellationToken));
        Assert.Null(exception);
    }

    [Fact]
    public async Task DebitAsync_WithDuplicateReference_ShouldThrowConflictException()
    {
        // Arrange
        var wallet = await CreateTestWallet("maduranga@gmail.com", "971501234567", 5000);
        var request = new DebitRequest
        {
            Amount = 1000,
            ReferenceId = "debit-001",
            Description = "Bill payment"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);
        await walletService.DebitAsync(wallet!.Id, request, CancellationToken);

        var secondRequest = new DebitRequest
        {
            Amount = 1000,
            ReferenceId = "debit-001", // same reference ID
            Description = "Bill payment"
        };

        // Act & Assert

        Assert.NotNull(wallet);
        var exception = await Assert.ThrowsAsync<ConflictAppException>(
            async () => await walletService.DebitAsync(wallet.Id, secondRequest, CancellationToken));

        Assert.Contains("already exists", exception.Message);
    }

    [Fact]
    public async Task DebitAsync_WithInvalidWalletId_ShouldThrowNotFoundException()
    {
        // Arrange
        var request = new DebitRequest
        {
            Amount = 100,
            ReferenceId = "debit-001",
            Description = "Mobile Reload"
        };

        var walletService = new TestWalletService(_dbContext, _mockLogger.Object);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<NotFoundException>(
            async () => await walletService.DebitAsync(Guid.NewGuid(), request, CancellationToken));

        Assert.Contains("was not found", exception.Message);
    }

    #endregion

    #region TransferAsync Tests

    #endregion

    #region Helpers

    private async Task<Wallet?> CreateTestWallet(string email, string mobile, decimal balance)
    {
        var request = new CreateWalletRequest
        {
            Name = $"Test User {Guid.NewGuid()}",
            Email = email,
            MobileNumber = mobile,
            InitialBalance = balance
        };

        var response = await _walletService.CreateWalletAsync(request, CancellationToken);
        return await _dbContext.Wallets.FindAsync([response.WalletId], CancellationToken);
    }

    /// <summary>
    /// Override the LockWalletAsync method for testing purposes.
    /// To bypass SQLite's unsupported row-locking syntax (FOR UPDATE, ROWLOCK, etc).
    /// </summary>
    private class TestWalletService : WalletService
    {
        public TestWalletService(MiniWalletDBContext dbContext, ILogger<WalletService> logger)
            : base(dbContext, logger)
        {
        }

        protected override async Task<Wallet?> LockWalletAsync(Guid walletId, CancellationToken ct)
        {
            return await base.DBContext.Wallets.FindAsync(new object[] { walletId }, cancellationToken: ct);
        }
    }

    #endregion

}
