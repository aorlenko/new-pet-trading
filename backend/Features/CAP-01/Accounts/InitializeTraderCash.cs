using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TradingPets.Api.FeatureRegistration;
using TradingPets.Api.Identity;
using TradingPets.Api.Persistence;

namespace TradingPets.Api.Accounts;

internal sealed class InitializeTraderCash(TradingPetsDbContext database, IConfiguration configuration)
    : IBackendStartupTask
{
    public int Order => 0;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.BeginTransactionAsync(cancellationToken);
        var accounts = database.Set<TraderCashPosition>();
        var existingTraderIds = await accounts.Select(account => account.TraderId).ToHashSetAsync(cancellationToken);

        foreach (var trader in ExerciseTraders.All)
        {
            if (!existingTraderIds.Contains(trader.TraderId))
            {
                accounts.Add(new TraderCashPosition(trader.TraderId, ReadStartingCash(trader.TraderId)));
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private decimal ReadStartingCash(string traderId)
    {
        var key = $"Accounts:StartingCash:{traderId}";
        var value = configuration[key];
        if (value is null)
        {
            return 0m;
        }

        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var cash)
            || cash < 0m)
        {
            throw new InvalidOperationException($"{key} must contain a nonnegative dollar amount.");
        }

        return cash;
    }
}
