using System.Runtime.ExceptionServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Interfaces;
using QuotesApi.Models;

namespace QuotesApi.Messaging;

//The unique index on (SubscriptionName, MessageId) decides who processes a message, not the lookup.
//The row is inserted BEFORE the operation runs, in the same transaction:
//  - a concurrent duplicate waits on the first consumer's uncommitted index entry
//  - if the first commits, the second gets a unique violation and is a duplicate
//  - if the first fails, its row is rolled back and the second takes over
//Writes the operation makes through the same scoped AppDbContext commit or roll back with the row.
public sealed class MessageDeduplicationService(
    AppDbContext dbContext,
    IClock clock) : IMessageDeduplicationService
{
    //SQL Server error numbers for a duplicate key in a unique index and in a unique constraint
    private const int DuplicateIndexKey = 2601;
    private const int DuplicateConstraintKey = 2627;

    public async Task<bool> ProcessOnceAsync(
        string subscriptionName,
        Guid messageId,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        //EnableRetryOnFailure only allows a manual transaction inside its execution strategy,
        //which reruns the whole block after a transient SQL error
        var strategy = dbContext.Database.CreateExecutionStrategy();
        ExceptionDispatchInfo? operationFailure = null;

        var processed = await strategy.ExecuteAsync(
            async token =>
            {
                (var done, operationFailure) =
                    await ProcessInTransactionAsync(subscriptionName, messageId, operation, token);
                return done;
            },
            cancellationToken);

        //Thrown only here, outside the strategy. It counts any TimeoutException as transient, so it would
        //rerun a timed-out operation several times within one delivery. Retrying that is the broker's job.
        operationFailure?.Throw();
        return processed;
    }

    private async Task<(bool Processed, ExceptionDispatchInfo? OperationFailure)> ProcessInTransactionAsync(
        string subscriptionName,
        Guid messageId,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        //A rerun must not see entities tracked by the failed attempt
        dbContext.ChangeTracker.Clear();

        //Disposing without a commit rolls back
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        //Cheap answer for the usual, non-concurrent duplicate
        var alreadyProcessed = await dbContext.ProcessedMessages.AnyAsync(
            m => m.SubscriptionName == subscriptionName && m.MessageId == messageId,
            cancellationToken);
        if (alreadyProcessed)
        {
            return (false, null);
        }

        dbContext.ProcessedMessages.Add(
            new ProcessedMessage(subscriptionName, messageId, clock.UtcNow));

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            //Another consumer committed this message after the lookup above
            return (false, null);
        }

        try
        {
            await operation(cancellationToken);
        }
        catch (Exception exception)
        {
            return (false, ExceptionDispatchInfo.Capture(exception));
        }

        await transaction.CommitAsync(cancellationToken);
        return (true, null);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: DuplicateIndexKey or DuplicateConstraintKey };
}
