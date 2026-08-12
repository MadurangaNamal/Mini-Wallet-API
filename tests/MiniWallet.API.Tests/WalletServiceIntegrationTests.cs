using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MiniWallet.API.Data;
using MiniWallet.API.Services;
using Moq;

namespace MiniWallet.API.Tests;

public class WalletServiceIntegrationTests : IAsyncLifetime
{
    private MiniWalletDBContext _dbContext;
    private WalletService _walletService;
    private readonly Mock<ILogger<WalletService>> _mockLogger;

    public WalletServiceIntegrationTests()
    {
        _mockLogger = new Mock<ILogger<WalletService>>();
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MiniWalletDBContext>()
           .UseSqlite("Data Source=:MiniWalletTestDb:")
           .Options;

        _dbContext = new MiniWalletDBContext(options);
        await _dbContext.Database.EnsureCreatedAsync();

        _walletService = new WalletService(_dbContext, _mockLogger.Object);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.Database.EnsureDeletedAsync();
        await _dbContext.DisposeAsync();
    }

    [Fact]
    public void sampleTest()
    {
        Assert.True(true);
    }
}
