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
    /*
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

        // Act
        var creditResponse = await _walletService.CreditAsync(wallet!.Id, request, CancellationToken);

        // Assert
        Assert.Equal(wallet.Id, creditResponse.WalletId);
        Assert.Equal(TransactionType.Credit, creditResponse.Type);
        Assert.Equal(500, creditResponse.Amount);
        Assert.Equal(5000, creditResponse.BalanceBefore);
        Assert.Equal(5500, creditResponse.BalanceAfter);
        Assert.Equal("credit-001", creditResponse.ReferenceId);
        Assert.Equal(TransactionStatus.Success, creditResponse.Status);

        // Verify wallet balance updated
        var updatedWallet = await _dbContext.Wallets.FindAsync(new object[] { wallet.Id }, CancellationToken);
        Assert.NotNull(updatedWallet);
        Assert.Equal(5500, updatedWallet.Balance);
    }
    */

    #endregion

    #region Helper Methods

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

    #endregion
}
